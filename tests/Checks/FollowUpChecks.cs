using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using WhisperWindows;

internal static class FollowUpChecks
{
    private const string Transcript="\n## Transcript\n[00:00:01] Mic · Rae: We should test this week.\r\n[00:00:04] PC: OK.\n";
    private const string Note="# Meeting · Dec 12, 2026 · Pilot review\n\n## My notes\n\n- [00:00:01] Private marker\n"+Transcript;
    private const string Summary="## Summary\n\nPilot underway.\n\n## Action items\n\n"+
        "- Confirm the test schedule · Owner: Mic · Rae · Due: Friday [E2 00:00:04 Mic · Rae]\n"+
        "- Confirm the test schedule · Owner: Mic · Rae · Due: Friday [E3 00:00:05 Mic · Rae]\n"+
        "- Check laptop memory · Owner: Unassigned [E3 00:00:05 PC]";
    private static string Demo=>Notes.WithDraft(Note,Summary);

    internal static void Run(Action<bool,string> check)
    {
        static bool Reject(Action f)
        {
            try { f(); return false; }
            catch(InvalidDataException) { return true; }
        }
        var demo=Demo;
        foreach(string label in new[]{"Speaker 1","Rae"})
        {
            var paired=new FollowUpList(NoteSharingChecks.TwinOwners(label));
            string mic=$"Review the plan · Owner: Mic · {label} · Due: Friday";
            string pc=$"Review the plan · Owner: PC · {label} · Due: Friday";
            check(paired.Suggestions.SequenceEqual([mic,pc]) &&
                new FollowUpList(paired.Write([new(mic,true)])).Suggestions.SequenceEqual([pc]),
                "completing a task preserves the other source's identical assignment · "+label);
        }
        var list=new FollowUpList(demo);
        string next=list.Suggestions[0];
        check(list.Tasks.Count==0 && list.Suggestions.Count==2 && next=="Confirm the test schedule · Owner: Rae · Due: Friday" &&
            list.Write([])==demo,"review generated actions without implicit imports or duplicate citations");
        var updated=list.Write([new("Private follow-up"),new(next,true)]);
        var changed=new FollowUpList(updated);
        check(changed.Suggestions.SequenceEqual(["Check laptop memory · Owner: Unassigned"]) && changed.Tasks[1].Done &&
            changed.Write(changed.Tasks)==updated && changed.Write([])==demo,"completed tasks stay checked and suggestions stay distinct across reopen");
        check(Notes.Recap(updated)==Notes.Recap(demo) && SummarySpeech.Extract(updated)==SummarySpeech.Extract(demo) &&
            updated.EndsWith(Transcript) && updated[updated.IndexOf("<!-- whisper-draft ",StringComparison.Ordinal)..]==
            demo[demo.IndexOf("<!-- whisper-draft ",StringComparison.Ordinal)..],"task changes preserve the draft, transcript, recap and read-aloud");
        var retry=Notes.WithDraft(updated,Summary.Replace("Pilot underway.","Pilot approved."));
        check(new FollowUpList(retry).Tasks.SequenceEqual(changed.Tasks) && new FollowUpList(retry).Suggestions.Count==1 &&
            Notes.Recap(retry).Contains("Pilot approved."),"regeneration preserves human tasks and suppresses checked suggestions");
        var reopened=new FollowUpList(changed.Write([new(next)]));
        check(!reopened.Tasks.Single().Done && reopened.Suggestions.Count==1,"reopen completed work");
        var memo=("# Memo · Friday"+Transcript).Replace("\r\n","\n").Replace("\n","\r\n");
        var added=new FollowUpList(memo).Write([new("Buy groceries")]);
        check(new FollowUpList(added).Write([])==memo && added.EndsWith(memo[memo.IndexOf("\r\n## Transcript",StringComparison.Ordinal)..]) &&
            !added.Replace("\r\n","").Contains('\n') && SummarySpeech.Extract(added)=="" && Notes.Recap(added)=="",
            "manual tasks work in CRLF transcript-only memos without enabling speech or sharing");
        var excerpt=Notes.WithDraft(Note,"## Source excerpts\n\nA quote.\n\n## Action items and reminders\n\n- “I will send the PDF.” [E1 00:00:01 Mic]");
        check(new FollowUpList(excerpt).Suggestions.SequenceEqual(["“I will send the PDF.”"]) &&
            new FollowUpList(excerpt.Replace("send","print")).Suggestions.Count==0 &&
            new FollowUpList(Note.Replace("Private marker","Action items\n- Private reminder")).Suggestions.Count==0,
            "only intact generated action sections can suggest follow-ups");
        var repeated=Notes.WithDraft(Note,"## Source excerpts\n\nA quote.\n\n## Action items and reminders\n\n"+
            "- “I will send the PDF.” [E1 00:00:01 Mic · Speaker 1]\n"+
            "- “I will send the PDF.” [E2 00:00:04 PC · Speaker 1]");
        check(new FollowUpList(repeated).Suggestions.SequenceEqual([
            "“I will send the PDF.” · Mic · Speaker 1","“I will send the PDF.” · PC · Speaker 1"]) &&
            !Notes.Recap(repeated).Contains("Speaker 1") && !SummarySpeech.Extract(repeated).Contains("Speaker 1"),
            "separate matching excerpt suggestions by speaker without adding citation names to copies or speech");
        check(Reject(()=>list.Write([new("Task"),new("task.")])) && Reject(()=>list.Write([new("cancel\n## Transcript")])) &&
            Reject(()=>list.Write([new("<!-- whisper-draft ... -->")])) && Reject(()=>list.Write([new("\u2028bad")])) &&
            Reject(()=>list.Write([new("bad\u2028line")])) && Reject(()=>list.Write([new(new string('a',501))])),
            "reject duplicates and section injection in tasks");
        check(Reject(()=>new FollowUpList(updated.Replace("- [ ] Private","Unmanaged private"))) &&
            Reject(()=>new FollowUpList(updated.Replace("## My tasks","## My tasks\n\n## My tasks"))) &&
            Reject(()=>new FollowUpList(demo.Replace("## Summary","## My tasks"))) && Reject(()=>new FollowUpList("# Memo · Friday")),
            "refuse ambiguous, malformed or manually reformatted task sections");
        var longList=Enumerable.Range(1,FollowUpList.Limit).Select(i=>new FollowUpList.Item($"Task {i}",i%2==0)).ToArray();
        check(new FollowUpList(list.Write(longList)).Tasks.SequenceEqual(longList) && Reject(()=>list.Write([..longList,new("Too many")])),
            "long task lists round trip without truncation");
    }

