using System.Runtime.InteropServices;

namespace WhisperWindows;

internal interface ISummaryVoice : IDisposable
{
    string[] Voices {get;}
    bool Done {get;}
    void Start(string plainText,string? name,int speed);
    void Pause();
    void Resume();
    void SetRate(int rate);
}

// Windows' desktop speech engine. Use only installed Microsoft SAPI voices,
// never a web endpoint, SSML, file reference or caller-supplied voice ID.
internal sealed class LocalVoice : ISummaryVoice
{
    private const int Async=1, Purge=2, PlainText=16;
    private readonly dynamic _speaker=Create("SAPI.SpVoice");
    private readonly dynamic? _memory;
    private bool _started;
    private bool _paused;
    private bool _disposed;
    private string? _selected;

    private static object Create(string id)=>Activator.CreateInstance(Type.GetTypeFromProgID(id,true)!)!;
    private static void Release(object? value)
    {
        if(value!=null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    internal LocalVoice(bool testInMemory=false,bool englishSample=false)
    {
        try
        {
            if(testInMemory || englishSample)
            {
                _memory=Create("SAPI.SpMemoryStream");
                if(englishSample)
                {
                    // SAFT16kHz16BitMono in sapi.h. Only the built-in speech
                    // check uses this route. Never send its sample to speakers.
                    dynamic format=_memory.Format;
                    try { format.Type=18; _memory.Format=format; }
                    finally { Release((object)format); }
                    _speaker.AllowAudioOutputFormatChangesOnNextSet=false;
                }
                _speaker.AudioOutputStream=_memory;
            }
            Voices=GetVoices(null,englishSample);
            if(Voices.Length==0) throw new InvalidOperationException("No local Microsoft voice.");
        }
        catch { Dispose(); throw; }
    }

    public string[] Voices {get;}
    private string[] GetVoices(string? select,bool englishOnly=false)
    {
        dynamic list=_speaker.GetVoices("Vendor=Microsoft","");
        var names=new List<string>();
        try
        {
            for(int i=0;i<list.Count;i++)
            {
                dynamic voice=list.Item(i);
                try
                {
                    string name=voice.GetDescription();
                    if(!name.StartsWith("Microsoft ",StringComparison.OrdinalIgnoreCase)) continue;
                    if(englishOnly)
                    {
                        string lang=voice.GetAttribute("Language");
                        if(!SpeechProbe.IsEnglish(lang)) continue;
                    }
                    names.Add(name);
                    if(name==select) _speaker.Voice=voice;
                }
                finally { Release((object)voice); }
            }
        }
        finally { Release((object)list); }
        return names.ToArray();
    }

    public bool Done=>_speaker.WaitUntilDone(0);
    internal int TestBytes=>_memory==null?0:((byte[])_memory.GetData()).Length;
    internal static float[] EnglishSample(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            using var voice=new LocalVoice(englishSample:true);
            voice.Start(SpeechProbe.Script,voice.Voices[0],0);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(!voice.Done)
            {
                if(clock.Elapsed.TotalSeconds>15) throw new TimeoutException();
                if(token.WaitHandle.WaitOne(20)) token.ThrowIfCancellationRequested();
            }
            token.ThrowIfCancellationRequested();
            dynamic memory=(object?)voice._memory ?? throw new InvalidOperationException();
            dynamic format=memory.Format;
            try { if((int)format.Type!=18) throw new InvalidOperationException(); }
            finally { Release((object)format); }
            byte[] pcm=memory.GetData();
            return SpeechProbe.Samples(pcm);
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            throw new System.IO.InvalidDataException("Couldn’t create the sample. Try Test with audio file or install an English Microsoft desktop voice.",ex);
        }
    }
    public void Start(string plainText,string? name,int speed)
    {
        string choice=name!=null && Voices.Contains(name)?name:Voices[0];
        if(_selected!=choice)
        {
            if(!GetVoices(choice).Contains(choice)) throw new InvalidOperationException("Voice unavailable.");
            _selected=choice;
        }
        SetRate(speed);
        _started=true;
        _speaker.Speak(plainText,Async|PlainText);
    }
    public void Pause() { _speaker.Pause(); _paused=true; }
    public void Resume() { _speaker.Resume(); _paused=false; }
    public void SetRate(int rate)=>_speaker.Rate=Math.Clamp(rate,-5,5);

    public void Dispose()
    {
        if(_disposed) return;
        _disposed=true;
        try
        {
            if(_started)
            {
                _speaker.Speak("",Purge|Async|PlainText);
                if(_paused) _speaker.Resume();
            }
        }
        catch(COMException) { }
        finally { Release((object)_speaker); Release((object?)_memory); }
    }
}
