using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WhisperWindows;

internal static class SnippetChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const string body="ACME\nScratch that. New paragraph. desine.\n📎 example.org";
        var settings=new MainWindow.UserSettings
        {
            Spellings=new() {["desine"]="design",["send footer"]="my work signature"},
            SmartEdit=true, SmartFormat=true, SpokenLists=true, CleanupLevel=3, Persist=true
        };
        var error=VoiceSnippets.Prepare(settings.Snippets,null," my  work signature. ",body,out var entries);
        settings.Snippets=entries;
        check(error==null && VoiceSnippets.Format(" MY work  SIGNATURE! ",settings)==(body,true),
              "whole phrase expands verbatim before cleanup, spelling and spoken commands");
        check(new[]{"Send my work signature.","My work signatures","My work signature. Scratch that.",
                   "send footer","My\nwork signature","My work signature? Yes."}.All(s=>!VoiceSnippets.Format(s,settings).IsSnippet)
              && VoiceSnippets.Format("desine",settings)==("design",false),
              "partial commands, spelling substitutions and edits cannot activate a snippet");
        check(VoiceSnippets.Prepare(entries,null,"My WORK signature!","replacement",out _)!=null &&
              VoiceSnippets.Prepare(entries,null,"a",body,out _)!=null &&
              VoiceSnippets.Prepare(entries,null,"one phrase"," \n",out _)!=null &&
              VoiceSnippets.Prepare(entries,null,"one phrase","unsafe\tinput",out _)!=null &&
              VoiceSnippets.Prepare(entries,null,"one phrase","unsafe\0input",out _)!=null &&
              VoiceSnippets.Prepare(entries,null,"one phrase",new string('a',4097),out _)!=null &&
              entries.Count==1 && entries["my work signature"]==body,
              "reject duplicate phrases, empty expansions, control keys and oversized snippets without mutation");
        check(!PasteTarget.CanTypeDirect(body) && !PasteTarget.CanTypeDirect("First\nSecond")
              && PasteTarget.CanTypeDirect("Single line"),"multiline snippets and dictation never send Enter via direct typing");
        var full=Enumerable.Range(0,64).ToDictionary(i=>$"phrase {i}",i=>i.ToString());
        check(VoiceSnippets.Prepare(full,null,"next phrase",body,out _)!=null &&
              VoiceSnippets.Prepare(full,"phrase 0","我的签名",body,out var renamed)==null &&
              renamed.Count==64 && !renamed.ContainsKey("phrase 0") && renamed["我的签名"]==body,
              "snippet limit permits renaming multilingual phrases without retaining the old command");
        check(VoiceSnippets.Load(null).Count==0 &&
              VoiceSnippets.Load(new() {["my email"]="one",["My Email"]="two"}).Count==0 &&
              VoiceSnippets.Load(new() {["my email"]=null!}).Count==0,
              "null and ambiguous snippet settings fail closed");
        var export=MainWindow.Portable.From(settings).Export();
        MainWindow.Portable.Read(export).Apply(settings);
        check(!export.Contains("Snippets") && !export.Contains("ACME") && settings.Snippets.Count==1 &&
              TextRules.BuildWhisperPrompt(settings.Spellings)?.Contains("ACME")==false,
              "portable settings and Whisper prompts exclude snippet text, restore leaves snippets untouched");
        var root=Directory.CreateTempSubdirectory("WhisperSnippets-");
        try
        {
            var writer=new SettingsWriter();
            var snapshot=JsonSerializer.SerializeToUtf8Bytes(settings);
            check(writer.Write(root.FullName,snapshot,writer.Reserve()) &&
                  VoiceSnippets.Format("MY WORK SIGNATURE.",MainWindow.LoadSettingsFrom(root.FullName,out _))==(body,true),
                  "local JSON reload restores case-insensitive snippet matching");
            var queued=writer.Reserve();
            settings.Snippets.Clear();
            var cleared=JsonSerializer.SerializeToUtf8Bytes(settings);
            check(writer.Write(root.FullName,cleared,writer.Reserve()) && !writer.Write(root.FullName,snapshot,queued)
                  && MainWindow.LoadSettingsFrom(root.FullName,out _).Snippets.Count==0
                  && !File.ReadAllText(Path.Combine(root.FullName,"settings.lastgood.json")).Contains("ACME"),
                  "stale background settings cannot resurrect deleted snippets in primary or recovery JSON");
        }
        finally { root.Delete(true); }
    }

    internal static async Task CheckEditor(MainWindow window,MainWindow.UserSettings settings)
    {
        static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button ActionButton(string label)
        {
            var row=(DockPanel)window.SnippetList.ItemTemplate.LoadContent();
            row.DataContext=window.SnippetList.Items[0];
            return ((StackPanel)row.Children[0]).Children.OfType<Button>().Single(b=>b.Content.ToString()==label);
        }
        window.DictionaryNav.IsChecked=true;
        window.SnippetsTab.IsChecked=true;
        Click(window.NewSnippet);
        window.SnippetPhrase.Text="my work signature";
        window.SnippetBody.Text="Regards,\r\nSam";
        Click(window.SaveSnippet);
        if(window.SnippetList.Items.Count!=1 || settings.Snippets["MY WORK SIGNATURE"]!="Regards,\r\nSam")
            throw new Exception("Snippet save failed");
        Click(window.NewSnippet);
        window.SnippetPhrase.Text="MY WORK SIGNATURE";
        window.SnippetBody.Text="Duplicate";
        Click(window.SaveSnippet);
        if(!window.SnippetStatus.Text.Contains("already") || settings.Snippets.Values.Single()=="Duplicate")
            throw new Exception("Duplicate snippet overwrote saved text");
        Click(window.CancelSnippet);
        Click(ActionButton("Edit"));
        if(window.SnippetBody.Text!="Regards,\r\nSam") throw new Exception("Snippet edit lost content");
        window.SnippetPhrase.Text="new work signature";
        Click(window.SaveSnippet);
        if(settings.Snippets.Keys.Single()!="new work signature" || window.SnippetBody.Text.Length!=0)
            throw new Exception("Snippet rename failed");
        Click(ActionButton("Delete"));
        if(window.Confirmation.Visibility!=Visibility.Visible) throw new Exception("Deletion did not ask for confirmation");
        Click(window.ConfirmAccept);
        for(int i=0; i<100 && settings.Snippets.Count!=0; i++) await Task.Delay(10);
        if(settings.Snippets.Count!=0 || window.SnippetList.Items.Count!=0)
            throw new Exception("Snippet deletion failed");
        for(int i=0;i<7;i++)
        {
            Click(window.NewSnippet);
            window.SnippetPhrase.Text=$"my phrase {i}";
            window.SnippetBody.Text="Hidden body";
            Click(window.SaveSnippet);
        }
        window.SnippetFilter.Text="PHRASE 5";
        if(window.SnippetList.Items.Count!=1 || window.SnippetList.Items[0].ToString()!="my phrase 5")
            throw new Exception("Phrase filter did not match");
        window.SnippetFilter.Text="Hidden";
        if(window.SnippetList.Items.Count!=0) throw new Exception("Phrase filter searched private body");
        window.SnippetFilter.Clear();
        window.SpellingsTab.IsChecked=true;
        Console.WriteLine("PASS Voice snippets add, duplicate protection, cancel, edit, rename, confirmed deletion and filtering");
    }
}
