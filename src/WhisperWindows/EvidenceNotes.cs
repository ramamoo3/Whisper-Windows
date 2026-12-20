using System.Text.RegularExpressions;

namespace WhisperWindows;

internal static partial class Notes
{
    internal enum Template { Automatic, Meeting, Podcast, Lecture, Interview, Personal, General }
    internal static readonly string[] Templates=["Automatic","Meeting","Podcast","Lecture","Interview","Personal notes","General"];

    internal static Template Resolve(Template choice,string text)
    {
        if (choice!=Template.Automatic) return choice;
        if (Regex.IsMatch(text,@"(?i)\b(podcast|this episode|our listeners|episode is brought|our viewers|many viewers|subscribe to the channel)\b")) return Template.Podcast;
        if (Regex.IsMatch(text,@"(?i)\b(lecture|today's class|homework)\b")) return Template.Lecture;
        if (Regex.IsMatch(text,@"(?i)\b(interview|our guest)\b")) return Template.Interview;
        if (Regex.IsMatch(text,@"(?i)\b(note to self|remind me)\b")) return Template.Personal;
        return Template.Meeting;
    }

    // Remove only clearly bounded sponsor reads. Keep every word in the transcript.
    internal static List<Passage> FilterAds(List<Passage> source)
    {
        var result=new List<Passage>();
        for(int i=0;i<source.Count;i++)
        {
            var lead=string.Join(" ",source.Skip(i).Take(5).Select(p=>p.Speech));
            // Require a bounded sponsor read. Never filter the stored transcript.
            var intro=Regex.Match(lead,@"(?i)\b(?:click the link|use the link|check out|thanks to|message from)\b.{0,60}?\bour sponsor\b");
            if(intro.Success && intro.Index<source[i].Speech.Length)
            {
                int stop=source.FindIndex(i+1,Math.Min(40,source.Count-i-1),p=>
                    Regex.IsMatch(p.Speech,@"(?i)\b(?:at the link (?:down )?below|link in the description|go to .{1,55}\.(?:org|com|net)|back to (?:the|our) (?:show|episode))\b"));
                if(stop>i)
                {
                    if(intro.Index>0) result.Add(source[i] with {Speech=source[i].Speech[..intro.Index].Trim()});
                    i=stop;
                    continue;
                }
            }
            var start=Regex.Match(lead,@"(?i)\b(?:(?:this|today's) )?(?:episode|podcast) (?:is )?(?:brought to you by|sponsored by)\b");
            if (start.Success && start.Index<source[i].Speech.Length)
            {
                int stop=source.FindIndex(i,Math.Min(36,source.Count-i),p=>
                    Regex.IsMatch(p.Speech,@"(?i)\b(?:visit |go to |use code |head to ).{0,80}(?:\.org|\.com|\.net|discount|off\b)|\bback to (?:the|our) (?:show|episode)\b"));
                if (stop>=0)
                {
                    if (start.Index>0) result.Add(source[i] with {Speech=source[i].Speech[..start.Index].Trim()});
                    i=stop;
                    continue;
                }
            }
            result.Add(source[i]);
        }
        return result;
    }

    // Never combine speakers. Bound individual spans so overlap can advance even
    // for a long imported line without punctuation or whitespace.
    internal static List<Passage> Sections(List<Passage> source)
    {
        List<Passage> result=[];
        foreach(var p in source)
        {
            var text=p.Speech;
            for(int i=0;i<text.Length;)
            {
                int end=Math.Min(i+600,text.Length);
                if(end<text.Length)
                {
                    int space=text.LastIndexOf(' ',end-1,200);
                    if(space>=0) end=space+1;
                    if(char.IsHighSurrogate(text[end-1])) end--;
                }
                result.Add(p with {Speech=text[i..end],Id="E"+(result.Count+1)});
                i=end;
            }
        }
        return result;
    }

