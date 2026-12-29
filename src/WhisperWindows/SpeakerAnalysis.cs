using NAudio.Wave;
using SherpaOnnx;
using System.Numerics;

namespace WhisperWindows;

// Use the segmenter's native ten-second window with overlapping context,
// retaining each instant once. Only embeddings and timings survive a read.
internal sealed class SpeakerAnalysis : IDisposable
{
    const int Rate = 16000;
    readonly OfflineSpeakerDiarization segmenter;
    readonly SpeakerEmbeddingExtractor extractor;
    internal readonly record struct Turn(double Start,double End,string Label);
    internal sealed record Sample(int Window,float[]? Vector,double Seconds,List<(double Start,double End)> Parts)
    {
        // Seconds includes the model's overlapping context. Parts contains
        // only the region retained from this window. Count that region once.
        internal double Retained=>Math.Min(Seconds,Parts.Sum(p=>p.End-p.Start));
    }

    internal SpeakerAnalysis(string voices,string segmentation)
    {
        int threads = Math.Clamp(Environment.ProcessorCount/2,2,6);
        var config = new OfflineSpeakerDiarizationConfig();
        config.Segmentation.Pyannote.Model = segmentation;
        config.Segmentation.NumThreads = threads;
        config.Embedding.Model = voices;
        config.Embedding.NumThreads = threads;
        config.MinDurationOff = .1f;
        config.MinDurationOn = .12f;
        segmenter = new(config);
        try { extractor = new(config.Embedding); }
        catch { segmenter.Dispose(); throw; }
    }

    public void Dispose()
    {
        try { extractor.Dispose(); }
        finally { segmenter.Dispose(); }
    }

    internal List<Turn> Analyze(ISampleProvider source,int limit,Action<int> progress,CancellationToken token,bool detailed=false) =>
        Cluster(Collect(source,progress,token,detailed),limit,token);

    internal List<Sample> Collect(ISampleProvider source,Action<int> progress,CancellationToken token,bool detailed)
    {
        var samples = new List<Sample>();
        var audio = new float[Rate*10];
        var clean = new float[Rate*10];
        float[]? quiet=null;
        int margin=detailed?3:1,step=10-2*margin;
        int used=0;
        for (int offset=0; ; offset+=step)
        {
            token.ThrowIfCancellationRequested();
            while (used<audio.Length)
            {
                int n=source.Read(audio,used,audio.Length-used);
                if (n==0) break;
                used+=n;
            }
            bool last=used<audio.Length;
            if (used==0) break;
            if (last) Array.Clear(audio,used,audio.Length-used);
            for (int k = 0; k < used; k++)
                if (!float.IsFinite(audio[k])) audio[k] = 0f;
            // Use the ASR noise floor and bounded gain for quiet recordings.
            // The sliding buffer must retain the original levels: its tail
            // will be processed again alongside new, unscaled samples.
            var input=audio;
            if(!audio.AsSpan(0,used).ContainsAnyExceptInRange(-.002f,.002f) &&
                audio.AsSpan(0,used).ContainsAnyExceptInRange(-.00006f,.00006f))
            {
                input=quiet??=new float[audio.Length];
                audio.CopyTo(input,0);
                SpeechChunks.Normalize(input.AsSpan(0,used));
            }
            if (input.AsSpan(0,used).ContainsAnyExceptInRange(-.002f,.002f))
            {
                var spans=segmenter.Process(input);
                foreach(var group in spans.GroupBy(t=>t.Speaker))
                {
                    token.ThrowIfCancellationRequested();
                    var parts=new List<(double Start,double End)>();
                    int count=0;
                    foreach(var span in group)
                    {
                        double start=Math.Max(offset==0 ? 0 : margin,span.Start);
                        double end=Math.Min(last ? used/(double)Rate : 10-margin,span.End);
                        if (end<=start) continue;
                        parts.Add((offset+start,offset+end));
                        // Exclude concurrent voices from the reference recording.
                        int a=Math.Clamp((int)(span.Start*Rate),0,used);
                        int b=Math.Clamp((int)(span.End*Rate),0,used);
                        foreach(var other in spans.Where(t=>t.Speaker!=group.Key && t.End>span.Start && t.Start<span.End).OrderBy(t=>t.Start))
                        {
                            int stop=Math.Min(b,(int)(other.Start*Rate));
                            int copyLen = Math.Min(stop - a, used - count);
                            if (copyLen>0) { Array.Copy(input,a,clean,count,copyLen); count+=copyLen; }
                            a=Math.Max(a,(int)(other.End*Rate));
                        }
                        int tailLen = Math.Min(b - a, used - count);
                        if (tailLen>0) { Array.Copy(input,a,clean,count,tailLen); count+=tailLen; }
                    }
                    if (parts.Count==0) continue;
                    float[]? vector=null;
                    if (count>=Rate*.8)
                    {
                        using var stream=extractor.CreateStream();
                        stream.AcceptWaveform(Rate,clean[..count]);
                        stream.InputFinished();
                        if (extractor.IsReady(stream))
                        {
                            var v=extractor.Compute(stream);
                            if (Normalize(v)) vector=v;
                        }
                    }
                    samples.Add(new(offset,vector,count/(double)Rate,parts));
                }
            }
            progress(offset+step);
            if (last) break;
            used=(10-step)*Rate;
            Array.Copy(audio,step*Rate,audio,0,used);
        }
        token.ThrowIfCancellationRequested();
        return samples;
    }

