using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace WhisperWindows;

internal sealed class Meeting : IDisposable
{
    private readonly Stopwatch clock = new();
    private readonly List<Track> tracks = [];
    private readonly WaveStream? imported;
    public TimeSpan Elapsed => imported?.TotalTime ?? clock.Elapsed;
    internal bool SilentMic => tracks.Count>0 && tracks[0].Label=="Mic" && tracks[0].Silent;

    // Meter just the existing input buffers. A silent loopback may stop delivering callbacks.
    internal bool MeterEnabled
    {
        get=>tracks.Count>0 && tracks[0].MeterEnabled;
        set { foreach(var track in tracks) track.MeterEnabled=value; }
    }
    internal float Level
    {
        get
        {
            float level=0;
            foreach(var track in tracks) level=Math.Max(level,track.Level);
            return level;
        }
    }

    internal static float Peak(ReadOnlySpan<byte> buffer,WaveFormat format)
    {
        bool pcm=format.Encoding==WaveFormatEncoding.Pcm && format.BitsPerSample==16;
        if(!pcm && (format.BitsPerSample!=32 || format.Encoding!=WaveFormatEncoding.IeeeFloat &&
            !(format is WaveFormatExtensible ext && ext.SubFormat==NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT))) return 0;
        int size=pcm?2:4;
        if(format.BlockAlign<size*format.Channels || format.BlockAlign<=0) return 0;
        int frames=buffer.Length/format.BlockAlign;
        float peak=0;
        for(int frame=0;frame<frames;frame+=Math.Max(1,frames/96))
        for(int ch=0;ch<Math.Min((int)format.Channels,2);ch++)
        {
            var sample=buffer[(frame*format.BlockAlign+ch*size)..];
            float v=pcm?BitConverter.ToInt16(sample)/32768f:BitConverter.ToSingle(sample);
            if(float.IsFinite(v)) peak=Math.Max(peak,Math.Abs(v));
        }
        return Math.Min(1,MathF.Sqrt(peak*2));
    }

    public Meeting(string file)
    {
        if (!Path.IsPathFullyQualified(file) || new Uri(file).IsUnc || !File.Exists(file))
            throw new IOException("Choose an existing local audio file.");
        imported=Path.GetExtension(file).Equals(".wav",StringComparison.OrdinalIgnoreCase)
            ? new WaveFileReader(file) : new MediaFoundationReader(file);
        if(imported.Length==0) { imported.Dispose(); throw new InvalidDataException("This audio file is empty."); }
    }
    private ISampleProvider ReadSource(int index)
    {
        if(imported==null) return tracks[index].Read();
        imported.Position=0;
        return Mono(imported.ToSampleProvider(),imported.WaveFormat);
    }

    internal void EnableCaptions(bool enabled)
    {
        foreach(var track in tracks)
            track.Live=enabled ? new CaptionAudio(track.Format) : null;
    }

    internal float[] CaptionChunk()
    {
        var mix=new float[16000*6];
        int size=0;
        foreach(var track in tracks)
            if(track.Live is { } live) size=Math.Max(size,live.Mix(mix));
        return size==mix.Length ? mix : mix[..size];
    }

    internal static ISampleProvider Mono(ISampleProvider source,WaveFormat format)
    {
        if(format.Channels==2) source=source.ToMono();
        else if(format.Channels>2)
        {
            var mono=new MultiplexingSampleProvider([source],1);
            mono.ConnectInputToOutput(0,0);
            source=mono;
        }
        return format.SampleRate==16000 ? source : new WdlResamplingSampleProvider(source,16000);
    }
    public string? Error => tracks.Select(t => t.Error).FirstOrDefault(e => e != null);

    public Meeting(string folder,int? device,bool playback) : this(folder,
        device is int index ? new WaveInEvent { DeviceNumber = index, WaveFormat = new WaveFormat(16000,16,1), BufferMilliseconds = 100 } : null,
        playback ? () => new WasapiLoopbackCapture() : null) { }

