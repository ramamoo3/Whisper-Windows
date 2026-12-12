using System.Net;
using System.Net.Sockets;
using System.Text;

static class LocalServerFixture
{
    public static async Task Serve()
    {
        var dir=Environment.GetEnvironmentVariable("OLLAMA_MODELS")!;
        if(!Path.GetFullPath(dir).StartsWith(Path.GetFullPath(".local-build",FindRoot())+Path.DirectorySeparatorChar)
            || Path.GetFileName(dir)!="Server") throw new Exception("Unexpected fixture location");
        using var locked=File.Open(Path.Combine(dir,"lock"),FileMode.Create,FileAccess.Write,FileShare.None);
        int port=int.Parse(Environment.GetEnvironmentVariable("OLLAMA_HOST")!.Split(':')[1]);
        using var socket=new TcpListener(IPAddress.Loopback,port);
        socket.Start();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while(!timeout.IsCancellationRequested)
        {
            using var connection=await socket.AcceptTcpClientAsync(timeout.Token);
            using var stream=connection.GetStream();
            using var reader=new StreamReader(stream);
            string url=(await reader.ReadLineAsync(timeout.Token))!.Split(' ')[1];
            int count=0;
            bool chunked=false;
            while(await reader.ReadLineAsync(timeout.Token) is {Length:>0} header)
            {
                if(header.StartsWith("Content-Length:")) count=int.Parse(header.Split(':')[1]);
                if(header.Contains("chunked")) chunked=true;
            }
            if(chunked)
            {
                while(await reader.ReadLineAsync(timeout.Token) is {Length:>0}) {}
            }
            else if(count>0) await reader.ReadBlockAsync(new char[count],timeout.Token);
            var data=url switch
            {
                "/api/tags"=>"""{"models":[]}""",
                "/api/pull"=>"""{"status":"success"}""",
                "/api/show"=>"""{"model_info":{"general.architecture":"fake"},"capabilities":["completion"]}""",
                _=>throw new Exception("Unexpected endpoint")
            };
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {data.Length}\r\nConnection: close\r\n\r\n{data}"),timeout.Token);
        }
    }

    static string FindRoot()
    {
        for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir!=null;dir=dir.Parent)
            if(File.Exists(Path.Combine(dir.FullName,"tests","Checks","Checks.csproj"))) return dir.FullName;
        throw new Exception("Fixture must run inside the repository");
    }
}
