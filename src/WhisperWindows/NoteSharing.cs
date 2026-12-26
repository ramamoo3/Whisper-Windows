using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;

namespace WhisperWindows;

// A custom title lives on the first Markdown line. Keep the date prefix and
// existing file path so older releases, saved links and recovery keep working.
internal sealed record NoteHeading(bool Memo,string Prefix,string Name)
{
    internal static NoteHeading? Parse(string source)
    {
        int end=source.IndexOf('\n');
        var line=(end<0?source:source[..end]).TrimEnd('\r');
        bool memo=line.StartsWith("# Memo · ",StringComparison.Ordinal);
        if(!memo && !line.StartsWith("# Meeting · ",StringComparison.Ordinal)) return null;
        int split=line.IndexOf(" · ",memo?9:12,StringComparison.Ordinal);
        string prefix=split<0?line:line[..split],name=split<0?"":line[(split+3)..];
        if(prefix.Length>128 || name.Length>72 || line.Any(char.IsControl)) return null;
        return new(memo,prefix,name);
    }

    internal static NoteHeading? Read(string path)=>Read(path,false,default,out _);

    internal static NoteHeading? Read(string path,bool countTasks,CancellationToken token,out int open)
    {
        open=0;
        // Listing a folder shouldn't hydrate cloud files or load transcripts.
        try
        {
            if((File.GetAttributes(path)&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0) return null;
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var input=new StreamReader(stream);
            if(countTasks)
            {
                var heading=Parse(input.ReadLine()??"");
                if(heading!=null) open=OpenTasks(input,token);
                return heading;
            }
            Span<char> buffer=stackalloc char[220];
            int count=input.ReadBlock(buffer);
            return Parse(buffer[..count].ToString());
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { return null; }
    }

    // Scan just the personal section. A quoted checkbox, a generated action
    // or a speaker saying "my tasks" must never create work for the user.
    internal static int OpenTasks(TextReader input,CancellationToken token)
    {
        int open=0;
        bool tasks=false;
        while(input.ReadLine() is string line)
        {
            token.ThrowIfCancellationRequested();
            if(line.StartsWith("<!-- whisper-draft ",StringComparison.Ordinal) ||
                line.TrimEnd()=="## Transcript") break;
            if(line.StartsWith('#'))
            {
                if(tasks) break;
                tasks=line.TrimEnd()=="## My tasks";
            }
            else if(tasks && line.StartsWith("- [ ] ",StringComparison.Ordinal) && line.Length>6 &&
                FollowUpList.Valid(line[6..])) open++;
        }
        return open;
    }

    internal static string Rename(string text,string name)
    {
        name=name.Trim();
        var header=Parse(text);
        if(header==null || !text.Contains("\n## Transcript",StringComparison.Ordinal))
            throw new InvalidDataException("Only notes with a recognized title and transcript can be renamed.");
        if(name.Length>72 || name.Any(char.IsControl) || name.IndexOfAny(['\u2028','\u2029','<','>'])>=0)
            throw new InvalidDataException("Use one line up to 72 characters without angle brackets.");
        int end=text.IndexOf('\n');
        if(end>0 && text[end-1]=='\r') end--;
        return header.Prefix+(name==""?"":" · "+name)+text[end..];
    }
}

internal static partial class Notes
{
    // Speaker numbers are local to an audio source. Keep those qualifiers
    // through copying, speech and checklist deduplication. A human name may
    // stand alone only if the draft doesn't use it on another source.
    internal sealed class OwnerLabels
    {
        private const string Label=@"(?<source>Mic|PC|File) · (?<name>[\p{L}\p{M}\p{N} .’'\-]{1,48})";
        private static readonly Regex Mention=new(@"\b"+Label+@"(?= · | \[|; |\]|, |\r?$)",RegexOptions.Multiline);
        private static readonly Regex Owner=new(@"\bOwner: "+Label+@"(?= · |$)");
        private static readonly Regex Numbered=new(@"^Speaker \d+$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private static readonly Regex QuoteSource=new(@"” \[E\d+ \d\d:\d\d:\d\d "+Label+@"\]$");
        private readonly Dictionary<string,string> sources=new(StringComparer.OrdinalIgnoreCase);

        internal OwnerLabels(string draft)
        {
            if(!draft.Contains("Owner: ",StringComparison.Ordinal)) return;
            foreach(Match match in Mention.Matches(draft))
            {
                string name=match.Groups["name"].Value, source=match.Groups["source"].Value;
                if(!sources.TryAdd(name,source) && sources[name]!=source) sources[name]="";
            }
        }

        internal static OwnerLabels ForPlayback(string note)
        {
            int end=note.IndexOf("\n## Transcript",StringComparison.Ordinal);
            var header=end<0 ? note : note[..end];
            int start=header.LastIndexOf(DraftStart,StringComparison.Ordinal);
            return new(start<0 ? header : header[start..]);
        }

        internal string Format(string line)=>Owner.Replace(line,match=>
        {
            string name=match.Groups["name"].Value;
            return Numbered.IsMatch(name) || name.Equals("Unassigned",StringComparison.OrdinalIgnoreCase) ||
                   sources.GetValueOrDefault(name)!=match.Groups["source"].Value
                ? match.Value : "Owner: "+name;
        });

        // Excerpts are direct quotes. Retain their speaker in local task
        // suggestions without assigning ownership or adding names to copies.
        internal static string AttributeTaskQuote(string line)=>QuoteSource.Replace(line,match=>
            match.Groups["name"].Value is "unknown" or "overlap" ? match.Value :
            "” · "+match.Groups["source"].Value+" · "+match.Groups["name"].Value);
    }

    // Only the last complete, intact app-generated draft is eligible for
    // automatic copying. Do not gather lines by scanning the entire file.
    internal static string Recap(string markdown,bool taskSuggestions=false)
    {
        int end=markdown.IndexOf("\n## Transcript",StringComparison.Ordinal);
        if(end<0) return "";
        string header=markdown[..end].Replace("\r\n","\n");
        int start=header.LastIndexOf(DraftStart,StringComparison.Ordinal);
        if(start<0) return "";
        int hash=start+DraftStart.Length, body=hash+64;
        if(body>=header.Length || !header.AsSpan(body).StartsWith(" -->\n")) return "";
        body+=5;
        int finish=header.IndexOf(DraftEnd,body,StringComparison.Ordinal);
        if(finish<=body || Digest(header[body..finish])!=header.Substring(hash,64)) return "";
        string draft=header[body..finish];
        var owners=new OwnerLabels(draft);
        var lines=new List<string>();
        string? title=null;
        bool section=false,reminders=false;
        foreach(string original in draft.Split('\n'))
        {
            var line=original.Trim();
            if(line.StartsWith('#'))
            {
                title=line switch
                {
                    "## Summary" or "## Key discussion points" or "## Action items" or
                    "## Source excerpts" or "## Decisions to review" or "## Questions to review" or
                    "## Action items and reminders" => line[3..],
                    _=>null
                };
                section=title!=null;
                reminders=title=="Action items and reminders";
                continue;
            }
            if(!section || line.Length==0 || line.StartsWith("_Draft ·") ||
                line is "No additional verified points." or "No verified action items." or
                "Summary unavailable. Check the transcript for missing topics.") continue;
            if(MatchTrackLine(line).Success || line.Contains("<!--")) return "";
            if(taskSuggestions && reminders && line.StartsWith("- “",StringComparison.Ordinal))
                line=OwnerLabels.AttributeTaskQuote(line);
            line=Regex.Replace(line,@"\s*\[E\d+ \d\d:\d\d:\d\d [^\]]*\]$","",RegexOptions.NonBacktracking);
            line=owners.Format(line).Replace("**","");
            if(title!=null)
            {
                if(lines.Count>0) lines.Add("");
                lines.Add(title);
                title=null;
            }
            lines.Add(line);
        }
        return string.Join(Environment.NewLine,lines);
    }
}

public partial class MainWindow
{
    // WPF's default text selection copy bypasses the application's Windows
    // clipboard-history flags. Route both keyboard and context menu commands.
    private void ConfirmInput_Copying(object sender,System.Windows.DataObjectCopyingEventArgs e)
    {
        if(e.IsDragDrop) e.CancelCommand();
    }
    private async void ConfirmInput_Executing(object sender,ExecutedRoutedEventArgs e)
    {
        if(e.Command!=ApplicationCommands.Copy && e.Command!=ApplicationCommands.Cut) return;
        e.Handled=true;
        var owner=_answer;
        string selected=ConfirmInput.SelectedText;
        int at=ConfirmInput.SelectionStart;
        if(owner==null || selected.Length==0 || _closing) return;
        try
        {
            bool copied=await TryCopyAsync(selected,_shutdown.Token);
            if(owner!=_answer || _closing) return;
            if(!copied) ConfirmDetails.Text="Couldn't copy. Try the selection again.";
            else if(e.Command==ApplicationCommands.Cut && ConfirmInput.SelectionStart==at && ConfirmInput.SelectedText==selected)
                ConfirmInput.SelectedText="";
        }
        catch(Exception) { if(owner==_answer && !_closing) ConfirmDetails.Text="Couldn't copy the selection."; }
    }

    private async void CopyRecap_Click(object sender,RoutedEventArgs e)
    {
        if(_closing || Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry {Meeting:true} entry ||
            Preview.Document.Tag is not string snapshot) return;
        string recap=Notes.Recap(snapshot);
        if(recap.Length==0) return;
        string edited="";
        string warning=Notes.NeedsSummaryReview(snapshot) ?
            "The transcript changed since this draft. Check the recap before sharing. Edits here affect only the clipboard." :
            "Check quotes, names and sensitive details. Edits here affect only the clipboard.";
        if(!await ConfirmAsync("Review recap",warning,
            "Copy",recap,value=>edited=value,true) || _closing) return;
        if(edited.Length==0) { LibraryStatus.Text="Nothing copied."; return; }
        try
        {
            if(!ReferenceEquals(entry,Files.SelectedItem) || snapshot!=await File.ReadAllTextAsync(entry.Path,_shutdown.Token))
            { LibraryStatus.Text="This note changed. Refresh before copying."; return; }
            bool copied=await TryCopyAsync(edited,_shutdown.Token);
            if(!_closing) LibraryStatus.Text=copied?"Recap copied.":"Could not verify clipboard text. Try again.";
        }
        catch(Exception ex) { if(!_closing) LibraryStatus.Text=ex.Message; }
    }

    private async void NameNote_Click(object sender,RoutedEventArgs e)
    {
        if(_closing || Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry {Meeting:true} entry ||
            Preview.Document.Tag is not string snapshot) return;
        var heading=NoteHeading.Parse(snapshot);
        if(heading==null) { LibraryStatus.Text="This note has a custom heading. Edit it in your notes folder."; return; }
        string name="";
        if(!await ConfirmAsync("Edit title","Use up to 72 characters. Clear the title to use the default.",
            "Save",heading.Name,value=>name=value) || _closing || name==heading.Name || !ReferenceEquals(entry,Files.SelectedItem)) return;
        try
        {
            if(ReaderBusy(entry.Path)) return;
            var updated=NoteHeading.Rename(snapshot,name);
            await SaveNoteEdit(entry,snapshot,updated);
            if(_closing) return;
            if(_readerPath==entry.Path && _reader?.HasEditor!=true) _reader?.Close();
            if(ReferenceEquals(entry,Files.SelectedItem)) ShowNote(updated,true);
            if(LibraryPage.Visibility==Visibility.Visible) Search();
        }
        catch(Exception ex) { if(!_closing) LibraryStatus.Text=ex.Message; }
    }
}
