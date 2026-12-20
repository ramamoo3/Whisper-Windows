using System.Diagnostics;
using System.Windows;
using NAudio.Wave;
using Whisper.net;
using RectI=System.Drawing.Rectangle;

namespace WhisperWindows;

// A bounded second copy only while CC is open. The capture callback never waits
// for resampling, inference, the UI or a slow reader.
internal sealed class CaptionAudio(WaveFormat format)
{
    private readonly byte[] ring=new byte[checked(format.AverageBytesPerSecond*6)];
    private int cursor,count;
    internal void Push(byte[] data,int length)
    {
        if(!Monitor.TryEnter(ring)) return;
        try
        {
            int size=Math.Min(length,ring.Length);
            int first=Math.Min(size,ring.Length-cursor);
            Buffer.BlockCopy(data,length-size,ring,cursor,first);
            if(size>first) Buffer.BlockCopy(data,length-size+first,ring,0,size-first);
            count=Math.Min(count+size,ring.Length);
            cursor=(cursor+size)%ring.Length;
        }
        finally { Monitor.Exit(ring); }
    }

    internal int Mix(float[] mix)
    {
        byte[] copy;
        lock(ring)
        {
            if(count==0) return 0;
            copy=new byte[count];
            int start=(cursor-count+ring.Length)%ring.Length;
            int first=Math.Min(count,ring.Length-start);
            Buffer.BlockCopy(ring,start,copy,0,first);
            if(count>first) Buffer.BlockCopy(ring,0,copy,first,count-first);
            count=0;
        }
        using var raw=new RawSourceWaveStream(copy,0,copy.Length,format);
        var mono=Meeting.Mono(raw.ToSampleProvider(),format);
        var samples=new float[mix.Length];
        int n=mono.Read(samples,0,samples.Length);
        for(int i=0;i<n;i++) mix[i]=Math.Clamp(mix[i]+samples[i],-1,1);
        return n;
    }
}

internal sealed class CaptionHistory
{
    private readonly Queue<(TimeSpan At,string Text)> rows=[];
    private int chars;
    internal bool Add(TimeSpan at,string text)
    {
        bool changed=false;
        if(!string.IsNullOrWhiteSpace(text))
        {
            text=text[..Math.Min(text.Length,1500)];
            rows.Enqueue((at,text));
            chars+=text.Length;
            changed=true;
        }
        while(rows.TryPeek(out var first) && (at-first.At>=TimeSpan.FromMinutes(3) || chars>12000 || rows.Count>90))
        {
            chars-=rows.Dequeue().Text.Length;
            changed=true;
        }
        return changed;
    }
    public override string ToString()=>string.Join(Environment.NewLine,rows.Select(r=>r.Text));

    internal static RectI Position(RectI work,RectI bar,double width,double height,double scale)
    {
        int gap=(int)(scale*6);
        int w=Math.Min(work.Width,(int)(width*scale)),h=Math.Min(work.Height,(int)(height*scale));
        int left=bar.Left-work.Left-gap,right=work.Right-bar.Right-gap;
        int x=bar.Left,y=bar.Bottom-h;
        if(Math.Max(left,right)>=300*scale)
        {
            w=Math.Min(w,Math.Max(left,right));
            x=right>=left ? bar.Right+gap : bar.Left-w-gap;
        }
        else y=bar.Top-work.Top>=h+gap ? bar.Top-h-gap : bar.Bottom+gap;
        return new(Math.Clamp(x,work.Left,work.Right-w),Math.Clamp(y,work.Top,work.Bottom-h),w,h);
    }
}

public partial class MainWindow
{
    private CaptionWindow? _captions;
    private Task _captionWorker=Task.CompletedTask;
    private void ToggleLive()
    {
        if(_captions!=null) { _captions.Close(); return; }
        if(_meeting is not Meeting session || _model==null || _floating==null) return;
        if(!_captionWorker.IsCompleted) { MeetingStatus.Text="Captions are stopping. Try again in a moment."; return; }
        var panel=new CaptionWindow {Owner=_floating,Icon=Icon};
        var cancel=CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _captions=panel;
        panel.Closed+=(_,_)=>
        {
            _captions=null;
            cancel.Cancel();
            session.EnableCaptions(false);
            cancel.Dispose();
        };
        try
        {
            session.EnableCaptions(true);
            _floating.PlaceCaptions(panel);
            panel.Show();
            _captionWorker=RunCaptions(session,_model,panel,cancel.Token,RecognitionLanguage);
        }
        catch(Exception) { panel.Close(); MeetingStatus.Text="Live captions unavailable. Recording continues."; }
    }

    // 384 audio tokens cover the complete six-second ring plus a margin.
    internal static WhisperProcessor CreateCaptionProcessor(WhisperFactory model,string language="auto") =>
        SpeechLanguage.Builder(model,language).WithAudioContextSize(384).WithNoContext()
            .WithThreads(Math.Clamp(Environment.ProcessorCount/3,1,4)).Build();

    private static async Task RunCaptions(Meeting session,IDisposable model,CaptionWindow panel,CancellationToken token,string language)
    {
        try
        {
            var history=new CaptionHistory();
            await Task.Run(async ()=>
            {
                using var processor=model is WhisperFactory whisper ? CreateCaptionProcessor(whisper,language) : null;
                using var cadence=new PeriodicTimer(TimeSpan.FromSeconds(3));
                int slow=0;
                while(await cadence.WaitForNextTickAsync(token))
                {
                    var watch=Stopwatch.StartNew();
                    var audio=session.CaptionChunk();
                    string text="";
                    if(audio.Length>3200 && audio.Any(s=>Math.Abs(s)>.006))
                    {
                        if(model is ParakeetSpeech parakeet)
                            text=string.Join(" ",(await parakeet.Decode(audio,token)).Select(s=>s.Text));
                        else
                            await foreach(var segment in processor!.ProcessAsync(audio,token))
                                text+=" "+segment.Text.Trim();
                    }
                    if(watch.Elapsed.TotalSeconds>6)
                    {
                        if(++slow>=2)
                        {
                            session.EnableCaptions(false);
                            await panel.Dispatcher.InvokeAsync(()=>panel.Publish("Captions paused because this model cannot keep up. Try Tiny English for your next recording. Your meeting is still recording."));
                            return;
                        }
                    }
                    else slow=0;
                    if(history.Add(session.Elapsed,text.Trim()))
                    {
                        var snapshot=history.ToString();
                        await panel.Dispatcher.InvokeAsync(()=>{ if(!token.IsCancellationRequested) panel.Publish(snapshot); });
                    }
                }
            },token);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { }
        catch(Exception) { if(!token.IsCancellationRequested) { session.EnableCaptions(false); panel.Publish("Captions unavailable. Recording continues. Close and reopen CC to retry."); } }
    }
}
