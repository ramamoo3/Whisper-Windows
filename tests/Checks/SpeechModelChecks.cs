using System.Text.Json;
using WhisperWindows;

// The two speech model lists, and what happens to settings saved by earlier releases.
internal static class SpeechModelChecks
{
    internal static void Run(string sandbox,Action<bool,string> check)
    {
        check(SpeechChoice.All.Length==6 && SpeechChoice.All[0].Whisper==ModelFile.TheWhisper &&
            SpeechChoice.All.Concat(SpeechChoice.Retired).Select(c=>c.Name).Distinct().Count()==10 &&
            SpeechChoice.Retired.All(c=>SpeechChoice.Find(c.Name)==c && SpeechChoice.Offered(c).Contains(c) &&
                !SpeechChoice.Offered(SpeechChoice.All[1]).Contains(c)),
            "a retired dictation model is listed only for someone already using it");
        var qwen=MeetingChoice.Find(MeetingBundle.Qwen.Name);
        check(MeetingChoice.All.Length==4 && MeetingChoice.Find(null).Bundle==null && MeetingChoice.Find("unknown").Bundle==null &&
            qwen.Bundle==MeetingBundle.Qwen && !MeetingChoice.All.Contains(qwen) && MeetingChoice.Offered(qwen).Contains(qwen) &&
            MeetingBundle.All.All(b=>MeetingChoice.Find(b.Name).Bundle==b),
            "a retired meeting model is listed only for someone already using it");

        static MainWindow.UserSettings Load(string json)=>JsonSerializer.Deserialize<MainWindow.UserSettings>(json)!;
        foreach(var (field,bundle) in new[]{("Parakeet",MeetingBundle.Parakeet),("QwenAsr",MeetingBundle.Qwen),("CohereAsr",MeetingBundle.Cohere)})
        {
            var old=Load("{\"Parakeet\":false,\"QwenAsr\":false,\"CohereAsr\":false}".Replace($"\"{field}\":false",$"\"{field}\":true"));
            var saved=JsonSerializer.Serialize(old);
            check(old.MeetingSpeech==bundle.Name && Load(saved).MeetingSpeech==bundle.Name && saved.Contains($"\"{field}\":true"),
                $"settings from before 0.68 keep the {field} meeting model, and older releases can still read it");
        }
        var large=new MainWindow.UserSettings { MeetingSpeech=MeetingBundle.CohereLarge.Name };
        check(Load(JsonSerializer.Serialize(large)).MeetingSpeech==large.MeetingSpeech && !large.Parakeet && !large.QwenAsr && !large.CohereAsr,
            "Cohere Transcribe 2 survives a restart");

        var target=new MainWindow.UserSettings { QwenAsr=true };
        MainWindow.Portable.Read(MainWindow.Portable.From(large).Export()).Apply(target);
        check(target.MeetingSpeech==large.MeetingSpeech,"Cohere Transcribe 2 survives backup and restore");
        MainWindow.Portable.Read(MainWindow.Portable.From(new()).Export()).Apply(target);
        check(target.MeetingSpeech==null,"a backup using the dictation model clears the meeting override");
        target.QwenAsr=true;
        var none=System.Text.Json.Nodes.JsonNode.Parse(MainWindow.Portable.From(new()).Export())!.AsObject();
        foreach(var name in new[]{"MeetingSpeech","Parakeet","QwenAsr","CohereAsr"}) none.Remove(name);
        var silent=MainWindow.Portable.Read(none.ToJsonString());
        silent.Apply(target);
        check(target.QwenAsr && silent.MeetingLabel=="Keep current","a backup that never named a meeting model keeps the current one");
        none["MeetingSpeech"]="../other";
        bool rejected=false;
        try { MainWindow.Portable.Read(none.ToJsonString()); } catch(InvalidDataException) { rejected=true; }
        check(rejected,"reject an unknown meeting model in a backup");

        var uninstaller=File.ReadAllText("scripts/Uninstall-WhisperWindows.ps1");
        check(ModelFile.Whispers.Concat(MeetingBundle.Downloads.SelectMany(b=>b.Files)).Append(MeetingBundle.Vad)
                .All(f=>uninstaller.Contains($"'{f.Name}'='{f.Hash}'",StringComparison.OrdinalIgnoreCase)) &&
            MeetingBundle.Downloads.All(b=>uninstaller.Contains("'^"+System.Text.RegularExpressions.Regex.Escape(b.Name)+"(")),
            "the uninstaller recognizes every speech model the app can download");

        // A full check runs once, then again as soon as a file looks different.
        static string Hash(string text)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
        var pair=new MeetingBundle("checked-once",new ModelFile("one","one",3,Hash("one")),new ModelFile("two","two",3,Hash("two")));
        var folder=Directory.CreateDirectory(Path.Combine(sandbox,pair.Name)).FullName;
        foreach(var file in pair.Files) File.WriteAllText(Path.Combine(folder,file.Name),file.Name);
        bool Accepted() { try { pair.Verify(folder,default).GetAwaiter().GetResult(); return true; } catch(IOException) { return false; } }
        bool first=Accepted() && Accepted();
        File.WriteAllText(Path.Combine(folder,"two"),"bad");
        File.SetLastWriteTimeUtc(Path.Combine(folder,"two"),DateTime.UtcNow.AddSeconds(2));
        bool changed=!Accepted() && !Accepted();
        File.Delete(Path.Combine(folder,"two"));
        bool missing=!Accepted();
        File.WriteAllText(Path.Combine(folder,"two"),"two");
        check(first && changed && missing && Accepted(),"a changed, damaged or missing model file is checked in full again");
        Directory.Delete(folder,true);

        // Very old previews never saved the default model's name.
        var data=Directory.CreateDirectory(Path.Combine(sandbox,"early-preview")).FullName;
        var turbo=Path.Combine(Directory.CreateDirectory(Path.Combine(data,"Models")).FullName,ModelFile.Speech[0].Name);
        File.WriteAllText(Path.Combine(data,"settings.json"),"{\"TourSeen\":true}");
        string? Speech()=>MainWindow.LoadSettingsFrom(data,out _).Speech;
        bool fresh=Speech()==null;
        File.WriteAllText(turbo,"");
        check(fresh && Speech()==ModelFile.Speech[0].Name,"an early preview keeps its downloaded Whisper Turbo");
        Directory.Delete(data,true);
    }
}
