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

    public static string RemoveFillers(string input,string? language=null,int lean=0)
    {
        bool? filler=null;
        bool alone=input.Trim(' ','.',',','!','?','…').Equals("um",StringComparison.OrdinalIgnoreCase);
        var text = Regex.Replace(input,@"(?i)(?<!\w|\w-)(?<sound>u+h+m*|u+m+|e+r+m+|a+h+m+)(?!\w|-\w)(?<after>[, ]*)",m=>
        {
            // A plain "um" is also a word in German, Portuguese and others.
            if(!m.Groups["sound"].Value.Equals("um",StringComparison.OrdinalIgnoreCase)) return "";
            if(filler??=EnglishText.UmIsFiller(input,language,lean)) return "";
            bool unknown=language is null or "" or "auto";
            bool paused=alone || m.Groups["after"].Value.Contains(',');
            return unknown && paused && EnglishText.Score(input)==0 && lean>=0 ? "" : m.Value;
        });
        text = Regex.Replace(text,@",[ \t]*([.?!])","$1");
        return Regex.Replace(text,@"[ \t]+([.,?!])","$1").Trim(' ', ',');
    }

    public static string Clean(string input,string? language=null,int lean=0)
    {
        var text=RemoveFillers(input,language,lean);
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
        public double EstimatedGB => Size/1e9 * 1.3 + (Size>=5_000_000_000 ? 3.5 : 3);
        public bool Fits(double free) => EstimatedGB < free;
    }

    internal static Choice? Known(string? tag)=>LocalSummary.Downloads.FirstOrDefault(m=>m.Name==tag);

    internal static readonly AsyncLocal<bool> RetryOnCpu=new();
    internal sealed class BackendFailure(Exception cause) : Exception("GPU backend failed.",cause);

    private static async Task<JsonElement> Post(string endpoint,object request,CancellationToken token)
    {
        try
        {
            using var response = await Client.PostAsJsonAsync(endpoint,request,token);
            if(RetryOnCpu.Value && !response.IsSuccessStatusCode &&
                ((int)response.StatusCode>=500 || Regex.IsMatch(await response.Content.ReadAsStringAsync(token),
                    @"(?i)out of (device )?memory|out_of_device_memory|failed to allocate|\bOOM\b")))
                throw new BackendFailure(new HttpRequestException("Server could not allocate memory."));
            response.EnsureSuccessStatusCode();
            var result=await response.Content.ReadFromJsonAsync<JsonElement>(token);
            // Optional benchmark totals. Never store text, labels or audio.
            if(endpoint=="chat/completions" && Counters.Value is {} metrics)
            {
                metrics.Requests++;
                if(result.TryGetProperty("usage",out var usage) && usage.ValueKind==JsonValueKind.Object)
                {
                    if(usage.TryGetProperty("prompt_tokens",out var input) && input.TryGetInt32(out var n)) metrics.PromptTokens+=n;
                    if(usage.TryGetProperty("completion_tokens",out var output) && output.TryGetInt32(out var m)) metrics.CompletionTokens+=m;
                }
                if(result.TryGetProperty("choices",out var choices) && choices.GetArrayLength()>0 &&
                    choices[0].TryGetProperty("finish_reason",out var reason) && reason.GetString()=="length") metrics.Truncated++;
            }
            return result;
        }
        catch(Exception ex) when(RetryOnCpu.Value && !token.IsCancellationRequested &&
            ex is HttpRequestException {StatusCode:null} or HttpIOException)
        {
            throw new BackendFailure(ex);
        }
    }

    private static readonly Regex TrackLine = new(
        @"^\[(?<time>\d\d:\d\d:\d\d)\] (?<source>Mic|PC|File)(?: · (?<speaker>[\p{L}\p{M}\p{N} .’'\-]{1,48}))?:\s*(?<speech>.*)$");
    internal static Match MatchTrackLine(string line) => TrackLine.Match(line);

    internal sealed record ReviewLine(int Index,string Source,string Label,string Display);
    internal static List<ReviewLine> Review(string note)
    {
        var lines=note.Split('\n');
        int start=Array.FindIndex(lines,line=>line.Trim()=="## Transcript");
        List<ReviewLine> result=[];
        if (start<0) return result;
        for(int i=start+1;i<lines.Length;i++)
        {
            // Stop at the next Markdown section, just as transcript export does.
            if(lines[i].TrimStart().StartsWith('#')) break;
            var m=TrackLine.Match(lines[i]);
            if (m.Success) result.Add(new(i,m.Groups["source"].Value,m.Groups["speaker"].Value,lines[i].TrimEnd('\r')));
        }
        return result;
    }

    internal static string CorrectTurn(string note,ReviewLine row,int offset,string heard,string replacement) =>
        ApplyCorrection(note,row,offset,heard,replacement,false);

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
        var updated=string.Join("\n",lines);
        if(!all || selected.Label is "" or "unknown" or "overlap") return updated;
        // Update only generated label fields in an intact draft. Never rewrite
        // personal notes, edited summaries, transcript speech or another track.
        return RefreshLabels(updated,selected.Source+" · "+selected.Label,selected.Source+" · "+name);
    }

    private static string RefreshLabels(string note,string before,string after)
    {
        var divider=Regex.Match(note,@"(?m)^## Transcript\r?$");
        if(!divider.Success) return note;
        int left=note.LastIndexOf(DraftStart,divider.Index,StringComparison.Ordinal);
        if(left<0) return note;
        int hash=left+DraftStart.Length;
        int body=hash+64;
        if(body>=divider.Index || !note.AsSpan(body).StartsWith(" -->")) return note;
        string newline=note.AsSpan(body+4).StartsWith("\r\n") ? "\r\n" : "\n";
        body+=4+newline.Length;
        int right=note.IndexOf(newline+"<!-- /whisper-draft -->",body,StringComparison.Ordinal);
        if(right<body || right>=divider.Index) return note;
        var draft=note[body..right].Replace("\r\n","\n");
        if(Digest(draft)!=note.Substring(hash,64)) return note;
        var fields=draft.Split('\n');
        for(int i=0;i<fields.Length;i++)
        {
            if(i==2 && fields[0]=="## Attendees")
                fields[i]=string.Join(", ",fields[i].Split(", ").Select(x=>x==before?after:x).Distinct());
            else fields[i]=Regex.Replace(fields[i],@"(?<=Owner: |\d\d:\d\d:\d\d )"+Regex.Escape(before)+@"(?= · | \[|; |\]|$)",_=>after);
        }
        var revised=string.Join("\n",fields);
        return note[..hash]+Digest(revised)+" -->"+newline+revised.Replace("\n",newline)+note[right..];
    }

    internal sealed record Passage(string Time,string Source,string Speech,string Speaker="S_UNKNOWN",string Id="")
    {
        // Set only when Speech has a masked name. Never send this to a model.
        internal string? Original { get; init; }
    }
    internal static List<Passage> Passages(string transcript) => Passages(transcript,new Speakers());

    // Session-local only. Never serialize the display labels or the original rows.
    private sealed class Speakers
    {
        readonly Dictionary<(string Source,string Label),string> ids=new();
        readonly Dictionary<string,string> labels=new();
        Regex? names;

        public void Register(Turn[] rows)
        {
            var manual=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var row in rows)
            {
                if(row.Speaker is "" or "unknown" or "overlap") continue;
                if(ids.TryAdd((row.Source,row.Speaker),"S"+(ids.Count+1)))
                    labels[ids[(row.Source,row.Speaker)]]=row.Source+" · "+row.Speaker;
                if(!Regex.IsMatch(row.Speaker,@"^Speaker \d+$")) manual.Add(row.Speaker.Trim().Normalize());
            }
            if(manual.Count>0)
                names=new Regex(@"(?<![\p{L}\p{N}])(?:"+string.Join("|",manual.OrderByDescending(x=>x.Length).Select(Regex.Escape))+@")(?![\p{L}\p{N}])",
                    RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        public string Id(Turn row) => row.Speaker=="overlap" ? "S_OVERLAP" :
            ids.GetValueOrDefault((row.Source,row.Speaker),"S_UNKNOWN");
        public string Display(string id) => labels.GetValueOrDefault(id,id);
        public string Redact(string text) => names?.Replace(text.Normalize(),"…") ?? text;

        // Find an exact masked quote in its turn and return the words spoken.
        public string? Restore(string text,Passage turn)
        {
            if(turn.Original==null || names==null) return null;
            bool quoted=text.StartsWith('“') && text.EndsWith('”');
            var quote=quoted ? text[1..^1] : text;
            var hidden=names.Matches(turn.Original);
            int Position(int at)
            {
                int shift=0;
                foreach(Match name in hidden)
                {
                    if(name.Index-shift>=at) break;
                    shift+=name.Length-1;
                }
                return at+shift;
            }
            string? result=null;
            for(int at=turn.Speech.IndexOf(quote,StringComparison.OrdinalIgnoreCase);at>=0;
                at=turn.Speech.IndexOf(quote,at+1,StringComparison.OrdinalIgnoreCase))
            {
                var spoken=turn.Original[Position(at)..Position(at+quote.Length)];
                // The same words said to two people can't be told apart.
                if(result!=null && result!=spoken) return null;
                result=spoken;
            }
            return result==null ? null : quoted ? "“"+result+"”" : result;
        }

        // Match "Priya" to one labelled speaker. Keep the spoken name otherwise.
        public string Person(string name)
        {
            var matches=labels.Values.Where(label=>
            {
                var full=label[(label.IndexOf(" · ",StringComparison.Ordinal)+3)..];
                return full.Equals(name,StringComparison.OrdinalIgnoreCase) ||
                    full.StartsWith(name+" ",StringComparison.OrdinalIgnoreCase);
            }).Take(2).ToArray();
            return matches.Length==1 ? matches[0] : name;
        }
    }

    private static List<Passage> Passages(string transcript,Speakers speakers)
    {
        var parsed=ParseTurns(transcript);
        speakers.Register(parsed); // Include names from suppressed echoes and sponsor reads.
        var rows=WithoutEcho(parsed).ToArray();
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
            result.Add(new Passage(row.Stamp,row.Source,speech,speakers.Id(row)));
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
    private const string ReviewMarker = "<!-- whisper-review-summary -->";
    internal static bool NeedsSummaryReview(string note) =>
        note.Contains("\n"+ReviewMarker+"\n## Transcript\n",StringComparison.Ordinal) ||
        note.Contains("\n"+ReviewMarker+"\r\n## Transcript\r\n",StringComparison.Ordinal);

    // Keep the flag outside the draft's integrity check and the user's transcript.
    // It survives reopening, and restoring an earlier snapshot restores the flag too.
    internal static string FlagSummary(string note)
    {
        int start=note.IndexOf("\n## Transcript",StringComparison.Ordinal);
        if(start<0 || NeedsSummaryReview(note)) return note;
        var header=note.AsSpan(0,start);
        if(!header.Contains(DraftStart,StringComparison.Ordinal) &&
           !header.Contains("\n## Summary",StringComparison.Ordinal) &&
           !header.Contains("\n## Source excerpts",StringComparison.Ordinal)) return note;
        var nl=note.AsSpan(start+1).StartsWith("## Transcript\r\n") ? "\r\n" : "\n";
        return note.Insert(start+1,ReviewMarker+nl);
    }
    internal static string ForDisplay(string text) => Regex.Replace(text,
        @"(?m)^<!-- (?:whisper-draft [A-F0-9]{64}|/whisper-draft|whisper-review-summary) -->\r?\n?", "");

    private static string Digest(string text) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    internal static string WithDraft(string original,string summary)
    {
        int start = original.IndexOf(Divider,StringComparison.Ordinal);
        if (start < 0) throw new InvalidDataException("This file has no meeting transcript.");
        var notes = original[..start];
        if(notes.EndsWith("\n"+ReviewMarker,StringComparison.Ordinal)) notes=notes[..^ReviewMarker.Length];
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

    internal static async Task<bool> Summarize(string path,string model,CancellationToken token,Template template=Template.Automatic,bool excerpts=false,IProgress<string>? progress=null,bool startupFailed=false,string? expected=null)
    {
        var snapshot = await File.ReadAllTextAsync(path,token);
        if(expected!=null && snapshot!=expected) throw new IOException("This note changed on disk. Reopen it before refreshing.");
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
            var speakers=new Speakers();
            var source=Passages(transcript,speakers);
            var kind=Resolve(template,string.Join(" ",source.Select(x=>x.Speech)));
            if(kind==Template.Podcast) source=FilterAds(source);
            return await Compose(source,kind,speakers,excerpts,token,progress);
        },token);
        // An explicit switch to excerpts may replace an intact draft. A failure
        // during retry must not silently downgrade a previous summary.
        if((startupFailed || !excerpts && !summary.Split('\n').Contains("## Summary")) &&
            original[..start].Contains(DraftStart,StringComparison.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            throw new IOException("Couldn't regenerate the summary. Previous notes kept.");
        }
        // On first generation only, cancellation can leave local excerpts.
        if(token.IsCancellationRequested && !excerpts && summary.Contains("\n## Source excerpts\n",StringComparison.Ordinal))
            token=CancellationToken.None;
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
