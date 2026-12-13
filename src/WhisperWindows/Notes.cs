using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;

namespace WhisperWindows;

internal static partial class Notes
{
    public const string Divider = "\n## Transcript\n";
    internal static readonly AsyncLocal<HttpClient?> PrivateClient = new();
    private static HttpClient Client => PrivateClient.Value ?? throw new InvalidOperationException("No local summary session.");

    public static string RemoveFillers(string input)
    {
        var text = Regex.Replace(input,@"(?i)\b(?:u+h+m*|u+m+|e+r+m+|a+h+m+)\b[, ]*", "");
        text = Regex.Replace(text,@",[ \t]*([.?!])","$1");
        return Regex.Replace(text,@"[ \t]+([.,?!])","$1").Trim(' ', ',');
    }

    public static string Clean(string input)
    {
        var text=RemoveFillers(input);
        // A bare apology or "no" may be a separate thought. Only infer a
        // calendar correction when both sides are the same kind of date.
        const string weekday=@"(?:Mon|Tues|Wednes|Thurs|Fri|Satur|Sun)day";
        const string month=@"(?:January|February|March|April|May|June|July|August|September|October|November|December)";
        const string pause=@"(?:[ \t]*[,—–-][ \t]*|[ \t]+)";
        const string cue=@"(?:sorry(?:"+pause+@"(?:no|I mean|make that))?|no(?:"+pause+@"(?:sorry|I mean|make that))?|I mean|make that)";
        foreach(var date in new[]{weekday,month})
        {
            // Collapse only a repeated replacement, never ordinary emphasis.
            text=Regex.Replace(text,@"\b"+date+pause+cue+pause+@"(?<replacement>"+date+@")\b(?:"+pause+@"\k<replacement>\b)*",
                "${replacement}",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        // Limit replacements to explicit, short corrections with a clear boundary.
        text = Regex.Replace(text,@"(?i)\b[\w'-]+,\s*(?:no,?\s+I mean|I mean|sorry,?\s+make that|no,?\s+make that),?\s+(?=\w)", "");
        text = Regex.Replace(text,@"[ \t]+([.,?!])","$1");
        return Regex.Replace(text,@"[ \t]+"," ").Trim(' ', ',');
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Memory
    {
        public uint Length, Load;
        public ulong Total, Free, Page, FreePage, Virtual, FreeVirtual, Extended;
    }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool GlobalMemoryStatusEx(ref Memory memory);
    public static double FreeGB()
    {
        var info = new Memory { Length = (uint)Marshal.SizeOf<Memory>() };
        return GlobalMemoryStatusEx(ref info) ? info.Free / 1e9 : 0;
    }

    internal record Choice(string Name,long Size,string Description="",string Tier="")
    {
        public string CatalogLabel => Tier.Length==0 ? ToString() : $"{Tier} · {this}";
        public string Download => $"{Size/1e9:0.00} GB";
        public override string ToString() => $"{Name} · {Download}";
        public double EstimatedGB => Size/1e9 * 1.3 + 3;
        public bool Fits(double free) => EstimatedGB < free;
    }

    internal static Choice? Known(string? tag)=>LocalSummary.Downloads.FirstOrDefault(m=>m.Name==tag);

    private static async Task<JsonElement> Post(string endpoint,object request,CancellationToken token)
    {
        using var response = await Client.PostAsJsonAsync(endpoint,request,token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(token);
    }

    private static readonly Regex TrackLine = new(
        @"^\[(?<time>\d\d:\d\d:\d\d)\] (?<source>Mic|PC|File)(?: · (?<speaker>[\p{L}\p{M}\p{N} .’'\-]{1,48}))?:\s*(?<speech>.*)$");
    internal static Match MatchTrackLine(string line) => TrackLine.Match(line);

    internal sealed record ReviewLine(int Index,string Source,string Label,string Display);
    internal static List<ReviewLine> Review(string note)
    {
        var lines=note.Split('\n');
        int start=Array.FindIndex(lines,line=>line.TrimEnd('\r')=="## Transcript");
        List<ReviewLine> result=[];
        if (start<0) return result;
        for(int i=start+1;i<lines.Length;i++)
        {
            var m=TrackLine.Match(lines[i]);
            if (m.Success) result.Add(new(i,m.Groups["source"].Value,m.Groups["speaker"].Value,lines[i].TrimEnd('\r')));
        }
        return result;
    }

    internal static string CorrectTurn(string note,ReviewLine row,int offset,string heard,string replacement)
    {
        if(!TextRules.Phrase(heard) || !TextRules.Phrase(replacement) || heard==replacement)
            throw new ArgumentException("Use two different words or short phrases of up to 64 characters.");
        if(!Review(note).Contains(row)) throw new IOException("Transcript changed. Reopen this note.");
        var speech=TrackLine.Match(row.Display).Groups["speech"];
        if(offset<0 || offset>speech.Length-heard.Length || speech.Value.Substring(offset,heard.Length)!=heard)
            throw new ArgumentException("Select a word or phrase within one spoken line.");
        if(offset>0 && char.IsLetterOrDigit(speech.Value[offset-1]) ||
           offset+heard.Length<speech.Length && char.IsLetterOrDigit(speech.Value[offset+heard.Length]))
            throw new ArgumentException("Select complete words.");
        var lines=note.Split('\n');
        int start=speech.Index+offset;
        lines[row.Index]=lines[row.Index].Remove(start,heard.Length).Insert(start,replacement);
        return string.Join("\n",lines);
    }

    internal static string Relabel(string note,ReviewLine selected,string name,bool all)
    {
        if (!Regex.IsMatch(name,@"\A[\p{L}\p{M}\p{N} .’'\-]{1,48}\z") || !name.Any(char.IsLetterOrDigit))
            throw new ArgumentException("Use letters, numbers, spaces, periods, apostrophes or hyphens.");
        var lines=note.Split('\n');
        var rows=Review(note);
        if (!rows.Contains(selected)) throw new IOException("This turn has changed. Reopen the note.");
        foreach(var row in rows)
        {
            if (row.Index!=selected.Index && !(all && selected.Label is not ("" or "unknown" or "overlap")
                && row.Source==selected.Source && row.Label==selected.Label)) continue;
            var line=lines[row.Index];
            var source=TrackLine.Match(line).Groups["source"];
            lines[row.Index]=line[..(source.Index+source.Length)]+" · "+name+line[line.IndexOf(':',source.Index)..];
        }
        return string.Join("\n",lines);
    }

    internal sealed record Passage(string Time,string Source,string Speech);
    internal static List<Passage> Passages(string transcript)
    {
        var rows=WithoutEcho(transcript).ToArray();
        var result = new List<Passage>();
        for (int index=0; index<rows.Length; index++)
        {
            var row=rows[index];
            if (row.Key.Length==0 || row.Key is "uh" or "um" or "mm" or "mhm") continue;
            // Rejoin adjacent fragments from the same track and speaker, never
            // crossing another turn or a long pause. Keep the first timestamp.
            var speech = row.Speech;
            while (row.Speaker is not ("overlap" or "unknown") && row.Source.Length>0 && index+1<rows.Length && !Regex.IsMatch(speech,@"[.!?]$"))
            {
                var next=rows[index+1];
                if (next.Source!=row.Source || next.Speaker!=row.Speaker ||
                    next.Time-rows[index].Time>12 || speech.Length+next.Speech.Length>450) break;
                speech += " " + next.Speech;
                index++;
            }
            result.Add(new Passage(row.Stamp,row.Source,speech));
        }
        return result;
    }

    private static HashSet<string> Terms(string text) =>
        Regex.Matches(text.ToLowerInvariant(),@"\b[\p{L}\d]{4,}\b")
            .Select(m=>m.Value).Where(word=>word is not ("this" or "that" or "they" or "with" or "have"
                or "your" or "from" or "their" or "about" or "there" or "would" or "what" or "yeah"
                or "just" or "like" or "really" or "some" or "will" or "going" or "before" or "seen"))
            .ToHashSet();

    // Only replace a draft we wrote and whose contents have not been edited.
    // User notes and unmarked legacy drafts are preserved on regeneration.
    private const string DraftStart = "<!-- whisper-draft ";
    private const string DraftEnd = "\n<!-- /whisper-draft -->";
    internal static string ForDisplay(string text) => Regex.Replace(text,
        @"(?m)^<!-- (?:whisper-draft [A-F0-9]{64}|/whisper-draft) -->\r?\n?", "");

    private static string Digest(string text) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    internal static string WithDraft(string original,string summary)
    {
        int start = original.IndexOf(Divider,StringComparison.Ordinal);
        if (start < 0) throw new InvalidDataException("This file has no meeting transcript.");
        var notes = original[..start];
        var left = notes.LastIndexOf(DraftStart,StringComparison.Ordinal);
        if (left >= 0)
        {
            int body = notes.IndexOf(" -->\n",left,StringComparison.Ordinal);
            int right = notes.IndexOf(DraftEnd,left,StringComparison.Ordinal);
            if (body == left + DraftStart.Length + 64 && right >= body+5 &&
                Digest(notes[(body+5)..right]) == notes[(left+DraftStart.Length)..body])
                notes = notes.Remove(left,right+DraftEnd.Length-left);
        }
        var draft = summary+"\n\n_Draft · Verify names and commitments against the transcript._";
        return notes.TrimEnd('\n')+"\n\n"+DraftStart+Digest(draft)+" -->\n"+draft+DraftEnd+"\n"+original[start..];
    }

    internal static async Task<bool> Summarize(string path,string model,CancellationToken token,Template template=Template.Automatic,bool excerpts=false,IProgress<string>? progress=null)
    {
        var snapshot = await File.ReadAllTextAsync(path,token);
        var divMatch = Regex.Match(snapshot, @"\r?\n## Transcript\r?\n");
        if (!divMatch.Success) throw new InvalidDataException("This file has no meeting transcript.");
        var original = snapshot.Replace("\r\n","\n");
        var start = original.IndexOf(Divider,StringComparison.Ordinal);
        if (start < 0) throw new InvalidDataException("This file has no meeting transcript.");
        var transcript = original[(start+Divider.Length)..].Trim();
        if (transcript.Length == 0) throw new InvalidDataException("No speech detected.");
        if(!excerpts && (!LocalSummary.IsLlama(model) || PrivateClient.Value==null))
            throw new InvalidOperationException("Select a downloaded model in Settings.");
        var summary=await Task.Run(async ()=>
        {
            var source=Passages(transcript);
            var kind=Resolve(template,string.Join(" ",source.Select(x=>x.Speech)));
            if(kind==Template.Podcast) source=FilterAds(source);
            return await Compose(source,kind,model,excerpts,token,progress);
        },token);
        var temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            var updated = WithDraft(original,summary);
            // Preserve even mixed line endings in the original transcript.
            var header = updated[..updated.IndexOf(Divider,StringComparison.Ordinal)];
            if (divMatch.Value.Contains("\r\n")) header = header.Replace("\n","\r\n");
            updated = header + snapshot[divMatch.Index..];
            await File.WriteAllTextAsync(temp,updated,token);
            if (snapshot != await File.ReadAllTextAsync(path,token)) throw new IOException("Meeting edited during summary. Retry.");
            token.ThrowIfCancellationRequested();
            File.Move(temp,path,true);
            return summary.Split('\n').Contains("## Summary");
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
