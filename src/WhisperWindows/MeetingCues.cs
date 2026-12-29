using System.Text.RegularExpressions;

namespace WhisperWindows;

// People rarely say "Action item:" in a meeting. These rules decide which
// sentences can appear as a decision, task, question or concern. Explicit
// wording is recovered without the model. Looser wording needs the model to
// select the turn and stays marked for the user to confirm. Every result is
// the speaker's own sentence. Nothing here writes or completes a claim.
internal static partial class Notes
{
    internal const string Unconfirmed="suggested";

    private const RegexOptions Loose=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    // Atomic groups, (?>…), never give a word back. Otherwise "Thanks, can you"
    // could reread "Thanks" as a name, and "also say" could read "also" as work.
    private const string Lead=@"^(?>(?:(?:okay|ok|alright|all right|hey|hi|hello|so|yeah|yep|yes|right|and|then|well|great|sure|cool|perfect|fine|good|now|um|uh|oh|also|absolutely|of course|no problem|sounds good|thanks|thank you)[,.!]?\s+)*)";
    // A labelled speaker's name is masked before text reaches the model.
    private const string Name=@"(?:…|\p{Lu}[\p{L}’'\-]+(?: \p{Lu}[\p{L}’'\-]+)?)";
    // The model judges these turns too, so exclude talk about the meeting itself
    // instead of trying to list every kind of work.
    private const string Doing=@"(?!(?:be|say|admit|tell|see|think|guess|bet|assume|imagine|wait|stop|let|leave it|hand (?:it |this |things )?(?:over|back|off)|pass (?:it|this) (?:over|back|on)|turn it over|go (?:first|next|back|around|ahead\b(?! and))|start (?:with|by|off)|skip|jump|move on|get (?:to that|into|started|going|back to)|come back|circle back|take (?:that|questions|a question|any|over from here)|keep (?:it|this) (?:short|brief|quick)|never|always|probably|not|repeat|hear|remember|promise|explain|elaborate|live with|hold on|mute|unmute|have to|need|want|just say|only|really|give you a|remind you|show you|talk (?:about|more))\b)\p{L}+";
    private const string Often=@"(?>(?:also |just |then |go ahead and |quickly |personally |definitely |please |maybe |still |actually )*)";

    private static readonly Regex Settled=new(Lead+@"(?:we(?: have|['’]ve)?(?: all)? (?:agreed|decided|approved) (?:not to |to |that |the |on )|it (?:was|has been) (?:agreed|decided) (?:to |that )|(?:the|our) decision is (?:to |that ))",Loose);
    private static readonly Regex Settling=new(
        @"(?:"+Lead+@"(?:no,? |then |actually,? )?(?:let['’]s|let us) (?:not (?!(?:worry|forget|get|go|waste|rush|kid|panic|jump|assume|pretend)\b)\p{L}+|(?!(?:see|say|look|take a look|talk|move on|get|keep (?:going|moving)|start|begin|hear|jump|dive|wait|pause|go (?:around|back|over|through|on|round)|come back|circle back|be|not|just (?:say|see)|do (?:a )?(?:quick|round)|give|have|take (?:five|a |this|that)|turn|switch gears|quickly|discuss|review|revisit|check|think|hope|face|assume|pretend|wrap|finish|leave it there|pick this)\b)\p{L}+))"+
        @"|\bwe(?:['’]re| are) (?:all )?(?:not )?(?:going|sticking|moving forward|moving ahead|proceeding|staying|happy) with\b"+
        @"|\bwe(?:['’]re| are) (?:not )?(?:doing|dropping|cutting|cancell?ing|postponing|delaying|pushing|keeping|launching|shipping|skipping|freezing|moving|holding|using|killing|ending|scrapping|retiring|removing|closing|switching|replacing|cancelling)\b"+
        @"|\bwe(?:['’]ll| will| won['’]t) (?:go with|go ahead|ship|launch|use|keep|delay|postpone|move|stop|switch|drop|adopt|cancel|hold|proceed|stick|stay|do|cap|limit|skip|push|cut|freeze|start|require|offer|run|put|leave|pay|order|open|close|pick|take|allow|only)\b"+
        @"|\b(?:that|it|this)(?:['’]s| is) (?:settled|decided|agreed|approved|final)\b"+
        @"|\b(?:is|are) (?:approved|settled|agreed|decided)\b|\bwe(?:['’]ve| have) (?:agreed|decided|settled)\b|\bwe(?:['’]re| are) (?:all )?agreed\b|\bdecision(?: is|:)"+
        @"|\bit is,? then\b|"+Lead+@"(?<=\bthen,? )it['’]s\b",Loose);
    // A chair often settles a point with "Okay, so the release moves to Friday."
    // Opening words alone prove little, so skip feedback and changes of topic.
    private static readonly Regex Ruling=new(
        @"^(?:okay|ok|alright|all right|right|good|fine|great|perfect|agreed|done|deal|no)[,.]? (?>(?:(?:so|then|and|well|in that case),? )*)(?!\p{L}+,|(?:I|you|he|she|who|what|when|where|why|how|which|is|are|do|does|did|can|could|would|should|any|anyone|anybody|anything|next|thanks|thank|moving|let|got|cool|now|one more|last|first|just|sorry|yeah|yes|no|sure|good|great|that|this|it|they|there|because|but|if|maybe|not|never|on to|over to|back to|see|bye|hello|hi|morning|nice|sounds|makes|fair|understood|noted|hold|wait|please|everyone|everybody|enough)\b)(?=(?:\S+ ){3})",Loose);