    static bool Normalize(float[] v)
    {
        float norm=MathF.Sqrt(TensorDot(v,v));
        if (!float.IsFinite(norm) || norm<1e-6) return false;
        for(int j=0;j<v.Length;j++) v[j]/=norm;
        return true;
    }
    static float TensorDot(float[] a,float[] b)
    {
        float result=0;
        int i=0;
        for(;i+Vector<float>.Count<=a.Length;i+=Vector<float>.Count)
            result+=Vector.Dot(new Vector<float>(a,i),new Vector<float>(b,i));
        for(;i<a.Length;i++) result+=a[i]*b[i];
        return result;
    }

    sealed class Group(Sample seed)
    {
        public float[] Center=(float[])seed.Vector!.Clone();
        public double Weight=seed.Seconds;
        public bool IndependentExamples;
        public double Longest=seed.Seconds;
        public HashSet<int> Windows=[seed.Window];
        public double Retained=seed.Retained;
        public double LongestRetained=seed.Retained;
        public void Merge(Group other)
        {
            IndependentExamples|=other.IndependentExamples || TensorDot(Center,other.Center)<.995f;
            Longest=Math.Max(Longest,other.Longest);
            for(int j=0;j<Center.Length;j++)
                Center[j]=(float)(Weight*Center[j]+other.Weight*other.Center[j]);
            Normalize(Center);
            Weight+=other.Weight;
            Windows.UnionWith(other.Windows);
            Retained+=other.Retained;
            LongestRetained=Math.Max(LongestRetained,other.LongestRetained);
        }
        public void Add(Sample sample)
        {
            IndependentExamples|=TensorDot(Center,sample.Vector!)<.995f;
            Longest=Math.Max(Longest,sample.Seconds);
            for(int j=0;j<Center.Length;j++)
                Center[j]=(float)(Weight*Center[j]+sample.Seconds*sample.Vector![j]);
            Normalize(Center);
            Weight+=sample.Seconds;
            Windows.Add(sample.Window);
            Retained+=sample.Retained;
            LongestRetained=Math.Max(LongestRetained,sample.Retained);
        }

        // A voice heard only in short clipped edges may be a host whose
        // embeddings shifted with the context. Require a single convincing
        // match. Protect a guest who spoke alongside that host or who has
        // even one sustained example of their own.
        public bool BoundarySplit(List<Group> established)
        {
            if(LongestRetained>=1.65 || Retained*2>=Weight) return false;
            Group? match=null;
            float best=0,second=0;
            foreach(var other in established)
            {
                float score=TensorDot(Center,other.Center);
                if(score>best) { second=best; best=score; match=other; }
                else second=Math.Max(second,score);
            }
            return match!=null && best>=.60f && best-second>=.12f &&
                match.Retained>=2*Retained && !Windows.Overlaps(match.Windows);
        }
    }

