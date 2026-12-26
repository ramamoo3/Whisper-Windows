using System.Reflection;
using System.Windows;
using WhisperWindows;
using Filter=WhisperWindows.MainWindow.NoteFilter;

internal static class WorkflowChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var root=Directory.CreateTempSubdirectory("NoteFilters-");
        var created=new List<string>();
        void Add(string body,bool history=false)
        {
            string kind=history?"Dictation":"Meeting";
            string path=Path.Combine(root.FullName,$"Whisper {kind} 2026-12-09 12-00-00 {Guid.NewGuid():N}.md");
            created.Add(path);
            File.WriteAllText(path,body);
        }
        List<MainWindow.Entry> Find(Filter filter,string query="",bool history=false)=>
            MainWindow.LibraryEntries(root.FullName,[],query,history,default,filter);
        try
        {
            const string transcript="\n## Transcript\n[00:00:04] Mic: Test the captions.\n## My tasks\n- [ ] Fake transcript checkbox";
            const string memo="# Memo · Monday · Ideas\n\n## My tasks\n- [x] Reviewed\n- [ ] Budget\n"+transcript;
            Add(memo.Replace("\n","\r\n"));
            Add("# Meeting · Tuesday · Review\n\n## My tasks\n- [x] Completed\n"+transcript);
            Add("# Meeting · Sunday · Pilot\n\n## My tasks\n- [ ] Call Alex\n- [ ] Quote\n"+transcript);
            Add(Notes.WithDraft("# Meeting · Friday\n"+transcript,"## Action items\n\n- [ ] Suggested"));
            Add("quick",true);
            check(Find(Filter.All).Count==4 && Find(Filter.Meetings).Count==3 && Find(Filter.Memos).Single().DisplayName=="Ideas",
                "Library filters separate meeting and memo headings while preserving legacy filenames");
            CheckLibraryPaths(root,created[0],check);
            var pending=Find(Filter.OpenTasks);
            check(pending.Count==2 && pending.Sum(entry=>entry.PendingTasks)==3 &&
                pending.Single(x=>x.DisplayName=="Ideas").TaskLabel=="1 open task",
                "unfinished task counts exclude checked items, suggested actions and transcript lookalikes");
            check(Find(Filter.OpenTasks,"alex").Single().DisplayName=="Pilot" &&
                Find(Filter.OpenTasks,"captions").Count==2 && Find(Filter.OpenTasks,"Budget").Count==1 &&
                Find(Filter.OpenTasks,history:true).Single().Kind=="Quick dictation",
                "filter plus search finds text across tasks and transcript without filtering dictation History");
            File.WriteAllText(created[0],memo.Replace("- [ ]","- [x]"));
            check(Find(Filter.OpenTasks).Single().PendingTasks==2,"closing the last task removes a note from the filtered list");
            using var cancel=new CancellationTokenSource();
            cancel.Cancel();
            try { NoteHeading.OpenTasks(new StringReader(memo),cancel.Token); throw new Exception("Task scan ignored cancellation"); }
            catch(OperationCanceledException) { check(true,"task scan cancels between header lines"); }
        }
        finally
        {
            foreach(string path in created) File.Delete(path);
            Find(Filter.All);
            root.Delete();
        }
    }

    private static void CheckLibraryPaths(DirectoryInfo folder,string note,Action<bool,string> check)
    {
        bool Rejected(string path)
        {
            try { MainWindow.CheckLibraryRead(folder.FullName,path); return false; }
            catch(IOException) { return true; }
        }
        check(!Rejected(note) && Rejected(Path.Combine(folder.FullName,"..",Path.GetFileName(note))) &&
            Rejected(note+":metadata"),"preview and summary retry accept current local notes and reject stale paths and alternate streams");

        var link=Path.Combine(folder.FullName,$"Whisper Meeting 2026-12-10 12-00-00 {Guid.NewGuid():N}.md");
        try { File.CreateSymbolicLink(link,note); }
        catch(Exception ex) when(ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Console.WriteLine("SKIP linked note test · symbolic link creation unavailable");
            return;
        }
        try
        {
            List<MainWindow.Entry> Read(string query)=>MainWindow.LibraryEntries(folder.FullName,[],query,false,default);
            var listed=Read("");
            var searched=Read("Budget");
            check(Rejected(link) && listed.Any(e=>e.Path==note) && !listed.Any(e=>e.Path==link) &&
                searched.Single().Path==note,"skip a linked note during indexing, content search, preview and summary retry");
        }
        finally { File.Delete(link); }
    }

    internal static async Task Dictation(MainWindow window,MainWindow.UserSettings settings)
    {
        var folder=settings.Folder!;
        int prior=window.HistoryList.Items.Count;
        settings.CountUsage=true;
        settings.ActivityDays=[];
        settings.Persist=true;
        window.SkipHistory.IsChecked=true;
        string? error=await window.RememberDictation("private text","speech",false,window.SkipHistory.IsChecked==true,default);
        if(error!=null || window.HistoryList.Items.Count!=prior || settings.ActivityDays.Count!=0 ||
            Directory.EnumerateFiles(folder,"Whisper Dictation *.md").Any() ||
            !window.RecordButtonDetail.Text.Contains("clipboard") || !settings.Persist)
            throw new Exception("Skip history failed to override auto-save or usage");
        window.SkipHistory.IsChecked=false;
        error=await window.RememberDictation("normal text","speech",false,false,default);
        string path=Directory.EnumerateFiles(folder,"Whisper Dictation *.md").Single();
        if(error!=null || window.HistoryList.Items.Count!=prior+1 || settings.ActivityDays.Single().Dictations!=1 ||
            File.ReadAllText(path)!="normal text") throw new Exception("Auto-save did not resume");
        File.Delete(path);
        settings.Persist=false;
        // Construct the capture object without opening or starting the microphone.
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var type=typeof(MainWindow);
        var capture=type.GetNestedType("Capture",BindingFlags.NonPublic)!;
        using var unused=(IDisposable)Activator.CreateInstance(capture,[-1,false])!;
        type.GetField("_capture",flags)!.SetValue(window,unused);
        var state=type.GetField("_state",flags)!;
        state.SetValue(window,Enum.Parse(state.FieldType,"Recording"));
        type.GetMethod("DiscardCapture",flags)!.Invoke(window,null);
        if(capture.GetProperty("Discard",flags)!.GetValue(unused) is not true) throw new Exception("Discard did not latch");
        // No recording means NAudio will not raise a stopped event.
        type.GetMethod("FinishCapture",flags)!.Invoke(window,[unused,null]);
        await (Task)type.GetField("_processing",flags)!.GetValue(window)!;
        if(window.MainStatus.Text!="Dictation discarded" || window.HistoryList.Items.Count!=prior+1 ||
            settings.ActivityDays.Single().Dictations!=1 || window.LiveDraft.Text!="" ||
            Directory.EnumerateFiles(folder,"Whisper Dictation *.md").Any())
            throw new Exception("Discarded recording reached the normal output path");
        Console.WriteLine("PASS skip history overrides auto-save and counting, normal history resumes, discard stops before recognition");
    }
}
