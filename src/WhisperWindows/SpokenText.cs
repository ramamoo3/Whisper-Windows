using System.Text.RegularExpressions;

namespace WhisperWindows;

internal static class MicSignal
{
    // A silent input cannot tell us whether the user is speaking. Give meetings
    // a longer grace period so ordinary listening pauses do not trigger alerts.
    internal static bool Silent(long elapsed,long last,bool meeting) =>
        elapsed-last >= (meeting ? last==0 ? 8000 : 30000 : 2000);
}

internal static class SpokenText
{
    private static readonly Regex Commands=new(
        @"(?i)\b(?<cmd>new paragraph|new line|question mark|exclamation (?:point|mark)|comma|full stop|scratch that|strike that|delete last word|start (?:a |the )?(?:numbered |bullet )?list|next item|end (?:the )?list)\b");
    private static readonly Regex Ordinals=new(
        @"(?i)(?:^|(?<=[.!?:;,\n]))\s*(?:number\s+)?(first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|tenth|one|two|three|four|five|six|seven|eight|nine|ten)[,:.)]?\s+");

    internal static string Apply(string input,bool lists,bool format,bool edit)
    {
        if(!lists && !format && !edit) return input;
        if(edit)
            input=Regex.Replace(input,@"(?i)(?<![\w.])\d+(?:\.\d+)?,?\s+(?:actually|make that),?\s+(?=\d+\b)","");
        string result="";
        int start=0,number=0;
        bool inList=false;
        foreach(Match match in Commands.Matches(input))
        {
            var cmd=match.Value.ToLowerInvariant();
            var left=input[start..match.Index];
            var right=match.Index+match.Length;
            string? insert=null;
            if(lists && cmd.StartsWith("start ") && !inList)
            {
                inList=true;
                number=cmd.Contains("numbered") ? 1 : 0;
                insert=number==0 ? "\n• " : "\n1. ";
            }
            else if(inList && cmd=="next item") insert=number==0 ? "\n• " : $"\n{++number}. ";
            else if(inList && cmd.StartsWith("end ")) { inList=false; insert="\n"; }
            else if(format)
                insert=cmd switch
                {
                    "new paragraph"=>"\n\n", "new line"=>"\n", "question mark"=>"? ",
                    "exclamation point" or "exclamation mark"=>"! ", "comma"=>", ", "full stop"=>". ",_=>null
                };
            if(edit && cmd is "scratch that" or "strike that" or "delete last word")
            {
                var before=(result+left).TrimEnd(' ',',',';','.', '!', '?');
                if(cmd=="delete last word")
                    result=Regex.Replace(before,@"\S+$","").TrimEnd();
                else
                {
                    var last=before.LastIndexOfAny(['.','!','?','\n',';']);
                    result=last<0 ? "" : before[..(last+1)];
                }
                insert=result.EndsWith('\n') ? "" : " ";
                left="";
            }
            if(insert==null) continue;
            result+=left;
            result=result.TrimEnd(' ',',',';');
            if(insert is ". " or "? " or "! " or ", ") result=result.TrimEnd('.','?','!');
            result+=insert;
            while(right<input.Length && input[right] is ' ' or ',' or ':' or '.' or ';') right++;
            start=right;
        }
        result=(result+input[start..]).Trim();
        if(lists) result=DigitList(result)??(!inList && !result.Contains('\n') ? Numbered(result) : result);
        if(format)
        {
            result=Regex.Replace(result,@"[ \t]+([,.;:!?])","$1");
            result=Regex.Replace(result,@"(?i)\bi\b","I");
            result=Regex.Replace(result,@"(?i)\b([a-z0-9-]+) dot (com|org|net|edu|gov|io|ai|co|dev)\b","$1.$2");
            result=Regex.Replace(result,@"(?i)\b([\w.+-]+) at ([a-z0-9-]+\.(?:com|org|net|edu|gov|io|ai|co|dev))\b","$1@$2");
            result=Regex.Replace(result,@"(?i)\b((?:1[0-2]|[1-9])(?::[0-5]\d)?)\s*([ap])\.?\s*m\b",
                m=>m.Groups[1].Value+" "+m.Groups[2].Value.ToUpperInvariant()+"M");
            result=Regex.Replace(result,@"(?m)(?:^|(?<=[.!?]) +)(?:• |\d+\. )?(?!\S+@|\w+\.[a-z]{2})[a-z]",
                m=>m.Value[..^1]+char.ToUpperInvariant(m.Value[^1]));
        }
        return result.ReplaceLineEndings(Environment.NewLine);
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
