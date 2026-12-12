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
    private static HttpClient Client => PrivateClient.Value ?? SharedClient;
    private static readonly HttpClient SharedClient = new(new HttpClientHandler { AllowAutoRedirect=false, UseProxy=false })
    {
        BaseAddress = new Uri("http://127.0.0.1:11434/api/"), Timeout = TimeSpan.FromMinutes(4)
    };

    public static string Clean(string input)
    {
        var text = Regex.Replace(input,@"(?i)\b(?:u+h+m*|u+m+|e+r+m+|a+h+m+)\b[, ]*", "");
        // Limit replacements to explicit, short corrections with a clear boundary.
        text = Regex.Replace(text,@"(?i)\b[\w'-]+,\s*(?:no,?\s+I mean|I mean|sorry,?\s+make that|no,?\s+make that),?\s+(?=\w)", "");
        text = Regex.Replace(text,@"\s+([.,?!])","$1");
        return Regex.Replace(text,@"[ \t]+"," ").Trim(' ', ',');
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Memory
    {
        public uint Length, Load;
        public ulong Total, Free, Page, FreePage, Virtual, FreeVirtual, Extended;
    }
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref Memory memory);
    public static double FreeGB()
    {
        var info = new Memory { Length = (uint)Marshal.SizeOf<Memory>() };
        return GlobalMemoryStatusEx(ref info) ? info.Free / 1e9 : 0;
    }

    internal record Choice(string Name,long Size,string Description="",long MinimumSize=0,string Tier="")
    {
        public string CatalogLabel => Tier.Length==0 ? ToString() : $"{Tier} · {this}";
        public bool Matches(string tag) => Name==tag || (!tag.Contains(':') && Name==tag+":latest");
        public string Download => MinimumSize > 0 ? $"{MinimumSize/1e9:0.0}–{Size/1e9:0.0} GB"
            : Size < 1000000000 ? $"{Size/1e6:0} MB" : $"{Size/1e9:0.0} GB";
        public override string ToString() => $"{Name} · {Download}";
        public double EstimatedGB => Size/1e9 * 1.3 + 3;
        public bool Fits(double free) => EstimatedGB < free;
    }

    // The picker is ordered by hardware tier. Keep download size separate
    // from the conservative memory estimate and never pull during discovery.
    internal static readonly Choice[] Catalog = [
        new("gemma3:1b",806_000_000,"Smallest download. Use for brief notes and check details.",Tier:"Entry-level"),
        new("granite3.3:2b",1_500_000_000,"Compact model for meeting summaries on CPU.",Tier:"Entry-level"),
        new("lfm3:1.7b",1_700_000_000,"For quick recaps on limited hardware. May fall back to excerpts.",1_100_000_000,"Entry-level"),
        new("granite4.1:3b",2_100_000_000,"For extracting decisions and tasks from meeting transcripts.",Tier:"Mid-range"),
        new("qwen3.5:4b",4_000_000_000,"For discussions with several topics. Allow extra time on CPU.",3_300_000_000,"Mid-range"),
        new("granite4.1:8b",5_300_000_000,"For detailed summaries and action items on PCs with ample memory.",Tier:"High-end"),
        new("qwen3.5:9b",7_600_000_000,"Optional for complex discussions. Expect a larger download and longer processing.",6_600_000_000,"High-end")
    ];

    // Preserve existing private selections and their cleanup receipts even
    // after retiring a tag from new downloads.
    private static readonly Choice[] EarlierModels = [
        new("qwen3.5:2b",3_100_000_000),new("granite4:3b",2_100_000_000),
        new("phi4-mini:3.8b",2_500_000_000),new("gemma4:e2b",7_500_000_000),
        new("gemma",5_000_000_000),new("qwen2.5:3b",1_900_000_000)
    ];
    internal static Choice? Known(string? tag)=>Catalog.Concat(EarlierModels).FirstOrDefault(m=>m.Name==tag);

    internal static Choice Suggest(double free,ulong dedicatedBytes=0)
    {
        if(free>=12 && dedicatedBytes>=8_000_000_000) return Known("granite4.1:8b")!;
        if(free>=9 && (dedicatedBytes==0 || dedicatedBytes>=4_000_000_000)) return Known("qwen3.5:4b")!;
        if(free>=6.5) return Known("granite4.1:3b")!;
        return Known("granite3.3:2b")!.Fits(free) ? Known("granite3.3:2b")! : Known("gemma3:1b")!;
    }

    internal static async Task<List<Choice>> Installed(CancellationToken token)
    {
        var data = await Client.GetFromJsonAsync<JsonElement>("tags",token);
        return data.GetProperty("models").EnumerateArray()
            .Select(m => new Choice(m.GetProperty("name").GetString()!,m.GetProperty("size").GetInt64()))
            .Where(m => m.Size > 0 && !m.Name.Contains("cloud",StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.Size).ToList();
    }

    private static async Task<JsonElement> Post(string endpoint,object request,CancellationToken token)
    {
        using var response = await Client.PostAsJsonAsync(endpoint,request,token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(token);
    }

    internal static async Task<bool> IsLocalChat(string model,CancellationToken token)
    {
        var details = await Post("show",new {model},token);
        return !details.TryGetProperty("remote_host",out _) && !details.TryGetProperty("remote_model",out _) &&
            details.TryGetProperty("model_info",out var info) && info.TryGetProperty("general.architecture",out _) &&
            details.TryGetProperty("capabilities",out var skills) && skills.EnumerateArray().Any(v=>v.GetString()=="completion");
    }

    private static readonly Regex TrackLine = new(
        @"^\[(?<time>\d\d:\d\d:\d\d)\] (?<source>Mic|PC|File)(?: · (?<speaker>[\p{L}\p{M}\p{N} .’'\-]{1,48}))?:\s*(?<speech>.*)$");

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

    internal static async Task Summarize(string path,string model,CancellationToken token,Template template=Template.Automatic,bool excerpts=false,IProgress<string>? progress=null)
    {
        var snapshot = await File.ReadAllTextAsync(path,token);
        var original = snapshot.Replace("\r\n","\n");
        var start = original.IndexOf(Divider,StringComparison.Ordinal);
        if (start < 0) throw new InvalidDataException("This file has no meeting transcript.");
        var transcript = original[(start+Divider.Length)..].Trim();
        if (transcript.Length == 0) throw new InvalidDataException("No speech detected.");
        if (!excerpts)
        {
            var local = (await Installed(token)).FirstOrDefault(m => m.Matches(model))
                ?? throw new InvalidOperationException("Select an installed local Ollama model in Settings.");
            if (!await IsLocalChat(model,token))
                throw new InvalidOperationException("Choose a verified local model.");
            if (!local.Fits(FreeGB())) throw new InvalidOperationException("Low available RAM. Free memory or choose a smaller model.");
        }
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
            var originalDivider = snapshot.Contains("\r\n## Transcript\r\n") ? "\r\n## Transcript\r\n" : Divider;
            var header = updated[..updated.IndexOf(Divider,StringComparison.Ordinal)];
            if (originalDivider != Divider) header = header.Replace("\n","\r\n");
            updated = header + snapshot[snapshot.IndexOf(originalDivider,StringComparison.Ordinal)..];
            await File.WriteAllTextAsync(temp,updated,token);
            if (snapshot != await File.ReadAllTextAsync(path,token)) throw new IOException("Meeting edited during summary. Retry.");
            token.ThrowIfCancellationRequested();
            File.Move(temp,path,true);
        }
        finally { File.Delete(temp); }
    }
}
