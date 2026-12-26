using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32.SafeHandles;

namespace WhisperWindows;

// Only the fixed download manifests are candidates. Shared VAD and segmentation
// weights, partial downloads and the separately managed summary store stay out.
internal sealed record StoredModel(string Title, ModelFile[] Files, string? Bundle=null)
{
    internal static readonly StoredModel[] Catalog=[
        ..ModelFile.Speech.Select(f=>new StoredModel("Whisper "+f.Label.Split('·')[0].Trim(),[f])),
        new("Parakeet v3 Q4",MeetingBundle.Parakeet.Files,MeetingBundle.Parakeet.Name),
        new("Qwen3-ASR 1.7B",MeetingBundle.Qwen.Files,MeetingBundle.Qwen.Name),
        new("Cohere Nano",MeetingBundle.Cohere.Files,MeetingBundle.Cohere.Name),
        new("Fast speaker detection",[ModelFile.FastVoices]),
        new("Detailed speaker detection",[ModelFile.Voices])];

    internal string Id=>Bundle ?? Files[0].Name;
    internal long Bytes=>Files.Sum(f=>f.Size);
    internal string Size=>Bytes>=(1L<<30) ? $"{Bytes/1073741824d:0.##} GiB" : $"{Bytes/1048576d:0} MiB";

    internal bool InUse(MainWindow.UserSettings settings)
    {
        if(Id==SpeechChoice.Find(settings.Speech).Name) return true;
        if(Id==MeetingBundle.Parakeet.Name) return settings.Parakeet;
        if(Id==MeetingBundle.Qwen.Name) return settings.QwenAsr;
        if(Id==MeetingBundle.Cohere.Name) return settings.CohereAsr;
        if(!settings.DetectSpeakers || settings.VoiceMode==3) return false;
        // Auto can use either embedding, including the fallback during recovery.
        return Id==ModelFile.FastVoices.Name && settings.VoiceMode!=2 ||
            Id==ModelFile.Voices.Name && settings.VoiceMode!=1;
    }

    private static string Child(string root,string name)
    {
        if(string.IsNullOrWhiteSpace(name) || name is "." or ".." || name!=Path.GetFileName(name) ||
           name.IndexOfAny(Path.GetInvalidFileNameChars())>=0) throw new IOException("Invalid model file name.");
        var path=Path.Combine(root,name);
        LocalSummary.CheckPath(path);
        return path;
    }

    // Listing checks names and lengths only. Never read model contents to show Settings.
    internal bool Present(string root)
    {
        LocalSummary.CheckPath(root);
        var folder=Bundle==null ? root : Child(root,Bundle);
        if(Bundle!=null && (!Directory.Exists(folder) ||
            Directory.EnumerateFileSystemEntries(folder).Take(Files.Length+1).Count()!=Files.Length)) return false;
        return Files.All(f=>{
            var info=new FileInfo(Child(folder,f.Name));
            return info.Exists && info.Length==f.Size && !info.IsReadOnly;
        });
    }

