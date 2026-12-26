using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WhisperWindows;

internal static class UpdateChecks
{
    private const string Site="https://github.com/ramamoo3/Whisper-Windows/releases/download/";
    private const string Latest="https://api.github.com/repos/ramamoo3/Whisper-Windows/releases/latest";
    private const string Name="Whisper-Windows-Setup.exe";
    private const string Blob="https://release-assets.githubusercontent.com/github-production-release-asset/data?download=1";
    private static readonly byte[] Payload="sample"u8.ToArray();

    private static string Metadata(string tag,byte[]? bytes=null)
    {
        bytes??=Payload;
        return JsonSerializer.Serialize(new {
            tag_name=tag, draft=false, prerelease=false,
            assets=new[] {
                new {name=Name,state="uploaded",size=bytes.Length,digest="sha256:"+Convert.ToHexString(SHA256.HashData(bytes)),
                     browser_download_url=Site+tag+"/"+Name}
            }
        });
    }

    private sealed class Handler : HttpMessageHandler
    {
        internal Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> Reply {get;set;}=
            (_,_)=>throw new Exception("Unexpected update request");
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            if(request.Method!=HttpMethod.Get || !request.Headers.UserAgent.Any())
                throw new Exception("Expected GET with app user agent");
            var result=await Reply(request,token);
            result.RequestMessage=request;
            return result;
        }
    }

    private sealed class Monitor : IProgress<int>
    {
        internal readonly List<int> Values=[];
        public void Report(int percent)=>Values.Add(percent);
    }

    private static HttpResponseMessage Redirect(string url) =>
        new(HttpStatusCode.Found) {Headers={Location=new Uri(url,UriKind.RelativeOrAbsolute)}};
    private static HttpResponseMessage Body(byte[] data) =>
        new(HttpStatusCode.OK) {Content=new ByteArrayContent(data)};

    internal static async Task Run(Action<bool,string> check)
    {
        var json=Metadata("v1.2.3");
        var release=AppRelease.Parse(json);
        check(release.NewerThan("1.2.3-preview.3+abc") && !release.NewerThan("1.2.3+build-42") &&
            !release.NewerThan("1.3.0-preview.1") && release.NewerThan("1.2"),"stable release upgrade boundaries");
        foreach(var malformed in new[] {json.Replace("uploaded","starter"),json.Replace("v1.2.3","v1.2.3-rc"),
            json.Replace("\"draft\":false","\"draft\":true,\"draft\":false"),json.Replace("\"size\":6","\"size\":1073741825"),
            json.Replace(Name,"Unrelated.exe"),json.Replace(Site,Site.Replace("ramamoo3","other"))})
        {
            bool rejected=false;
            try { AppRelease.Parse(malformed); }
            catch(Exception ex) when(ex is InvalidDataException or JsonException or InvalidOperationException) { rejected=true; }
            check(rejected,"reject incomplete, ambiguous or unexpected release metadata");
        }
        var handler=new Handler();
        using var client=new HttpClient(handler);
        handler.Reply=(request,_)=>Task.FromResult(request.RequestUri!.AbsoluteUri==Latest &&
            request.Headers.CacheControl?.NoCache==true && request.Headers.Accept.Any(a=>a.MediaType=="application/vnd.github+json")
            ? Body(Encoding.UTF8.GetBytes(json)) : throw new Exception("Wrong latest endpoint or headers"));
        check(await AppRelease.Latest(default,client)==release,"check canonical GitHub metadata without stale cache");
        handler.Reply=(_,_)=>Task.FromResult(Redirect(Blob));
        try { await AppRelease.Latest(default,client); throw new Exception("Followed release metadata redirect"); }
        catch(HttpRequestException) { check(true,"refuse redirected update metadata"); }

        var dir=Directory.CreateTempSubdirectory("Updater-");
        var path=Path.Combine(dir.FullName,$"WhisperUpdate-{Guid.NewGuid():N}.exe");
        var part=path+".part";
        try
        {
            async Task Reject(Func<HttpResponseMessage> response,int calls,string why)
            {
                handler.Reply=(_,_)=>Task.FromResult(response());
                var before=handler.Calls;
                var counter=new Monitor();
                bool rejected=false;
                try { await release.Download(path,counter,default,client); }
                catch(InvalidDataException) { rejected=true; }
                check(rejected && handler.Calls-before==calls && !File.Exists(path) && !File.Exists(part) &&
                    !counter.Values.Contains(100),why);
            }
            foreach(var target in new[]{"http://github.com/file","https://github.com.invalid/file",
                    "https://github.com:8443/file","https://name@github.com/file","https://invalid.example/file"})
                await Reject(()=>Redirect(target),1,"reject update redirect before sending to "+target);
            await Reject(()=>Redirect("/loop"),5,"stop a redirect cycle");
            await Reject(()=>Body([1,2]),1,"reject installer length mismatch");
            await Reject(()=>Body("edited"u8.ToArray()),1,"discard a corrupt staged installer");
            await Reject(()=>new HttpResponseMessage(HttpStatusCode.PartialContent)
                {Content=new ByteArrayContent(Payload)},1,"reject partial update response");
            handler.Reply=(request,_)=>Task.FromResult(request.RequestUri!.Host=="github.com" ? Redirect(Blob) : Body(Payload));
            var progress=new Monitor();
            await release.Download(path,progress,default,client);
            check(File.ReadAllBytes(path).SequenceEqual(Payload) && !File.Exists(part) && progress.Values.Last()==100,
                "verified installer promoted after GitHub asset redirect");
            using(var locked=await release.LockVerified(path,default))
            {
                bool blocked=false;
                try { using var writer=File.OpenWrite(path); } catch(IOException) { blocked=true; }
                check(blocked,"verified installer locked against changes through launch");
            }
            File.WriteAllText(path,"edited");
            try { using var file=await release.LockVerified(path,default); throw new Exception("Accepted disk mismatch"); }
            catch(InvalidDataException) { check(true,"reject changes between download and restart"); }
            try { await release.Download(path,progress,default,client); throw new Exception("Overwrote another file"); }
            catch(IOException) { check(File.ReadAllText(path)=="edited" && !File.Exists(part),"preserve pre-existing update target"); }
            File.WriteAllText(part,"existing");
            try { await release.Download(path,progress,default,client); throw new Exception("Overwrote partial file"); }
            catch(IOException) { check(File.ReadAllText(part)=="existing","preserve pre-existing partial file"); }
        }
        finally
        {
            File.Delete(path);
            File.Delete(part);
            dir.Delete();
        }
    }

    internal static void Ui()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            var app=new App {ResourcesOnly=true};
            app.InitializeComponent();
            var handler=new Handler();
            using var client=new HttpClient(handler);
            var window=new MainWindow(true) { ReleaseClient=client };
            var frame=new DispatcherFrame();
            window.Dispatcher.InvokeAsync(async ()=>
            {
                try { await CheckButton(window,handler); }
                catch(Exception ex) { failure=ex; }
                finally { frame.Continue=false; }
            });
            Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if(failure!=null) throw new Exception("Update UI tests failed",failure);
    }

    private static async Task CheckButton(MainWindow window,Handler handler)
    {
        static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static async Task Until(Func<bool> done)
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            while(!done()) await Task.Delay(10,timeout.Token);
        }
        async Task Status(string expected)
        {
            await Until(()=>Equals(window.CheckUpdates.Content,"Check for Updates"));
            if(!window.UpdateStatus.Text.Contains(expected,StringComparison.OrdinalIgnoreCase) || !window.Shell.IsEnabled)
                throw new Exception($"Expected {expected}, got {window.UpdateStatus.Text}");
            Console.WriteLine("PASS Check for Updates · "+window.UpdateStatus.Text);
        }
        window.SettingsNavButton.IsChecked=true;
        window.OpenSettingsGroup(window.GoGeneralPanel);
        handler.Reply=(_,_)=>Task.FromResult(Body(Encoding.UTF8.GetBytes(Metadata("v0.1.0"))));
        Click(window.CheckUpdates);
        await Status("No newer stable");
        handler.Reply=(_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        Click(window.CheckUpdates);
        await Status("limited");
        handler.Reply=(_,_)=>Task.FromResult(Body("incomplete"u8.ToArray()));
        Click(window.CheckUpdates);
        await Status("verification failed");
        handler.Reply=async (_,token)=>{ await Task.Delay(Timeout.Infinite,token); return Body([]); };
        Click(window.CheckUpdates);
        if(!Equals(window.CheckUpdates.Content,"Cancel")) throw new Exception("No update cancellation");
        Click(window.CheckUpdates);
        await Status("cancelled");

        // Use only a copy of the unsigned test assembly. Never approve a launch.
        var dir=Directory.CreateTempSubdirectory("UpdateUI-");
        string temp=Path.Combine(dir.FullName,"Temp");
        try
        {
            typeof(MainWindow).GetField("_data",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(window,dir.FullName);
            var bytes=File.ReadAllBytes(Assembly.GetExecutingAssembly().Location);
            var json=Metadata("v900.1.0",bytes);
            handler.Reply=(req,_)=>Task.FromResult(Body(req.RequestUri!.AbsoluteUri==Latest ? Encoding.UTF8.GetBytes(json) : bytes));
            Click(window.CheckUpdates);
            await Until(()=>window.Confirmation.Visibility==Visibility.Visible);
            Click(window.ConfirmCancel);
            await Status("available");
            if(Directory.Exists(temp)) throw new Exception("Created staging folder before consent");
            Click(window.CheckUpdates);
            await Until(()=>window.Confirmation.Visibility==Visibility.Visible);
            Click(window.ConfirmAccept);
            await Until(()=>window.Confirmation.Visibility==Visibility.Visible && Equals(window.ConfirmAccept.Content,"Install and restart"));
            if(!window.ConfirmDetails.Text.Contains("unsigned") || Directory.GetFiles(temp,"*.exe").Length!=1)
                throw new Exception("Missing unsigned update disclosure or verified installer");
            Click(window.ConfirmCancel);
            await Status("postponed");
            if(Directory.EnumerateFileSystemEntries(temp).Any()) throw new Exception("Postponed installer left on disk");
        }
        finally
        {
            if(Directory.Exists(temp)) Directory.Delete(temp);
            dir.Delete();
        }
    }
}
