using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SherpaOnnx;
using Whisper.net;

namespace WhisperWindows;

internal sealed class Meeting : IDisposable
{
    private readonly Stopwatch clock = new();
    private readonly List<Track> tracks = [];
    public TimeSpan Elapsed => clock.Elapsed;
    public string? Error => tracks.Select(t => t.Error).FirstOrDefault(e => e != null);

    public Meeting(string folder,int device,bool playback) : this(folder,
        new WaveInEvent { DeviceNumber = device, WaveFormat = new WaveFormat(16000,16,1), BufferMilliseconds = 100 },
        playback ? () => new WasapiLoopbackCapture() : null) { }

    internal Meeting(string folder,IWaveIn mic,Func<IWaveIn>? playback)
    {
        try
        {
            tracks.Add(new Track(folder, "Mic", mic, clock));
            if (playback != null) tracks.Add(new Track(folder,"PC",playback(),clock));
            clock.Start();
            foreach (var track in tracks) track.Start();
        }
        catch { Dispose(); throw; }
    }

    public async Task Stop()
    {
        await Task.WhenAll(tracks.Select(t => t.Stop()));
        clock.Stop();
    }

    private static SpeakerEmbeddingExtractor? OpenSpeakers(string? path)
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            return new SpeakerEmbeddingExtractor(
                new SpeakerEmbeddingExtractorConfig { Model = path, NumThreads = 2, Provider = "cpu" });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    public async Task<bool> Transcribe(WhisperFactory model, string? voicePath, string path,
        IProgress<string> progress, CancellationToken token)
    {
        using var voices = OpenSpeakers(voicePath);
        bool labelsUnavailable = voicePath != null && voices == null;
        using var processor = model.CreateBuilder().WithLanguage("en").Build();
        await using var output = new StreamWriter(path,append:true);
        var sources = tracks.Select(t => t.Read()).ToArray();
        var buffer = new float[16000 * 28];
        for (var block = 0; ; block++)
        {
            token.ThrowIfCancellationRequested();
            var rows = new List<(TimeSpan Time,string Text)>();
            var any = false;
            for (var i = 0; i < sources.Length; i++)
            {
                var count = sources[i].Read(buffer,0,buffer.Length);
                if (count == 0) continue;
                any = true;
                if (count < 1600 || !buffer.AsSpan(0,count).ContainsAnyExceptInRange(-.002f,.002f)) continue;
                // The processor finishes enumerating before the next read reuses the buffer.
                var samples = count == buffer.Length ? buffer : buffer[..count];
                await foreach (var segment in processor.ProcessAsync(samples,token))
                {
                    var text = segment.Text.Trim();
                    if (text.Length == 0) continue;
                    var time = TimeSpan.FromSeconds(28L * block) + segment.Start;
                    var speaker = tracks[i].Label;
                    if (voices != null && !labelsUnavailable)
                    {
                        try { speaker = tracks[i].Identify(voices,samples,segment.Start,segment.End); }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        {
                            // A speaker model failure must not discard the remaining conversation.
                            labelsUnavailable = true;
                        }
                    }
                    rows.Add((time,$"[{time:hh\\:mm\\:ss}] {speaker}: {text}"));
                }
            }
            if (!any) break;
            foreach (var row in rows.OrderBy(r => r.Time)) await output.WriteLineAsync(row.Text + "\n");
            await output.FlushAsync(token);
            progress.Report($"Transcribing · {Math.Min(100, (block+1)*2800 / Math.Max(1,Elapsed.TotalSeconds)):0}%");
        }
        return labelsUnavailable;
    }

    public void Dispose()
    {
        // Always close both temporary files, even if one device fails to release.
        Exception? firstError = null;
        foreach (var track in tracks)
        {
            try { track.Dispose(); }
            catch (Exception ex) { firstError ??= ex; }
        }
        tracks.Clear();
        if (firstError != null) throw new IOException("Error closing meeting audio.",firstError);
    }

