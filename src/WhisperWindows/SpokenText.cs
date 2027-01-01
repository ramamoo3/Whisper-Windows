using System.Text.RegularExpressions;

namespace WhisperWindows;

internal static class MicSignal
{
    // A silent input cannot tell us whether the user is speaking. Give meetings
    // a longer grace period so ordinary listening pauses do not trigger alerts.
    internal static bool Silent(long elapsed,long last,bool meeting) =>
        elapsed-last >= (meeting ? last==0 ? 8000 : 30000 : 2000);

    // A call can be quiet for a while. Total silence for this long usually
    // means that its sound is going somewhere else.
    internal static bool SilentPlayback(long elapsed,long last)=>elapsed-last>=(last==0 ? 60_000 : 240_000);
}

internal static class SpokenText
{
    private static readonly Regex Commands=new(
        @"(?i)\b(?<cmd>new paragraph|new line|question mark|exclamation (?:point|mark)|comma|full stop|scratch that|strike that|delete last word|(?:start|^(?:create|make)) (?:a |the )?(?:numbered |bullet )?list(?!\s+of\b)|next item|end (?:the )?list)\b");
    private static readonly Regex Ordinals=new(
        @"(?i)(?:^|(?<=[.!?:;,\n]))\s*(?:number\s+)?(first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth|one|two|three|four|five|six|seven|eight|nine|ten)[,:.)]?\s+");

    internal static string Apply(string input,bool lists,bool format,bool edit,string? language=null)
    {
        if(!lists && !format && !edit) return input;
        int english=EnglishText.Score(input,language);
        if(edit)
            input=Regex.Replace(input,@"(?i)(?<![\w.,])\d{1,3}(?:,\d{3})*(?:\.\d+)?,?\s+(?:actually|make that),?\s+(?=\d+\b)","");
        string result="";
        int start=0,number=0;
        bool inList=false,explicitList=false,numberedStart=false;
        foreach(Match match in Commands.Matches(input))
        {
            var cmd=match.Value.ToLowerInvariant();
            var left=input[start..match.Index];
            var right=match.Index+match.Length;
            string? insert=null;
            if(lists && cmd.EndsWith(" list") && !cmd.StartsWith("end ") && !inList)
            {
                explicitList=result.Length==0 && string.IsNullOrWhiteSpace(left);
                inList=true;
                numberedStart=cmd.Contains("numbered");
                number=numberedStart ? 1 : 0;
                insert=number==0 ? "\n• " : "\n1. ";
            }
            else if(inList && cmd=="next item") insert=number==0 ? "\n• " : $"\n{++number}. ";
            else if(inList && cmd.StartsWith("end ")) { inList=false; insert="\n"; }
            else if(format && (cmd!="comma" || english>=0))
                insert=cmd switch
                {
                    "new paragraph"=>"\n\n", "new line"=>"\n", "question mark"=>"? ",
                    "exclamation point" or "exclamation mark"=>"! ", "comma"=>", ", "full stop"=>". ",_=>null
                };
            if(edit && cmd is "scratch that" or "strike that" or "delete last word")
            {
                var before=(result+left).TrimEnd(' ',',',';','.', '!', '?');
                if(cmd=="delete last word")
                {
                    result=Regex.Replace(before,@"\S+$","").TrimEnd(' ','\t');
                    insert=result.EndsWith('\n') || result.Length==0 ? "" : " ";
                }
                else
                {
                    var last=SentenceEnd(before);
                    result=last<0 ? "" : before[..(last+1)];
                    if(inList && result.EndsWith('\n')) insert=number==0 ? "• " : $"{number}. ";
                    else insert=result.EndsWith('\n') || result.Length==0 ? "" : " ";
                }
                left="";
            }
            if(insert==null) continue;
            result+=left;
            result=result.TrimEnd(' ',',',';');
            if(insert is ". " or "? " or "! " or ", ") result=result.TrimEnd('.','?','!');
            result+=insert;
            bool terminal=insert is ". " or "? " or "! ";
            while(right<input.Length && (input[right] is ' ' or ',' or ':' or '.' or ';' || (terminal && input[right] is '?' or '!'))) right++;
            start=right;
        }
        result=(result+input[start..]).Trim();
        if(lists) result=(explicitList ? CommandNumbers(result,numberedStart) : null)??DigitList(result)??(!inList && !result.Contains('\n') ? Numbered(result) : result);
        if(format)
        {
            result=Regex.Replace(result,@"[ \t]+([,.;:!?])","$1");
            if(english>0) result=Regex.Replace(result,@"(?i)(?<![.@])\bi\b(?![.@])","I");
            result=Regex.Replace(result,@"(?i)\b([a-z0-9-]+) dot (com|org|net|edu|gov|io|ai|co|dev)\b","$1.$2");
            result=Regex.Replace(result,@"(?i)\b(?!(?:look|looking|looked|work|working|worked|live|living|lived|stay|staying|stayed|meet|meeting|met|arrive|arriving|arrived|start|starting|started|stop|stopping|stopped|check|checking|checked|point|pointing|pointed|aim|aiming|aimed|be|is|are|was|were|been|here|there|back|down|up|over|out|available|hosted|found|seen|posted|published|listed|go|going|visit|visiting|me|us|you|him|her|it|them|they|we|he|she|this|that|these|those|more|online|now|today|everything|everyone|anyone|details|page|site|website|only|also|just|directly|again|and|or|not|read|look|see)\b)([\w.+-]+) at ([a-z0-9-]+\.(?:com|org|net|edu|gov|io|ai|co|dev))\b","$1@$2");
            // German also writes "um 5 am Montag".
            if(english>=0) result=Regex.Replace(result,@"(?i)\b((?:1[0-2]|[1-9])(?::[0-5]\d)?)\s*([ap])\.?\s*m(?:\.(?=\s+[a-z])|\b)",
                m=>m.Groups[1].Value+" "+m.Groups[2].Value.ToUpperInvariant()+"M");
            result=Regex.Replace(result,@"(?m)(?:^|(?<=[.!?]) +)(?:• |\d+\. )?(?!\S+@|\w+\.[a-z]{2})[a-z]",
                m=>m.Value[..^1]+char.ToUpperInvariant(m.Value[^1]));
        }
        return result.ReplaceLineEndings(Environment.NewLine);
    }

