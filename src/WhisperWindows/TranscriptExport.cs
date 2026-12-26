using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;

namespace WhisperWindows;

internal static class TranscriptExport
{
    internal sealed record Result(string Text,int Omitted);
    private sealed record Row(int Start,string Source,string Speech);

    // Export the displayed transcript only. Never run summary heuristics here:
    // speakers, repetitions, corrections and overlapping turns belong in the file.
    internal static Result Format(string snapshot,string extension)
    {
        extension=extension.ToLowerInvariant();
        if(extension is not (".txt" or ".srt" or ".vtt"))
            throw new InvalidDataException("Use a .txt, .srt or .vtt file name.");
        var rows=new List<Row>();
        int omitted=0;
        bool transcript=false;
        using var reader=new StringReader(snapshot);
        while(reader.ReadLine() is string raw)
        {
            string line=raw.Trim();
            if(!transcript) { transcript=line=="## Transcript"; continue; }
            if(line.Length==0) continue;
            if(line.StartsWith('#')) break;
            var match=Notes.MatchTrackLine(line);
            string stamp=match.Groups["time"].Value;
            var speech=Regex.Replace(match.Groups["speech"].Value,@"[\p{Cc}\p{Zl}\p{Zp}]+"," ").Trim();
            if(!match.Success || speech.Length==0 ||
               !int.TryParse(stamp.AsSpan(0,2),NumberStyles.None,CultureInfo.InvariantCulture,out int h) ||
               !int.TryParse(stamp.AsSpan(3,2),NumberStyles.None,CultureInfo.InvariantCulture,out int m) || m>59 ||
               !int.TryParse(stamp.AsSpan(6,2),NumberStyles.None,CultureInfo.InvariantCulture,out int s) || s>59)
            {
                omitted++;
                continue;
            }
            string speaker=match.Groups["speaker"].Value;
            string source=match.Groups["source"].Value+(speaker.Length==0 ? "" : " · "+speaker);
            rows.Add(new(((h*60+m)*60+s)*1000,source,speech));
        }
        if(rows.Count==0) throw new InvalidDataException("This note has no timed transcript to export.");

        var output=new StringBuilder();
        if(extension==".txt")
        {
            foreach(var row in rows)
                output.AppendLine($"[{Clock(row.Start)}] {row.Source}: {row.Speech}");
            return new(output.ToString(),omitted);
        }

        bool web=extension==".vtt";
        if(web) output.AppendLine("WEBVTT").AppendLine();
        string Timestamp(int ms)=>Clock(ms)+(web?".":",")+(ms%1000).ToString("000",CultureInfo.InvariantCulture);
        var groups=rows.GroupBy(r=>r.Start).OrderBy(g=>g.Key).ToArray();
        int cue=0;
        for(int i=0;i<groups.Length;i++)
        {
            // Markdown stores whole-second starts, not ends or word alignments.
            // Bound estimated display time by the next distinct timestamp.
            var group=groups[i];
            int start=group.Key;
            int duration=Math.Clamp(group.Max(r=>r.Speech.Length),30,375)*80;
            if(i+1<groups.Length) duration=Math.Min(duration,groups[i+1].Key-start);
            string[] pieces;
            if(group.Count()==1)
            {
                var row=group.First();
                pieces=Split(row.Speech,duration).Select(part=>row.Source+": "+part).ToArray();
            }
            else
            {
                // Keep simultaneous speakers on separate lines of one cue.
                pieces=[string.Join(Environment.NewLine,group.Select(row=>row.Source+": "+row.Speech))];
            }
            for(int j=0;j<pieces.Length;j++)
            {
                int from=start+duration*j/pieces.Length, to=start+duration*(j+1)/pieces.Length;
                output.AppendLine((++cue).ToString(CultureInfo.InvariantCulture))
                      .Append(Timestamp(from)).Append(" --> ").AppendLine(Timestamp(to))
                      .AppendLine(Escape(pieces[j])).AppendLine();
            }
        }
        return new(output.ToString(),omitted);
    }

    private static string Clock(int ms)=>FormattableString.Invariant($"{ms/3600000:00}:{ms/60000%60:00}:{ms/1000%60:00}");

    private static string Escape(string text)=>text.Replace("&","&amp;").Replace("<","&lt;")
        .Replace(">","&gt;").Replace(@"{\",@"&#123;\");

    private static IEnumerable<string> Split(string text,int duration)
    {
        if(text.Length<=76 || duration<3000) { yield return text; yield break; }
        var starts=StringInfo.ParseCombiningCharacters(text);
        int count=Math.Min((starts.Length+75)/76,duration/1500);
        int first=0;
        for(int left=count;left>1;left--)
        {
            int target=first+(starts.Length-first)/left;
            int end=target;
            while(end>target-14 && end>first && !char.IsWhiteSpace(text[starts[end]])) end--;
            if(end<=first || !char.IsWhiteSpace(text[starts[end]])) end=target;
            string part=text[starts[first]..starts[end]].Trim();
            if(part.Length>0) yield return part;
            first=end;
        }
        string last=text[starts[first]..].Trim();
        if(last.Length>0) yield return last;
    }

    internal static int Save(string snapshot,string path)
    {
        if(path.Length<3 || path.AsSpan(2).Contains(':')) throw new IOException("Choose a local file name.");
        LocalSummary.CheckPath(path);
        var result=Format(snapshot,Path.GetExtension(path));
        string temp=Path.Combine(Path.GetDirectoryName(path)!,$".{Guid.NewGuid():N}.tmp");
        bool created=false;
        try
        {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;
                using var writer=new StreamWriter(file,new UTF8Encoding(false,true));
                writer.Write(result.Text);
            }
            File.Move(temp,path,overwrite:false);
            created=false;
            return result.Omitted;
        }
        catch(IOException) when(File.Exists(path))
        { throw new IOException("That file already exists. Choose a new name to keep both copies."); }
        finally
        {
            if(created)
                try { File.Delete(temp); }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

public partial class MainWindow
{
    private async void ExportTranscript_Click(object sender,RoutedEventArgs e)
    {
        if(_closing || Files.SelectedItems.Count!=1 || Files.SelectedItem is not Entry {Meeting:true} entry ||
           Preview.Document.Tag is not string snapshot) return;
        var picker=new Microsoft.Win32.SaveFileDialog
        {
            Title="Export transcript · Subtitle timing is approximate",
            FileName=entry.Title+" transcript",
            Filter="Timed transcript (*.txt)|*.txt|SubRip subtitles (*.srt)|*.srt|WebVTT subtitles (*.vtt)|*.vtt",
            AddExtension=true, AddToRecent=false, OverwritePrompt=false, DereferenceLinks=false
        };
        if(picker.ShowDialog(this)!=true || _closing) return;
        string path=picker.FileName;
        if(!Path.HasExtension(path)) path+=picker.FilterIndex switch {2=>".srt",3=>".vtt",_=>".txt"};
        ExportTranscript.IsEnabled=false;
        LibraryStatus.Text="Exporting transcript…";
        string message;
        try
        {
            int omitted=await Task.Run(()=>TranscriptExport.Save(snapshot,path));
            message=$"Exported {Path.GetFileName(path)}.";
            if(!path.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)) message+=" Subtitle timing is approximate.";
            if(omitted!=0) message+=$" Skipped {omitted} lines without usable transcript timing.";
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        { message="Export failed. "+ex.Message; }
        finally { ExportTranscript.IsEnabled=true; }
        if(!_closing && ReferenceEquals(entry,Files.SelectedItem)) LibraryStatus.Text=message;
    }
}
