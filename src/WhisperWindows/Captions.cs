using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using NAudio.Wave;
using Whisper.net;
using RectI=System.Drawing.Rectangle;

namespace WhisperWindows;

// A bounded second copy only while CC is open. The capture callback never waits
// for resampling, inference, the UI or a slow reader.
internal sealed class CaptionAudio(WaveFormat format, Func<long>? elapsedMs)
{
    internal CaptionAudio(WaveFormat format,Stopwatch? clock=null)
        : this(format,clock==null?null:()=>clock.ElapsedMilliseconds) { }

    private readonly byte[] ring=new byte[checked(format.AverageBytesPerSecond*6)];
    // One worker per ring. Keep capture's critical section down to two copies,
    // with no allocation or conversion while the capture callback needs the lock.
    private readonly byte[] snapshot=new byte[checked(format.AverageBytesPerSecond*6)];
    private int cursor,count;
    private long lastWriteMs,windowBytes,written;
    private long windowStartMs=elapsedMs?.Invoke()??0;

    internal void Push(byte[] data,int length)
    {
        if(length<=0 || !Monitor.TryEnter(ring)) return;
        try
        {
            if(elapsedMs!=null)
            {
                long nowMs=elapsedMs();
                // Loopback stops sending packets in silence. Place the returning
                // packet at its actual onset, accounting for its own duration.
                // Silence *after* a packet must never shift earlier words.
                if(count==0 || nowMs-lastWriteMs>200)
                {
                    long end=(nowMs-windowStartMs)*format.AverageBytesPerSecond/1000;
                    long gap=end/format.BlockAlign*format.BlockAlign-windowBytes-length;
                    if(gap>0)
                    {
                        WriteZeros((int)Math.Min(ring.Length,gap));
                        windowBytes+=gap;
                    }
                }
                windowBytes+=length;
                lastWriteMs=nowMs;
            }
            int size=Math.Min(length,ring.Length);
            int first=Math.Min(size,ring.Length-cursor);
            Buffer.BlockCopy(data,length-size,ring,cursor,first);
            if(size>first) Buffer.BlockCopy(data,length-size+first,ring,0,size-first);
            count=Math.Min(count+size,ring.Length);
            cursor=(cursor+size)%ring.Length;
            written+=length;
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

    internal int Mix(float[] mix,bool consume=true)=>Mix(mix,consume,out _);

    internal int Mix(float[] mix,bool consume,out long receivedSamples)
    {
        int bytes;
        lock(ring)
        {
            receivedSamples=written*16000/format.AverageBytesPerSecond;
            bytes=count;
            int start=(cursor-count+ring.Length)%ring.Length;
            int first=Math.Min(count,ring.Length-start);
            Buffer.BlockCopy(ring,start,snapshot,0,first);
            if(count>first) Buffer.BlockCopy(ring,0,snapshot,first,count-first);
            if(consume)
            {
                count=0;
                windowBytes=0;
                lastWriteMs=0;
                windowStartMs=elapsedMs?.Invoke()??0;
            }
        }
        if(bytes==0) return 0;
        // Both live inputs deliver little-endian PCM after capture conversion.
        if(format.Encoding==WaveFormatEncoding.Pcm && format.BitsPerSample==16 &&
            format.SampleRate==16000 && format.Channels==1)
        {
            var pcm=MemoryMarshal.Cast<byte,short>(snapshot.AsSpan(0,bytes));
            int length=Math.Min(mix.Length,pcm.Length);
            for(int i=0;i<length;i++) mix[i]=Math.Clamp(mix[i]+pcm[i]/32768f,-1,1);
            return length;
        }
        using var raw=new RawSourceWaveStream(snapshot,0,bytes,format);
        var mono=Meeting.Mono(raw.ToSampleProvider(),format);
        var samples=new float[mix.Length];
        int total=0;
        while(total<samples.Length)
        {
            int read=mono.Read(samples,total,samples.Length-total);
            if(read==0) break;
            total+=read;
        }
        for(int i=0;i<total;i++) mix[i]=Math.Clamp(mix[i]+samples[i],-1,1);
        return total;
    }
}

// For signals below the usual mic gate, require two voice-like changes
// against a recent quieter frame. A flat hum, steady hiss, isolated click or
// digital silence alone must not trigger extra dictation work.
internal sealed class QuietSpeech
{
    private readonly float[] levels=new float[8]; // 480 ms at 60 ms per packet
    private int next,remaining;
    internal bool Push(float rms,float peak)
    {
        float low=float.MaxValue;
        foreach(var value in levels) if(value>0) low=Math.Min(low,value);
        levels[next]=rms;
        next=(next+1)%levels.Length;
        if(remaining>0) remaining--;
        if(rms<.00018f || peak<.0007f || peak<rms*2.5f || low>=rms*.2f) return false;
        bool repeated=remaining>0;
        remaining=16;
        return repeated;
    }
}

internal static class PreviewSignal
{
    // A cut inside a word can make Parakeet reject the entire packet. Add
    // decoder context only at hot edges. These samples never reach the saved
    // recording, meeting timestamps or the final dictation pass.
    internal static float[] PadParakeet(float[] audio)
    {
        int edge=Math.Min(1600,audio.Length);
        if(!Audible(audio.AsSpan(0,edge)) && !Audible(audio.AsSpan(audio.Length-edge))) return audio;
        const int pad=16000/4;
        var guarded=new float[audio.Length+pad*2];
        audio.CopyTo(guarded,pad);
        return guarded;
    }

    // The last packet can be a quiet syllable. Avoid dropping it solely due to
    // a low peak, while keeping very low-level background noise out of ASR.
    internal static bool Audible(ReadOnlySpan<float> audio)
    {
        if(audio.IsEmpty) return false;
        if(audio.ContainsAnyExceptInRange(-.002f,.002f)) return true;
        const int step=960;
        if(audio.Length<step*3) return false;
        var quiet=new QuietSpeech();
        for(int i=0;i+step<=audio.Length;i+=step)
        {
            var frame=audio.Slice(i,step);
            double sum=0;
            float peak=0;
            foreach(float sample in frame)
            {
                sum+=sample*sample;
                peak=Math.Max(peak,MathF.Abs(sample));
            }
            if(quiet.Push((float)Math.Sqrt(sum/step),peak)) return true;
        }
        return false;
    }
}

// Defer a possible partial word at a caption tick to the next decode. Only
// split at a real pause, and never repeat or discard any part of the input.
internal sealed class CaptionPhrases
{
    private float[] pending=[];
    internal float[] Take(float[] audio)
    {
        if(pending.Length>0)
        {
            audio=[..pending,..audio];
            pending=[];
        }
        if(audio.Length<16000 || !PreviewSignal.Audible(audio.AsSpan(^640))) return audio;
        int split=Meeting.FindQuietSplit(audio,audio.Length,audio.Length-11200,audio.Length-640);
        if(split<320 || split+320>audio.Length || PreviewSignal.Audible(audio.AsSpan(split-320,640))) return audio;
        pending=audio[split..];
        return audio[..split];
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

    // 384 audio tokens cover the complete six-second ring plus a pending word.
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
                var phrases=new CaptionPhrases();
                int slow=0;
                while(await cadence.WaitForNextTickAsync(token))
                {
                    var watch=Stopwatch.StartNew();
                    var audio=phrases.Take(session.CaptionChunk());
                    string text="";
                    if(PreviewSignal.Audible(audio))
                    {
                        // A final short word can be followed by no loopback
                        // packets at all. Pad that word instead of skipping it.
                        if(audio.Length<6400) Array.Resize(ref audio,6400);
                        SpeechChunks.Normalize(audio);
                        if(model is ISpeechRecognizer recognizer)
                            text=string.Join(" ",(await recognizer.Decode(
                                model is ParakeetSpeech ? PreviewSignal.PadParakeet(audio) : audio,token)).Select(s=>s.Text));
                        else
                            await foreach(var segment in processor!.ProcessAsync(audio,token))
                                text+=" "+segment.Text.Trim();
                    }
                    token.ThrowIfCancellationRequested();
                    if(watch.Elapsed.TotalSeconds>6)
                    {
                        if(++slow>=2)
                        {
                            session.EnableCaptions(false);
                            await panel.Dispatcher.InvokeAsync(()=>{ if(!token.IsCancellationRequested) panel.Publish("Captions paused because this model cannot keep up. Recording continues. Try a smaller model in Settings → Speech."); });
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