    private static readonly Regex Assigned=new(Lead+@"(?:action item:|remind me to |reminder to )",Loose);
    private static readonly Regex Promise=new(@"\bI(?:['’]ll| will| shall|['’]m going to| am going to) "+Often+Doing+@"\b",Loose);
    // "I'm seeing them Thursday" or "I can do it tomorrow" is a plan only
    // because it has a date.
    private static readonly Regex Planned=new(@"\bI can "+Often+Doing+@"\b|\bI(?:['’]m| am) (?!going to\b|being\b|thinking\b|hoping\b|trying\b|wondering\b|assuming\b|talking\b|looking forward\b|saying\b|leaving\b|losing\b)\p{L}+ing\b",Loose);
    private static readonly Regex TeamTask=new(@"\bwe(?:['’]ll| will) "+Often+Doing+@"\b|\b(?:we|someone|somebody|one of us|one of you) (?>(?:also |still |really )?)(?:need|needs|have|has) to "+Often+Doing+@"\b",Loose);
    // Names keep their capital letters, so these three stay case-sensitive.
    private const string NotName=@"(?!(?:Thanks|Thank|Perfect|Cool|Alright|All|Also|Good|Now|Um|Uh|Oh|Hey|Hi|Hello|Fine|Absolutely|Definitely|Sorry|Please|Actually|Maybe|Just|According|Welcome|In|On|At|For|From|With|As|After|Before|Because|While|Once|Since|Not|Next|First|Last|Finally|Is|Are|Do|Does|Did|Have|Has|Should|Here|Some|Any|Every|Each|Both|Most|One|Two|Three|Everything|Ich|Er|Sie|Wir|Ihr|Man|Es|Das|Die|Der|I|It|He|She|We|You|They|This|That|These|Those|There|Who|What|Which|Where|When|Why|How|The|A|An|And|But|Or|So|If|Then|Okay|Ok|Yeah|Yes|No|Sure|Well|Right|Great|Everyone|Everybody|Someone|Somebody|Anyone|Nobody|People|Nothing|Something|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday|Sunday|January|February|March|April|May|June|July|August|September|October|November|December|Can|Could|Will|Would|Let|Let's|Let’s|Action|Our|My|Your|His|Her|Their|Its)\b)";
    private static readonly Regex Named=new(@"(?:^|(?<=[\s,]))"+NotName+@"(?<name>"+Name+@")(?:['’]ll| will| is going to|['’]s going to| can) "+Often+Doing+@"\b",RegexOptions.CultureInvariant);
    // Someone can be asked by name, or simply with "can you".
    private const string Ask=@"(?:(?i:can|could|will|would) (?>your team|you guys|you two|you both|you|someone|somebody|one of you) (?>(?:please |maybe |also |just |possibly |at least )*)"+Doing+@"|(?i:I need you to|I['’]ll need you|I['’]d like you to|I want you to|I['’]d love you to|(?:would|do) you mind|(?:if you|if your team|you|your team) could|please|you['’]ll|you will|you can|you need to|you should|(?:that|this)(?: one)?(?:['’]s| is) (?:yours|on you|one for you)|over to you)\b)";
    private static readonly Regex Asked=new(@"^(?i:"+Lead[1..]+@")"+NotName+@"(?<name>"+Name+@"),? (?:(?i:and|so|then|maybe|I think|I guess|I know you['’]re busy,? but),? )*"+Ask+@"|"+Ask+@"\b[^?.!]*, "+NotName+@"(?<name2>"+Name+@")[?.!]?$|\b(?i:can|could|will|would) (?>your team|you guys|you two|you both|you|someone|somebody|one of you) (?>(?:please |maybe |also |just |possibly |at least )*)"+Doing+@"\b[^.!]*\?$|\b(?i:I need you to|I['’]d like you to|I want you to|I['’]ll need you (?:on|to|at|for))\b",RegexOptions.CultureInvariant);
    private static readonly Regex Delegated=new(@"(?:(?i:let['’]s have|let['’]s get|can we have|can we get|I['’]d like|I want|I need)) "+NotName+@"(?<name>"+Name+@") (?:to )?"+Doing+@"\b",RegexOptions.CultureInvariant);