    internal static bool Supported(string claim,string evidence,double minimum=.42)
    {
        if (claim.Length is <12 or >360 || claim.IndexOfAny(['\n','\r','<','>','[',']','#','|'])>=0) return false;
        foreach(Match name in Regex.Matches(claim,@"\b[A-Z][a-z]+ (?:[A-Z]\. )?[A-Z][a-z]+\b"))
            if(!evidence.Contains(name.Value,StringComparison.OrdinalIgnoreCase)) return false;
        // Allow common inflections when comparing an abstract to speech.
        static HashSet<string> Roots(string line)=>Terms(line).Select(t=>
            t.Length>5 ? Regex.Replace(t,@"(?:ing|ed|es|s)$","") : t).ToHashSet();
        var terms=Roots(claim);
        var common=terms.Intersect(Roots(evidence)).Count();
        if (common<2 || common<terms.Count*minimum) return false;
        // Distinct examples can share vocabulary. Reject claims whose
        // supporting words are scattered across unrelated sentences.
        var sentences=Regex.Split(evidence,@"(?<=[.?!])\s+");
        if(!sentences.Select((_,i)=>Roots(string.Join(" ",sentences.Skip(i).Take(4))))
             .Any(window=>terms.Intersect(window).Count()>=common*.70)) return false;
        if (Regex.IsMatch(claim,@"(?i)\b(?:invented|created|designed|approved|assigned|agreed|promised|committed) by\b") &&
            !Regex.Matches(claim,@"(?i)\b(?:invented|created|designed|approved|assigned|agreed|promised|committed) by [\p{L}-]+")
                .Any(m=>evidence.Contains(m.Value,StringComparison.OrdinalIgnoreCase))) return false;
        if (Regex.IsMatch(evidence,@"(?i)\b(?:correction|scratch that|no longer|cancelled|canceled|instead of|did not approve|will not|won't)\b")) return false;
        if (Regex.IsMatch(claim,@"(?i)\b(?:agreed|approved|assigned|promised|decided|deadline|committed)\b") &&
            !Regex.IsMatch(evidence,@"(?i)\b(?:agreed|approved|assigned|promised|decided|deadline|committed)\b")) return false;
        foreach(Match m in Regex.Matches(claim,@"\b\d+(?:[.,]\d+)*\b|(?<!^)\b[A-Z][\p{L}-]+\b"))
            if (!Regex.IsMatch(evidence,@"(?i)\b"+Regex.Escape(m.Value)+@"\b")) return false;
        return true;
    }

    private static string Quote(Passage section)
    {
        var pieces=Regex.Split(section.Speech,@"(?<=[.?!])\s+");
        var counts=pieces.SelectMany(p=>Terms(p)).GroupBy(t=>t).ToDictionary(g=>g.Key,g=>g.Count());
        var best=pieces.Where(p=>p.Length is >=28 and <=260 && Regex.IsMatch(p,@"[.!]$"))
            .MaxBy(p=>Terms(p).Sum(t=>Math.Min(counts[t],4)) - p.Length/32.0 -
                (char.IsLower(p[0]) ? 16 : 0) -
                (Regex.IsMatch(p,@"(?i)\b(?:okay|i mean|kind of|sort of|last episode|listen|like,|by the way|we did an episode)\b") ? 7 : 0) -
                (Regex.IsMatch(p,@"(?i)^(?:I |I've |okay|yeah|but |so |like |and |they |that's |we did an episode |the problem |so, |there are |we had |if |this version |have you )") ? 6 : 0));
        return "“"+(best??(section.Speech.Length<=310 ? section.Speech : section.Speech[..300]+"…"))+"”";
    }

