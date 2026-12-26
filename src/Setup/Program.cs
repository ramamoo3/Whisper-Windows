using System.ComponentModel;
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
        if (!TryParseArgs(args, out string? packagePath, out bool updating, out bool silent, out string? logPath) ||
            packagePath is null || !Path.IsPathFullyQualified(packagePath))
        {
            Environment.ExitCode = 1;
            return;
        }
        if (silent && string.IsNullOrEmpty(logPath))
            logPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Whisper Windows", "setup.log");
        if (!silent) ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, @"Local\WhisperWindows.Setup", out var acquired);
        if (!acquired)
        {
            WriteLog(logPath, "Setup is already running.");
            if (silent) Environment.ExitCode = 2;
            else MessageBox.Show("Setup is already open.", Title);
            return;
        }

        try
        {
            if (silent)
            {
                try
                {
                    WriteLog(logPath, $"Starting silent install from {packagePath}");
                    if (!HasVcRedist())
                        WriteLog(logPath, "WARNING: Visual C++ 2015-2022 Redistributable (x64) was not detected in System32. Whisper Windows may require it to start.");
                    CloseRunningAppAsync(null, null, silent: true).GetAwaiter().GetResult();
                    var exe = Install(new Progress<string>(), packagePath, createDesktopShortcut: false);
                    WriteLog(logPath, $"Silent install completed: {exe}");
                }
                catch (Exception ex)
                {
                    WriteLog(logPath, $"ERROR: {ex.GetType().FullName}: {ex.Message}");
                    Environment.ExitCode = 2;
                }
                return;
            }
            using var dialog = new Form
            {
                Text = Title, ClientSize = new Size(440, 212), StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                ControlBox = false, BackColor = Color.FromArgb(238, 238, 240),
                ShowIcon = true
            };
            try
            {
                if (Environment.ProcessPath is string exePath)
                    dialog.Icon = Icon.ExtractAssociatedIcon(exePath);
            }
            catch (Exception) { }
            var label = new Label
            {
                Text = "Set up Whisper Windows", AutoSize = true, Location = new Point(22, 22),
                Font = new Font("Segoe UI", 15, FontStyle.Bold)
            };
            var progress = new ProgressBar
            {
                Style = ProgressBarStyle.Marquee, Location = new Point(24, 73), Size = new Size(372, 13),
                Visible = false
            };
            var desktop = new CheckBox
            {
                Text = "Create a Desktop shortcut",
                Checked = !updating, AutoSize = true, Location = new Point(24, 96), TabIndex = 0
            };
            var cpu = new CheckBox
            {
                Text = "Use CPU transcription and source excerpts",
                AutoSize = true, Location = new Point(24, 124), TabIndex = 1
            };
            var begin = new Button { Text = "Install", Location = new Point(316, 164), Size = new Size(92, 32), TabIndex = 2 };
            var cancel = new Button { Text = "Cancel", Location = new Point(216, 164), Size = new Size(92, 32), TabIndex = 3 };
            dialog.Controls.Add(new Label
            {
                Text = "Installs for this Windows account. Speech models download when you choose them.",
                Location = new Point(24, 54), Size = new Size(392, 34)
            });
            dialog.Controls.AddRange([desktop, cpu, begin, cancel]);
            cancel.Click+=(_,_)=>dialog.Close();
            dialog.AcceptButton=begin;
            dialog.CancelButton=cancel;
            dialog.Controls.Add(label);
            dialog.Controls.Add(progress);
            async Task RunSetup()
            {
                try
                {
                    begin.Enabled=cancel.Enabled=cpu.Enabled=desktop.Enabled=false;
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
                        for(int i=0;i<150 && IsAppRunning();i++)
                            await Task.Delay(200);
                    }
                    else
                    {
                        if(!await CloseRunningAppAsync(dialog,label,silent:false)) return;
                        await EnsureVcRedistAsync(dialog,label);
                    }
                    bool createDesktopShortcut = !updating && desktop.Checked;
                    var executable=await Task.Run(()=>Install(stages,packagePath,createDesktopShortcut));
                    label.Text="Opening Whisper Windows…";
                    dialog.Update();
                    Process.Start(new ProcessStartInfo(executable)
                    {
                        Arguments=cpu.Checked ? "--cpu-excerpts" : "",
                        WorkingDirectory=Path.GetDirectoryName(executable)!,UseShellExecute=true
                    });
                }
                catch(Exception ex)
                {
                    WriteLog(logPath, $"ERROR: {ex.GetType().FullName}: {ex.Message}");
                    Environment.ExitCode = 2;
                    MessageBox.Show(dialog,ex.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Error);
                }
                finally { dialog.Close(); }
            }
            if(updating) dialog.Shown+=async (_,_)=>await RunSetup();
            else begin.Click+=async (_,_)=>await RunSetup();
            Application.Run(dialog);
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static bool TryParseArgs(string[] args, out string? packagePath, out bool updating, out bool silent, out string? logPath)
    {
        packagePath = null;
        updating = false;
        silent = false;
        logPath = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--package" when i + 1 < args.Length && packagePath is null:
                    packagePath = args[++i];
                    break;
                case "--update" when !updating && !silent:
                    updating = true;
                    break;
                case "--silent" when !silent && !updating:
                    silent = true;
                    break;
                case "--log" when i + 1 < args.Length && logPath is null:
                    var candidate = args[++i];
                    if (!Path.IsPathFullyQualified(candidate)) return false;
                    logPath = candidate;
                    break;
                default:
                    return false;
            }
        }
        return packagePath is not null;
    }

    private static void WriteLog(string? path, string message)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.AppendAllText(path, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] {message}{Environment.NewLine}");
        }
        catch (Exception) { }
    }

    private static bool IsAppRunning()
    {
        var running = Process.GetProcessesByName("WhisperWindows");
        foreach (var process in running) process.Dispose();
        return running.Length > 0;
    }

    private static async Task<bool> CloseRunningAppAsync(Form? dialog, Label? label, bool silent)
    {
        if (!IsAppRunning()) return true;
        if (!silent)
        {
            var answer = MessageBox.Show(dialog!,
                "Whisper Windows is currently running.\n\nClose it now and continue setup? Make sure any active meeting recording is stopped first.",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return false;
        }
        if (label != null && (dialog == null || !dialog.IsDisposed))
        {
            label.Text = "Closing Whisper Windows…";
            dialog?.Update();
        }
        if (EventWaitHandle.TryOpenExisting(@"Local\WhisperWindows.Shutdown", out var shutdown))
        {
            using (shutdown) shutdown.Set();
            for (int i = 0; i < 40 && IsAppRunning(); i++)
                await Task.Delay(200);
        }
        if (IsAppRunning())
            throw new InvalidOperationException("Whisper Windows is still running (or finishing a recording). Quit it from the notification area, then run setup again.");
        return true;
    }

    private static bool HasVcRedist()
    {
        var sys = Environment.SystemDirectory;
        return File.Exists(Path.Combine(sys, "vcruntime140.dll")) &&
               File.Exists(Path.Combine(sys, "vcruntime140_1.dll")) &&
               File.Exists(Path.Combine(sys, "msvcp140.dll"));
    }

    private static async Task EnsureVcRedistAsync(Form dialog, Label label)
    {
        if (HasVcRedist()) return;
        var ask = MessageBox.Show(dialog,
            "Whisper Windows requires the Microsoft Visual C++ 2015\u20132022 Redistributable (x64).\n\nInstall it automatically now using Windows Package Manager (winget)?",
            Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (ask == DialogResult.Yes)
        {
            if (!dialog.IsDisposed)
            {
                label.Text = "Installing Microsoft Visual C++ Runtime…";
                dialog.Update();
            }
            try
            {
                // Setup can be launched from Downloads. Never search that folder
                // or the inherited PATH for a package manager.
                string winget=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Microsoft\WindowsApps\winget.exe");
                if(!File.Exists(winget)) throw new InvalidOperationException("Windows Package Manager is unavailable.");
                using var child = Process.Start(new ProcessStartInfo(winget)
                {
                    Arguments = "install --source winget --id Microsoft.VCRedist.2015+.x64 --exact --accept-package-agreements --accept-source-agreements --disable-interactivity",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (child != null)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                    try { await child.WaitForExitAsync(cts.Token); }
                    catch (OperationCanceledException) { try { child.Kill(entireProcessTree: true); } catch (Exception) { } }
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
        }
        if (!HasVcRedist())
        {
            var dl = MessageBox.Show(dialog,
                "The Visual C++ 2015\u20132022 Redistributable (x64) was not detected.\n\nOpen Microsoft\u2019s official download page in your browser? You can still finish setup now and install it before launching Whisper Windows.",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (dl == DialogResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo("https://aka.ms/vs/17/release/vc_redist.x64.exe") { UseShellExecute = true }); }
                catch (Exception) { }
            }
        }
    }

    private static string Install(IProgress<string> progress, string package, bool createDesktopShortcut)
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
            foreach (var file in new[] { Executable, "Uninstall-WhisperWindows.ps1", @"Assets\whisper-windows-neon.ico", @"runtimes\win-x64\whisper.dll", @"runtimes\vulkan\win-x64\whisper.dll", @"llama\llama-server.exe" })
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

        progress.Report("Registering Whisper Windows…");
        var appPath = Path.Combine(destination, Executable);
        // Register removal before optional shortcuts, including on machines
        // where Windows Script Host is disabled by the organization.
        RegisterUninstall(destination, appPath);
        UpdateStartupPath(local, appPath);
        progress.Report("Updating shortcuts…");
        var menuShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
        CreateShortcut(menuShortcut, destination, appPath);
        var desktopShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
        if (createDesktopShortcut || File.Exists(desktopShortcut))
            CreateShortcut(desktopShortcut, destination, appPath);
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

    private static void CreateShortcut(string shortcutPath, string directory, string appPath)
    {
        if(!Path.IsPathFullyQualified(shortcutPath)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
            if(Path.Exists(shortcutPath) && (File.GetAttributes(shortcutPath)&FileAttributes.ReparsePoint)!=0) return;
            var type=Type.GetTypeFromProgID("WScript.Shell");
            if(type==null) return;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            if(File.Exists(shortcutPath) && !string.Equals((string)shortcut.TargetPath,appPath,StringComparison.OrdinalIgnoreCase)) return;
            shortcut.TargetPath = appPath;
            shortcut.WorkingDirectory = directory;
            shortcut.IconLocation = Path.Combine(directory, @"Assets\whisper-windows-neon.ico") + ",0";
            shortcut.Save();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // A read-only Desktop or a disabled WScript.Shell must not leave an
            // otherwise complete application looking like a failed install.
        }
    }

    private static void RegisterUninstall(string directory, string executable)
    {
        var script = Path.Combine(directory,"Uninstall-WhisperWindows.ps1");
        var uninstall = InstallRegistration.UninstallCommand(script);
        var digest = InstallRegistration.UninstallerDigest(script);
        long totalBytes = 0;
        try { totalBytes = new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        int estimatedKb = (int)Math.Clamp(totalBytes / 1024, 1, int.MaxValue);
        using var key = Registry.CurrentUser.CreateSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WhisperWindows");
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayIcon", executable);
        key.SetValue("DisplayVersion", FileVersionInfo.GetVersionInfo(executable).ProductVersion?.Split('+')[0] ?? "");
        key.SetValue("Publisher", AppName);
        key.SetValue("URLInfoAbout", "https://github.com/ramamoo3/Whisper-Windows");
        key.SetValue("EstimatedSize", estimatedKb, RegistryValueKind.DWord);
        key.SetValue("InstallLocation", directory);
        key.SetValue("UninstallerSha256", digest);
        key.SetValue("UninstallString", uninstall);
        key.SetValue("QuietUninstallString", uninstall + " -Silent");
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
        key.SetValue(AppName, InstallRegistration.StartupCommand(appPath));
    }
}