    internal static StoredModel[] List(string root,CancellationToken token)
    {
        LocalSummary.CheckPath(root);
        var models=new List<StoredModel>();
        foreach(var entry in Catalog)
        {
            token.ThrowIfCancellationRequested();
            try { if(entry.Present(root)) models.Add(entry); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { /* Unsafe or inaccessible. */ }
        }
        return models.ToArray();
    }

    // Windows delete-by-handle keeps the identity we just verified. An in-use
    // file or a single changed member must stop the entire operation before
    // marking anything for deletion. Never recursively delete a directory.
    internal async Task RemoveAsync(string root,MainWindow.UserSettings settings,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(InUse(settings)) throw new IOException("Switch to another model before removing this one.");
        if(!Present(root)) throw new IOException("The model folder changed. Refresh and try again.");
        string folder=Bundle==null ? root : Child(root,Bundle);
        var opened=new List<FileStream>();
        try
        {
            foreach(var item in Files)
            {
                token.ThrowIfCancellationRequested();
                var path=Child(folder,item.Name);
                var stream=OpenExclusive(path);
                opened.Add(stream);
                LocalSummary.CheckPath(path);
                if(stream.Length!=item.Size || !Convert.ToHexString(await SHA256.HashDataAsync(stream,token))
                    .Equals(item.Hash,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The files differ from the original download. They were kept.");
            }
            token.ThrowIfCancellationRequested();
            if(InUse(settings) || !Present(root)) throw new IOException("The model changed. Refresh and try again.");
            for(int i=0;i<opened.Count;i++)
            {
                if(SetDelete(opened[i].SafeFileHandle,FileDispositionInfo,1,1)) continue;
                for(int j=0;j<i;j++) SetDelete(opened[j].SafeFileHandle,FileDispositionInfo,0,1);
                throw new IOException("Windows could not remove the model. Check permissions and try again.");
            }
        }
        finally { foreach(var stream in opened) stream.Dispose(); }
        if(Bundle!=null)
        {
            try
            {
                LocalSummary.CheckPath(folder);
                Directory.Delete(folder,recursive:false);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            { throw new IOException("Model removed. Move its remaining folder before downloading again.",ex); }
        }
    }

    private const uint GenericRead=0x80000000, DeleteAccess=0x00010000, OpenExisting=3,
        OpenReparsePoint=0x00200000, SequentialScan=0x08000000, FileDispositionInfo=4;

    private static FileStream OpenExclusive(string path)
    {
        var handle=CreateFileW(path,GenericRead|DeleteAccess,FileShare.None,0,OpenExisting,OpenReparsePoint|SequentialScan,0);
        try
        {
            if(handle.IsInvalid || !GetFileInformationByHandle(handle,out var info) ||
                info.Links!=1 || (info.Attributes & (FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0)
                throw new IOException("A model file is shared, in use or protected. The files were kept.");
            return new FileStream(handle,FileAccess.Read,131072,false);
        }
        catch { handle.Dispose(); throw; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoByHandle
    {
        internal FileAttributes Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;
        internal uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern SafeFileHandle CreateFileW(string path,uint access,FileShare share,nint security,uint mode,uint flags,nint template);
    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileInfoByHandle info);
    [DllImport("kernel32.dll",EntryPoint="SetFileInformationByHandle")]
    private static extern bool SetDelete(SafeFileHandle handle,uint infoClass,in byte deleteFile,uint size);
}

public partial class MainWindow
{
    private sealed record DownloadRow(StoredModel Model,bool InUse)
    {
        public string Label=>$"{Model.Title} · {Model.Size} · {(InUse ? "In use" : "Inactive")}";
    }

    private CancellationTokenSource? _modelListing;
    private string? _listedFolder;
    private bool StorageOpen=>!_layoutOnly && !_closing && ModelDownloads is { IsVisible:true,IsExpanded:true };
    private bool CanManageModels=>StorageOpen && CanUpdate && _testing==null;

    private void UpdateModelStorageControls()
    {
        if(!StorageOpen) { _modelListing?.Cancel(); return; }
        bool idle=CanManageModels && _modelListing==null;
        bool current=idle && Models==_listedFolder && StoredModels.Items.Count>0;
        RefreshModels.IsEnabled=idle;
        StoredModels.IsEnabled=current;
        RemoveModel.IsEnabled=current && StoredModels.SelectedItem is DownloadRow row && !row.Model.InUse(_settings);
        if(idle && _listedFolder!=null && _listedFolder!=Models)
        {
            _listedFolder=null;
            StoredModels.ItemsSource=null;
            ModelStorageStatus.Text="Model folder changed. Refresh to see its downloads.";
        }
    }

    private void ModelDownloads_Visibility(object sender,DependencyPropertyChangedEventArgs e)
    {
        if(StorageOpen) ListDownloads();
        else _modelListing?.Cancel();
    }
    private void ModelDownloads_Expanded(object sender,RoutedEventArgs e)=>ListDownloads();
    private void ModelDownloads_Collapsed(object sender,RoutedEventArgs e)=>_modelListing?.Cancel();
    private void RefreshModels_Click(object sender,RoutedEventArgs e)=>ListDownloads();
    private void StoredModels_Changed(object sender,SelectionChangedEventArgs e)=>UpdateModelStorageControls();

    private async void ListDownloads(string? result=null)
    {
        if(!StorageOpen) return;
        if(!CanManageModels)
        {
            UpdateModelStorageControls();
            ModelStorageStatus.Text="Refresh after the current task finishes.";
            return;
        }
        _modelListing?.Cancel();
        using var listing=CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _modelListing=listing;
        var root=Models;
        string? selected=(StoredModels.SelectedItem as DownloadRow)?.Model.Id;
        _listedFolder=null;
        StoredModels.ItemsSource=null;
        ModelStorageStatus.Text="Checking downloads…";
        UpdateModelStorageControls();
        try
        {
            var items=await Task.Run(()=>StoredModel.List(root,listing.Token),listing.Token);
            if(listing.IsCancellationRequested || !StorageOpen) return;
            if(root!=Models) { ModelStorageStatus.Text="Model folder changed. Refresh to see its downloads."; return; }
            var rows=items.Select(m=>new DownloadRow(m,m.InUse(_settings))).OrderBy(x=>x.InUse).ToArray();
            _listedFolder=root;
            StoredModels.ItemsSource=rows;
            StoredModels.SelectedItem=rows.FirstOrDefault(x=>x.Model.Id==selected) ?? rows.FirstOrDefault();
            ModelStorageStatus.Text=result ?? (rows.Length==0 ? "No complete speech downloads here." :
                rows.All(x=>x.InUse) ? "Switch models to free space." : "Only inactive downloads can be removed.");
        }
        catch(OperationCanceledException) { }
        catch(Exception) { if(!listing.IsCancellationRequested) ModelStorageStatus.Text="Couldn’t read the model folder. Check permissions and refresh."; }
        finally
        {
            if(_modelListing==listing) _modelListing=null;
            UpdateModelStorageControls();
        }
    }

    private async void RemoveModel_Click(object sender,RoutedEventArgs e)
    {
        if(!CanManageModels || _answer!=null || _modelListing!=null || Models!=_listedFolder ||
            StoredModels.SelectedItem is not DownloadRow row || !StoredModel.Catalog.Contains(row.Model) ||
            row.Model.InUse(_settings)) return;
        var root=Models;
        if(!await ConfirmAsync($"Remove {row.Model.Title}?",
            $"This permanently deletes the {row.Model.Size} download. Your notes stay on this PC. You can download the model again later.","Remove")) return;
        if(!CanManageModels || Models!=root || row.Model.InUse(_settings)) return;
        _setupTask=RemoveDownloadAsync(root,row.Model);
        await _setupTask;
    }

    private async Task RemoveDownloadAsync(string root,StoredModel model)
    {
        var previous=(State:_state,Title:MainStatus.Text,Detail:StatusDetail.Text);
        ModelStorageStatus.Text="Verifying files before removal…";
        SetStatus(State.Preparing,"Checking download",model.Title);
        string result;
        try
        {
            await Task.Run(()=>model.RemoveAsync(root,_settings,_shutdown.Token),_shutdown.Token);
            result=$"Removed {model.Title} · {model.Size}";
        }
        catch(OperationCanceledException) { result="Removal cancelled."; }
        catch(IOException ex) { result=ex.Message; }
        catch(Exception) { result="Couldn’t remove this download. Check folder permissions."; }
        if(_closing) return;
        SetStatus(previous.State,previous.Title,previous.Detail);
        ListDownloads(result);
    }
}
