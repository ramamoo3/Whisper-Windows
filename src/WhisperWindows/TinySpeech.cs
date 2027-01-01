using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace WhisperWindows;

// Runs Telegram's TinyASR with its own engine, tinyasr.dll, which the project
// builds from a pinned commit. Each recognition needs one exact language.
internal sealed class TinySpeech : ISpeechRecognizer
{
    // English is in two packs. This one made fewer mistakes in our English test.
    private static readonly Dictionary<string,string> Packs=new()
    {
        ["en"]="en-ru-uk",["ru"]="en-ru-uk",["uk"]="en-ru-uk",
        ["es"]="en-es-it-pt",["it"]="en-es-it-pt",["pt"]="en-es-it-pt",
        ["fr"]="fr-de",["de"]="fr-de"
    };
    internal static IEnumerable<string> Languages=>Packs.Keys;
    internal static bool Supports(string? language)=>language!=null && Packs.ContainsKey(language);
    internal static string Pack(string language)=>Packs[language]+".tzf.gz";

    private const int Rate=SpeechChunk.Rate;
    private readonly Engine engine;
    private readonly byte[] language;

    internal TinySpeech(string path,string language,string vad)
    {
        if(!Supports(language)) throw new ArgumentException("Select a supported spoken language for TinyASR.",nameof(language));
        var pack=MeetingBundle.Tiny.Files.First(f=>f.Name==Pack(language));
        var info=new FileInfo(Path.Combine(path,pack.Name));
        LocalSummary.CheckPath(info.FullName);
        if(!info.Exists || info.Length!=pack.Size)
            throw new IOException($"Missing or damaged TinyASR file ({pack.Name}). Download the model again.");
        using var unpacked=new MemoryStream(40_000_000);
        using(var file=info.OpenRead())
        using(var zip=new GZipStream(file,CompressionMode.Decompress)) zip.CopyTo(unpacked);
        engine=Engine.Load(unpacked,File.ReadAllBytes(vad));
        Engine.SetThreads(engine,(uint)Math.Clamp(Environment.ProcessorCount/2,1,4));
        this.language=Encoding.UTF8.GetBytes(language+"\0");
    }

    public Task<List<SpeechSegment>> Decode(float[] samples,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var segments=new List<SpeechSegment>();
        if(samples.Length<Rate/10 || !samples.AsSpan().ContainsAnyExcept(0f)) return Task.FromResult(segments);
        if(!samples.All(float.IsFinite)) samples=[..samples.Select(x=>float.IsFinite(x) ? x : 0)];
        double duration=samples.Length/(double)Rate;
        var words=new List<SpeechWord>();
        bool held=false;
        nint run=0;
        try
        {
            // Keep the model alive until this recognition has been freed.
            engine.DangerousAddRef(ref held);
            var error=new byte[512];
            run=Engine.Start(engine,language,0,error,(nuint)error.Length);
            if(run==0) throw new IOException("TinyASR could not start. "+Engine.Text(error));
            Engine.Push(run,samples,(nuint)samples.Length);
            Engine.Finish(run);
            for(nint piece;(piece=Engine.Next(run))!=0;)
            {
                token.ThrowIfCancellationRequested();
                Read(Marshal.PtrToStringUTF8(piece)!,duration,words);
            }
        }
        finally
        {
            if(run!=0) Engine.End(run);
            if(held) engine.DangerousRelease();
        }
        TrimEllipsis(words);
        var text=string.Concat(words.Select(w=>w.Text)).Trim();
        if(TranscriptClipboard.HasWords(text)) segments.Add(new(words[0].Start,words[^1].End,text,words));
        return Task.FromResult(segments);
    }

    public Task<List<SpeechSegment>> DecodeChunk(SpeechChunk chunk,CancellationToken token)=>
        ParakeetSpeech.WithOpening(chunk,Decode,token);

    internal static void Read(string json,double duration,List<SpeechWord> words)
    {
        using var document=JsonDocument.Parse(json);
        foreach(var item in document.RootElement.EnumerateArray())
        {
            var text=item.GetProperty("text").GetString()!.ReplaceLineEndings(" ");
            if(string.IsNullOrWhiteSpace(text)) continue;
            bool join=item.TryGetProperty("join",out var joined) && joined.GetBoolean();
            double start=Math.Clamp(item.GetProperty("start").GetDouble(),0,duration);
            double end=Math.Clamp(item.GetProperty("end").GetDouble(),start,duration);
            words.Add(new(start,end,join ? text : " "+text.TrimStart()));
        }
    }

    // The engine marks an unfinished last sentence with "...", which nobody said.
    internal static void TrimEllipsis(List<SpeechWord> words)
    {
        if(words.Count==0 || !words[^1].Text.EndsWith("...",StringComparison.Ordinal)) return;
        var text=words[^1].Text.TrimEnd('.');
        if(string.IsNullOrWhiteSpace(text)) words.RemoveAt(words.Count-1);
        else words[^1]=words[^1] with { Text=text };
    }

    public void Dispose()=>engine.Dispose();

    internal sealed class Engine() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        internal const uint Version=10;
        private const string Library="tinyasr";

        internal static Engine Load(MemoryStream model,byte[] vad)
        {
            if(GetVersion()!=Version) throw new IOException("TinyASR doesn't match this version of the app. Reinstall Whisper Windows.");
            var error=new byte[512];
            var engine=Open(model.GetBuffer(),(nuint)model.Length,vad,(nuint)vad.Length,error,(nuint)error.Length);
            if(!engine.IsInvalid) return engine;
            engine.Dispose();
            throw new IOException("TinyASR could not load its model. "+Text(error));
        }

        internal static string Text(byte[] buffer)
        {
            int end=Array.IndexOf(buffer,(byte)0);
            return Encoding.UTF8.GetString(buffer,0,end<0 ? buffer.Length : end);
        }

        protected override bool ReleaseHandle() { Free(handle); return true; }

        [DllImport(Library,EntryPoint="tinyasr_version",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        internal static extern uint GetVersion();
        [DllImport(Library,EntryPoint="tinyasr_load",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern Engine Open(byte[] model,nuint size,byte[] vad,nuint vadSize,byte[] error,nuint errorSize);
        [DllImport(Library,EntryPoint="tinyasr_free",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        private static extern void Free(nint engine);
        [DllImport(Library,EntryPoint="tinyasr_set_threads",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        internal static extern void SetThreads(Engine engine,uint threads);
        // A zero beam width asks for the engine's default, which is its most accurate setting.
        [DllImport(Library,EntryPoint="tinyasr_file_new",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        internal static extern nint Start(Engine engine,byte[] language,uint beam,byte[] error,nuint errorSize);
        [DllImport(Library,EntryPoint="tinyasr_file_push",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        internal static extern void Push(nint run,float[] samples,nuint count);
        [DllImport(Library,EntryPoint="tinyasr_file_finish",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        internal static extern void Finish(nint run);
        [DllImport(Library,EntryPoint="tinyasr_file_next",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        internal static extern nint Next(nint run);
        [DllImport(Library,EntryPoint="tinyasr_file_free",ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
        internal static extern void End(nint run);
    }
}
