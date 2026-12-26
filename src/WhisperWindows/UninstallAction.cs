using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using Microsoft.Win32;

namespace WhisperWindows;

internal static class UninstallAction
{
    private const string Registration=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WhisperWindows";
    private const string Script="Uninstall-WhisperWindows.ps1";

    // Never run a command string from the registry. A developer or portable build
    // must not accidentally remove a different installed copy.
    internal static bool Matches(string expected,string? registered,string? current) =>
        !string.IsNullOrWhiteSpace(registered) && !string.IsNullOrWhiteSpace(current) &&
        string.Equals(expected,registered,StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Path.Combine(expected,"WhisperWindows.exe"),current,StringComparison.OrdinalIgnoreCase);

    internal static ProcessStartInfo Prepare(string installed,string? digest,int pid, out FileStream held)
    {
        if(pid<=0 || digest?.Length!=64) throw new InvalidDataException("Missing uninstall information.");
        var path=Path.Combine(installed,Script);
        LocalSummary.CheckPath(path);
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try
        {
            if(file.Length is <=0 or >4_194_304 ||
                !Convert.ToHexString(SHA256.HashData(file)).Equals(digest,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Removal files changed.");
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"))
                {UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory};
            foreach(string arg in new[]{"-NoProfile","-STA","-WindowStyle","Hidden","-ExecutionPolicy","RemoteSigned",
                "-File",path,"-WaitForExit",pid.ToString(System.Globalization.CultureInfo.InvariantCulture)})
                info.ArgumentList.Add(arg);
            held=file;
            return info;
        }
        catch { file.Dispose(); throw; }
    }

    internal static Process Start()
    {
        string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs","Whisper Windows");
        using var key=Registry.CurrentUser.OpenSubKey(Registration);
        if(!Matches(installed,key?.GetValue("InstallLocation") as string,Environment.ProcessPath))
            throw new InvalidOperationException("Run the installed copy of Whisper Windows.");
        var info=Prepare(installed,key!.GetValue("UninstallerSha256") as string,Environment.ProcessId,out var file);
        using(file) return Process.Start(info)??throw new IOException("Could not start removal.");
    }
}

public partial class MainWindow
{
    private bool _startingUninstaller;
    private async void Uninstall_Click(object sender,RoutedEventArgs e)
    {
        if(_startingUninstaller || !CanPromptUpdate || _update!=null)
        { UninstallStatus.Text="Finish recording, processing or checking for updates first."; return; }
        string warning=_history.Any(d=>!d.Saved) ? "\n\nUnsaved dictations will be lost. Cancel to save them first." : "";
        if(!await ConfirmAsync("Close and open the uninstaller?",
            "The next window lets you choose what to keep. Saved notes and recordings are kept by default."+warning,
            "Continue") || !CanPromptUpdate || _update!=null) return;
        if(_layoutOnly) { UninstallStatus.Text="Preview only. Nothing removed."; return; }
        try
        {
            _startingUninstaller=true;
            UninstallButton.IsEnabled=false;
            UninstallStatus.Text="Opening the uninstaller…";
            using var ready=new EventWaitHandle(false,EventResetMode.AutoReset,
                @"Local\WhisperWindows.UninstallReady."+Environment.ProcessId);
            using var process=UninstallAction.Start();
            // Group Policy can prevent the script from starting. Keep the
            // app open until its verified helper actually reaches the wait.
            bool waiting=await Task.Run(()=>
            {
                for(int i=0;i<100 && !process.HasExited;i++)
                    if(ready.WaitOne(100)) return true;
                return false;
            });
            if(_closing) return;
            if(!waiting || process.HasExited)
            {
                UninstallStatus.Text="Windows couldn’t start removal. Check your organization’s policy or try Windows Settings → Apps.";
                return;
            }
            if(!CanPromptUpdate || _update!=null)
            {
                UninstallStatus.Text="Removal paused. Finish your current task and retry.";
                return;
            }
            await QuitAsync();
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or System.ComponentModel.Win32Exception
            or InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            UninstallStatus.Text="Couldn’t start verified removal. Reinstall from the official release to repair it, then retry.";
            AppLog.Write("Uninstall",ex,"Unable to start verified removal.");
        }
        finally { _startingUninstaller=false; UninstallButton.IsEnabled=!_closing; }
    }
}
