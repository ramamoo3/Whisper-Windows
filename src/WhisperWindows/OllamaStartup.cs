using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;

namespace WhisperWindows;

internal static class OllamaStartup
{
    internal static bool ShouldStart(bool enabled,bool excerpts,string? saved) =>
        enabled && !excerpts && !string.IsNullOrWhiteSpace(saved);

    internal static ProcessStartInfo StartInfo(string executable)
    {
        var info=new ProcessStartInfo(executable,"serve")
        {
            WorkingDirectory=Path.GetDirectoryName(executable)!,
            UseShellExecute=false, CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden
        };
        // Inherit OLLAMA_MODELS, overriding the bind address for this process only.
        info.Environment["OLLAMA_HOST"]="127.0.0.1:11434";
        info.Environment["OLLAMA_NO_CLOUD"]="1";
        return info;
    }

    internal static string? Find()
    {
        // Deliberately avoid running an executable found in a notes folder or on PATH.
        string[] candidates=[
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Ollama","ollama.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Ollama","ollama.exe")
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    internal static void Launch()
    {
        var executable=Find()
            ?? throw new FileNotFoundException("Install Ollama or open your custom installation, then select Refresh.");
        // Release our handle. Other applications may also be using the server.
        using var process=Process.Start(StartInfo(executable)) ?? throw new IOException("Ollama didn't start.");
    }

    internal static bool Refused(HttpRequestException ex) =>
        ex.InnerException is SocketException {SocketErrorCode: SocketError.ConnectionRefused};

    internal static async Task<List<Notes.Choice>> Connect(
        Func<CancellationToken,Task<List<Notes.Choice>>> probe,Action? launch,
        CancellationToken token,int delayMs=350)
    {
        token.ThrowIfCancellationRequested();
        try { return await probe(token); }
        catch(HttpRequestException ex) when(launch!=null && Refused(ex))
        {
            token.ThrowIfCancellationRequested();
            launch();
        }
        // Only a refused connection warrants starting a server. Never try to
        // replace another service in response to a timeout or a bad response.
        for(int attempt=0;attempt<24;attempt++)
        {
            await Task.Delay(delayMs,token);
            try { return await probe(token); }
            catch(HttpRequestException ex) when(Refused(ex)) { }
        }
        throw new TimeoutException("Ollama didn't become ready. Open Ollama and select Refresh.");
    }
}
