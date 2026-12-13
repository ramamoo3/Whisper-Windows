using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace WhisperWindows;

internal sealed record AppRelease(string Tag,Version Version,long Bytes,string Hash)
{
    private const string Repo="ramamoo3/Whisper-Windows";
    private const string Installer="Whisper-Windows-Setup.exe";
    private static readonly string AppUserAgent="Whisper-Windows/" +
        (Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.63");
    private static readonly HttpClient Client=new() { Timeout=TimeSpan.FromSeconds(25), MaxResponseContentBufferSize=2_000_000 };
    private string Url=>$"https://github.com/{Repo}/releases/download/{Tag}/{Installer}";

    internal static async Task<AppRelease> Latest(CancellationToken token)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,$"https://api.github.com/repos/{Repo}/releases/latest");
        request.Headers.UserAgent.ParseAdd(AppUserAgent);
        using var response=await Client.SendAsync(request,token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
    }

    internal static AppRelease Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        var tag=root.GetProperty("tag_name").GetString()??"";
        if(root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
            !Regex.IsMatch(tag,@"\Av?\d{1,5}\.\d{1,5}(?:\.\d{1,5})?\z") ||
            !Version.TryParse(tag.TrimStart('v'),out var v)) throw new InvalidDataException();
        var asset=root.GetProperty("assets").EnumerateArray().Single(a=>a.GetProperty("name").GetString()==Installer);
        var digest=asset.GetProperty("digest").GetString()??"";
        if(!Regex.IsMatch(digest,@"\Asha256:[a-fA-F0-9]{64}\z")) throw new InvalidDataException();
        var release=new AppRelease(tag,new Version(v.Major,v.Minor,Math.Max(0,v.Build)),asset.GetProperty("size").GetInt64(),digest[7..]);
        if(release.Bytes is <1 or >1_073_741_824 || asset.GetProperty("browser_download_url").GetString()!=release.Url)
            throw new InvalidDataException();
        return release;
    }

    internal bool NewerThan(string local)
    {
        var info=local.Split('+')[0].Split('-');
        var current=Version.Parse(info[0]);
        var stable=new Version(current.Major,current.Minor,Math.Max(0,current.Build));
        return Version>stable || Version==stable && info.Length>1;
    }

    internal async Task Download(string path,IProgress<int> progress,CancellationToken token)
    {
        using var response=await Client.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var origin=response.RequestMessage?.RequestUri;
        if(origin?.Scheme!="https" || origin.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com") ||
            response.Content.Headers.ContentLength is long length && length!=Bytes) throw new InvalidDataException();
        await using var input=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
        await CopyVerified(input,output,progress,token).ConfigureAwait(false);
    }

    internal async Task CopyVerified(Stream input,Stream output,IProgress<int> progress,CancellationToken token)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[81920];
        int last=-1;
        long total=0;
        while(true)
        {
            int count=await input.ReadAsync(buffer,token).ConfigureAwait(false);
            if(count==0) break;
            total+=count;
            if(total>Bytes) throw new InvalidDataException();
            hash.AppendData(buffer,0,count);
            await output.WriteAsync(buffer.AsMemory(0,count),token).ConfigureAwait(false);
            int percent=(int)(total*100/Bytes);
            if(percent!=last) progress.Report(last=percent);
        }
        if(total!=Bytes || !Convert.ToHexString(hash.GetHashAndReset()).Equals(Hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }

    internal enum SignatureState { Trusted, Unsigned, Invalid }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint StructSize;
        public string FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint StructSize;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UIChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfoPtr;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProvFlags;
        public uint UIContext;
        public IntPtr SignatureSettings;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid actionId, ref WinTrustData data);

    internal static SignatureState VerifyAuthenticode(string path)
    {
        var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        var fileInfo = new WinTrustFileInfo { StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>(), FilePath = path };
        var filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        bool populated = false;
        try
        {
            Marshal.StructureToPtr(fileInfo, filePtr, false);
            populated = true;
            var data = new WinTrustData
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustData>(),
                UIChoice = 2,          // WTD_UI_NONE
                RevocationChecks = 0,  // WTD_REVOKE_NONE
                UnionChoice = 1,       // WTD_CHOICE_FILE
                FileInfoPtr = filePtr,
                StateAction = 1,       // WTD_STATEACTION_VERIFY
                ProvFlags = 0x10       // WTD_REVOCATION_CHECK_NONE
            };
            uint status = WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            data.StateAction = 2; // WTD_STATEACTION_CLOSE
            WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            return status switch
            {
                0 => SignatureState.Trusted,
                0x800B0100 => SignatureState.Unsigned, // TRUST_E_NOSIGNATURE
                _ => SignatureState.Invalid
            };
        }
        finally
        {
            if (populated) Marshal.DestroyStructure<WinTrustFileInfo>(filePtr);
            Marshal.FreeHGlobal(filePtr);
        }
    }

    internal static async Task RemoveOldInstallers(string folder)
    {
        try
        {
            // Snapshot the previous session's files before the user can start another download.
            if(!Directory.Exists(folder)) return;
            LocalSummary.CheckPath(folder);
            var files=Directory.GetFiles(folder,"WhisperUpdate-*.exe")
                .Where(f=>Regex.IsMatch(Path.GetFileName(f),@"\AWhisperUpdate-[a-f0-9]{32}\.exe\z")).ToArray();
            if(files.Length==0) return;
            await Task.Delay(5000).ConfigureAwait(false);
            foreach(var file in files)
            {
                try { LocalSummary.CheckPath(file); File.Delete(file); }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
    }
}

public partial class MainWindow
{
    private CancellationTokenSource? _update;
    private Task? _updateTask;
    private bool CanUpdate=>!_closing && !_deleting && !_savingLabel && _saving.Count==0 && _work==null &&
        _setupCancel==null && _state is State.Ready or State.SetupError;

    private async void CheckUpdates_Click(object sender,RoutedEventArgs e)
    {
        if(_update!=null) { _update.Cancel(); return; }
        if(!CanUpdate) { UpdateStatus.Text="Finish recording, saving or processing before updating."; return; }
        var task=CheckUpdatesAsync();
        _updateTask=task;
        try { await task; }
        finally { if(_updateTask==task) _updateTask=null; }
    }

    private async Task CheckUpdatesAsync()
    {
        using var pending=CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _update=pending;
        CheckUpdates.Content="Cancel";
        UpdateStatus.Text="Checking GitHub…";
        string? path=null;
        try
        {
            var release=await AppRelease.Latest(pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            var local=Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
            if(!release.NewerThan(local)) { UpdateStatus.Text=$"No newer stable release. Latest on GitHub is {release.Tag}."; return; }
            if(!CanUpdate) { UpdateStatus.Text="Check again when recording and processing have finished."; return; }
            if(!await ConfirmAsync("Update available",$"Download Whisper Windows {release.Tag} ({release.Bytes/1_000_000d:0} MB) from GitHub? You’ll be asked before the app restarts.",
                "Download"))
            { UpdateStatus.Text=$"{release.Tag} available."; return; }
            pending.Token.ThrowIfCancellationRequested();
            string folder=Path.Combine(_data,"Temp");
            LocalSummary.CheckPath(folder);
            Directory.CreateDirectory(folder);
            path=Path.Combine(folder,$"WhisperUpdate-{Guid.NewGuid():N}.exe");
            pending.CancelAfter(TimeSpan.FromMinutes(30));
            UpdateStatus.Text="Downloading update…";
            var progress=new Progress<int>(n=>{if(_update==pending) UpdateStatus.Text=$"Downloading {release.Tag} · {n}%";});
            await release.Download(path,progress,pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            pending.CancelAfter(Timeout.InfiniteTimeSpan);
            var sig=await Task.Run(()=>AppRelease.VerifyAuthenticode(path),pending.Token);
            if(sig==AppRelease.SignatureState.Invalid) throw new InvalidDataException("Invalid installer signature.");
            if(!CanUpdate) { UpdateStatus.Text="Update postponed during recording or processing. Check again when finished."; return; }
            var sigNote=sig==AppRelease.SignatureState.Trusted ? "" : "\n\nNote: This installer is unsigned and verified by GitHub release SHA-256 only.";
            var warning=_history.Any(d=>!d.Saved) ? "\n\nUnsaved session dictations will be lost. Choose Cancel to save them first." : "";
            if(!await ConfirmAsync("Update verified",$"Install {release.Tag} and restart now? Saved notes, settings and models will stay in place.{sigNote}{warning}",
                "Install and restart") || !CanUpdate)
            { UpdateStatus.Text="Update postponed. Check again when ready."; return; }
            pending.Token.ThrowIfCancellationRequested();
            // Keep a read-only lock through process creation and verify the actual file on disk.
            LocalSummary.CheckPath(path);
            using var locked=File.OpenRead(path);
            var hash=await SHA256.HashDataAsync(locked,pending.Token);
            if(locked.Length!=release.Bytes || !Convert.ToHexString(hash).Equals(release.Hash,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            pending.Token.ThrowIfCancellationRequested();
            if(!CanUpdate) { UpdateStatus.Text="Finish your current task and check again."; return; }
            var psi=new ProcessStartInfo(path){UseShellExecute=false,WorkingDirectory=folder};
            psi.ArgumentList.Add("--update");
            using var setup=Process.Start(psi) ?? throw new IOException("Could not start setup.");
            path=null;
            _updateTask=null;
            await QuitAsync();
        }
        catch(OperationCanceledException) { UpdateStatus.Text="Update cancelled or timed out."; }
        catch(HttpRequestException) { UpdateStatus.Text="Couldn’t reach the release on GitHub. Check your connection and retry."; }
        catch(Exception ex) when(ex is InvalidDataException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        { UpdateStatus.Text="Release or installer verification failed. Nothing installed."; }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { UpdateStatus.Text="Couldn’t save or start setup. Check disk space and permissions."; }
        finally
        {
            if(path!=null) try { File.Delete(path); } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
            _update=null;
            CheckUpdates.Content="Check for Updates";
        }
    }
}