    internal static string FollowUps(List<Passage> source,Template kind)
    {
        if(kind is Template.Podcast or Template.Lecture) return "";
        var blocks=new List<string>();
        void Extract(string title,string pattern)
        {
            var rows=new List<string>();
            for(int i=0;i<source.Count;i++)
            {
                var p=source[i];
                var pieces=Regex.Split(p.Speech,@"(?<=[.!?])\s+");
                for(int k=0;k<pieces.Length;k++)
                {
                    var sentence=pieces[k];
                    if (!Regex.IsMatch(sentence,pattern,RegexOptions.IgnoreCase) ||
                        Regex.IsMatch(sentence,@"(?i)\b(?:if|unless|maybe|might|would|could|won't|not|never|no longer|cancelled|canceled|instead of|didn't|haven't|nobody)\b|\?")) continue;
                    string next=k+1<pieces.Length ? pieces[k+1] : i+1<source.Count ? source[i+1].Speech : "";
                    if (Regex.IsMatch(next,@"(?i)^(?:no[, ]|actually|correction|scratch that|cancel that|instead|sorry[, ])")) continue;
                    if(Regex.IsMatch(sentence,@"(?i)\b(?:this|that|it)\.?$") && Terms(sentence).Count<2) continue;
                    rows.Add($"- [{p.Time}] {p.Source} · “{sentence}”");
                }
            }
            if(rows.Count>0) blocks.Add("## "+title+"\n"+string.Join("\n",rows.Distinct()));
        }
        Extract("Introductions to review",@"\b(?:my name is|joining us is|our guest is)\s+\p{L}");
        Extract("Decisions to review",@"\b(?:we (?:have )?(?:decided|agreed|approved)|decision is|it was decided)\b");
        Extract("Action items and reminders",@"\b(?:(?:I|we)(?:['’]ll| will| shall) (?!be\b|see\b|probably\b|consider\b|try\b|need\b)\w+|remind me to|reminder to|action item|assigned to|will (?:send|deliver|review|schedule|submit|prepare|follow up))\b");
        return blocks.Count==0 ? "" : "\n\n"+string.Join("\n\n",blocks);
    }

    // Compare short claims only. Preserve changed numbers and opposite conclusions.
    internal static bool Repeats(string a,string b)
    {
        if(string.Equals(a,b,StringComparison.OrdinalIgnoreCase)) return true;
        static string Facts(string s)=>string.Join(" ",Regex.Matches(s.ToLowerInvariant(),
            @"\b(?:\d+(?:[.,]\d+)?|not|never|no|against|disagree|rejected|approved|cancelled|declined|without)\b"));
        if(Facts(a)!=Facts(b)) return false;
        static HashSet<string> Words(string s)=>Terms(s).Select(x=>
            x.Length>5 ? Regex.Replace(x,@"(?:ing|ed|es|s)$","") : x).ToHashSet();
        var x=Words(a);var y=Words(b);
        int shared=x.Intersect(y).Count();
        return shared>=3 && shared>=Math.Min(x.Count,y.Count)*.65 && shared*2>=Math.Max(x.Count,y.Count);
    }

    private static string Excerpts(List<Passage> source,Template kind,bool failed)
    {
        var quotes=source.Select(Quote).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if(quotes.Count>3) quotes=[quotes[0],quotes[(quotes.Count-1)/2],quotes[^1]];
        var parts=new List<string>();
        var reason=failed ? "Summary unavailable. Check the transcript for missing topics.\n\n" : "";
        parts.Add("## Source excerpts\n\n"+reason+string.Join("\n\n",quotes));
        var follow=FollowUps(source,kind).Split("\n\n",StringSplitOptions.RemoveEmptyEntries);
        foreach(var block in follow)
        {
            if(block.StartsWith("## Action items")) parts.Add(block.Replace("reminders\n","reminders\n\n"));
            else if(block.StartsWith("## Decisions"))
            {
                // Keep explicit decisions even when a model highlights a different topic.
                var decisions=block[(block.IndexOf('\n')+1)..];
                parts.Add("## Decisions to review\n\n"+decisions);
            }
        }
        return string.Join("\n\n",parts);
    }