    internal Meeting(string folder,IWaveIn? mic,Func<IWaveIn>? playback)
    {
        try
        {
            if (mic == null && playback == null) throw new ArgumentException("Choose a meeting audio source.");
            if (mic != null) tracks.Add(new Track(folder, "Mic", mic, clock));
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

    internal sealed record Speakers(string[] Names,List<SpeakerAnalysis.Turn>?[] Turns,bool Unavailable);

    internal Speakers AnalyzeSpeakers(string? voicePath,IProgress<string> progress,CancellationToken token,
        int limit,CancellationToken skip,bool detailed)
    {
        var names=imported==null ? tracks.Select(t=>t.Label).ToArray() : new[]{"File"};
        var turns=new List<SpeakerAnalysis.Turn>?[names.Length];
        bool labelsUnavailable=false;
        if (voicePath!=null)
        {
            try
            {
                using var analysisToken=CancellationTokenSource.CreateLinkedTokenSource(token,skip);
                var segmentation=Path.Combine(Path.GetDirectoryName(voicePath)!,ModelFile.Segmentation.Name);
                if (!File.Exists(voicePath) || !File.Exists(segmentation)) throw new FileNotFoundException("Missing speaker model.");
                analysisToken.Token.ThrowIfCancellationRequested();
                using var analysis=new SpeakerAnalysis(voicePath,segmentation);
                for (int i=0;i<names.Length;i++)
                {
                    var label=names[i];
                    progress.Report($"Finding speakers · {label}…");
                    turns[i]=analysis.Analyze(ReadSource(i),limit,seconds=>
                        progress.Report($"Finding speakers · {label} · {Math.Min(100,seconds*100/Math.Max(1,Elapsed.TotalSeconds)):0}%"),analysisToken.Token,detailed);
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !token.IsCancellationRequested)
            {
                Array.Clear(turns);
                labelsUnavailable=true;
            }
        }
        token.ThrowIfCancellationRequested();
        return new(names,turns,labelsUnavailable);
    }

    internal async Task<bool> RunQwen(string weights,string? runtime,string language,LocalSummary.ServerOptions options,
        string vadPath,Speakers speakers,string path,IProgress<string> progress,CancellationToken token,
        TextRules? rules,int cleanup,Action<string>? detected=null)
    {
        await MeetingBundle.Qwen.Verify(weights,token);
        using(var vad=new SpeechChunks(vadPath))
        {
            bool speech=Enumerable.Range(0,speakers.Names.Length)
                .Any(i=>vad.Read(ReadSource(i),token).Any(chunk=>chunk.Audio.Length>0));
            if(!speech) return speakers.Unavailable;
        }
        // A failed GPU attempt may already have decoded several chunks.
        // Publish only a complete attempt, preserving the original header.
        var header=await File.ReadAllBytesAsync(path,token);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await LocalSummary.WithServer(runtime,server=>LocalSummary.Host(server,
                Path.Combine(weights,MeetingBundle.AsrModel.Name),Path.Combine(weights,MeetingBundle.Projector.Name),false,
                async (client,alias,cpu)=>{
                    await File.WriteAllBytesAsync(temp,header,token);
                    await RunRecognition(()=>new Qwen3AsrRecognizer(client,alias,language,cpu,detected),
                        vadPath,speakers,temp,progress,token,rules,cleanup);
                },token,options),token);
            var current=await File.ReadAllBytesAsync(path,token);
            if(!header.SequenceEqual(current))
                throw new IOException("The meeting changed during transcription. Your edits were kept. Retry the import.");
            token.ThrowIfCancellationRequested();
            File.Move(temp,path,true);
            return speakers.Unavailable;
        }
        finally { File.Delete(temp); }
    }

    // A timestamp-free recognizer must hear separate audio to assign separate
    // speakers. Only split on a gap between consecutive, distinct voices.
    internal static IEnumerable<SpeechChunk> SpeakerSlices(IEnumerable<SpeechChunk> chunks,List<SpeakerAnalysis.Turn>? turns)
    {
        int cursor=0;
        foreach(var chunk in chunks)
        {
            int begin=0;
            if(turns!=null && chunk.Audio.Length>0)
            {
                while(cursor<turns.Count && turns[cursor].End<=chunk.Offset) cursor++;
                for(int i=cursor;i+1<turns.Count;i++)
                {
                    var a=turns[i];
                    var b=turns[i+1];
                    if(b.Start>=chunk.Offset+chunk.Audio.Length/(double)SpeechChunk.Rate) break;
                    if(a.Label==b.Label || b.Start-a.End<.28 || !a.Label.StartsWith("Speaker ") ||
                        !b.Label.StartsWith("Speaker ")) continue;
                    int cut=(int)(Math.Round((a.End+b.Start)*SpeechChunk.Rate/2)-chunk.Start);
                    if(cut-begin<8000 || chunk.Audio.Length-cut<8000) continue;
                    yield return new(chunk.Start+begin,chunk.Audio[begin..cut],begin==0 && chunk.Overlap,chunk.Start+cut);
                    begin=cut;
                }
            }
            yield return begin==0 ? chunk : new(chunk.Start+begin,chunk.Audio[begin..],false,chunk.Next);
        }
    }

    internal async Task<bool> RunRecognition(Func<ISpeechRecognizer> create,string vadPath,Speakers speakers,
        string path,IProgress<string> progress,CancellationToken token,TextRules? rules,int cleanup)
    {
        token.ThrowIfCancellationRequested();
        using var recognizer=create();
        return await Recognize(recognizer,vadPath,speakers,path,progress,token,rules,cleanup);
    }

    internal async Task<bool> Recognize(ISpeechRecognizer recognizer,string vadPath,Speakers speakers,string path,
        IProgress<string> progress,CancellationToken token,TextRules? rules,int cleanup)
    {
        var (names,turns,labelsUnavailable)=speakers;
        token.ThrowIfCancellationRequested();
        progress.Report("Transcribing…");
        using var vad=new SpeechChunks(vadPath);
        await using var output=new StreamWriter(path,append:true);
        var tracks=Enumerable.Range(0,names.Length).Select(i=>{
            var chunks=vad.Read(ReadSource(i),token,recognizer.PreserveShortContext);
            return (recognizer.CoarseTiming ? SpeakerSlices(chunks,turns[i]) : chunks).GetEnumerator();
        }).ToArray();
        var rows=new List<(double Time,string Text)>();
        var next=new long[names.Length];
        var tails=new string[names.Length];
        try
        {
            while(next.Min()!=long.MaxValue)
            {
                token.ThrowIfCancellationRequested();
                int i=Array.IndexOf(next,next.Min());
                if(!tracks[i].MoveNext()) next[i]=long.MaxValue;
                else
                {
                    var chunk=tracks[i].Current;
                    double replay=(next[i]+SpeechChunk.Rate-chunk.Start)/(double)SpeechChunk.Rate;
                    next[i]=chunk.Next;
                    if(chunk.Audio.Length>0)
                    {
                        var segments=await recognizer.Decode(chunk.Audio,token);
                        var parts=segments.SelectMany(s=>Attribute(s,turns[i],chunk.Offset)).ToList();
                        // Only compare text that falls inside the one-second replay.
                        // A later repetition elsewhere in the same turn is legitimate.
                        int skip=chunk.Overlap ? SharedWords(tails[i]??"",OverlapText(segments,0,replay)) : 0;
                        double cut=(chunk.Next-chunk.Start)/(double)SpeechChunk.Rate;
                        tails[i]=OverlapText(segments,cut,cut+1);
                        foreach(var part in parts)
                        {
                            string text=part.Text;
                            if(skip>0)
                            {
                                var words=text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                                text=string.Join(" ",words.Skip(skip));
                                skip=Math.Max(0,skip-words.Length);
                            }
                            if(text.Length==0) continue;
                            var speech=TextRules.Cleanup(text,cleanup);
                            if(cleanup!=0 && !TranscriptClipboard.HasWords(speech)) continue;
                            if(rules!=null) speech=rules.Correct(speech);
                            var time=TimeSpan.FromSeconds(part.Start);
                            rows.Add((part.Start,$@"[{time:hh\:mm\:ss}] {names[i]}{part.Label}: {speech}"));
                        }
                    }
                    else tails[i]="";
                }
                // Tracks may have different silence boundaries. Flush only settled rows.
                double through=next.Min()/(double)SpeechChunk.Rate;
                foreach(var row in rows.Where(r=>r.Time<through).OrderBy(r=>r.Time))
                    await output.WriteLineAsync(row.Text+"\n");
                rows.RemoveAll(r=>r.Time<through);
                await output.FlushAsync(token);
                progress.Report($"Transcribing · {Math.Min(100,through*100/Math.Max(1,Elapsed.TotalSeconds)):0}%");
            }
        }
        finally { foreach(var track in tracks) track.Dispose(); }
        return labelsUnavailable;
    }

    internal static string OverlapText(IEnumerable<SpeechSegment> segments,double start,double end)
    {
        var pieces=new List<string>();
        foreach(var segment in segments)
        {
            if(segment.End<=start || segment.Start>=end) continue;
            if(segment.Words.Count>0 && string.Concat(segment.Words.Select(w=>w.Text)).Trim()==segment.Text)
                pieces.Add(string.Concat(segment.Words.Where(w=>w.End>start && w.Start<end).Select(w=>w.Text)).Trim());
            else pieces.Add(segment.Text);
        }
        return string.Join(" ",pieces);
    }

    internal static int SharedWords(string previous,string current)
    {
        static string[] Words(string text)=>text.Split(' ',StringSplitOptions.RemoveEmptyEntries)
            .Select(w=>w.Trim('.',',','!','?',':',';','"').ToLowerInvariant()).ToArray();
        var left=Words(previous);
        var right=Words(current);
        for(int n=Math.Min(10,Math.Min(left.Length,right.Length));n>0;n--)
            if(left.AsSpan(left.Length-n).SequenceEqual(right.AsSpan(0,n))) return n;
        return 0;
    }

    internal static IEnumerable<(double Start,string Label,string Text)> Attribute(
        SpeechSegment segment,List<SpeakerAnalysis.Turn>? turns,double offset)
    {
        double start=offset+segment.Start,end=offset+segment.End;
        var text=segment.Text.Trim();
        if(text.Length==0) yield break;
        if(turns==null) { yield return (start,"",text); yield break; }
        var label=SpeakerAnalysis.Match(turns,start,end);
        var words=segment.Words.Select(w=>new SpeechWord(offset+w.Start,offset+w.End,w.Text)).ToList();
        if (words.Count<2 || string.Concat(words.Select(w=>w.Text)).Trim()!=text ||
            words.Any(w=>w.Start<start-.05 || w.End>end+.05 || w.End<w.Start) ||
            words.Zip(words.Skip(1)).Any(p=>p.Second.Start<p.First.Start))
        {
            yield return (start," · "+label,text);
            yield break;
        }
        var parts=new List<(double Start,string Label,string Text)>();
        foreach(var word in words)
        {
            var voice=SpeakerAnalysis.MatchWord(turns,word.Start,word.End);
            if (voice=="unknown" && word.End>=word.Start)
                voice=SpeakerAnalysis.InPause(turns,(word.Start+word.End)/2,start,end);
            if (parts.Count>0 && parts[^1].Label==voice)
                parts[^1]=(parts[^1].Start,voice,parts[^1].Text+word.Text);
            else parts.Add((word.Start,voice,word.Text));
        }
        if (parts.All(p=>p.Label==label) && label.StartsWith("Speaker "))
        {
            yield return (start," · "+label,text);
            yield break;
        }
        foreach(var p in parts)
            if (!string.IsNullOrWhiteSpace(p.Text)) yield return (p.Start," · "+p.Label,p.Text.Trim());
    }

    public void Dispose()
    {
        // Always close both temporary files, even if one device fails to release.
        imported?.Dispose();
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
        internal WaveFormat Format=>input.WaveFormat;
        internal volatile CaptionAudio? Live;
        internal volatile bool MeterEnabled;
        private volatile float level;
        private long sampleTime;
        private long lastSignal;
        internal bool Silent=>MicSignal.Silent(clock.ElapsedMilliseconds,Interlocked.Read(ref lastSignal),true);
        internal float Level=>Environment.TickCount64-Interlocked.Read(ref sampleTime)<230 ? level : 0;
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
                Live?.Push(args.Buffer,args.BytesRecorded);
                if(MeterEnabled || label=="Mic")
                {
                    level=Peak(args.Buffer.AsSpan(0,args.BytesRecorded),format);
                    if(label=="Mic" && level>=.045f) Interlocked.Exchange(ref lastSignal,clock.ElapsedMilliseconds);
                    Interlocked.Exchange(ref sampleTime,Environment.TickCount64);
                }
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
            return Mono(new RawSourceWaveStream(file,format).ToSampleProvider(),format);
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
