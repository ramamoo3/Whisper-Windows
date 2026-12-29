using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace WhisperWindows;

// A loopback capture stays on the device it was opened with. When someone
// connects a headset mid-call, Windows moves the call there and the original
// device goes silent. Follow the default playback device instead.
internal sealed class PlaybackCapture : IWaveIn
{
    private readonly Func<string?> current;
    private readonly Func<IWaveIn> open;
    private readonly TimeSpan interval;
    private readonly object gate=new();
    private IWaveIn? source,lost;
    private string? device;
    private System.Threading.Timer? timer;
    private int checking;
    private bool ended;

    public WaveFormat WaveFormat {get;set;}
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    internal PlaybackCapture() : this(DefaultDevice,()=>new WasapiLoopbackCapture(),TimeSpan.FromSeconds(2)) { }

    // The interval is zero in checks, which call Check themselves.
    internal PlaybackCapture(Func<string?> current,Func<IWaveIn> open,TimeSpan interval)
    {
        this.current=current;
        this.open=open;
        this.interval=interval;
        device=current();
        source=open();
        WaveFormat=source.WaveFormat;
        Attach(source);
    }

    private static string? DefaultDevice()
    {
        using var devices=new MMDeviceEnumerator();
        if(!devices.HasDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia)) return null;
        using var found=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
        return found.ID;
    }

    private void Attach(IWaveIn next)
    {
        next.DataAvailable+=OnData;
        next.RecordingStopped+=OnStopped;
    }

    private static void Release(IWaveIn old)
    {
        // A device that was just unplugged can fail to stop or close.
        try { old.StopRecording(); } catch(Exception) { }
        try { old.Dispose(); } catch(Exception) { }
    }

    public void StartRecording()
    {
        source!.StartRecording();
        if(interval>TimeSpan.Zero) timer=new System.Threading.Timer(_=>Check(),null,interval,interval);
    }

    internal void Check()
    {
        if(Interlocked.Exchange(ref checking,1)!=0) return;
        try
        {
            string? wanted;
            try { wanted=current(); }
            catch(Exception) { return; }
            IWaveIn? old;
            lock(gate)
            {
                old=lost;
                lost=null;
            }
            // Close an unplugged device here. Closing it inside its own stop
            // event would make the driver thread wait for itself.
            if(old!=null) Drop(old);
            lock(gate)
            {
                if(ended || wanted==null || wanted==device && source!=null) return;
                old=source;
                source=null;
            }
            // Never hold the lock while a driver stops or starts. Packets
            // still in flight from the previous device are ignored.
            if(old!=null) Drop(old);
            IWaveIn? next=null;
            try
            {
                next=open();
                Attach(next);
                lock(gate)
                {
                    if(!ended)
                    {
                        // The old device has closed, so no packet in its
                        // format can still arrive.
                        WaveFormat=next.WaveFormat;
                        device=wanted;
                        source=next;
                    }
                }
                bool late;
                lock(gate) late=ended;
                if(late) { Drop(next); return; }
                next.StartRecording();
                // Stop may arrive while the driver is still starting.
                lock(gate) late=ended;
                if(late) next.StopRecording();
            }
            // Windows can report a new device before it is ready. Try again
            // on the next check rather than ending the recording.
            catch(Exception)
            {
                bool stopping;
                lock(gate)
                {
                    stopping=ended && next!=null && source==next;
                    if(source==next) source=null;
                }
                if(next!=null) Drop(next);
                // A device that never started can't report that it stopped.
                if(stopping) RecordingStopped?.Invoke(this,new StoppedEventArgs());
            }
        }
        finally { Volatile.Write(ref checking,0); }
    }

    private void Drop(IWaveIn next)
    {
        next.DataAvailable-=OnData;
        next.RecordingStopped-=OnStopped;
        Release(next);
    }

    private void OnData(object? sender,WaveInEventArgs args)
    {
        lock(gate) if(ended || !ReferenceEquals(sender,source)) return;
        DataAvailable?.Invoke(this,args);
    }

    private void OnStopped(object? sender,StoppedEventArgs args)
    {
        lock(gate)
        {
            if(!ReferenceEquals(sender,source)) return;
            if(!ended)
            {
                // The device went away. The next check opens its replacement.
                lost=source;
                source=null;
                return;
            }
        }
        RecordingStopped?.Invoke(this,args);
    }

    public void StopRecording()
    {
        IWaveIn? active;
        lock(gate)
        {
            ended=true;
            active=source;
        }
        timer?.Dispose();
        if(active==null) RecordingStopped?.Invoke(this,new StoppedEventArgs());
        else active.StopRecording();
    }

    public void Dispose()
    {
        IWaveIn? active,gone;
        lock(gate)
        {
            ended=true;
            active=source;
            gone=lost;
            source=lost=null;
        }
        timer?.Dispose();
        if(gone!=null) Drop(gone);
        if(active==null) return;
        active.DataAvailable-=OnData;
        active.RecordingStopped-=OnStopped;
        active.Dispose();
    }
}