    // Verify each sentence against the closest source sentences, even if
    // the subject and the result straddle two batching boundaries.
    internal static string? EvidenceFor(string claim,string evidence)
    {
        var terms=Terms(claim);
        if(terms.Count==0) return null;
        var snippets=Regex.Split(evidence,@"(?<=[.?!])\s+|\n")
            .Select((s,i)=>(Text:s,Index:i,Words:Terms(s))).ToList();
        var remaining=terms.ToHashSet();
        var selected=new List<int>();
        while(selected.Count<4 && remaining.Count>0)
        {
            var best=snippets.MaxBy(s=>s.Words.Count(remaining.Contains));
            if(!best.Words.Any(remaining.Contains)) break;
            selected.Add(best.Index);
            remaining.ExceptWith(best.Words);
        }
        if(selected.Count==0) return null;
        var compact=string.Join(" ",selected.Order().Select(i=>snippets[i].Text));
        // Co-occurrence alone cannot establish a motive, a classification or
        // a supplier. A comparison in the source can become a literal example.
        foreach(Match relation in Regex.Matches(claim,
            @"(?i)\b(?:sub(?:set|type) of|in order to|to avoid|(?:like|such as) (?:those |ones )?from)\b"))
            if(!compact.Contains(relation.Value,StringComparison.OrdinalIgnoreCase)) return null;
        // A task being discussed or attempted is not evidence of completion.
        if(Regex.IsMatch(claim,@"(?i)\b(solved|resolved|fixed|successfully|completed|eliminated|prevented)\b") &&
           !Regex.IsMatch(compact,@"(?i)\b(solved|resolved|fixed|successfully|completed|eliminated|prevented|works now|working now)\b")) return null;
        if(Regex.IsMatch(claim,@"(?i)\b(automatically|fully automatic)\b") &&
           !snippets.Any(s=>s.Text.Contains("automatically",StringComparison.OrdinalIgnoreCase) &&
               s.Words.Intersect(terms).Count()>=3)) return null;
        // A recommendation and its reason must occur together. Adjacent
        // speakers can recommend different products for unrelated reasons.
        var advice=Regex.Match(claim,@"(?i)\b(?:recommend(?:s|ed|ing)?|suggest(?:s|ed|ing)?|advis(?:e|es|ed))\b");
        if(advice.Success)
        {
            var subjectTerms=Terms(claim[..advice.Index]);
            var reasonTerms=Terms(claim[(advice.Index+advice.Length)..].Split(',',2)[0]);
            if(!snippets.Any(s=>Regex.IsMatch(s.Text,@"(?i)\b(?:recommend\w*|suggest\w*|advis\w*|should|better|worth)\b")
                && (subjectTerms.Count==0 || s.Words.Overlaps(subjectTerms))
                && (reasonTerms.Count==0 || s.Words.Overlaps(reasonTerms)))) return null;
        }
        // Require a subject and its distinguishing terms to occur together.
        // Two products mentioned in the same paragraph can have different roles.
        var subject=Regex.Match(claim,@"^([A-Z][a-zA-Z0-9-]{2,})\s+(?:[A-Z]+ (?:tool |agent )?)?(?:uses|handles|runs|supports|provides|offers|manages|performs)\b");
        if(subject.Success && !snippets.Any(s=>s.Text.Contains(subject.Groups[1].Value,StringComparison.OrdinalIgnoreCase)
            && s.Words.Intersect(terms).Count()>=Math.Max(2,terms.Count*.55))) return null;
        // The semantic verifier still has to confirm the whole claim. A
        // paraphrase often keeps the subject and changes the verbs.
        if(!Supported(claim,compact,.25)) return null;
        return string.Join(" ",selected.SelectMany(i=>new[]{i-1,i,i+1}).Where(i=>i>=0 && i<snippets.Count)
            .Distinct().Order().Select(i=>snippets[i].Text));
    }

    internal static string LocalProof(string line,string evidence)
    {
        var context=EvidenceFor(line,evidence);
        if(context==null) return "";
        var terms=Terms(line);
        var strongest=Regex.Split(context,@"(?<=[.?!])\s+")
            .OrderByDescending(s=>Terms(s).Intersect(terms).Count()).First();
        return Terms(strongest).Intersect(terms).Count()>=2 ? strongest : "";
    }

    internal static bool VerifiedSentence(string line,string proof,string evidence)
    {
        if(line.Length<12 || line.Contains('“') || line.Contains('"') || evidence.Contains(line,StringComparison.OrdinalIgnoreCase)) return false;
        static string Normalize(string text)=>Regex.Replace(text.ToLowerInvariant().Replace('’','\''),@"[^\p{L}\p{N}']+"," ").Trim();
        var phrase=Normalize(proof);
        if(phrase.Count(c=>c==' ')<3 || !(" "+Normalize(evidence)+" ").Contains(" "+phrase+" ")) return false;
        if(!Terms(line).Overlaps(Terms(phrase))) return false;
        return EvidenceFor(line,evidence)!=null;
    }
}