    private static readonly Regex Unresolved=new(@"\b(?:open question|still (?:unresolved|unclear|undecided)|need to clarify|to be decided|haven['’]t (?:decided|figured out|settled))\b",Loose);
    private static readonly Regex Smalltalk=new(Lead+@"(?:can (?:you|everyone|everybody|people|we) (?:all )?(?:hear|see)|is (?:everyone|everybody|this thing)|are (?:you|we) (?:there|ready|all here|recording)|how (?:are|is|was) (?:you|your|everyone)|any (?:other |more )?questions|does (?:that|this) (?:make sense|work)|(?:does )?anyone else|(?:is )?anything else|sorry|what['’]s up|you know|right|really|who['’]s (?:here|next|on)|shall we|should we (?:move on|start|get started)|can you repeat|what did you say|what was that)\b",Loose);
    private static readonly Regex Opposed=new(Lead+@"(?:I|we) (?:disagree|object|oppose)\b",Loose);
    private static readonly Regex Worried=new(
        @"\bI (?:strongly |really |completely |respectfully |have to )?(?:disagree|object|oppose)\b|\bI (?:really )?(?:do not|don['’]t) (?:think (?:that|this|it|we|the|you)|agree|like|love|support|believe|buy|see how|want us)\b"+
        @"|\bI(?:['’]m| am) (?:still |really |a (?:little|bit) |a little bit |pretty |very |quite )?(?:not (?:\p{L}+ )?(?:comfortable|convinced|sold|happy|in favou?r|okay|ok|a fan|sure (?:about|that|we|this|it))|against|concerned|worried|nervous|uncomfortable|uneasy|opposed|skeptical|sceptical)\b"+
        @"|\b(?:concern|worry|objection|problem|issue|trouble|risk) (?:is|here|with|about|there|for)\b|(?:['’]s| is| are|['’]re) (?:\p{L}+ )?(?:a |an )?(?:\p{L}+ )?(?:problem|risk|worry|concern|mistake|dealbreaker|bad idea|terrible idea|risky|non-starter)\b"+
        @"|\bI(?:['’]d| would) (?:\p{L}+ )?(?:push back|be (?:\p{L}+ )?(?:careful|wary|nervous|worried)|argue against|rather not|hate)\b|\bI have (?:a |some |serious |real )*(?:concerns?|reservations|doubts|a problem)\b"+
        @"|\b(?:would|will|['’]ll|['’]d) (?:\p{L}+ )?(?:break|kill|ruin|hurt|block|backfire|upset|never)\b|\btoo (?:risky|tight|expensive|aggressive|late|soon|much|early|short|long|many|few|big|fast)\b|\b(?:can['’]t|cannot) (?:afford|risk|expect|ask)\b",Loose);

