using System.Runtime.InteropServices;
using System.Text;
using WhisperWindows;

internal static class ClipboardPrivacyChecks
{
    // Simulate the critical section without opening, reading or writing the system clipboard.
    internal static async Task Run(Action<bool,string> check)
    {
        nint opened=0;
        int opens=0;
        bool Open(nint owner) { opens++; opened=owner; return true; }
        check(!TranscriptClipboard.OpenWithOwner(0,Open) && opens==0 &&
            TranscriptClipboard.OpenWithOwner(123,Open) && opened==123 && opens==1 &&
            !TranscriptClipboard.OpenWithOwner(123,_=>false),
            "writes require a real window owner and respect open failure before clearing");

        var target=new PasteTarget(7,11,[3,5]);
        check(target.SameField(new(7,11,[3,5])) && !target.SameField(new(7,11,[3,6])) &&
            !target.SameField(new(7,11,null)) && !target.SameField(null) &&
            !target.SameField(new(7,12,[3,5])) && !target.SameField(new(8,11,[3,5])),
            "direct typing stops when the window, focus HWND or accessible field changes");
        int calls=0;
        Task<bool> Focus(CancellationToken _)=>Task.FromResult(true);
        uint Send(PasteTarget.Input[] inputs) { calls++; return (uint)inputs.Length; }
        foreach(var text in new[]{"a\rb","a\nb","a\tb","a\0b"})
            check(await PasteTarget.TypeChunksAsync(text,default,Focus,Send)==PasteOutcome.Blocked && calls==0,
                "control characters use paste instead of simulated keystrokes");
        check(await PasteTarget.TypeChunksAsync("hello",default,Focus,_=>0)==PasteOutcome.Blocked &&
            await PasteTarget.TypeChunksAsync("hello",default,Focus,_=>2)==PasteOutcome.Partial,
            "a partially accepted first chunk is distinguished from a blocked start");
        string longText=new string('a',63)+"📎"+new string('z',65);
        check(await PasteTarget.TypeChunksAsync(longText,default,_=>Task.FromResult(calls==0),Send)==PasteOutcome.Partial &&
            calls==1,"a focus change stops direct typing after the accepted prefix");
        var chunks=new List<string>();
        var outcome=await PasteTarget.TypeChunksAsync(longText,default,Focus,inputs=>
        {
            chunks.Add(new string(inputs.Where((_,i)=>i%2==0).Select(i=>(char)i.Data.Keyboard.ScanCode).ToArray()));
            return (uint)inputs.Length;
        });
        check(outcome==PasteOutcome.Sent && chunks.Count>1 && string.Concat(chunks)==longText &&
            chunks.All(c=>!char.IsHighSurrogate(c[^1]) && !char.IsLowSurrogate(c[0])),
            "chunked typing retains Unicode and never splits a surrogate pair at a wait");
        using(var cancel=new CancellationTokenSource())
        {
            try
            {
                await PasteTarget.TypeChunksAsync("hello",cancel.Token,_=>{cancel.Cancel(); return Task.FromResult(true);},Send);
                throw new Exception("Cancelled direct typing was accepted");
            }
            catch(OperationCanceledException) { check(calls==1,"cancellation during target checks prevents typing"); }
        }

        const uint monitor=50101,history=50102,cloud=50103,html=50104,unicode=13;
        var all=new TranscriptClipboard.PrivacyFormats(monitor,history,cloud);
        var recap=Encoding.Unicode.GetBytes("Decision · Friday\0");
        var rich=Encoding.UTF8.GetBytes("<b>Decision</b>\0");
        var before=new TranscriptClipboard.Snapshot([(html,rich),(unicode,recap)],false,false);
        int clears=0;
        var writes=new List<(uint Format,byte[] Data)>();
        bool Clear() { clears++; return true; }
        void Write(uint format,byte[] data)=>writes.Add((format,data));
        bool Restore(TranscriptClipboard.Snapshot snapshot,TranscriptClipboard.PrivacyFormats formats,
            uint expected=17,uint actual=17)=>TranscriptClipboard.RestoreLocked(snapshot,expected,actual,formats,Clear,Write);
        check(Restore(before,all) && clears==1 &&
            writes.Select(w=>w.Format).SequenceEqual([monitor,history,cloud,html,unicode]) &&
            writes.Take(3).All(w=>w.Data.Length==4 && w.Data.All(b=>b==0)) &&
            writes[3].Data.SequenceEqual(rich) && writes[4].Data.SequenceEqual(recap),
            "restore applies privacy markers before recap and rich text without changing payloads");
        writes.Clear();
        var untrusted=before with {Items=[(unicode,recap),(history,[1,0,0,0]),(cloud,[1,0,0,0])]};
        check(Restore(untrusted,all) && writes.Count==4 && writes.Take(3).All(w=>w.Data.All(b=>b==0)),
            "restore never overwrites exclusions with clipboard history or sync opt-ins");
        writes.Clear();
        check(Restore(before,new(0,history,cloud)) && writes.Select(w=>w.Format).SequenceEqual([history,cloud,html,unicode]),
            "separate Windows opt-outs protect restores if the combined format is unavailable");
        writes.Clear();
        check(Restore(before,new(monitor,0,0)) && writes.Select(w=>w.Format).SequenceEqual([monitor,html,unicode]),
            "combined Windows opt-out protects restores if separate formats are unavailable");
        writes.Clear();
        clears=0;
        check(!Restore(before,new(0,history,0)) && !Restore(before,new(0,0,cloud)) && !Restore(before,default) &&
            clears==0 && writes.Count==0,"missing privacy coverage leaves clipboard untouched");
        check(!Restore(before,all,17,18) && !Restore(before,all,0,0) &&
            !Restore(before with {HadUnsupported=true},all) && !Restore(new([],false,false),all) &&
            clears==0 && writes.Count==0,"unknown or changed clipboard sequence and unsupported snapshots cannot clear contents");
        check(!TranscriptClipboard.RestoreLocked(before,17,17,all,()=>false,Write) && writes.Count==0,
            "failed clipboard clear writes nothing");
        check(Restore(new([],true,false),default) && clears==1 && writes.Count==0,
            "restoring an empty clipboard leaves no privacy markers or data");
        try
        {
            TranscriptClipboard.RestoreLocked(before,17,17,all,Clear,(format,data)=>
            {
                if(format==cloud) throw new ExternalException("Simulated marker failure");
                Write(format,data);
            });
            throw new Exception("Expected marker write failure");
        }
        catch(ExternalException)
        {
            check(writes.Select(w=>w.Format).SequenceEqual([monitor,history]),
                "failed privacy marker cannot publish restored text");
        }
    }
}
