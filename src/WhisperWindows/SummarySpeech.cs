using System.IO;
using System.Text.RegularExpressions;

namespace WhisperWindows;

// Plain text only. The UI supplies the in-memory Markdown snapshot. No file,
// network, voice API or model access is needed to decide what can be read.
internal static class SummarySpeech
{
    internal sealed record Section(string Title,string Text)
    {
        // Keep individual SAPI calls small, including for pasted paragraphs.
        // Prefer paragraph and sentence boundaries. Never split surrogate pairs.
        internal const int MaxPart=1200;
        internal string[] Parts()
        {
            if(Text.Length<=MaxPart) return [Text];
            var parts=new List<string>();
            int start=0;
            while(Text.Length-start>MaxPart)
            {
                var window=Text.AsSpan(start,MaxPart);
                int length=window.LastIndexOf('\n')+1;
                if(length<MaxPart/3) length=window.LastIndexOfAny(".!?。！？…")+1;
                if(length<MaxPart/3) length=window.LastIndexOfAny(' ','\n')+1;
                if(length<MaxPart/3) length=char.IsHighSurrogate(window[^1])?MaxPart-1:MaxPart;
                parts.Add(Text.Substring(start,length));
                start+=length;
            }
            parts.Add(Text[start..]);
            return parts.ToArray();
        }
    }

    // The library parses these on the UI thread whenever the selection changes.
    // Keep the per-line patterns warm, independent of the shared regex cache.
    private static readonly Regex TranscriptRow=new(@"^\[\d\d:\d\d:\d\d\] (Mic|PC|File)(?: · [^:]+)?:");
    private static readonly Regex Bullet=new(@"^(?:[-*+] |\d+[.)] )(?:\[[ xX]\] )?");
    private static readonly Regex Timestamp=new(@"^\[\d\d:\d\d:\d\d\] (?:Mic|PC|File) · ");
    private static readonly Regex Citation=new(@"\[(?:E\d+\b|\d\d:\d\d:\d\d)[^\]]*\]",RegexOptions.NonBacktracking);
    private static readonly Regex Link=new(@"!?\[([^\]]+)\]\([^)]*\)",RegexOptions.NonBacktracking);
    private static readonly Regex Markup=new(@"<[A-Za-z/!][^>]*>|https?://\S+",RegexOptions.NonBacktracking);
    private static readonly Regex EvidenceId=new(@"\bE\d+\b");
    private static readonly Regex SpeakerId=new(@"\bS(?:\d+|_UNKNOWN|_OVERLAP)\b");
    private static readonly Regex Emphasis=new(@"[*_`<>“”]");
    private static readonly Regex Spacing=new(@"[\s\p{Cc}]+");

    internal static string Extract(string markdown)=>string.Join("\n",Sections(markdown).Select(s=>s.Text));

    internal static Section[] Sections(string markdown)
    {
        using var reader=new StringReader(markdown);
        var owners=Notes.OwnerLabels.ForPlayback(markdown);
        var spoken=new List<Section>();
        var lines=new List<string>();
        string? section=null;
        void FinishSection()
        {
            if(section!=null && lines.Count>0)
                spoken.Add(new(section,section+".\n"+string.Join("\n",lines)));
            section=null;
            lines.Clear();
        }
        bool hasSummary=false,managed=false,inside=false,comment=false;
        char fence='\0';
        while(reader.ReadLine() is string raw)
        {
            var line=raw.Trim().TrimStart('\uFEFF');
            if(line.Length==0) continue;
            if(line.StartsWith('#') && line.TrimStart('#',' ').Equals("Transcript",StringComparison.OrdinalIgnoreCase)) break;

            // A regenerated note can retain a previous, manually edited draft.
            // Read only the newest complete block and never its surroundings.
            if(line.StartsWith("<!-- whisper-draft ",StringComparison.Ordinal))
            {
                managed=true;
                inside=Regex.IsMatch(line,@"^<!-- whisper-draft [A-Fa-f0-9]{64} -->$");
                spoken.Clear();
                lines.Clear();
                hasSummary=comment=false;
                section=null;
                fence='\0';
                continue;
            }
            if(line=="<!-- /whisper-draft -->")
            {
                inside=false;
                FinishSection();
                continue;
            }
            if(managed && !inside) continue;
            if(comment || line.Contains("<!--"))
            {
                comment=!line.Contains("-->");
                continue;
            }
            if(line.StartsWith("~~~") || line.StartsWith("```"))
            {
                if(fence=='\0') fence=line[0];
                else if(fence==line[0]) fence='\0';
                continue;
            }
            if(fence!='\0') continue;
            if(line.StartsWith('#'))
            {
                FinishSection();
                section=line switch
                {
                    "## Summary" or "## Source excerpts" or "## Takeaways" or "## Key takeaways" or
                    "## Key discussion points" or "## Decisions to review" or "## Questions to review" or
                    "## Action items" or "## Possible action items" or "## Action items and reminders"=>line[3..],
                    _=>null
                };
                if(section is "Summary" or "Source excerpts" or "Takeaways" or "Key takeaways") hasSummary=true;
                continue;
            }
            if(!hasSummary || section==null || line is "No additional verified points." or "No verified action items." or
                "Summary unavailable. Check the transcript for missing topics.") continue;
            if(line.StartsWith("_Draft ·") || TranscriptRow.IsMatch(line))
            {
                FinishSection();
                continue;
            }
            var text=Clean(line,owners);
            if(!text.Any(char.IsLetterOrDigit)) continue;
            lines.Add(text);
        }
        FinishSection();
        return hasSummary && !inside ? spoken.ToArray() : [];
    }

    private static string Clean(string line,Notes.OwnerLabels owners)
    {
        var text=Bullet.Replace(line,"");
        // Earlier excerpt drafts used leading timecodes. New drafts attach
        // one or more evidence references to the end of the sentence.
        text=Timestamp.Replace(text,"");
        text=Citation.Replace(text,"");
        text=Link.Replace(text,"$1");
        text=Markup.Replace(text,"");
        text=EvidenceId.Replace(text,"");
        text=SpeakerId.Replace(text,"a speaker");
        text=owners.Format(text.TrimEnd());
        text=Emphasis.Replace(text,"").Replace(" · ",", ");
        text=Spacing.Replace(text," ").Trim();
        return text.Length==0 || ".!?。！？…".Contains(text[^1]) ? text : text+".";
    }
}
