using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NAudio.Wave;
using WhisperWindows;

internal static class SpeechStartupChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var gpu=new SpeechDevice("gpu","NVIDIA GeForce RTX 5070 Ti",0,true,16_000_000_000,"Vulkan0");
        var version=new Version(1,9,1,0);
        string turbo=ModelFile.Speech[0].Name;
        check(SpeechStartup.Applies(gpu,turbo,version,true) && SpeechStartup.Applies(gpu,ModelFile.TheWhisper.Name,version,true) &&
            !SpeechStartup.Applies(gpu,ModelFile.Speech[1].Name,version,true) &&
            !SpeechStartup.Applies(gpu,turbo,new(1,9,2,0),true),
            "only the tested Turbo builds can choose the faster Vulkan startup path");
        check(!SpeechStartup.Applies(gpu with { Dedicated=false },turbo,version,true) &&
            !SpeechStartup.Applies(gpu with { Name=gpu.Name+" Laptop GPU" },turbo,version,true) &&
            !SpeechStartup.Applies(SpeechDevice.Cpu,turbo,version,true) &&
            !SpeechStartup.Applies(gpu,turbo,version,false),
            "CPU, other cards and other runtimes keep default initialization");
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ucrtbase.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    private static extern IntPtr getenv(string name);

    internal static async Task Live(Action<bool,string> check)
    {
        var file=ModelFile.Speech[0];
        var path=Path.Combine("local-data","Models",file.Name);
        if(!await file.Valid(path,default)) throw new Exception("Verified local Turbo model required.");
        var env=Environment.GetEnvironmentVariable(SpeechStartup.Disable);
        var crt=Marshal.PtrToStringAnsi(getenv(SpeechStartup.Disable));
        bool Restored()=>env==Environment.GetEnvironmentVariable(SpeechStartup.Disable) &&
            crt==Marshal.PtrToStringAnsi(getenv(SpeechStartup.Disable));
        var devices=SpeechDevice.Discover();
        var gpu=SpeechDevice.Candidates(devices,"auto").First();
        bool tuned=SpeechStartup.Applies(gpu,path,typeof(Whisper.net.WhisperFactory).Assembly.GetName().Version,true) &&
            env==null && crt==null && Environment.GetEnvironmentVariable(SpeechStartup.OptOut)==null;
        try
        {
            SpeechStartup.Allocate<bool>(gpu,path,()=>{
                check(Environment.GetEnvironmentVariable(SpeechStartup.Disable)==env &&
                    Marshal.PtrToStringAnsi(getenv(SpeechStartup.Disable))==(tuned?"1":crt),
                    "native shortcut respects overrides and child process environment");
                throw new OperationCanceledException();
            });
        }
        catch(OperationCanceledException) { }
        check(Restored(),"restore runtime settings when a GPU load is interrupted");
        var watch=Stopwatch.StartNew();
        var engine=SpeechDevice.Load(path,devices,"auto",default);
        using var model=engine.Model;
        check(engine.Active.Index>=0 && Restored(),"real Vulkan allocation restores startup settings");
        Console.WriteLine($"{engine.Active.Name} tuned={tuned} loading {watch.ElapsedMilliseconds}ms");
        using var wav=new AudioFileReader(".local-build/1-two-speakers-en.wav");
        var samples=new float[16000*16];
        if(wav.Read(samples,0,samples.Length)!=samples.Length) throw new Exception("Incomplete fixture");
        SpeechChunks.Normalize(samples);
        using(var processor=MainWindow.CreateCaptionProcessor(model))
        {
            var captions=new List<string>();
            for(int i=0;i<5;i++)
            {
                watch.Restart();
                var text="";
                await foreach(var segment in processor.ProcessAsync(samples[(i*48000)..((i+1)*48000)],default))
                    text+=segment.Text;
                captions.Add(text);
                Console.WriteLine($"3s caption {i} in {watch.ElapsedMilliseconds}ms");
            }
            var hash=SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",captions)));
            Console.WriteLine($"5 captions SHA256 {Convert.ToHexString(hash)}");
        }
        using var recognizer=new WhisperSpeech(model,"auto",true);
        watch.Restart();
        var result=await recognizer.Decode(samples,default);
        var expected=WaveThree.Words(WaveThree.First+" "+WaveThree.Second);
        int edits=WaveThree.Errors(expected,WaveThree.Words(string.Join(" ",result.Select(s=>s.Text))));
        Console.WriteLine($"16s meeting in {watch.ElapsedMilliseconds}ms · {edits}/{expected.Length} word edits");
        check(edits==0,"Turbo retains all words on two-speaker fixture");
    }
}