    // Each endpoint writes to its own temporary file. Loopback can omit silent
    // intervals entirely, so align resumed packets to a common monotonic clock.
    private sealed class Track : IDisposable
    {
        private readonly IWaveIn input;
        private readonly string label;
        public string Label => label;
        private readonly Stopwatch clock;
        private readonly FileStream file;
        private readonly TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<float[]> centroids = [];
        private volatile bool stopping;
        private volatile string? error;
        public string? Error => error;

        public Track(string folder,string label,IWaveIn input,Stopwatch clock)
        {
            this.input = input;
            this.label = label;
            this.clock = clock;
            try
            {
                Directory.CreateDirectory(folder);
                file = new FileStream(Path.Combine(folder,Guid.NewGuid()+".pcm"),FileMode.CreateNew,
                    FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose);
                input.DataAvailable += Write;
                input.RecordingStopped += End;
            }
            catch { file?.Dispose(); input.Dispose(); throw; }
        }
        public void Start() => input.StartRecording();

        private void Write(object? sender,WaveInEventArgs args)
        {
            if (error != null) return;
            try
            {
                var format = input.WaveFormat;
                long offset = (long)(clock.Elapsed.TotalSeconds * format.SampleRate) * format.BlockAlign - args.BytesRecorded;
                if (offset - file.Position > format.AverageBytesPerSecond / 4) file.Position = offset;
                file.Write(args.Buffer,0,args.BytesRecorded);
            }
            catch (Exception ex) { error = ex.Message; }
        }

        private void End(object? sender,StoppedEventArgs args)
        {
            if (!stopping || args.Exception != null) error ??= args.Exception?.Message ?? label + " disconnected.";
            stopped.TrySetResult();
        }

        public async Task Stop()
        {
            stopping = true;
            if (!stopped.Task.IsCompleted) input.StopRecording();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(8));
        }

        public ISampleProvider Read()
        {
            file.Position = 0;
            var format = input.WaveFormat;
            ISampleProvider source = new RawSourceWaveStream(file,format).ToSampleProvider();
            if (format.Channels > 1)
            {
                var mono = new MultiplexingSampleProvider([source],1);
                mono.ConnectInputToOutput(0,0);
                source = format.Channels == 2 ? source.ToMono() : mono;
            }
            return format.SampleRate == 16000 ? source : new WdlResamplingSampleProvider(source,16000);
        }

        public string Identify(SpeakerEmbeddingExtractor? extractor,float[] samples,TimeSpan start,TimeSpan end)
        {
            if (extractor == null) return label;
            int a = Math.Clamp((int)(start.TotalSeconds*16000),0,samples.Length);
            int b = Math.Clamp((int)(end.TotalSeconds*16000),0,samples.Length);
            if (b-a < 12800) return label + " · unknown";
            using var stream = extractor.CreateStream();
            stream.AcceptWaveform(16000,samples[a..b]);
            stream.InputFinished();
            if (!extractor.IsReady(stream)) return label + " · unknown";
            var vector = extractor.Compute(stream);
            Normalize(vector);
            int best = -1;
            float score = .55f;
            for (int i=0;i<centroids.Count;i++)
            {
                float dot = 0;
                for (int j=0;j<vector.Length;j++) dot += vector[j]*centroids[i][j];
                if (dot > score) { score = dot; best = i; }
            }
            if (best < 0)
            {
                if (centroids.Count >= 24) return label + " · unknown";
                best = centroids.Count;
                centroids.Add(vector);
            }
            else
            {
                var center = centroids[best];
                for (int j=0;j<vector.Length;j++) center[j] = .8f*center[j]+.2f*vector[j];
                Normalize(center);
            }
            return $"{label} · Speaker {best+1}";
        }

        private static void Normalize(float[] vector)
        {
            var length = Math.Max(1e-9f,MathF.Sqrt(vector.Sum(x => x*x)));
            for (int i=0;i<vector.Length;i++) vector[i] /= length;
        }

        public void Dispose()
        {
            stopping = true;
            input.DataAvailable -= Write;
            input.RecordingStopped -= End;
            try { input.Dispose(); }
            finally { file.Dispose(); }
        }
    }
}
