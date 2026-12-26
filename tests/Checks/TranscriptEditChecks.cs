using WhisperWindows;

internal static class TranscriptEditChecks
{
    public static void Run()
    {
        static void Check(bool ok,string description)
        {
            if(!ok) throw new Exception(description);
            Console.WriteLine("PASS "+description);
        }
        static bool Reject(Action edit)
        {
            try { edit(); return false; }
            catch(ArgumentException) { return true; }
            catch(IOException) { return true; }
        }

        const string header="# May\r\n## My tasks\r\n- [ ] May\r\n## Summary\r\nMay\r\n## Transcript\r\n";
        const string first="[00:00:01] Mic · May: ";
        const string second="[00:00:03] PC · May: ";
        const string tail="\n  ## My appendix\r\n[00:00:50] Mic · May: May\r\n";
        const string body="May, MAY. Maybe @May May@company May_day May\u0301";
        var note=header+first+body+"\r\n\r\n"+second+"may!"+tail;
        var rows=Notes.Review(note);
        Check(rows.Count==2 && Notes.CountMatches(note,"May")==3 &&
            Notes.ReplaceAll(note,rows[0],5,"MAY","Mae")==header+first+
                "Mae, Mae. Maybe @May May@company May_day May\u0301\r\n\r\n"+second+"Mae!"+tail,
            "bulk correction matches Dictionary boundaries across spoken turns only and preserves mixed line endings");
        Check(Notes.CorrectTurn(note,rows[0],5,"MAY","Mae")==note.Replace("MAY.","Mae.") &&
            Notes.Relabel(note,rows[0],"Liz",true).EndsWith(tail),
            "single correction and speaker edits leave later Markdown sections intact");
        Check(Reject(()=>Notes.ReplaceAll(note,rows[0],10,"May","Mae")) &&
            Reject(()=>Notes.ReplaceAll(note,rows[0],5,"May","Mae")) &&
            Reject(()=>Notes.ReplaceAll(note,rows[0],0,"May","Mae\n## Summary")) &&
            Reject(()=>Notes.CorrectTurn(note,rows[0],body.IndexOf("@May",StringComparison.Ordinal)+1,"May","Mae")) &&
            Reject(()=>Notes.ReplaceAll(note.Replace("Maybe","Possibly"),rows[0],0,"May","Mae")),
            "reject partial words, mismatched selections, section injection and stale bulk corrections");

        var literal=header+first+"C++ C++ C++17";
        Check(Notes.CountMatches(literal,"C++")==2 &&
            Notes.ReplaceAll(literal,Notes.Review(literal)[0],0,"C++","C++ tools")==header+first+"C++ tools C++ tools C++17",
            "technical terms are literal and replacements run once");
        var overlap=header+first+"go go go";
        var phrase=Notes.Review(overlap)[0];
        Check(Reject(()=>Notes.ReplaceAll(overlap,phrase,3,"go go","run")) &&
            Notes.CorrectTurn(overlap,phrase,3,"go go","run")==header+first+"go run",
            "bulk edit cannot silently skip a selected overlapping phrase");

        var compact=header+"\r\n"+first+"We agree. Start now.";
        var row=Notes.Review(compact).Single();
        var split=Notes.SplitTurn(compact,row,9);
        Check(split==header+"\r\n"+first+"We agree.\r\n\r\n"+first+"Start now." &&
            Notes.SplitTurn(compact,row,10)==split && Notes.JoinNext(split,Notes.Review(split)[0])==compact,
            "split keeps the original timestamp, speaker and CRLF paragraph spacing and joins back without a trailing newline");
        var joined=Notes.JoinNext(header+first+"One.\n\r\n[00:00:07] Mic · May: Two.\r\n"+second+"Three.",
            Notes.Review(header+first+"One.").Single());
        Check(joined==header+first+"One. Two.\r\n"+second+"Three.",
            "join keeps the first time and the second line ending without crossing a following turn");
        Check(Reject(()=>Notes.SplitTurn(compact,row,0)) && Reject(()=>Notes.SplitTurn(compact,row,4)) &&
            Reject(()=>Notes.SplitTurn(compact,row,9999)) && Reject(()=>Notes.SplitTurn(split,row,9)) &&
            Reject(()=>Notes.JoinNext(compact,row)) && Reject(()=>Notes.JoinNext(split,row)),
            "reject splits inside a word, empty turns, stale rows and a missing next turn");
        bool RefuseJoin(string left,string right)
        {
            var pair=header+left+"One.\n"+right+"Two.";
            return Reject(()=>Notes.JoinNext(pair,Notes.Review(pair)[0]));
        }
        Check(RefuseJoin(first,second) && RefuseJoin(first,first.Replace("May","Liz")) &&
            RefuseJoin(first,"My annotation\n"+first) && RefuseJoin(first,"## Appendix\n"+first) &&
            RefuseJoin(first.Replace("May","unknown"),first.Replace("May","unknown")) &&
            RefuseJoin(first.Replace("May","overlap"),first.Replace("May","overlap")),
            "joining cannot discard annotations or cross sources, speakers, uncertain assignments or section boundaries");

        var plain="# Meeting · Today\n\n## My tasks\n\n- [ ] Call May\n"+Notes.Divider+first+"May.";
        var draft=Notes.WithDraft(plain,"## Summary\n\nMay.");
        var flagged=Notes.FlagSummary(draft);
        var fresh=Notes.WithDraft(flagged,"## Summary\n\nMae.");
        Check(Notes.FlagSummary(plain)==plain && Notes.NeedsSummaryReview(flagged) &&
            Notes.FlagSummary(flagged)==flagged && Notes.ForDisplay(flagged)==Notes.ForDisplay(draft) &&
            new FollowUpList(flagged).Tasks.Single().Text=="Call May" &&
            Notes.Recap(flagged)==Notes.Recap(draft) && !Notes.NeedsSummaryReview(fresh) &&
            fresh==Notes.WithDraft(plain,"## Summary\n\nMae.") &&
            Notes.WithDraft(flagged.Replace("May.\n\n_Draft","Personal edit.\n\n_Draft"),"## Summary\n\nMae.")
                .Contains("Personal edit."),
            "review reminder survives reopening without affecting copy, edited drafts or tasks and clears after regeneration");

        var history=new TranscriptHistory();
        for(int i=0;i<40;i++) history.Record("meeting",i.ToString(),(i+1).ToString(),null);
        Check(history.Next("different","40",false)==null && history.Next("meeting","external",false)==null,
            "history refuses another note and changes from outside the editor");
        for(int i=40;i>16;i--)
        {
            if(history.Next("meeting",i.ToString(),false)?.Before!=(i-1).ToString()) throw new Exception("Bad undo order");
            history.Advance(false,true);
        }
        Check(history.Next("meeting","16",false)==null && history.Next("meeting","16",true)?.After=="17",
            "24-step memory limit retains newest edits");
        history.Record("meeting","16","new",new("May","Mae"));
        history.Advance(false,false);
        Check(history.Next("meeting","16",true) is {After:"new",Learned:null},
            "new edit clears redo branch and an independently changed spelling stays detached");
        history.Record("other","new","other edit",null);
        Check(history.Next("meeting","16",true)==null && history.Next("other","other edit",false)?.Before=="new",
            "changing meetings replaces prior in-memory history");

        var longNote=plain+"\n"+string.Concat(Enumerable.Range(1,4200).Select(i=>
            $"[{i/3600:00}:{i/60%60:00}:{i%60:00}] File · Speaker {1+i%2}: We asked May to prepare the report.\n"));
        var last=Notes.Review(longNote)[^1];
        var changed=Notes.ReplaceAll(longNote,last,9,"May","Mae");
        Check(Notes.CountMatches(longNote,"May")==4201 && Notes.CountMatches(changed,"Mae")==4201 &&
            changed.EndsWith("We asked Mae to prepare the report.\n") && changed.Contains("- [ ] Call May"),
            "70-minute synthetic transcript bulk correction covers last turn and protects task text");
    }
}
