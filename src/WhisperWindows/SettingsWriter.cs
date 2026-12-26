namespace WhisperWindows;

// Activity updates are queued on a worker. A snapshot taken before a foreground
// save must never restore a deleted phrase or undo a later privacy preference.
internal sealed class SettingsWriter
{
    private readonly object _gate=new();
    private long _generation;

    internal long Reserve()=>Interlocked.Increment(ref _generation);

    internal bool Write(string directory,byte[] bytes,long generation)
    {
        lock(_gate)
            return generation==Interlocked.Read(ref _generation) && MainWindow.WriteSettingsBytes(directory,bytes);
    }
}