    // A limit is for the whole recording, not one allowance per audio source.
    // Give each speaking track a slot, then use speech duration for any extras.
    // Only regroup saved embeddings when necessary. Never replay the audio.
    internal static void LimitSources(List<Sample>[] sources,List<Turn>?[] turns,int limit,CancellationToken token)
    {
        if(limit<=0 || sources.Length<2) return;
        var ranked=turns.SelectMany((rows,index)=>(rows??[]).Where(t=>t.Label!="unknown")
            .GroupBy(t=>t.Label).Select(g=>g.Sum(t=>t.End-t.Start)).OrderDescending()
            .Select((duration,rank)=>(index,duration,first:rank==0))).ToList();
        if(ranked.Count<=limit) return;
        var keep=ranked.OrderByDescending(x=>x.first).ThenByDescending(x=>x.duration).Take(limit)
            .GroupBy(x=>x.index).ToDictionary(g=>g.Key,g=>g.Count());
        for(int i=0;i<sources.Length;i++)
        {
            int count=keep.GetValueOrDefault(i);
            if(count>=ranked.Count(x=>x.index==i)) continue;
            turns[i]=count==0 ? turns[i]!.Select(t=>t with { Label="unknown" }).ToList()
                : Cluster(sources[i],count,token);
        }
    }

