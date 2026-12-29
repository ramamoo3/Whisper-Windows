using System.IO;
using System.Text.RegularExpressions;

namespace WhisperWindows;

internal static partial class Notes
{
    internal record Turn(string Raw,string Speaker,string Source,int Time,string Stamp,string Speech,string Key);
    private static Turn[] ParseTurns(string transcript)
    {
        return transcript.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Select(line=>
        {
            var m=TrackLine.Match(line);
            var speech=m.Success ? m.Groups["speech"].Value : line;
            var stamp=m.Groups["time"].Value;
            var key=Regex.Replace(speech.ToLowerInvariant().Replace("’","'").Replace("gonna","going to")
                .Replace("wanna","want to"),@"[^\p{L}\p{N}']+"," ").Trim();
            return new Turn(line,m.Groups["speaker"].Value,m.Groups["source"].Value,Seconds(stamp),stamp,speech,key);
        }).ToArray();
    }

    // TimeSpan rejects "24:00:30" because its hours stop at 23.
    internal static int Seconds(string stamp)
    {
        var parts=stamp.Split(':');
        return parts.Length==3 && int.TryParse(parts[0],out int h) && int.TryParse(parts[1],out int m) &&
            int.TryParse(parts[2],out int s) && h<10_000 ? h*3600+m*60+s : 0;
    }

    internal static IEnumerable<Turn> WithoutEcho(string transcript) => WithoutEcho(ParseTurns(transcript));

    private static IEnumerable<Turn> WithoutEcho(Turn[] rows)
    {
        if(!rows.Any(r=>r.Source=="Mic") || !rows.Any(r=>r.Source=="PC")) return rows;
        // Prefer mic audio only when the entire PC phrase is duplicated nearby.
        // Compare across ASR cuts but never erase a partial match, changed amount
        // or negation. Short acknowledgements alone are not enough evidence.
        var mic=rows.Where(r=>r.Source=="Mic").SelectMany(r=>
        {
            var words=r.Key.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            return words.Select((word,index)=>(Word:word,r.Time,First:index==0,Last:index==words.Length-1));
        }).OrderBy(x=>x.Time).ToArray();
        var pc=rows.Where(r=>r.Source=="PC" && r.Key.Length>0).OrderBy(r=>r.Time).ToArray();
        var skip=new HashSet<Turn>(ReferenceEqualityComparer.Instance);
        int first=0;
        for(int i=0;i<pc.Length;i++)
        {
            while(first<mic.Length && mic[first].Time<pc[i].Time-9) first++;
            var words=new List<string>();
            int through=i-1;
            for(int k=i;k<pc.Length && k<i+5 && pc[k].Time-pc[i].Time<=9;k++)
            {
                words.AddRange(pc[k].Key.Split(' ',StringSplitOptions.RemoveEmptyEntries));
                if(words.Count<5) continue;
                for(int j=first;j+words.Count<=mic.Length && mic[j].Time<=pc[i].Time+9;j++)
                {
                    if(mic[j+words.Count-1].Time>pc[k].Time+9) break;
                    // The same words inside a longer mic turn can mean the
                    // opposite ("Do not approve ..."). Both ends must align
                    // with whole turns, even when one source split a phrase.
                    if(!mic[j].First || !mic[j+words.Count-1].Last) continue;
                    int n=0;
                    while(n<words.Count && words[n]==mic[j+n].Word) n++;
                    if(n==words.Count) { through=k; break; }
                }
            }
            if(through<i) continue;
            for(int j=i;j<=through;j++) skip.Add(pc[j]);
            i=through;
        }
        return rows.Where(r=>!skip.Contains(r));
    }

    internal static string ReadableTranscript(string text)
    {
        var groups=new List<Turn>();
        int lastTime=0;
        foreach(var r in WithoutEcho(text))
        {
            if(groups.Count>0 && r.Source!="" && r.Speaker is not ("unknown" or "overlap") &&
                groups[^1] is var last && last.Source==r.Source && last.Speaker==r.Speaker &&
                r.Time-last.Time<22 && last.Speech.Length+r.Speech.Length<420 &&
                (r.Time-lastTime<10 || !Regex.IsMatch(last.Speech,@"[.?!]$")))
            {
                groups[^1]=last with {Raw=last.Raw+" "+r.Speech,Speech=last.Speech+" "+r.Speech};
                lastTime=r.Time;
            }
            else { groups.Add(r); lastTime=r.Time; }
        }
        return string.Join("\n\n",groups.Select(r=>r.Raw))+"\n";
    }

    // Only compact freshly recorded files. In-progress output remains usable
    // on a cancellation, crash or write error. Never rewrite a user-edited note.
    internal static async Task CompactRecording(string path,CancellationToken token)
    {
        string snapshot=await File.ReadAllTextAsync(path,token);
        int split=snapshot.IndexOf(Divider,StringComparison.Ordinal);
        if(split<0) return;
        split+=Divider.Length;
        var text=snapshot[..split]+"\n"+ReadableTranscript(snapshot[split..]);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllTextAsync(temp,text,token);
            if(snapshot==await File.ReadAllTextAsync(path,token))
            {
                token.ThrowIfCancellationRequested();
                File.Move(temp,path,true);
            }
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