    internal static void Layout(MainWindow window,Action capture)
    {
        var note=new FollowUpList(Demo).Write([new("Share the draft with the design team"),new("Collect feedback from the pilot group",true)]);
        var panel=new FollowUpPanel(note,new(),_=>Task.CompletedTask,_=>Task.FromResult(false));
        var parent=(Grid)window.Confirmation.Parent;
        window.Shell.IsEnabled=false;
        parent.Children.Add(panel);
        try
        {
            capture();
            if(panel.Count.Text!="1 of 2 done" || panel.Suggestions.Items.Count!=2 || panel.Scroll.ActualHeight<92 ||
                panel.Save.IsEnabled || panel.Save.ActualWidth<80 || panel.Input.ActualWidth<150)
                throw new Exception("Follow-up layout or interaction state");
            var add=Find<Button>(panel.Suggestions)??throw new Exception("Missing suggestion button");
            add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if(panel.Tasks.Items.Count!=3 || panel.Suggestions.Items.Count!=1 || !panel.Save.IsEnabled)
                throw new Exception("Accepting a suggestion must move it to the checklist");
            for(int i=0;i<3;i++)
            {
                panel.Input.Text=i+new string('x',498);
                panel.Add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            panel.UpdateLayout();
            if(panel.Scroll.ScrollableWidth>0 || panel.Scroll.ScrollableHeight<=0 || panel.Tasks.Items.Count!=6)
                throw new Exception("Long checklist entries must wrap and scroll inside the task pane");
        }
        finally { parent.Children.Remove(panel); window.Shell.IsEnabled=true; }
    }

    private static T? Find<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T wanted) return wanted;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            if(Find<T>(VisualTreeHelper.GetChild(root,i)) is T child) return child;
        return null;
    }

    internal static async Task Editor(MainWindow window,string file)
    {
        static void Click(ButtonBase button)
        {
            if(!button.IsEnabled) throw new Exception($"Disabled task action {button.Name}");
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        static async Task Until(Func<bool> ready)
        {
            for(int i=0;i<300;i++) { if(ready()) return; await Task.Delay(20); }
            throw new Exception("Task editor timeout");
        }
        var parent=(Grid)window.Confirmation.Parent;
        FollowUpPanel Open()
        {
            if(!window.FollowUps.IsEnabled || window.FollowUps.Visibility!=Visibility.Visible) throw new Exception("Tasks missing from the More menu");
            window.FollowUps.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var panel=parent.Children.OfType<FollowUpPanel>().Single();
            panel.Measure(new Size(720,440));
            panel.Arrange(new Rect(0,0,720,440));
            panel.UpdateLayout();
            return panel;
        }
        string initial=File.ReadAllText(file);
        var panel=Open();
        panel.Input.Text="Discard me";
        Click(panel.Cancel);
        await Until(()=>window.Shell.IsEnabled);
        if(initial!=File.ReadAllText(file)) throw new Exception("Cancel wrote a task");
        panel=Open();
        panel.Input.Text="Review the new setup"; Click(panel.Add);
        panel.Input.Text="review the new setup."; Click(panel.Add);
        if(panel.Tasks.Items.Count!=1 || !panel.Status.Text.Contains("already")) throw new Exception("Duplicate task");
        panel.Input.Clear();
        panel.UpdateLayout();
        var box=Find<CheckBox>(panel.Tasks)??throw new Exception("Missing task");
        box.IsChecked=true; Click(box);
        Click(panel.Save);
        await Until(()=>window.Shell.IsEnabled);
        if(!File.ReadAllText(file).Contains("- [x] Review the new setup") || window.Preview.Document.Tag as string!=File.ReadAllText(file))
            throw new Exception("Saved tasks did not refresh");
        panel=Open();
        if(panel.Count.Text!="1 of 1 done") throw new Exception("Task status lost");
        Click(Find<Button>(panel.Tasks)??throw new Exception("No remove action"));
        Click(panel.Save);
        await Until(()=>window.Shell.IsEnabled);
        if(File.ReadAllText(file)!=initial) throw new Exception("Removing all tasks changed the note");
        panel=Open();
        panel.Input.Text="New item";
        File.AppendAllText(file,"external edit");
        Click(panel.Save);
        await Until(()=>panel.IsEnabled && panel.Status.Text.Contains("changed on disk"));
        Click(panel.Cancel);
        await Until(()=>window.Shell.IsEnabled);
        if(File.ReadAllText(file)!=initial+"external edit") throw new Exception("Overwrote an external edit");
        File.WriteAllText(file,initial);
        Console.WriteLine("PASS task editor cancel, duplicate, complete, save, remove, stale edit and reopen");
    }
}