    // Revisit brief replies after building references from the full conversation.
    internal static List<Turn> Cluster(List<Sample> samples,int limit,CancellationToken token)
    {
        var groups=new List<Group>();
        // With many clean examples, matching loosely can turn two similar
        // voices into a single reference before either speaker recurs.
        // Keep short clips and recordings with little usable speech flexible.
        bool longCall=samples.Count(s=>s.Vector!=null && s.Seconds>=1.65)>=48;
        float seedSimilarity=longCall ? .80f : .56f;
        float mergeSimilarity=longCall ? .69f : .39f;
        // Seed references with contrasting voices heard in the same window.
        // Starting with single-speaker windows can blend two similar voices
        // before the first evidence that they are distinct.
        var windows=samples.Where(s=>s.Vector!=null).GroupBy(s=>s.Window)
            .OrderByDescending(w=>w.Count()>1 ? w.Min(s=>s.Seconds) : 0)
            .ThenByDescending(w=>w.Max(s=>s.Seconds));
        foreach(var s in windows.SelectMany(w=>w.OrderByDescending(s=>s.Seconds)))
        {
            token.ThrowIfCancellationRequested();
            var best=groups.Where(g=>!g.Windows.Contains(s.Window)).MaxBy(g=>TensorDot(s.Vector!,g.Center));
            if (best!=null && TensorDot(s.Vector!,best.Center)>=seedSimilarity) best.Add(s);
            // A brief reply can match an existing voice. Require more
            // clean speech before declaring a new participant.
            else if (groups.Count<96 && s.Seconds>=1.65) groups.Add(new(s));
        }
        // Agglomerate the closest compatible pair. A pair detected as
        // distinct within any single window must never share a reference.
        // Cap the expensive pairwise work independently of meeting duration.
        while(groups.Count>1)
        {
            token.ThrowIfCancellationRequested();
            int left=-1,right=-1;
            // A noisy long call leaves many brief fragments. They are not extra
            // people, so they must not force two real voices together.
            bool crowded=limit>0 && (longCall ? groups.Count(g=>g.Weight>=12) : groups.Count)>limit;
            float highest=crowded ? .29f : mergeSimilarity;
            for(int i=0;i<groups.Count;i++)
                for(int j=i+1;j<groups.Count;j++)
                {
                    float similarity=TensorDot(groups[i].Center,groups[j].Center);
                    if(similarity<=highest || groups[i].Windows.Overlaps(groups[j].Windows)) continue;
                    if(longCall && similarity<=mergeSimilarity && (groups[i].Weight<12 || groups[j].Weight<12)) continue;
                    highest=similarity;
                    left=i;
                    right=j;
                }
            if(left<0) break;
            groups[left].Merge(groups[right]);
            groups.RemoveAt(right);
        }
        // A second participant may only give short replies. Require two
        // unambiguous, different examples from non-overlapping audio, each
        // heard alongside an established voice. Bound the comparison set.
        var replies=new Queue<Sample>();
        foreach(var s in samples)
        {
            if(groups.Count==0 || groups.Count>=(limit>0 ? Math.Min(limit,24) : 24)) break;
            if(s.Vector==null || s.Seconds>=1.65) continue;
            token.ThrowIfCancellationRequested();
            if(!groups.Any(g=>g.Windows.Contains(s.Window)) ||
                groups.Any(g=>TensorDot(s.Vector,g.Center)>=.39f)) continue;
            Sample? prior=null;
            float best=.70f;
            foreach(var r in replies)
            {
                if(s.Window-r.Window<10 || r.Seconds+s.Seconds<1.65) continue;
                float score=TensorDot(r.Vector!,s.Vector);
                if(score>best && score<.995f) { prior=r; best=score; }
            }
            if(prior!=null)
            {
                var group=new Group(prior);
                group.Add(s);
                groups.Add(group);
            }
            else
            {
                if(replies.Count==64) replies.Dequeue();
                replies.Enqueue(s);
            }
        }
        // Replays of an identical short sound (such as a stinger or
        // notification) do not establish another participant in a long call.
        // Stricter clustering can split a brief noisy sample from its
        // speaker. Require sustained evidence for additional references.
        var candidates=groups.OrderByDescending(g=>g.Weight)
            .Where((g,i)=>i<2 || samples.Count<24 || g.IndependentExamples || g.Longest>=5)
            .Where((g,i)=>!longCall || i<2 || g.Weight>=12 || limit>0 && g.Weight>=4 && g.IndependentExamples);
        var references=new List<Group>();
        foreach(var candidate in candidates)
        {
            // The user expects more people than were established. Give the
            // free places to quieter voices heard at different times, but only
            // if they aren't close enough to be a noisy sample of someone else.
            if(longCall && references.Count>=2 && candidate.Weight<12 &&
                (candidate.Windows.Count<2 || references.Any(r=>TensorDot(candidate.Center,r.Center)>=.45f))) continue;
            if(longCall && references.Count>=2 && candidate.BoundarySplit(references)) continue;
            references.Add(candidate);
            if(references.Count>=(limit>0 ? limit : Meeting.MaximumSpeakers)) break;
        }
        var labels=new Dictionary<Group,string>();
        var turns=new List<Turn>();
        foreach(var window in samples.GroupBy(s=>s.Window))
        {
            token.ThrowIfCancellationRequested();
            var assigned=new HashSet<Group>();
            foreach(var s in window.OrderByDescending(s=>s.Seconds))
            {
                var label="unknown";
                if (s.Vector!=null && references.Count>0)
                {
                    Group? bestGroup=null;
                    float bestScore=float.NegativeInfinity, secondScore=float.NegativeInfinity;
                    foreach(var g in references)
                    {
                        float score=TensorDot(s.Vector,g.Center);
                        if(score>bestScore) { secondScore=bestScore; bestScore=score; bestGroup=g; }
                        else if(score>secondScore) { secondScore=score; }
                    }
                    if (bestGroup!=null && bestScore>=.32f && (references.Count==1 || bestScore-secondScore>=.07f)
                        && assigned.Add(bestGroup))
                    {
                        if (!labels.TryGetValue(bestGroup,out var name))
                            labels[bestGroup]=name="Speaker "+(labels.Count+1);
                        label=name;
                    }
                }
                foreach(var part in s.Parts) turns.Add(new(part.Start,part.End,label));
            }
        }
        // Number speakers by first appearance, independent of reference strength.
        var order=new Dictionary<string,string>();
        return turns.OrderBy(t=>t.Start).Select(t=>
        {
            if (t.Label=="unknown") return t;
            if (!order.TryGetValue(t.Label,out var name))
                order[t.Label]=name="Speaker "+(order.Count+1);
            return t with { Label=name };
        }).ToList();
    }

