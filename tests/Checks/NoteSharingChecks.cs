using WhisperWindows;

internal static class NoteSharingChecks
{
    internal static string TwinOwners(string name="Speaker 1") =>
        Notes.WithDraft($"# Meeting · Monday{Notes.Divider}[00:00:01] Mic · {name}: I will review the plan.\n"+
            $"[00:00:08] PC · {name}: I will review the plan.\n",
            $"## Attendees\n\nMic · {name}, PC · {name}\n\n## Summary\n\nTwo reviews requested.\n\n## Action items\n\n"+
            $"- Review the plan · Owner: Mic · {name} · Due: Friday [E1 00:00:01 Mic · {name}]\n"+
            $"- Review the plan · Owner: PC · {name} · Due: Friday [E2 00:00:08 PC · {name}]");

    internal static async Task Replay(Action<bool,string> check)
    {
        var root=Directory.CreateTempSubdirectory("MemoReplay-");
        string path=Path.Combine(root.FullName,$"Whisper Meeting 2026-12-12 13-45-07 {Guid.NewGuid():N}.md");
        using var wav=new NAudio.Wave.WaveFileReader(".local-build/1-two-speakers-en.wav");
        var raw=new byte[wav.Length];
        wav.ReadExactly(raw);
        var progress=new Progress<string>();
        var clock=System.Diagnostics.Stopwatch.StartNew();
        using(var input=new Meeting(root.FullName,new Fake(wav.WaveFormat,raw),null,(int)Notes.Template.Personal,3,memo:true))
        {
            var notes=new MeetingAnnotations();
            notes.Add(TimeSpan.FromSeconds(4),"CONFIDENTIAL-ANNOTATION");
            notes.Mark(TimeSpan.FromSeconds(9));
            await input.SaveAnnotations(notes.Snapshot());
            input.PreserveAudio();
            await input.Stop();
        }
        var session=Meeting.FindRecoverableSessions(root.FullName).Single();
        using(var memo=new Meeting(session))
        using(var recognizer=new ParakeetSpeech(Path.GetFullPath(".local-build/w3/Parakeet-v3-q4")))
        {
            var labels=memo.AnalyzeSpeakers(null,progress,default,default,false);
            check(session.Memo && labels.Names.SequenceEqual(["Mic"]) && labels.Turns.Single()==null,"recovered memo is mic only without diarization");
            await File.WriteAllTextAsync(path,"# Memo · Saturday\n"+memo.RecoveredNotes+Notes.Divider);
            await memo.Recognize(recognizer,".local-build/w3/silero_vad.onnx",labels,path,progress,default,null,0);
        }
        await Notes.CompactRecording(path,default);
        var rawNote=await File.ReadAllTextAsync(path);
        var review=Notes.Review(rawNote);
        check(review.Count>0 && review.All(r=>r.Source=="Mic") && rawNote.Contains("pencil") && rawNote.Contains("eyes") &&
              rawNote.Contains("CONFIDENTIAL-ANNOTATION") && rawNote.Contains("[00:00:09] Bookmark"),"native memo transcription retains both ends and recovered comments");
        var start=clock.Elapsed;
        await Notes.Summarize(path,"",default,Notes.Template.Personal,true);
        var complete=await File.ReadAllTextAsync(path);
        var elapsed=clock.Elapsed;
        var recap=Notes.Recap(complete);
        var audio=SummarySpeech.Extract(complete);
        check(recap.Length>0 && audio.Length>0 && !(recap+audio).Contains("CONFIDENTIAL") &&
            complete.EndsWith(rawNote[rawNote.IndexOf(Notes.Divider)..]) && MainWindow.LibraryEntries(root.FullName,[],"memo",false,default).Count==1,
            "memo highlights, reading text, private annotations, search and transcript preservation");
        Console.WriteLine($"Native CPU replay {wav.TotalTime.TotalSeconds:F1}s in {elapsed.TotalSeconds:F2}s including {(elapsed-start).TotalMilliseconds:F0}ms for excerpts");
        File.Delete(path);
        root.Delete();
    }