    // Finished, conditional and withdrawn work is not an outcome. "Decided not
    // to renew" is a real decision, so its own negation doesn't count here.
    private static readonly Regex Refusal=new(@"\b(?:decided|agreed|decision is) not to\b|\blet['’]s not\b|\bwe(?: won['’]t| are not|['’]re not) ",Loose);
    // "I'll ask whether that would work" is still a definite task.
    private static readonly Regex Inquiry=new(@"\b(?:see|check|ask(?: \p{L}+)?|find out|figure out|confirm|test|look at) (?:if|whether)\b.*",Loose);
    private static bool Doubtful(string sentence)=>Regex.IsMatch(Inquiry.Replace(Refusal.Replace(sentence," ")," "),Uncertain);
    // Things people do during the call are not tasks to follow up.
    private static readonly Regex Housekeeping=new(@"\b(?:my|the|this|your) (?:screen|slides?|chat|camera|mic|microphone|window|tab)\b|\bin (?:a|one) (?:second|sec|minute|moment|bit)\b|\b(?:right|real) (?:now|quick)\b|\bin the chat\b",Loose);
    private static readonly Regex Withdrawn=new(@"\b(?:cancelled|canceled|completed|withdrawn|already (?:did|done|sent|finished|fixed|booked)|scratch that|never mind|nevermind|just kidding|joking|in theory|hypothetically|used to|last (?:week|month|year|time)|back when)\b",Loose);
    // "No owner yet" and "No later than Friday" describe the task.
    private static readonly Regex Denied=new(@"^(?:um,? |uh,? |oh,? |well,? |yeah,? )?(?:no(?=[,.!?;]|$| (?:don['’]t|do not|not|we|I|you|he|she|they|it|that|let['’]s|wait|stop|actually|sorry|need|longer|way|thanks|scratch|cancel|forget|leave)\b)|nope\b|actually\b|correction\b|scratch that\b|cancel that\b|instead\b|sorry\b|disregard that\b|never ?mind\b|hold on\b|wait\b|I can['’]t\b|we can['’]t\b|not (?:really|yet)\b|don['’]t\b|no need\b|you don['’]t (?:need|have)\b|(?:that|it)(?:['’]s| is| was) already\b|on second thought\b|I (?:already|just) (?:did|sent|finished)\b|already (?:did|done|sent)\b)",Loose);
    private static readonly Regex Accepted=new(@"^(?:um,? |uh,? |oh,? )?(?:yes|yeah|yep|yup|sure|will do|of course|absolutely|no problem|happy to|on it|got it|I(?:['’]ll| will| can)|okay|ok|sounds good|done|consider it done|definitely)\b",Loose);
    private static readonly Regex Due=new(@"\b(?:by |before |due |on |for )?(?<due>(?:(?:next|this|end of(?: the)?|first thing) )?(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday|tomorrow(?: morning| afternoon)?|tonight|today|noon|midnight|eod|eow|end of (?:the )?(?:day|week|month|quarter|year)|next (?:week|month|quarter)|this (?:week|month|quarter|afternoon|evening|morning)|the \d{1,2}(?:st|nd|rd|th)|(?:january|february|march|april|june|july|august|september|october|november|december|may)(?: the)? \d{1,2}(?:st|nd|rd|th)?))\b",Loose);

    internal static string[] Sentences(string speech)=>Regex.Split(speech,@"(?<=[.!?])\s+");

    // Returns null, "explicit" or "suggested" for one sentence in a category.
    private static string? Strength(string sentence,string category)
    {
        string s=sentence.Trim();
        if(s.Length is <10 or >300 || s.IndexOfAny(['<','>','[',']','#','|'])>=0 || Terms(s).Count<2) return null;
        if(category=="open_questions")
        {
            if(Unresolved.IsMatch(s)) return "explicit";
            return s.EndsWith('?') && s.Length>=22 && !Smalltalk.IsMatch(s) && !Requested(s) ? Unconfirmed : null;
        }
        if(category=="dissent")
        {
            if(s.EndsWith('?')) return null;
            return Opposed.IsMatch(s) ? "explicit" : Worried.IsMatch(s) ? Unconfirmed : null;
        }
        if(Withdrawn.IsMatch(s)) return null;
        if(category=="decisions")
            return Doubtful(s) ? null : Settled.IsMatch(s) ? "explicit" : Settling.IsMatch(s) || Ruling.IsMatch(s) ? Unconfirmed : null;
        if(Housekeeping.IsMatch(s) && DueDate(s)==null) return null;
        // "Can you send it?" is polite wording for a request, not a doubt.
        if(Requested(s)) return Unconfirmed;
        if(Doubtful(s)) return null;
        if(Assigned.IsMatch(s)) return "explicit";
        return Promise.IsMatch(s) || Named.IsMatch(s) || TeamTask.IsMatch(s) || Planned.IsMatch(s) && DueDate(s)!=null ? Unconfirmed : null;
    }

    private static bool Requested(string sentence)=>(Asked.IsMatch(sentence) || Delegated.IsMatch(sentence)) &&
        !Regex.IsMatch(sentence,@"(?i)\b(?:unless|never|hear me|see my)\b|\bif (?!you could|your team could)");

