using System.Text;
using System.Text.RegularExpressions;

namespace WhisperWindows;

// Session-local annotations. Keep them above the transcript boundary so
// neither recognition nor subsequent summary generation sees the text.
internal sealed class MeetingAnnotations
{
    internal sealed record Item(TimeSpan At,string Text);
    readonly List<Item> items=[];
    internal Item[] Snapshot()=>items.ToArray();
    internal static string Recover(Item[]? saved)
    {
        if(saved is not { Length:>0 }) return "";
        var copy=new MeetingAnnotations();
        // Treat recovery metadata like pasted input. Keep it above the
        // transcript boundary even if another program has edited the JSON.
        foreach(var item in saved)
            if(item?.Text is {Length:>0 and <=500} && item.At>=TimeSpan.Zero && item.At.TotalHours<100)
                copy.Add(item.At,item.Text);
        return copy.Markdown();
    }
    internal int Count=>items.Count;
    internal string Last=>items.Count==0 ? "" : Line(items[^1]);
    internal void Mark(TimeSpan at)=>items.Add(new(at,"Bookmark"));
    internal void Undo() { if(items.Count>0) items.RemoveAt(items.Count-1); }

    internal void Add(TimeSpan at,string text)
    {
        // Pasted multiline text must never start a heading, transcript
        // row or managed draft marker in the Markdown file.
        string line=Regex.Replace(text,@"[\p{Cc}\p{Zl}\p{Zp}]+"," ").Trim()
            .Replace("<!--","‹!--",StringComparison.Ordinal);
        if(line.Length!=0) items.Add(new(at,line));
    }

    static string Line(Item item)=>
        $"[{(int)item.At.TotalHours:00}:{item.At.Minutes:00}:{item.At.Seconds:00}] {item.Text}";

    internal string Markdown()
    {
        if(items.Count==0) return "";
        var result=new StringBuilder("\n## My notes\n\n");
        foreach(var item in items.OrderBy(x=>x.At))
            result.Append("- ").Append(Line(item)).Append('\n');
        return result.ToString();
    }
}
