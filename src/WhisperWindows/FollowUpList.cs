using System.IO;
using System.Text.RegularExpressions;

namespace WhisperWindows;

// This is a user-owned Markdown section. Generated notes may suggest tasks,
// but regenerating a draft must never change the user's list or its status.
internal sealed class FollowUpList
{
    internal sealed record Item(string Text,bool Done=false);

    private const string Heading="## My tasks";
    internal const int MaxLength=500, Limit=250;
    private readonly string before,after,newline,original;
    internal IReadOnlyList<Item> Tasks { get; }
    private readonly string[] candidates;
    internal IReadOnlyList<string> Suggestions=>Available(Tasks.Select(x=>x.Text)).ToArray();

    internal IEnumerable<string> Available(IEnumerable<string> tasks)
    {
        var existing=tasks.Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return candidates.Where(x=>!existing.Contains(Key(x)));
    }

    internal FollowUpList(string note)
    {
        var divider=Regex.Match(note,@"(?m)^## Transcript\r?\n");
        if(!divider.Success || NoteHeading.Parse(note)==null)
            throw new InvalidDataException("Tasks need a saved note with its original heading and transcript.");

        var header=note[..divider.Index];
        int draft=header.IndexOf("<!-- whisper-draft ",StringComparison.Ordinal);
        int insert=draft==-1?header.Length:draft;
        if(insert==0 || header[insert-1]!='\n')
            throw new InvalidDataException("Check the summary markers in this file before adding tasks.");
        newline=header.EndsWith("\r\n",StringComparison.Ordinal)?"\r\n":"\n";

        var found=Regex.Matches(header,@"(?m)^## My tasks[ \t]*\r?$");
        var items=new List<Item>();
        var existing=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int end=insert;
        if(found.Count!=0)
        {
            if(found.Count!=1 || found[0].Index>=insert) throw CustomSection();
            // Only accept a complete block of checkboxes before the first
            // managed draft. Leave unrelated hand-written content alone.
            int boundary=insert;
            insert=found[0].Index;
            end=insert+found[0].Length+1;
            while(end<boundary)
            {
                int lf=header.IndexOf('\n',end);
                string row=header[end..lf].TrimEnd('\r');
                if(row.StartsWith('#')) break;
                if(row.Length!=0)
                {
                    if(row.Length<=6 || !row.StartsWith("- [",StringComparison.Ordinal) ||
                        row[3] is not (' ' or 'x' or 'X') || row[4..6]!="] " || items.Count==Limit) throw CustomSection();
                    string text=row[6..];
                    if(!Valid(text) || !existing.Add(Key(text))) throw CustomSection();
                    items.Add(new(text,row[3]!=' '));
                }
                end=lf+1;
            }
            if(items.Count==0) throw CustomSection();
        }
        before=note[..insert];
        original=note[insert..end];
        after=note[end..];
        Tasks=items;
        candidates=FromRecap(Notes.Recap(note,taskSuggestions:true)).ToArray();
    }

    private static InvalidDataException CustomSection() =>
        new("The My tasks section has custom formatting. Review it in the notes folder before editing tasks here.");

    internal static bool Valid(string text) => text.Length is >0 and <=MaxLength &&
        text.Trim()==text && !text.Any(char.IsControl) && text.IndexOfAny(['\u2028','\u2029'])<0 &&
        !text.Contains("<!--",StringComparison.Ordinal);

    internal static string Key(string text) => Regex.Replace(text,@"\s+"," ").TrimEnd('.').TrimEnd();
    internal static bool Same(string left,string right) => Key(left).Equals(Key(right),StringComparison.OrdinalIgnoreCase);

    // Recap verifies the latest draft hash, strips citations and preserves
    // the owner and due date. Never scan personal notes or transcript lines.
    private static IEnumerable<string> FromRecap(string recap)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool actions=false;
        using var reader=new StringReader(recap);
        while(reader.ReadLine() is string line)
        {
            if(line is "Action items" or "Action items and reminders") { actions=true; continue; }
            if(!line.StartsWith("- ",StringComparison.Ordinal)) { actions=false; continue; }
            if(!actions) continue;
            // Choosing a suggestion confirms it, so don't keep the marker.
            var text=line[2..].Trim();
            if(text.StartsWith(Notes.ToConfirm,StringComparison.Ordinal)) text=text[Notes.ToConfirm.Length..];
            if(Valid(text) && seen.Add(Key(text))) yield return text;
        }
    }

    internal string Write(IReadOnlyList<Item> tasks)
    {
        if(tasks.Count>Limit) throw new InvalidDataException($"Keep at most {Limit} tasks per note.");
        if(tasks.SequenceEqual(Tasks)) return before+original+after;
        if(tasks.Count==0) return before+after;
        var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in tasks)
        {
            if(!Valid(item.Text)) throw new InvalidDataException($"Use one line of up to {MaxLength} characters.");
            if(!unique.Add(Key(item.Text))) throw new InvalidDataException("This task is already on your list.");
        }
        string gap=newline+newline;
        return before+Heading+gap+string.Join(newline,tasks.Select(x=>x.Done?"- [x] "+x.Text:"- [ ] "+x.Text))+gap+after;
    }
}