    // Build once per source. Turns are ordered by start, not by end: a
    // long monologue can fully contain several short interruptions.
    internal sealed class Timeline(List<Turn> turns)
    {
        readonly double[] ends=MaxEnds(turns);

        static double[] MaxEnds(List<Turn> rows)
        {
            var result=new double[rows.Count];
            for(int i=0;i<rows.Count;i++)
                result[i]=i==0 ? rows[i].End : Math.Max(result[i-1],rows[i].End);
            return result;
        }

        int FirstCandidate(double start)
        {
            int lo=0,hi=ends.Length;
            while(lo<hi)
            {
                int mid=lo+(hi-lo)/2;
                if(ends[mid]<=start) lo=mid+1; else hi=mid;
            }
            return lo;
        }

        // Native token times can drift into silence. An unresolved turn
        // competes with a named voice on either side of the pause.
        internal string InPause(double time,double start,double end)
        {
            string? bestLabel=null;
            double bestGap=1.65;
            double competingGap=double.PositiveInfinity;
            for(int i=FirstCandidate(time-1.65);i<turns.Count && turns[i].Start<Math.Min(end,time+1.65);i++)
            {
                var t=turns[i];
                if(t.End<=start) continue;
                double gap=Math.Max(0,Math.Max(t.Start-time,time-t.End));
                if(gap==0) return Match(time-.02,time+.02);
                if(gap>=1.65) continue;
                if(gap<bestGap)
                {
                    if(bestLabel!=null && t.Label!=bestLabel) competingGap=bestGap;
                    bestGap=gap;
                    bestLabel=t.Label;
                }
                else if(t.Label!=bestLabel) competingGap=Math.Min(competingGap,gap);
            }
            return competingGap-bestGap<.25 ? "unknown" : bestLabel??"unknown";
        }

        // Only forgive timing drift on a word edge if one named voice
        // spans the central 80% without interruption. Never erase a true
        // handoff by assigning it to whoever happens to own the midpoint.
        internal string MatchWord(double start,double end,double utteranceStart,double utteranceEnd)
        {
            var (label,conflict,_)=Measure(start,end);
            if(conflict && end-start>=.25)
            {
                double margin=(end-start)*.10;
                var center=Measure(start+margin,end-margin);
                if(center.Full && center.Label.StartsWith("Speaker ",StringComparison.Ordinal))
                    return center.Label;
            }
            if(label=="unknown" && !conflict && utteranceEnd>utteranceStart)
                return InPause((start+end)/2,utteranceStart,utteranceEnd);
            return label;
        }

        internal string Match(double start,double end)=>Measure(start,end).Label;

        (string Label,bool Conflict,bool Full) Measure(double start,double end)
        {
            if(end<=start) return ("unknown",false,false);
            double covered=0,until=start;
            string? label=null;
            bool mixed=false;
            for(int i=FirstCandidate(start);i<turns.Count && turns[i].Start<end;i++)
            {
                var t=turns[i];
                double a=Math.Max(start,t.Start),b=Math.Min(end,t.End);
                if(a>=b) continue;
                bool same=label==t.Label && label!="unknown";
                if(!same && a<until-.02) return ("overlap",true,false);
                if(label!=null && t.Label!=label) mixed=true;
                label=t.Label;
                covered+=Math.Max(0,b-Math.Max(a,until));
                until=Math.Max(until,b);
            }
            if(mixed || label=="unknown") return ("unknown",true,false);
            if(label==null || covered<.5*(end-start)) return ("unknown",false,false);
            return (label,false,covered>=end-start-1e-6);
        }
    }

    internal static string Match(List<Turn> turns,double start,double end)=>new Timeline(turns).Match(start,end);
    internal static string MatchWord(List<Turn> turns,double start,double end)=>new Timeline(turns).MatchWord(start,end,0,0);
    internal static string InPause(List<Turn> turns,double time,double start,double end)=>new Timeline(turns).InPause(time,start,end);
}
