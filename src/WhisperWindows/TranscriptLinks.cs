using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;

namespace WhisperWindows;

// No URI parsing, navigation or shell execution. An exact source/time/speaker
// match is required for citations. A bookmark instead seeks the preceding turn.
internal sealed class TranscriptLinks
{
    private static readonly Regex Citations=new(
        @"(?<=\[|; )E[0-9]{1,8} (?<time>[0-9]{2}:[0-5][0-9]:[0-5][0-9]) (?<source>Mic|PC|File)(?: · (?<speaker>[\p{L}\p{M}\p{N} .’'\-]{1,48}))?(?=; |\])");
    private static readonly Regex Bookmark=new(@"^•  \[(?<time>[0-9]{2}:[0-5][0-9]:[0-5][0-9])\]");
    private readonly List<(Run Run,string Time,string? Key)> pending=[];
    private readonly Dictionary<string,Paragraph?> bySpeaker=new();
    private readonly List<(string Time,Paragraph Target)> ordered=[];

    private static string Key(Match m)
    {
        var who=m.Groups["speaker"].Value;
        return m.Groups["time"].Value+" "+m.Groups["source"].Value+" "+(who=="unknown"?"":who);
    }

    internal void AddTurn(Match track,Paragraph paragraph)
    {
        // A split or two short turns can share a second, source and label.
        // In that case the citation cannot uniquely identify the words.
        var key=Key(track);
        if(!bySpeaker.TryAdd(key,paragraph)) bySpeaker[key]=null;
        ordered.Add((track.Groups["time"].Value,paragraph));
    }

    internal void Format(Paragraph paragraph,string line,bool personal)
    {
        int last=0;
        foreach(Match m in (personal?Bookmark:Citations).Matches(line))
        {
            var time=m.Groups["time"];
            int start=personal?time.Index:m.Index;
            if(start>last) MainWindow.AddInlineText(paragraph,line[last..start]);
            var run=new Run(personal?time.Value:m.Value);
            paragraph.Inlines.Add(run);
            pending.Add((run,time.Value,personal?null:Key(m)));
            last=start+run.Text.Length;
        }
        if(last<line.Length) MainWindow.AddInlineText(paragraph,line[last..]);
    }

    internal void Connect()
    {
        if(ordered.Count==0 || pending.Count==0) return;
        if(pending.Any(x=>x.Key==null)) ordered.Sort((a,b)=>string.CompareOrdinal(a.Time,b.Time));
        foreach(var (run,time,key) in pending)
        {
            Paragraph target;
            if(key!=null)
            {
                if(!bySpeaker.TryGetValue(key,out var exact) || exact==null) continue;
                target=exact;
            }
            else
            {
                int lo=0,hi=ordered.Count;
                while(lo<hi)
                {
                    int mid=lo+(hi-lo)/2;
                    if(string.CompareOrdinal(ordered[mid].Time,time)<=0) lo=mid+1;
                    else hi=mid;
                }
                target=ordered[Math.Max(0,lo-1)].Target;
            }
            var link=new Hyperlink(run.ElementStart,run.ElementEnd) { ToolTip="Go to transcript · "+time };
            link.SetResourceReference(TextElement.ForegroundProperty,"AccentTextFillColorPrimaryBrush");
            link.Click+=(_,e)=>{
                e.Handled=true;
                target.BringIntoView();
                if(target.Parent is FlowDocument {Parent:System.Windows.Controls.RichTextBox editor} &&
                    target.Inlines.LastInline is Run speech)
                {
                    editor.Focus();
                    editor.Selection.Select(speech.ContentStart,speech.ContentEnd);
                }
            };
        }
    }
}
