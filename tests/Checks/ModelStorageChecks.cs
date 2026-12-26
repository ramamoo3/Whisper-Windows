using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using WhisperWindows;

internal static class ModelStorageChecks
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern bool CreateHardLinkW(string name,string existing,nint security);

    internal static void Run(Action<bool,string> check)
    {
        var catalog=StoredModel.Catalog;
        StoredModel Find(string id)=>catalog.Single(x=>x.Id==id);
        var settings=new MainWindow.UserSettings();
        check(ModelFile.Speech.All(x=>Find(x.Name).Bytes==x.Size) &&
            catalog.All(x=>!x.Files.Contains(ModelFile.Segmentation) && !x.Files.Contains(MeetingBundle.Vad)),
            "storage lists Whisper downloads and excludes shared VAD and segmentation");
        foreach(var choice in SpeechChoice.All)
        {
            settings.Speech=choice.Name;
            check(Find(choice.Name).InUse(settings),"protect active "+choice.Label);
        }
        settings.Speech=null;
        settings.Parakeet=settings.QwenAsr=settings.CohereAsr=true;
        check(new[]{MeetingBundle.Parakeet,MeetingBundle.Qwen,MeetingBundle.Cohere}.All(x=>
            Find(x.Name).InUse(settings) && Find(x.Name).Bytes==x.Files.Sum(f=>f.Size)),
            "protect all configured meeting models and count entire bundles");
        settings.Parakeet=settings.QwenAsr=settings.CohereAsr=false;
        var fast=Find(ModelFile.FastVoices.Name);
        var detailed=Find(ModelFile.Voices.Name);
        for(int mode=0;mode<=3;mode++)
        {
            settings.VoiceMode=mode;
            check(fast.InUse(settings)==(mode is 0 or 1) && detailed.InUse(settings)==(mode is 0 or 2),
                $"protect speaker embeddings used by mode {mode}");
        }

        // Exercise the actual Windows removal path against tiny private fixtures.
        var root=Directory.CreateTempSubdirectory("DownloadedModels-").FullName;
        ModelFile Fixture(string name,string value)=>new(name,name,value.Length,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))));
        var single=new StoredModel("test",[Fixture(ModelFile.Speech[1].Name,"test")]);
        var group=new StoredModel("group",[Fixture("a.bin","abc"),Fixture("b.bin","xyz")],"test-bundle");
        var lone=Path.Combine(root,single.Id);
        var shared=Path.Combine(root,MeetingBundle.Vad.Name);
        var folder=Directory.CreateDirectory(Path.Combine(root,group.Id)).FullName;
        var first=Path.Combine(folder,"a.bin");
        var second=Path.Combine(folder,"b.bin");
        var extra=Path.Combine(folder,"private.txt");
        var linked=Path.Combine(root,"link.bin");
        void Remove(StoredModel model,CancellationToken token=default)=>
            Task.Run(()=>model.RemoveAsync(root,settings,token)).GetAwaiter().GetResult();
        bool Refused(StoredModel model)
        {
            try { Remove(model); return false; }
            catch(IOException) { return true; }
        }
        try
        {
            File.WriteAllText(lone,"test");
            File.WriteAllText(shared,"keep");
            check(StoredModel.List(root,default).Length==0,"ignore truncated official downloads and unknown files");
            settings.Speech=single.Id;
            check(Refused(single) && File.Exists(lone),"removal independently checks active speech model");
            settings.Speech=null;
            if(CreateHardLinkW(linked,lone,0))
            {
                check(Refused(single) && File.Exists(lone) && File.Exists(linked),"keep hard-linked weights");
                File.Delete(linked);
            }
            Remove(single);
            check(!File.Exists(lone) && File.ReadAllText(shared)=="keep","remove only a verified inactive model");
            File.WriteAllText(first,"abc");
            check(Refused(group) && File.Exists(first),"keep incomplete bundles");
            File.WriteAllText(second,"bad");
            check(group.Present(root) && Refused(group) && File.Exists(first) && File.ReadAllText(second)=="bad",
                "a modified last member stops removal of the entire bundle");
            File.WriteAllText(second,"xyz");
            File.WriteAllText(extra,"mine");
            check(Refused(group) && File.ReadAllText(extra)=="mine" && File.Exists(first) && File.Exists(second),
                "keep every file in a bundle containing unknown files");
            File.Delete(extra);
            using(var busy=File.OpenRead(second))
                check(Refused(group) && File.Exists(first),"keep entire bundle when a member is in use");
            try { Remove(group,new CancellationToken(true)); throw new Exception("Ignored cancellation"); }
            catch(OperationCanceledException) { check(group.Present(root),"cancelled verification leaves downloads intact"); }
            Remove(group);
            check(!Directory.Exists(folder) && File.ReadAllText(shared)=="keep","remove verified bundle and keep shared files");
        }
        finally
        {
            foreach(string file in new[]{first,second,extra,lone,linked,shared}) if(File.Exists(file)) File.Delete(file);
            if(Directory.Exists(folder)) Directory.Delete(folder);
            Directory.Delete(root);
        }
    }
}
