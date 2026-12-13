using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

namespace WhisperWindows.Setup;

internal static class Program
{
    private const string Title = "Whisper Windows Setup";
    private const string Executable = "WhisperWindows.exe";
    private const string AppName = "Whisper Windows";

    [STAThread]
    private static void Main(string[] args)
    {
        if (args is not (["--package", _] or ["--package", _, "--update"]) ||
            !Path.IsPathFullyQualified(args[1])) { Environment.ExitCode=1; return; }
        ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, @"Local\WhisperWindows.Setup", out var acquired);
        if (!acquired)
        {
            MessageBox.Show("Setup is already open.", Title);
            return;
        }

        try
        {
            using var dialog = new Form
            {
                Text = Title, ClientSize = new Size(440, 178), StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                ControlBox = false, BackColor = Color.FromArgb(238, 238, 240),
                ShowIcon = false
            };
            var label = new Label
            {
                Text = "Installing Whisper Windows", AutoSize = true, Location = new Point(22, 22),
                Font = new Font("Segoe UI", 15, FontStyle.Bold)
            };
            var progress = new ProgressBar
            {
                Style = ProgressBarStyle.Marquee, Location = new Point(24, 73), Size = new Size(372, 13)
            };
            var cpu = new CheckBox
            {
                Text="Use CPU transcription and source excerpts",
                AutoSize=true,Location=new Point(24,98),TabIndex=0
            };
            var begin=new Button {Text="Install",Location=new Point(316,134),Size=new Size(92,32),TabIndex=1};
            var cancel=new Button {Text="Cancel",Location=new Point(216,134),Size=new Size(92,32),TabIndex=2};
            label.Text="Set up Whisper Windows";
            progress.Visible=false;
            dialog.Controls.Add(new Label {Text="Leave unchecked to use your saved settings or automatic GPU selection.",Location=new Point(24,58),Size=new Size(400,38)});
            dialog.Controls.AddRange([cpu,begin,cancel]);
            cancel.Click+=(_,_)=>dialog.Close();
            dialog.AcceptButton=begin;
            dialog.CancelButton=cancel;
            dialog.Controls.Add(label);
            dialog.Controls.Add(progress);
            bool updating=args.Length==3;
            async Task RunSetup()
            {
                try
                {
                    begin.Enabled=cancel.Enabled=cpu.Enabled=false;
                    dialog.CancelButton=null;
                    label.Text=updating ? "Updating Whisper Windows" : "Installing Whisper Windows";
                    foreach(Control control in dialog.Controls)
                        if(control!=label && control!=progress) control.Visible=false;
                    progress.Visible=true;
                    dialog.Update();
                    var stages=new Progress<string>(s=>{ if(!dialog.IsDisposed) label.Text=s; });
                    if(updating)
                    {
                        label.Text="Waiting for Whisper Windows to close…";
                        // Wait for graceful shutdown. Install also checks again before replacing files.
                        for(int i=0;i<150;i++)
                        {
                            var running=Process.GetProcessesByName("WhisperWindows");
                            foreach(var process in running) process.Dispose();
                            if(running.Length==0) break;
                            await Task.Delay(200);
                        }
                    }
                    var executable=await Task.Run(()=>Install(stages,args[1]));
                    label.Text="Opening Whisper Windows…";
                    dialog.Update();
                    Process.Start(new ProcessStartInfo(executable)
                    {
                        Arguments=cpu.Checked ? "--cpu-excerpts" : "",
                        WorkingDirectory=Path.GetDirectoryName(executable)!,UseShellExecute=true
                    });
                }
                catch(Exception ex) { MessageBox.Show(dialog,ex.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Error); }
                finally { dialog.Close(); }
            }
            if(updating) dialog.Shown+=async (_,_)=>await RunSetup();
            else begin.Click+=async (_,_)=>await RunSetup();
            Application.Run(dialog);
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static string Install(IProgress<string> progress, string package)
    {
        progress.Report("Checking the installation folder…");
        EnsureClosed();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programs = Path.GetFullPath(Path.Combine(local, "Programs"));
        var destination = Path.Combine(programs, AppName);
        var backup = Path.Combine(programs, ".whisper-previous-" + Guid.NewGuid().ToString("N"));
        var staging = Path.Combine(programs, ".whisper-install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(programs);
        if (Directory.Exists(destination) && (File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The existing app folder is a junction or link. Move it before updating.");

        try
        {
            progress.Report("Unpacking Whisper Windows…");
            Payload.Extract(package, staging);
            foreach (var file in new[] { Executable, "Uninstall-WhisperWindows.ps1", @"Assets\whisper-windows-neon.ico", @"runtimes\win-x64\whisper.dll", @"runtimes\vulkan\win-x64\whisper.dll" })
                if (!File.Exists(Path.Combine(staging, file)))
                    throw new InvalidDataException("The setup payload is incomplete. Download setup again.");

            EnsureClosed();
            progress.Report("Verifying and installing files…");
            var hadPrevious = Directory.Exists(destination);
            var remnants = hadPrevious && !File.Exists(Path.Combine(destination, Executable));
            if (remnants) InstallRecovery.Validate(destination, staging);
            if (hadPrevious && !remnants) InstallRecovery.CheckUpgrade(destination);
            if (hadPrevious) Directory.Move(destination, backup);
            try { Directory.Move(staging, destination); }
            catch
            {
                if (hadPrevious && !Directory.Exists(destination)) Directory.Move(backup, destination);
                throw;
            }
            if (remnants) InstallRecovery.Clean(backup, destination);
            else if(hadPrevious) InstallRecovery.CleanUpgrade(backup);
        }
        finally { DeleteTemporaryDirectory(staging); }

        progress.Report("Updating shortcuts…");
        var appPath = Path.Combine(destination, Executable);
        CreateStartMenuShortcut(destination, appPath);
        UpdateStartupPath(local, appPath);
        RegisterUninstall(destination, appPath);
        return appPath;
    }

    private static void EnsureClosed()
    {
        var processes = Process.GetProcessesByName("WhisperWindows");
        if (processes.Length == 0) return;
        foreach (var process in processes) process.Dispose();
        throw new InvalidOperationException("Quit Whisper Windows from the notification area, then open setup again.");
    }

    private static void DeleteTemporaryDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void CreateStartMenuShortcut(string directory, string appPath)
    {
        var menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        Directory.CreateDirectory(menu);
        var type = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows couldn’t create a Start menu shortcut.");
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic shortcut = shell.CreateShortcut(Path.Combine(menu, AppName + ".lnk"));
        shortcut.TargetPath = appPath;
        shortcut.WorkingDirectory = directory;
        shortcut.IconLocation = Path.Combine(directory, @"Assets\whisper-windows-neon.ico") + ",0";
        shortcut.Save();
    }

    private static void RegisterUninstall(string directory, string executable)
    {
        var script = Path.Combine(directory,"Uninstall-WhisperWindows.ps1");
        var shell = Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
        using var key = Registry.CurrentUser.CreateSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WhisperWindows");
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayIcon", executable);
        key.SetValue("DisplayVersion", FileVersionInfo.GetVersionInfo(executable).ProductVersion?.Split('+')[0] ?? "");
        key.SetValue("InstallLocation", directory);
        key.SetValue("UninstallString", $"\"{shell}\" -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File \"{script}\"");
        key.SetValue("NoModify",1,RegistryValueKind.DWord);
        key.SetValue("NoRepair",1,RegistryValueKind.DWord);
    }

    private static void UpdateStartupPath(string local, string appPath)
    {
        var path = Path.Combine(local, AppName, "settings.json");
        if (!File.Exists(path)) return;
        JsonDocument settings;
        try { settings = JsonDocument.Parse(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return; }
        using (settings)
        {
            if (settings.RootElement.ValueKind != JsonValueKind.Object ||
                !settings.RootElement.TryGetProperty("StartAtLogin", out var enabled) ||
                enabled.ValueKind != JsonValueKind.True) return;
        }
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        key.SetValue(AppName, $"\"{appPath}\"");
    }
}
