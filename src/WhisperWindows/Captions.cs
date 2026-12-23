using System.Diagnostics;
using System.Windows;
using NAudio.Wave;
using Whisper.net;
using RectI=System.Drawing.Rectangle;

namespace WhisperWindows;

// A bounded second copy only while CC is open. The capture callback never waits
// for resampling, inference, the UI or a slow reader.
internal sealed class CaptionAudio(WaveFormat format, Stopwatch? clock = null)
{
    private readonly byte[] ring=new byte[checked(format.AverageBytesPerSecond*6)];
    private int cursor,count;
    private long lastWriteMs;
    private long windowStartMs;

    internal void Push(byte[] data,int length)
    {
        if(!Monitor.TryEnter(ring)) return;
        try
        {
            if(clock != null && length > 0)
            {
                long nowMs = clock.ElapsedMilliseconds;
                if(count == 0) windowStartMs = nowMs;
                else if(lastWriteMs > 0 && nowMs - lastWriteMs > 200)
                {
                    int gapBytes = (int)Math.Min(ring.Length, ((nowMs - lastWriteMs) * format.AverageBytesPerSecond / 1000) / format.BlockAlign * format.BlockAlign);
                    if(gapBytes > 0) WriteZeros(gapBytes);
                }
                lastWriteMs = nowMs;
            }
            int size=Math.Min(length,ring.Length);
            int first=Math.Min(size,ring.Length-cursor);
            Buffer.BlockCopy(data,length-size,ring,cursor,first);
            if(size>first) Buffer.BlockCopy(data,length-size+first,ring,0,size-first);
            count=Math.Min(count+size,ring.Length);
            cursor=(cursor+size)%ring.Length;
        }
        finally { Monitor.Exit(ring); }
    }

    private void WriteZeros(int length)
    {
        int size = Math.Min(length, ring.Length);
        int first = Math.Min(size, ring.Length - cursor);
        Array.Clear(ring, cursor, first);
        if (size > first) Array.Clear(ring, 0, size - first);
        count = Math.Min(count + size, ring.Length);
        cursor = (cursor + size) % ring.Length;
    }

    internal int Mix(float[] mix)
    {
        byte[] copy;
        int leadSamples = 0;
        lock(ring)
        {
            if(count==0) return 0;
            if(clock != null && windowStartMs > 0)
            {
                long ageMs = Math.Clamp(clock.ElapsedMilliseconds - windowStartMs, 0, 6000);
                double audioMs = count * 1000.0 / Math.Max(1, format.AverageBytesPerSecond);
                double leadMs = Math.Max(0, ageMs - audioMs);
                leadSamples = Math.Clamp((int)(leadMs * 16), 0, mix.Length);
            }
            copy=new byte[count];
            int start=(cursor-count+ring.Length)%ring.Length;
            int first=Math.Min(count,ring.Length-start);
            Buffer.BlockCopy(ring,start,copy,0,first);
            if(count>first) Buffer.BlockCopy(ring,0,copy,first,count-first);
            count=0;
            lastWriteMs=0;
            windowStartMs=0;
        }
        using var raw=new RawSourceWaveStream(copy,0,copy.Length,format);
        var mono=Meeting.Mono(raw.ToSampleProvider(),format);
        var samples=new float[mix.Length];
        int total=0;
        while(total<samples.Length)
        {
            int read=mono.Read(samples,total,samples.Length-total);
            if(read==0) break;
            total+=read;
        }
        int offset = Math.Min(leadSamples, Math.Max(0, mix.Length - total));
        for(int i=0;i<total && offset+i<mix.Length;i++) mix[offset+i]=Math.Clamp(mix[offset+i]+samples[i],-1,1);
        return Math.Min(mix.Length, offset + total);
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
        bool started=false;
        panel.Closed+=(_,_)=>
        {
            if(ReferenceEquals(_captions,panel)) _captions=null;
            try { cancel.Cancel(); } catch(ObjectDisposedException) { }
            session.EnableCaptions(false);
        };
        try
        {
            session.EnableCaptions(true);
            _floating.PlaceCaptions(panel);
            _captions=panel;
            panel.Show();
            _captionWorker=RunCaptions(session,_model,panel,cancel,RecognitionLanguage,TextRules.BuildWhisperPrompt(_settings.Spellings));
            started=true;
        }
        catch(Exception)
        {
            if(!started)
            {
                if(ReferenceEquals(_captions,panel)) _captions=null;
                session.EnableCaptions(false);
                try { panel.Close(); } catch(Exception) { }
                try { cancel.Cancel(); } catch(ObjectDisposedException) { }
                cancel.Dispose();
            }
            MeetingStatus.Text="Live captions unavailable. Recording continues.";
        }
    }

    // 384 audio tokens cover the complete six-second ring plus a margin.
    internal static WhisperProcessor CreateCaptionProcessor(WhisperFactory model, string language="auto", string? prompt = null)
    {
        var builder = SpeechLanguage.Builder(model,language).WithAudioContextSize(384).WithNoContext()
            .WithThreads(Math.Clamp(Environment.ProcessorCount/3,1,4));
        if (!string.IsNullOrEmpty(prompt)) builder.WithPrompt(prompt);
        return builder.Build();
    }

    private static async Task RunCaptions(Meeting session,IDisposable model,CaptionWindow panel,CancellationTokenSource cancel,string language,string? prompt)
    {
        var token=cancel.Token;
        try
        {
            var history=new CaptionHistory();
            await Task.Run(async ()=>
            {
                using var processor=model is WhisperFactory whisper ? CreateCaptionProcessor(whisper,language,prompt) : null;
                await panel.Dispatcher.InvokeAsync(()=>{ if(!token.IsCancellationRequested) panel.Publish(""); });
                using var cadence=new PeriodicTimer(TimeSpan.FromSeconds(3));
                int slow=0;
                while(await cadence.WaitForNextTickAsync(token))
                {
                    var watch=Stopwatch.StartNew();
                    var audio=session.CaptionChunk();
                    string text="";
                    if(audio.Length>3200 && audio.AsSpan().ContainsAnyExceptInRange(-.002f,.002f))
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
                            await panel.Dispatcher.InvokeAsync(()=>{ if(!token.IsCancellationRequested) panel.Publish("Captions paused because this model cannot keep up. Try Tiny English for your next recording. Your meeting is still recording."); });
                            return;
                        }
                    }
                    else slow=0;
                    if(history.Add(session.Elapsed,TextRules.CollapseRepeatedSentences(text.Trim())))
                    {
                        var snapshot=history.ToString();
                        await panel.Dispatcher.InvokeAsync(()=>{ if(!token.IsCancellationRequested) panel.Publish(snapshot); });
                    }
                }
            },token);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { }
        catch(Exception)
        {
            if(!token.IsCancellationRequested)
            {
                session.EnableCaptions(false);
                await panel.Dispatcher.InvokeAsync(()=>{ if(!token.IsCancellationRequested) panel.Publish("Captions unavailable. Recording continues. Close and reopen CC to retry."); });
            }
        }
        finally { cancel.Dispose(); }
    }
}
