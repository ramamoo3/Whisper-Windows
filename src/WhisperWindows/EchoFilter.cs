using System.IO;
using System.Text.RegularExpressions;

namespace WhisperWindows;

internal static partial class Notes
{
    internal record Turn(string Raw,string Speaker,string Source,int Time,string Stamp,string Speech,string Key);
    internal static IEnumerable<Turn> WithoutEcho(string transcript)
    {
        var rows=transcript.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Select(line=>
        {
            var m=TrackLine.Match(line);
            var speech=m.Success ? m.Groups["speech"].Value : line;
            var stamp=m.Groups["time"].Value;
            TimeSpan.TryParseExact(stamp,@"hh\:mm\:ss",System.Globalization.CultureInfo.InvariantCulture,out var time);
            var normalized = Regex.Replace(speech.ToLowerInvariant().Replace("’","'"),@"\bgonna\b","going to");
            normalized = Regex.Replace(normalized,@"\bwanna\b","want to");
            var key=Regex.Replace(normalized,@"[^\p{L}\p{N}']+"," ").Trim();
            return new Turn(line,m.Groups["speaker"].Value,m.Groups["source"].Value,(int)time.TotalSeconds,stamp,speech,key);
        }).ToArray();
        if(!rows.Any(r=>r.Source=="Mic") || !rows.Any(r=>r.Source=="PC")) return rows;
        // Anchor near-simultaneous word pairs across both tracks, independent
        // of speaker labels and Whisper's different segment boundaries.
        var pc=rows.Where(r=>r.Source=="PC" && r.Key.Length>0).OrderBy(r=>r.Time)
            .SelectMany(r=>r.Key.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(w=>(Word:w,r.Time))).ToArray();
        var mic=rows.Where(r=>r.Source=="Mic").ToArray();
        var micWords=mic.Select(r=>r.Key.Length==0 ? Array.Empty<string>() : r.Key.Split(' ',StringSplitOptions.RemoveEmptyEntries)).ToArray();
        var words=micWords.SelectMany(w=>w).ToArray();
        if(pc.Length==0 || words.Length==0) return rows;
        var matched=new bool[words.Length];
        int offset=0,left=0,right=0,prevTime=int.MinValue;
        var exactShort=new HashSet<Turn>(ReferenceEqualityComparer.Instance);
        var exactLong=new HashSet<Turn>(ReferenceEqualityComparer.Instance);
        for(int idx=0;idx<mic.Length;idx++)
        {
            var row=mic[idx];
            int length=micWords[idx].Length;
            if(length==0) continue;
            if(row.Time<prevTime) { left=0; right=0; }
            prevTime=row.Time;
            while(left<pc.Length && pc[left].Time<row.Time-12) left++;
            while(right<pc.Length && pc[right].Time<=row.Time+9) right++;
            for(int i=offset;i<offset+length;i++)
            {
                for(int j=left;j<right;j++)
                {
                    if(pc[j].Word!=words[i]) continue;
                    if(i>0 && j>0 && pc[j-1].Word==words[i-1] ||
                       i+1<words.Length && j+1<pc.Length && pc[j+1].Word==words[i+1]) matched[i]=true;
                    if(i==offset && length>=3 && j+length<=right)
                    {
                        bool exactMatch=true;
                        for(int n=0;n<length;n++)
                            if(words[i+n]!=pc[j+n].Word) { exactMatch=false; break; }
                        if(exactMatch)
                        {
                            exactShort.Add(row);
                            if(length>=5 && pc[j].Time>=row.Time-4 && pc[j].Time<=row.Time+6) exactLong.Add(row);
                        }
                    }
                }
            }
            offset+=length;
        }
        offset=0;
        bool playbackDominates=words.Length>=120 && matched.Count(x=>x)>=words.Length*.88;
        // Without acoustic dominance, require >=5 matched words within a tight window so short headphone replies survive.
        var suppress=new HashSet<Turn>(playbackDominates ? exactShort : exactLong, ReferenceEqualityComparer.Instance);
        left=right=0;
        prevTime=int.MinValue;
        for(int i=0;i<mic.Length;i++)
        {
            var row=mic[i];
            int length=micWords[i].Length;
            if(length==0) continue;
            int end=offset+length;
            int count=matched.AsSpan(offset,length).Count(true);
            bool before=i>0 && row.Time-mic[i-1].Time<=8 && offset>=5 && matched.AsSpan(offset-5,5).Count(true)>=4;
            bool after=i+1<mic.Length && mic[i+1].Time-row.Time<=8 && words.Length-end>=5 && matched.AsSpan(end,5).Count(true)>=4;
            // A divergent local comment must survive even between long echoes.
            if(playbackDominates && (before || after) && count>=Math.Max(1,length-2) && count>=length*.5 &&
                (length>=5 || before && after) && !Regex.IsMatch(row.Key,@"\b(?:no|not|never|don't|won't|can't|didn't|\d+)\b"))
                suppress.Add(row);
            if(playbackDominates && !suppress.Contains(row))
            {
                if(row.Time<prevTime) { left=0; right=0; }
                prevTime=row.Time;
                while(left<pc.Length && pc[left].Time<row.Time-8) left++;
                while(right<pc.Length && pc[right].Time<=row.Time+6) right++;
                var nearby=pc[left..right].Select(w=>w.Word).ToHashSet();
                var phrase=words[offset..end];
                var shared=phrase.Count(nearby.Contains);
                bool contradiction=phrase.Any(w=>!nearby.Contains(w) && Regex.IsMatch(w,@"^(?:no|not|never|.*n't|\d+)$"));
                bool compound=length==2 && nearby.Contains(phrase[0]+phrase[1]);
                if(!contradiction && (compound || shared>=length*.72 || shared>=length*.55 && count>=length*.45 ||
                    length<=3 && shared==length && count>0)) suppress.Add(row);
            }
            offset=end;
        }
        return rows.Where(r=>!suppress.Contains(r));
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