    // The dot in "3.50" or "example.com" doesn't end a sentence.
    private static int SentenceEnd(string text)
    {
        for(int i=text.Length-1;i>=0;i--)
            if(text[i] is '!' or '?' or '\n' or ';' ||
                text[i]=='.' && (i+1==text.Length || char.IsWhiteSpace(text[i+1]))) return i;
        return -1;
    }

    // Bare numbers are ambiguous outside an explicit list command. Require
    // boundaries and an initial 1, 2 sequence, then preserve skipped labels.
    private static string? CommandNumbers(string text,bool numberedStart)
    {
        if(text.Contains('\n')) return null;
        var body=text.TrimStart('•',' ');
        if(numberedStart && body.StartsWith("1. ",StringComparison.Ordinal)) body=body[3..];
        var markers=Regex.Matches(body,@"(?i)(?:^|(?<=[,;:.]))[ \t]*(?:number )?([1-9]\d?|one|two|three|four|five|six|seven|eight|nine|ten)[,.:)]?[ \t]+");
        if(markers.Count<2 || markers[0].Index!=0)
        {
            if(!body.StartsWith("first",StringComparison.OrdinalIgnoreCase)) return null;
            var numbered=Numbered(body);
            return numbered==body ? null : numbered;
        }
        string[] words=["one","two","three","four","five","six","seven","eight","nine","ten"];
        var lines=new List<string>();
        int previous=0;
        for(int i=0;i<markers.Count;i++)
        {
            var marker=markers[i];
            var label=marker.Groups[1].Value;
            if(!int.TryParse(label,out var n)) n=Array.IndexOf(words,label.ToLowerInvariant())+1;
            if(n<=previous || (i<2 && n!=i+1)) return null;
            var end=i+1<markers.Count ? markers[i+1].Index-1 : body.Length;
            if(end<=marker.Index+marker.Length) return null;
            var item=body[(marker.Index+marker.Length)..end].Trim();
            if(item.Length==0) return null;
            lines.Add($"{n}. {item}");
            previous=n;
        }
        return string.Join("\n",lines);
    }

    private static string? DigitList(string text)
    {
        var matches=Regex.Matches(text,@"(?<!\S)([0-9]{1,2})[.)](?=\s+\S)");
        if(matches.Count<2) return null;
        string intro=text[..matches[0].Index].Trim(' ','•','\n','\r');
        if(intro.Length>0 && !intro.EndsWith(':')) return null;
        var lines=new List<string>();
        if(intro.Length>0) lines.Add(intro);
        for(int i=0;i<matches.Count;i++)
        {
            var m=matches[i];
            if(m.Groups[1].Value!=(i+1).ToString()) return null;
            var item=text[(m.Index+m.Length)..(i+1<matches.Count?matches[i+1].Index:text.Length)].Trim(' ',',',';','\n','\r','•');
            if(item.Length==0) return null;
            lines.Add($"{i+1}. {item}");
        }
        return string.Join("\n",lines);
    }

    private static string Numbered(string text)
    {
        var markers=Ordinals.Matches(text);
        if(markers.Count<2 || markers.Count>10) return text;
        string[] sequence=markers[0].Groups[1].Value.Equals("first",StringComparison.OrdinalIgnoreCase)
            ? ["first","second","third","fourth","fifth","sixth","seventh","eighth","ninth","tenth"]
            : ["one","two","three","four","five","six","seven","eight","nine","ten"];
        var lines=new List<string>();
        var intro=text[..markers[0].Index].Trim();
        if(intro.Length>0) lines.Add(intro);
        for(int i=0;i<markers.Count;i++)
        {
            var m=markers[i];
            if(!m.Groups[1].Value.Equals(sequence[i],StringComparison.OrdinalIgnoreCase)) return text;
            var body=text[(m.Index+m.Length)..(i+1<markers.Count?markers[i+1].Index:text.Length)].Trim(' ',',',';');
            if(body.Length==0) return text;
            lines.Add($"{i+1}. {body}");
        }
        return string.Join("\n",lines);
    }
}