    // The first usable sentence of each strength, with its reply considered.
    // A correction by anyone in the next breath cancels it.
    internal static IEnumerable<Fact> Candidates(List<Passage> spans,int index,string category)
    {
        var turn=spans[index];
        if(turn.Speaker=="S_OVERLAP") yield break;
        var sentences=Sentences(turn.Speech);
        for(int i=0;i<sentences.Length;i++)
        {
            var sentence=sentences[i].Trim();
            // Trailing dots are a cut-off thought. A masked name also uses
            // one ellipsis and is restored when the note is rendered.
            if(sentence.Contains("...") || sentence.Contains('…') && turn.Original==null) continue;
            var strength=Strength(sentence,category);
            if(strength==null) continue;
            bool last=i+1==sentences.Length;
            string next=!last ? sentences[i+1] : index+1<spans.Count ? spans[index+1].Speech : "";
            if(category is "decisions" or "action_items" && (Denied.IsMatch(next) || Withdrawn.IsMatch(Sentences(next)[0]) && Terms(next).Count<4)) continue;
            string? owner=null,status=strength=="explicit" ? category=="decisions" ? "agreed" : null : Unconfirmed;
            string[] evidence=[turn.Id];
            if(category=="action_items")
            {
                if((Promise.IsMatch(sentence) || Planned.IsMatch(sentence)) && !Requested(sentence))
                    owner=Regex.IsMatch(turn.Speaker,@"^S\d+$") ? turn.Speaker : null;
                else if(last && Requested(sentence) && index+1<spans.Count && spans[index+1] is var reply &&
                    reply.Speaker!=turn.Speaker && Regex.IsMatch(reply.Speaker,@"^S\d+$") && Accepted.IsMatch(reply.Speech))
                {
                    owner=reply.Speaker;
                    evidence=[turn.Id,reply.Id];
                }
            }
            yield return new("",category,sentence,evidence,status,owner,
                category=="action_items" ? DueDate(sentence) : null);
        }
    }

    // Prefer an explicit "by Friday" to a date that only describes the work.
    private static string? DueDate(string sentence)
    {
        var dates=Due.Matches(sentence).Where(m=>DueIn(sentence,m.Groups["due"].Value)).ToArray();
        var match=dates.FirstOrDefault(m=>Regex.IsMatch(m.Value,@"(?i)^(?:by|before|due) ")) ?? dates.LastOrDefault();
        return match?.Groups["due"].Value;
    }

    // Add what was said outright, even if a small model skipped the turn. "We
    // decided to drive" can be small talk, so a skipped decision needs confirming.
    // The caller still checks later reversals across the whole meeting.
    private static void RecoverExplicit(List<Fact> facts,List<Passage> spans)
    {
        for(int i=0;i<spans.Count;i++)
        foreach(var category in new[]{"decisions","action_items","open_questions","dissent"})
        foreach(var item in Candidates(spans,i,category))
            if(item.Status!=Unconfirmed && !Retracted(item,spans) && !Covered(facts,item))
                facts.Add(category=="decisions" ? item with {Status=Unconfirmed} : item);
    }

    private static bool Covered(List<Fact> facts,Fact item)=>facts.Any(f=>f.Category==item.Category &&
        (f.Text.Equals(item.Text,StringComparison.OrdinalIgnoreCase) && !item.Text.Contains('…') || f.Evidence.Intersect(item.Evidence).Any() &&
            (f.Text.Contains(item.Text,StringComparison.OrdinalIgnoreCase) ||
             item.Text.Contains(f.Text,StringComparison.OrdinalIgnoreCase) || Repeats(f.Text,item.Text))));

    // Name the person a sentence gives the work to. Never guess from context.
    private static string? NamedOwner(string sentence)
    {
        // "Remind me to ask Sam" is the speaker's own task.
        if(Regex.IsMatch(sentence,"(?i)"+Lead+@"(?:remind me|reminder) to ")) return null;
        foreach(var rule in new[]{Asked,Delegated,Named})
        {
            var match=rule.Match(sentence);
            if(!match.Success) continue;
            var name=match.Groups["name"].Success ? match.Groups["name"].Value : match.Groups["name2"].Value;
            if(name.Length>1 && !name.Contains('…')) return name;
        }
        return null;
    }
}