    internal static void Run(string path,Action<bool,string> check)
    {
        check(Meeting.WritePosition(true,0,3000,96000,0,3200)==92800 &&
            Meeting.WritePosition(false,0,3000,96000,0,3200)==0 &&
            Meeting.WritePosition(true,0,180,5760,0,3200)==0 &&
            Meeting.WritePosition(true,1200,3000,96000,38400,3200)==92800 &&
            Meeting.WritePosition(true,2900,3000,96000,91800,3200)==91800,
            "preserve initial PC silence and subsequent gaps without shifting ordinary packets");
        var saved=new MainWindow.UserSettings {Template=2,MeetingMic=false,MeetingPC=true,VoiceMode=2,DetectSpeakers=true};
        var plan=MainWindow.CapturePlan.Choose(true,saved,2,"local model");
        check(plan is {Template:Notes.Template.Personal,Mic:true,PC:false,VoiceMode:3,Summary:""} &&
            MainWindow.CapturePlan.Choose(false,saved,2,"local model") is {Template:Notes.Template.Podcast,Mic:false,PC:true,VoiceMode:2,Summary:"local model"},
            "memo uses mic and fast highlights without changing meeting preferences");
        check(MainWindow.CapturePlan.Choose(true,saved,2,null).Summary==null,"memo respects disabled summaries");
        var transcript=Notes.Divider+"[00:00:04] Mic: confidential transcript\n";
        var markdown=Notes.WithDraft("# Memo · Yesterday\n\n## My notes\n\nSecret memo\n## Summary\nUnmanaged notes"+transcript,
            "## Attendees\n\nHidden name\n\n## Summary\n\nPilot starts in May. [E2 00:00:04 Mic · Speaker 1]\n\n"+
            "## Key discussion points\n\n- **Dissent** · Time is short. [E2 00:00:05 Mic; E3 00:00:06 PC]\n\n"+
            "## Action items\n\n- Send the PDF · Owner: Mic · Rae · Due: Friday [E4 00:01:11 Mic · Rae]").Replace("\n","\r\n");
        var recap=Notes.Recap(markdown);
        foreach(string name in new[]{"Speaker 1","Rae"})
        {
            string paired=Notes.Recap(TwinOwners(name));
            check(paired.Contains($"Owner: Mic · {name} · Due: Friday") &&
                paired.Contains($"Owner: PC · {name} · Due: Friday") && !paired.Contains("[E"),
                "recap distinguishes identical labels across audio sources · "+name);
        }
        string ambiguous=Notes.WithDraft("# Meeting · Morning"+transcript,
            "## Attendees\n\nPC · Rae, Mic · Rae\n\n## Summary\n\nTask assigned.\n\n"+
            "## Action items\n\n- Review the plan · Owner: PC · Rae [E1 00:00:01 PC · Rae]");
        check(Notes.Recap(ambiguous).Contains("Owner: PC · Rae") &&
            SummarySpeech.Extract(ambiguous).Contains("Owner: PC, Rae."),
            "one assignment still needs a source when both attendees share a name");
        check(recap.Contains("Pilot starts in May.") && recap.Contains("Dissent") && recap.Contains("Owner: Rae · Due: Friday") &&
            !new[]{"Hidden","Secret","Unmanaged","confidential","[E","_Draft","**","00:00:"}.Any(recap.Contains),
            "plain recap includes action details and excludes personal notes, names list and transcript");
        var changed=markdown.Replace("May.","June.");
        check(Notes.Recap(changed)=="" && Notes.Recap("## Summary\nUnmanaged note"+transcript)=="" &&
            Notes.Recap(markdown.Replace("<!-- /whisper-draft -->",""))=="","copy rejects unmarked, tampered and incomplete drafts");
        var refreshed=Notes.WithDraft(changed.Replace("\r\n","\n"),"## Source excerpts\n\nNew version [E1 00:00:00 Mic]");
        check(Notes.Recap(refreshed).EndsWith("New version") && !Notes.Recap(refreshed).Contains("June."),"copy uses only newest complete draft");
        var titled=NoteHeading.Rename(markdown,"Research · follow-ups");
        check(NoteHeading.Rename(titled,"")==markdown && Notes.Recap(titled)==recap,"title round-trip preserves CRLF and existing notes");
        try { NoteHeading.Rename(markdown,"Title\n## Transcript"); throw new Exception("Unsafe title"); }
        catch(InvalidDataException) { check(true,"reject Markdown section injection via title"); }
        File.WriteAllText(path,titled);
        string folder=Path.GetDirectoryName(path)!;
        check(MainWindow.LibraryEntries(folder,[],"voice memo",false,default).Single(e=>e.Path==path) is
            {Kind:"Voice memo",DisplayName:"Research · follow-ups"} &&
            MainWindow.LibraryEntries(folder,[],"Research",false,default).Any(e=>e.Path==path) &&
            !MainWindow.LibraryEntries(folder,[],"",true,default).Any(e=>e.Path==path),"Library finds memos by type or title separately from dictations");
    }
}
