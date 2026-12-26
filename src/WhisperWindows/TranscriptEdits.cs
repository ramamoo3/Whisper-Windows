using System.IO;
using System.Text.RegularExpressions;

namespace WhisperWindows;

internal static partial class Notes
{
    // Keep the same word boundaries as Dictionary. Match only the speech in
    // each timed row, never its label, a draft, a task or a later section.
    private static Regex CorrectionPattern(string heard) =>
        new(@"(?<![\w@])"+Regex.Escape(heard)+@"(?![\w@])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    private static Group SpeechField(ReviewLine row) => TrackLine.Match(row.Display).Groups["speech"];

    // Times, amounts and percentages may be fixed without teaching a rule.
    internal static bool CorrectionText(string s)=>TextRules.Phrase(s) ||
        s is { Length:>0 and <=64 } && s.Trim()==s && Regex.IsMatch(s,@"\A[\p{Sc}\p{N} .,:/%+-]+\z") && s.Any(char.IsDigit);

    internal static int CountMatches(string note,string heard)
    {
        if(!CorrectionText(heard)) return 0;
        var pattern=CorrectionPattern(heard);
        return Review(note).Sum(row=>pattern.Count(SpeechField(row).Value));
    }

    internal static string ReplaceAll(string note,ReviewLine row,int offset,string heard,string replacement) =>
        ApplyCorrection(note,row,offset,heard,replacement,true);

    private static string ApplyCorrection(string note,ReviewLine row,int offset,string heard,string replacement,bool all)
    {
        if(!CorrectionText(heard) || !CorrectionText(replacement) || heard==replacement)
            throw new ArgumentException("Use two different words or short phrases of up to 64 characters.");
        var rows=Review(note);
        if(!rows.Contains(row)) throw new IOException("Transcript changed. Reopen this note.");
        var speech=SpeechField(row);
        if(offset<0 || offset>speech.Length-heard.Length || !speech.Value.AsSpan(offset,heard.Length).SequenceEqual(heard))
            throw new ArgumentException("Select a word or phrase within one spoken line.");
        var pattern=CorrectionPattern(heard);
        var selected=pattern.Match(speech.Value,offset);
        if(!selected.Success || selected.Index!=offset)
            throw new ArgumentException("Select complete words.");
        var lines=note.Split('\n');
        if(!all)
        {
            int start=speech.Index+offset;
            lines[row.Index]=lines[row.Index].Remove(start,heard.Length).Insert(start,replacement);
        }
        else
        {
            bool included=false;
            foreach(var item in rows)
            {
                var field=SpeechField(item);
                var corrected=pattern.Replace(field.Value,match=>{
                    if(item.Index==row.Index && match.Index==offset) included=true;
                    return replacement;
                });
                if(corrected!=field.Value)
                    lines[item.Index]=lines[item.Index].Remove(field.Index,field.Length).Insert(field.Index,corrected);
            }
            // For a phrase like the last "go go" in "go go go", an earlier
            // match can swallow the selection. Never change a different pair.
            if(!included) throw new ArgumentException("Matches overlap. Replace just the selected phrase.");
        }
        return string.Join("\n",lines);
    }

    internal static string SplitTurn(string note,ReviewLine row,int offset)
    {
        if(!Review(note).Contains(row)) throw new IOException("Transcript changed. Reopen this note.");
        var speech=SpeechField(row);
        var text=speech.Value;
        if(offset<=0 || offset>=text.Length || !(char.IsWhiteSpace(text[offset-1]) || char.IsWhiteSpace(text[offset])))
            throw new ArgumentException("Place the cursor between two words to split the turn.");
        var left=text[..offset].TrimEnd();
        var right=text[offset..].TrimStart();
        if(!TranscriptClipboard.HasWords(left) || !TranscriptClipboard.HasWords(right))
            throw new ArgumentException("Both turns need spoken text.");

        // Markdown has only a start time for the entire turn. Preserve that
        // timestamp on both sides instead of inventing word timings.
        var lines=note.Split('\n');
        int i=row.Index;
        var newline=lines[i+1<lines.Length ? i : i-1].EndsWith('\r') ? "\r\n" : "\n";
        bool spaced=string.IsNullOrWhiteSpace(lines[i-1]) ||
            i+2<lines.Length && string.IsNullOrWhiteSpace(lines[i+1]);
        var prefix=row.Display[..speech.Index];
        lines[i]=prefix+left+(spaced ? newline+newline : newline)+prefix+right+lines[i][row.Display.Length..];
        return string.Join("\n",lines);
    }

    internal static string JoinNext(string note,ReviewLine row)
    {
        var rows=Review(note);
        int at=rows.IndexOf(row);
        if(at<0) throw new IOException("Transcript changed. Reopen this note.");
        if(at+1>=rows.Count) throw new ArgumentException("There is no next turn to join.");
        var next=rows[at+1];
        if(row.Source!=next.Source || row.Label!=next.Label || row.Label is "unknown" or "overlap")
            throw new ArgumentException("Assign both turns to the same speaker on the same source before joining.");
        var lines=note.Split('\n').ToList();
        for(int i=row.Index+1;i<next.Index;i++)
            if(!string.IsNullOrWhiteSpace(lines[i])) throw new ArgumentException("Only adjacent turns can be joined.");
        if(SpeechField(row).Length==0 || SpeechField(next).Length==0)
            throw new ArgumentException("Both turns need spoken text.");
        // Keep the first prefix and the second row's exact line ending.
        lines[row.Index]=row.Display.TrimEnd()+" "+lines[next.Index][SpeechField(next).Index..];
        lines.RemoveRange(row.Index+1,next.Index-row.Index);
        return string.Join("\n",lines);
    }
}
