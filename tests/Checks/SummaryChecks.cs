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
            if(schema.GetProperty("name").GetString()=="extract")
            {
                Maps.Add(input);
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
            foreach(string mode in new[]{"normal","repeat","recursive","omitted","malformed","timeout","cancel"})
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
                check(stub.Maps.Count==3 && stub.Maps[0].Contains("[E1] S1:") && stub.Maps[0].Contains("[E2] S2:") &&
                    stub.Maps[0].Contains("[E3] S3:") && stub.Maps[0].Contains("[E12]") && stub.Maps[1].StartsWith("[E12]") &&
                    stub.Maps[2].Contains("[E29]"),mode+" routes three speakers with overlap");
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
