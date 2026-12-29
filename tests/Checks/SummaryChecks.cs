using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using WhisperWindows;

internal static class SummaryChecks
{
    private static readonly string Model=LocalSummary.Downloads[0].Name;
    internal static readonly string Fixture="# Notes\r\n"+Notes.Divider+string.Join("\r\n",
        Enumerable.Range(1,30).Select(i=>$"[00:00:{i:00}] PC · {i switch {1=>"Avery Quinn",2=>"River Jones",3=>"Morgan Lee",_=>"Avery Quinn"}}: "+
            (i switch {
                1=>"We agreed to launch the calendar.",
                2=>"I will prepare the report by Friday.",
                3=>"Action item: check the schedule. No owner yet.",
                4=>"I disagree with the budget.",
                5=>"Avery Quinn asked River Jones and Morgan Lee about 50 tickets.",
                12=>"We proposed a security review.",
                13=>"We agreed to the security review.",
                29=>"We reversed the decision to launch the calendar.",
                _=>$"The team reviewed example number {i}."
            })));

    internal static HttpResponseMessage Tokens(int count) =>
        new(HttpStatusCode.OK) {Content=JsonContent.Create(new {tokens=new int[count]})};

    private sealed class Stub(string mode,CancellationTokenSource cancel) : HttpMessageHandler
    {
        internal List<string> Payloads=[];
        internal List<string> Maps=[];
        internal int BoundedMaps;
        internal List<string> Reductions=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var raw=await request.Content!.ReadAsStringAsync(token);
            Payloads.Add(raw);
            using var doc=JsonDocument.Parse(raw);
            var root=doc.RootElement;
            if(request.RequestUri!.AbsolutePath=="/tokenize")
            {
                var content=root.GetProperty("content").GetString()!;
                // Simulate a high token cost per turn to force cuts at E12 and E23.
                if(content.StartsWith("[E")) return Tokens(410*content.Split('\n').Length);
                if(content.StartsWith("{")) return Tokens((mode=="recursive"?1500:100)*content.Split('\n').Length);
                return Tokens(900);
            }
            var input=root.GetProperty("messages")[1].GetProperty("content").GetString()!;
            var format=root.GetProperty("response_format");
            var schema=format.GetProperty("json_schema");
            if(format.GetProperty("type").GetString()!="json_schema" || !schema.GetProperty("strict").GetBoolean() ||
               root.GetProperty("temperature").GetDouble()!=0) throw new Exception("Expected strict deterministic generation.");
            if(mode=="cancel") { cancel.Cancel(); token.ThrowIfCancellationRequested(); }
            if(mode=="timeout") throw new TaskCanceledException();
            string answer;
            if(schema.GetProperty("name").GetString()=="meeting_section")
            {
                Maps.Add(input);
                var fields=schema.GetProperty("schema").GetProperty("properties");
                var keys=fields.GetProperty("main").GetProperty("enum").EnumerateArray().Select(x=>x.GetString()!).ToArray();
                if(keys.Any(id=>id!="skip" && !input.Contains($"[{id}]"))) throw new Exception("Invalid section ids");
                // Leave every list empty. Explicit outcomes must survive a model
                // that overlooks them.
                answer=JsonSerializer.Serialize(fields.EnumerateObject().ToDictionary(field=>field.Name,field=>(object)(
                    field.Name=="main" ? mode=="bad-id" && Maps.Count==2 ? "E999" : keys[0] :
                    field.Name=="detail" ? keys[1] : Array.Empty<string>())));
            }
            else if(schema.GetProperty("name").GetString()=="meeting_brief")
            {
                Reductions.Add(input);
                var keys=schema.GetProperty("schema").GetProperty("properties").GetProperty("first")
                    .GetProperty("enum").EnumerateArray().Select(x=>x.GetString()!).ToArray();
                answer=JsonSerializer.Serialize(new {first=keys[0],second=keys[^1],
                    sentence1="The calendar was approved by Ivan Smith.",sentence2="There are 981 new tickets."});
            }
            else if(schema.GetProperty("name").GetString()=="listening_digest")
            {
                Maps.Add(input);
                var choices=schema.GetProperty("schema").GetProperty("properties").EnumerateObject();
                answer=JsonSerializer.Serialize(choices.ToDictionary(item=>item.Name,item=>
                    item.Value.GetProperty("enum")[0].GetString()));
            }
            else if(schema.GetProperty("name").GetString()=="extract")
            {
                Maps.Add(input);
                var fields=schema.GetProperty("schema").GetProperty("properties");
                if(fields.GetProperty("topics").TryGetProperty("maxItems",out var topicsLimit))
                {
                    var topic=fields.GetProperty("topics").GetProperty("items").GetProperty("properties");
                    if(topicsLimit.GetInt32()!=3 || fields.GetProperty("action_items").GetProperty("maxItems").GetInt32()!=4 ||
                        fields.GetProperty("key_numbers_and_entities").GetProperty("maxItems").GetInt32()!=2 ||
                        topic.GetProperty("text").GetProperty("maxLength").GetInt32()>180 ||
                        topic.GetProperty("evidence_ids").GetProperty("maxItems").GetInt32()!=3)
                        throw new Exception("Long meeting extraction must bound each list and its evidence");
                    BoundedMaps++;
                }
                if(mode=="length" && Maps.Count==1)
                    return new(HttpStatusCode.OK) {Content=JsonContent.Create(new {choices=new[]{
                        new {finish_reason="length",message=new {content="{\"topics\":["}}}})};
                List<object> decisions=[],actions=[],dissent=[],topics=[];
                if(input.Contains("[E1]"))
                {
                    decisions.Add(new {text="launch the calendar",status="agreed",owner_id=(string?)null,deadline=(string?)null,evidence_ids=new[]{"E1"}});
                    if(mode!="omitted") actions.Add(new {task="prepare the report",owner_id="S2",deadline="Friday",evidence_ids=new[]{"E2"}});
                    actions.Add(new {task="check the schedule",owner_id=(string?)null,deadline=(string?)null,evidence_ids=new[]{"E3"}});
                    dissent.Add(new {text="I disagree with the budget.",evidence_ids=new[]{"E4"}});
                    topics.Add(new {text="Invalid reference",evidence_ids=new[]{"E999"}});
                    topics.Add(new {text="The team reviewed 500 tickets.",evidence_ids=new[]{"E5"}});
                }
                if(input.Contains("[E12]") && input.Contains("[E13]"))
                    decisions.Add(new {text="security review",status="agreed",owner_id=(string?)null,deadline=(string?)null,evidence_ids=new[]{"E12","E13"}});
                if(input.Contains("[E29]"))
                    decisions.Add(new {text="launch the calendar",status="reversed",owner_id=(string?)null,deadline=(string?)null,evidence_ids=new[]{"E29"}});
                answer=JsonSerializer.Serialize(new {topics,decisions,action_items=actions,open_questions=Array.Empty<object>(),
                    dissent,key_numbers_and_entities=Array.Empty<object>()});
            }
            else
            {
                Reductions.Add(input);
                // Deliberately omit dissent and return both conflicting decisions.
                var ids=input.Split('\n').Select(line=>JsonSerializer.Deserialize<JsonElement>(line).GetProperty("id").GetString()!).ToArray();
                var keep=mode=="recursive" && ids.Length==3 ? new[]{ids.Contains("F1")?"F1":ids.Last()} : ids.Where(id=>id!="F4").ToArray();
                answer=JsonSerializer.Serialize(new {keep,supersedes=new[]{new {earlier="F1",later="F6"}}});
            }
            return new(HttpStatusCode.OK) {Content=JsonContent.Create(new {choices=new[]{
                new {finish_reason="stop",message=new {content=mode=="malformed"?"{":answer}}}})};
        }
    }

    internal static async Task Run(string folder,Action<bool,string> check)
    {
        foreach(bool cancel in new[]{true,false})
        {
            using var pending=new CancellationTokenSource();
            var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Checks.exe"))
                {UseShellExecute=false,CreateNoWindow=true,ArgumentList={"--summary-child"}};
            Process? monitor=null;
            try
            {
                await using var child=new LocalSummary.ServerLifetime(info,pending.Token);
                monitor=Process.GetProcessById(child.Child.Id);
                check(!monitor.HasExited,"started isolated summary test process");
                if(cancel) pending.Cancel();
                else throw new InvalidDataException("Simulated generation failure.");
            }
            catch(InvalidDataException) when(!cancel) { }
            using(monitor) check(monitor?.HasExited==true,"summary child exited on "+(cancel?"cancel":"exception"));
        }
        var file=Path.Combine(folder,"summary-regression.md");
        var previous=Notes.PrivateClient.Value;
        string? baseline=null;
        try
        {
            CheckEvidence(check);
            await CheckShortNotes(file,check);
            await CheckLongTalk(file,check);
            await CheckLongMeeting(file,check);
            foreach(string mode in new[]{"normal","repeat","recursive","omitted","length","malformed","timeout","cancel"})
            {
                using var cancel=new CancellationTokenSource();
                var stub=new Stub(mode,cancel);
                using var http=new HttpClient(stub){BaseAddress=new Uri("http://localhost/v1/")};
                Notes.PrivateClient.Value=http;
                await File.WriteAllTextAsync(file,Fixture);
                bool generated=await Notes.Summarize(file,Model,cancel.Token,Notes.Template.Meeting);
                var saved=await File.ReadAllTextAsync(file);
                var draft=saved.Split(Notes.Divider)[0];
                check(saved.EndsWith(Fixture[Fixture.IndexOf(Notes.Divider)..],StringComparison.Ordinal),mode+" preserves raw transcript");
                check(stub.Payloads.Count>0 && !stub.Payloads.Any(x=>Regex.IsMatch(x,"Avery|Quinn|River Jones|Morgan Lee",RegexOptions.IgnoreCase)),
                    mode+" excludes manual names from all HTTP payloads");
                if(mode is "malformed" or "timeout" or "cancel")
                {
                    check(!generated && draft.Contains("## Source excerpts") && !draft.Contains("## Summary"),mode+" recovers with excerpts");
                    continue;
                }
                check(Regex.IsMatch(saved,@"(?s)## Attendees.*Avery Quinn.*## Summary.*## Key discussion points.*## Action items.*## Transcript"),
                    mode+" orders attendees, summary, topics, tasks and transcript");
                check(generated && draft.Contains("Owner: PC · River Jones") && draft.Contains("check the schedule · Owner: Unassigned"),
                    mode+" restores local names and preserves unassigned tasks");
                check(stub.BoundedMaps==stub.Maps.Count,mode+" constrains repeated figures, quotes and citations per section");
                check(stub.Maps.Count==(mode=="length"?5:3) && stub.Maps[0].Contains("[E1] S1:") && stub.Maps[0].Contains("[E2] S2:") &&
                    stub.Maps[0].Contains("[E3] S3:") && stub.Maps[0].Contains("[E12]") && stub.Maps[^2].StartsWith("[E12]") &&
                    stub.Maps[^1].Contains("[E29]"),mode+" routes three speakers with overlap");
                check(stub.Reductions.Count==(mode=="recursive"?3:1) && (mode=="omitted" || stub.Reductions[0].Contains("\"owner_id\":\"S2\"")) &&
                    stub.Reductions[0].Contains("\"owner_id\":null") && stub.Reductions.All(x=>!x.Contains("E999") && !x.Contains("500 tickets")),
                    mode+" reduces only supported evidence");
                check(draft.Contains("**reversed** · launch the calendar") && !draft.Contains("**agreed** · launch the calendar") &&
                    draft.Contains("I disagree with the budget") && Regex.Matches(draft,"security review").Count==1,
                    mode+" resolves late reversal and retains dissent and boundary decision");
                baseline??=saved;
                check(saved==baseline,mode+" deterministic Markdown");
            }
        }
        finally { Notes.PrivateClient.Value=previous; File.Delete(file); }
    }

    private static async Task CheckLongMeeting(string file,Action<bool,string> check)
    {
        var source=Fixture+"\r\n"+string.Join("\r\n",Enumerable.Range(31,25).Select(i=>
            $"[00:00:{i}] PC · Avery Quinn: The team reviewed evidence number {i} from the overnight test."));
        using var pending=new CancellationTokenSource();
        var handler=new Stub("meeting",pending);
        using var client=new HttpClient(handler){BaseAddress=new Uri("http://localhost/v1/")};
        Notes.PrivateClient.Value=client;
        await File.WriteAllTextAsync(file,source);
        await Notes.Summarize(file,"",default,Notes.Template.Meeting,true);
        bool success=await Notes.Summarize(file,Model,default,Notes.Template.Meeting);
        var saved=await File.ReadAllTextAsync(file);
        var recap=Notes.Recap(saved);
        check(success && handler.Maps.Count==5 && handler.Reductions.Count==1 &&
            Enumerable.Range(1,55).All(i=>handler.Maps.Count(m=>m.Contains($"[E{i}]"))==1) &&
            saved.EndsWith(source[source.IndexOf(Notes.Divider)..],StringComparison.Ordinal),
            "long meeting covers every source turn once and retains transcript bytes");
        check(!recap.Contains("981") && !recap.Contains("Ivan Smith") && recap.Contains("overnight test") &&
            !recap.Contains("agreed to launch") && recap.Contains("reversed") && recap.Contains("Friday") &&
            recap.Contains("check the schedule") && recap.Contains("disagree"),"long meeting keeps cited evidence and a later reversal");
        var bad=new Stub("bad-id",pending);
        using var other=new HttpClient(bad){BaseAddress=new Uri("http://localhost/v1/")};
        Notes.PrivateClient.Value=other;
        try { await Notes.Summarize(file,Model,default,Notes.Template.Meeting); throw new Exception("Invalid section saved"); }
        catch(IOException) { }
        check(bad.Maps.Count==2 && bad.Reductions.Count==0 && saved==await File.ReadAllTextAsync(file),
            "out-of-section reference stops generation immediately and preserves prior draft");
    }

    private static async Task CheckLongTalk(string file,Action<bool,string> check)
    {
        string source="# Recording"+Notes.Divider+string.Join("\n",Enumerable.Range(1,54).Select(i=>
            $"[00:00:{i:00}] File · Speaker 1: "+(i switch
            {
                2=>"Thanks for watching and please subscribe to our channel.",
                18=>"Use code SCHOOL for an exclusive discount from our sponsor.",
                _=>$"Portable laptops in campus study {i} offer several hours of battery life."
            })));
        await File.WriteAllTextAsync(file,source);
        using var cancel=new CancellationTokenSource();
        var handler=new Stub("digest",cancel);
        using var client=new HttpClient(handler){BaseAddress=new Uri("http://localhost/v1/")};
        Notes.PrivateClient.Value=client;
        var generated=await Notes.Summarize(file,Model,default,Notes.Template.Lecture);
        var saved=await File.ReadAllTextAsync(file);
        string recap=Notes.Recap(saved);
        check(generated && handler.Maps.Count==1 && !handler.Maps[0].Contains("subscribe") && !handler.Maps[0].Contains("SCHOOL"),
            "bounded lecture digest excludes promotional sentences");
        check(recap.Contains("“Portable laptops") && !recap.Contains("Action items") &&
            saved.EndsWith(source[source.IndexOf(Notes.Divider)..]) && Regex.Matches(saved,@"\[E\d+ 00:").Count==3,
            "lecture digest uses one exact linked quote per selected section");
        await File.WriteAllTextAsync(file,Fixture);
        await Notes.Summarize(file,"",default,Notes.Template.Meeting,true);
        var excerpts=Notes.Recap(await File.ReadAllTextAsync(file));
        check(excerpts.Contains("reversed the decision") && !excerpts.Contains("agreed to launch the calendar"),
            "early highlights avoid presenting a superseded decision as current");
    }

    private static void CheckEvidence(Action<bool,string> check)
    {
        const string disagreement="""
            [00:00:01] Mic · Speaker 1: Do not approve the final project budget.
            [00:00:02] PC · Speaker 1: Approve the final project budget.
            [00:00:12] Mic · Speaker 1: Please issue the final invoice for 100 dollars.
            [00:00:12] PC · Speaker 1: Please issue the final invoice.
            """;
        check(Notes.ReadableTranscript(disagreement).Contains("PC · Speaker 1: Approve the final project budget.") &&
            Notes.WithoutEcho(disagreement).Count(r=>r.Source=="PC")==2,
            "retain PC statements matching only the tail of a denial or the start of a longer mic turn");
        const string splitEcho="""
            [00:00:01] Mic · Speaker 1: We can deliver
            [00:00:02] PC · Speaker 1: We can
            [00:00:03] PC · Speaker 1: deliver the
            [00:00:04] Mic · Speaker 1: the report on Friday.
            [00:00:05] PC · Speaker 1: report on Friday.
            """;
        check(Notes.WithoutEcho(splitEcho).Select(r=>r.Source).SequenceEqual(["Mic","Mic"]),
            "remove exact playback echo split differently across multiple turns on both sources");

        const string approved="The launch is approved.", denied="The launch is not approved.";
        check(!Notes.Supported(approved,denied) && !Notes.Supported(denied,approved) &&
            Notes.EvidenceFor(approved,denied)==null && Notes.EvidenceFor(denied,approved)==null &&
            Notes.EvidenceFor(approved,"The launch isn't approved.")==null &&
            Notes.EvidenceFor(approved,"The launch is approved if the checks pass.")==null &&
            Notes.EvidenceFor(denied,"The launch is not approved by our team.")!=null,
            "reject paraphrases that reverse a denial or drop a condition while retaining negative evidence");
        var qualified=Notes.Sections(Notes.Passages("""
            [00:00:01] Mic · Speaker 1: It is not true that the launch is approved.
            [00:00:06] PC · Speaker 1: The design is approved if the checks pass.
            [00:00:11] Mic · Speaker 1: The report is approved. The invoice is not approved.
            """));
        var topics=Notes.ParseReply("""
            {"topics":[
                {"text":"The launch is approved.","evidence_ids":["E1"]},
                {"text":"The design is approved","evidence_ids":["E2"]},
                {"text":"The report is approved.","evidence_ids":["E3"]}],
             "action_items":[],"decisions":[],"open_questions":[],"dissent":[],"key_numbers_and_entities":[]}
            """);
        check(Notes.ReadFacts(topics,qualified.ToDictionary(p=>p.Id)).Select(f=>f.Text).SequenceEqual(["The report is approved."]),
            "an exact quote cannot drop its governing denial or condition, and other sentences remain eligible");

        var spans=Notes.Sections(Notes.Passages("""
            [00:00:01] PC · Speaker 1: We discussed the logo. We approved the budget.
            [00:00:10] PC · Speaker 2: I will send 50 tickets. We meet on Friday.
            [00:00:15] Mic · Speaker 1: I will send 50 tickets on Thursday.
            [00:00:20] Mic · Speaker 1: If we have time I will review the schedule.
            [00:00:25] Mic · Speaker 1: I won't change the template.
            [00:00:32] Mic · Speaker 1: Can we prepare the checklist?
            [00:00:37] PC · Speaker 1: I will ship the hardware. Scratch that.
            [00:00:47] PC · Speaker 1: I will write the memo on Tuesday and Sam will mail the forms on Monday.
            [00:00:52] PC · Speaker 2: Enviaré los documentos mañana.
            """));
        var mapped=Notes.ParseReply("""
            {"topics":[],"decisions":[
              {"text":"logo","status":"agreed","owner_id":null,"deadline":null,"evidence_ids":["E1"]},
              {"text":"budget","status":"agreed","owner_id":null,"deadline":null,"evidence_ids":["E1"]}],
             "action_items":[
              {"task":"send 50 tickets","owner_id":"S2","deadline":"Friday","evidence_ids":["E2"]},
              {"task":"send 50 tickets","owner_id":"S2","deadline":"Thursday","evidence_ids":["E2","E3"]},
              {"task":"send 50 tickets","owner_id":"S2","deadline":"50","evidence_ids":["E2"]},
              {"task":"send 50 tickets","owner_id":"S3","deadline":"Thursday","evidence_ids":["E2","E3"]},
              {"task":"review the schedule","owner_id":"S3","deadline":null,"evidence_ids":["E4"]},
              {"task":"change the template","owner_id":"S3","deadline":null,"evidence_ids":["E5"]},
              {"task":"prepare the checklist","owner_id":null,"deadline":null,"evidence_ids":["E6"]},
              {"task":"ship the hardware","owner_id":"S1","deadline":null,"evidence_ids":["E7"]},
              {"task":"mail the forms","owner_id":"S1","deadline":"Tuesday","evidence_ids":["E8"]},
              {"task":"los documentos","owner_id":"S2","deadline":"mañana","evidence_ids":["E9"]}],
             "open_questions":[],"dissent":[],"key_numbers_and_entities":[]}
            """);
        var facts=Notes.ReadFacts(mapped,spans.ToDictionary(p=>p.Id)).ToList();
        check(facts.Single(f=>f.Category=="decisions").Text=="budget","agreement applies to the cited subject only");
        var tasks=facts.Where(f=>f.Category=="action_items").ToList();
        check(tasks.Count==5 && tasks.Take(4).All(f=>f.Text=="send 50 tickets"),"discard conditional, declined, questioned and retracted tasks");
        check(tasks.Take(3).All(f=>f.Owner=="S2" && f.Deadline==null && f.Evidence.SequenceEqual(["E2"])),
            "ignore unrelated dates, quantities and other people's deadlines");
        check(tasks[3] is {Owner:"S3",Deadline:"Thursday"} && tasks[3].Evidence.SequenceEqual(["E3"]),
            "keep deadline and citation on the committing speaker");
        check(tasks.Last() is {Text:"mail the forms",Owner:null,Deadline:null},"separate deadlines and promises in compound sentences");
        check(facts.Any(f=>f.Category=="topics" && f.Text=="Enviaré los documentos mañana."),"preserve exact multilingual evidence when status cannot be confirmed");
        check(Notes.DecisionSubject("We reversed the decision to launch the pilot in Rome.")==Notes.DecisionSubject("launch the pilot in Rome") &&
            Notes.DecisionSubject("launch the pilot in Paris")!=Notes.DecisionSubject("launch the pilot in Rome"),
            "shared words alone cannot overwrite another decision");
        var withdrawn=Notes.Sections(Notes.Passages("""
            [00:00:01] PC · Speaker 1: I will send the invoices. I will publish the totals.
            [00:00:08] PC · Speaker 1: Actually, scratch that.
            """));
        var published=new Notes.Fact("F1","action_items","publish the totals",["E1"],null,"S1",null);
        check(Notes.Retracted(published,withdrawn) && !Notes.Retracted(published with {Text="send the invoices"},withdrawn) &&
            !Notes.Retracted(published,[withdrawn[0],withdrawn[1] with {Speaker="S2"}]) &&
            !Notes.Retracted(published,[withdrawn[0],withdrawn[1] with {Time="00:19:25"}]),
            "a withdrawal across turns applies only to the same speaker's immediately preceding task");
        var changes=Notes.Sections(Notes.Passages("""
            [00:00:00] Mic · Speaker 1: We agreed to launch the pilot in Paris.
            [00:00:10] Mic · Speaker 1: We agreed to launch the pilot in Rome.
            [00:00:22] Mic · Speaker 1: We reversed the decision to launch the pilot in Rome.
            [00:00:23] Mic · Speaker 2: We reversed the decision to launch the pilot in Paris if necessary.
            [00:00:30] Mic · Speaker 2: We revoked the decision to publish the report.
            [00:00:31] Mic · Speaker 2: Scratch that.
            """));
        var paris=new Notes.Fact("F1","decisions","launch the pilot in Paris",["E1"],"agreed",null,null);
        var rome=paris with {Id="F2",Text="launch the pilot in Rome",Evidence=["E2"]};
        var resolved=Notes.CheckReversals([paris,rome,rome with {Category="topics",Status=null}],changes);
        check(resolved.Count==2 && resolved[0]==paris && resolved[1].Status=="reversed" && resolved[1].Evidence.Single()=="E3",
            "recover omitted exact reversal without transferring it to another location or a retracted change");
        check(Notes.CheckReversals([..resolved,rome with {Evidence=["E6"]}],changes).Last().Status=="agreed",
            "a later verified agreement survives the earlier reversal");
    }

    private static async Task CheckShortNotes(string file,Action<bool,string> check)
    {
        const string manual="# Meeting\n\n## My notes\n\nMy handwritten note";
        var transcript=manual+Notes.Divider+"""
            [00:00:01] PC · Avery Quinn: We agreed to launch the calendar.
            [00:00:02] PC · River Jones: I will prepare the report by Friday.
            [00:00:03] PC · Morgan Lee: Action item: check the schedule. No owner yet.
            [00:00:04] PC · Avery Quinn: I disagree with the budget.
            [00:00:05] PC · River Jones: We have an open question about staffing.
            [00:00:06] PC · Morgan Lee: Thanks for joining.
            """;
        await File.WriteAllTextAsync(file,transcript);
        using var cancel=new CancellationTokenSource();
        var stub=new Stub("short",cancel);
        using var http=new HttpClient(stub){BaseAddress=new Uri("http://localhost/v1/")};
        Notes.PrivateClient.Value=http;
        await Notes.Summarize(file,"",default,Notes.Template.Meeting,true);
        var saved=await File.ReadAllTextAsync(file);
        var excerpt=saved.Split(Notes.Divider)[0];
        check(stub.Payloads.Count==0 && excerpt.Contains("Friday.” [E2 00:00:02 PC · River Jones]") &&
            excerpt.Contains("## Questions to review") && !excerpt.Contains("Thanks for joining."),
            "no-model brief links quotes and follow-ups to the source and avoids sign-offs");
        var renamed=Notes.Relabel(saved,Notes.Review(saved)[1],"Review lead",true);
        check(renamed.Contains("[E2 00:00:02 PC · Review lead]"),"relabel refreshes source excerpt citations");
        bool generated=await Notes.Summarize(file,Model,default,Notes.Template.Meeting);
        var revised=await File.ReadAllTextAsync(file);
        check(generated && stub.Maps.Count==1 && stub.Reductions.Count==0 && stub.Payloads.Count==3,
            "short, unambiguous speaker meeting needs two token counts and one generation");
        check(revised.Contains("Owner: PC · River Jones · Due: Friday") && revised.Contains("**Dissent**") &&
            revised.StartsWith(manual) && !revised.Contains("## Source excerpts") && !stub.Payloads.Any(p=>p.Contains("handwritten")) &&
            revised.EndsWith(transcript[transcript.IndexOf(Notes.Divider)..],StringComparison.Ordinal),
            "one-pass notes preserve personal input, commitments, disagreement and raw speech");
        foreach(string failure in new[]{"cancel","timeout","startup"})
        {
            using var retry=new CancellationTokenSource();
            using var client=new HttpClient(new Stub(failure,retry)){BaseAddress=http.BaseAddress};
            Notes.PrivateClient.Value=client;
            bool stopped=false;
            try { await Notes.Summarize(file,Model,retry.Token,Notes.Template.Meeting,failure=="startup",startupFailed:failure=="startup"); }
            catch(OperationCanceledException) when(retry.IsCancellationRequested) { stopped=true; }
            catch(IOException ex) when(ex.Message.Contains("Previous notes kept")) { stopped=true; }
            check(stopped && await File.ReadAllTextAsync(file)==revised,failure+" keeps last good summary intact during regeneration");
        }
        Notes.PrivateClient.Value=http;
        await Notes.Summarize(file,"",default,Notes.Template.Meeting,true);
        check(await File.ReadAllTextAsync(file)==saved,"user can explicitly switch an AI draft to source excerpts");
    }

    // --live-llm <existing LocalSummaries/GUID folder>. No downloads or model changes.
    internal static async Task Live(string path)
    {
        var receipt=JsonSerializer.Deserialize<LocalSummary.Receipt>(await File.ReadAllTextAsync(Path.Combine(path,"whisper-owned.json")))!;
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".md");
        try
        {
            await File.WriteAllTextAsync(file,Fixture);
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(10));
            bool generated=false;
            await LocalSummary.Summarize(Path.GetDirectoryName(path)!,Path.GetFileName(path),receipt.Tag,
                async ()=>generated=await Notes.Summarize(file,receipt.Tag,timeout.Token),timeout.Token);
            if(!generated || !(await File.ReadAllTextAsync(file)).EndsWith(Fixture[Fixture.IndexOf(Notes.Divider)..]))
                throw new Exception("Live generation did not produce a grounded draft.");
            var draft=Notes.ForDisplay((await File.ReadAllTextAsync(file)).Split(Notes.Divider)[0]);
            Console.WriteLine(draft);
            var actions=draft.Split("## Action items").Last();
            if(!actions.Contains("prepare the report",StringComparison.OrdinalIgnoreCase) ||
                !actions.Contains("Owner: PC · River Jones") || !actions.Contains("Owner: Unassigned") ||
                !draft.Contains("**reversed**") || !draft.Contains("**Dissent**"))
                throw new Exception("Missing owner, unassigned task, reversal or dissent.");
            Console.WriteLine("PASS live local summary");
        }
        finally { File.Delete(file); }
    }
}
