using System.Diagnostics;
using System.Windows;
using Whisper.net;

namespace WhisperWindows;

internal sealed class DraftAudio(CaptionAudio ring)
{
    private readonly float[] buffer=new float[6*16000];
    private long inspected;

    // Only the newly captured interval can trigger another inference. Keep the
    // preceding speech for context without repeatedly decoding a paused mic.
    internal float[]? Next()
    {
        Array.Clear(buffer);
        int count=ring.Mix(buffer,false,out var received);
        int fresh=(int)Math.Clamp(received-inspected,0,count);
        if(count<6400 || fresh==0) return null;
        inspected=received;
        if(!PreviewSignal.Audible(buffer.AsSpan(count-fresh,fresh))) return null;
        var audio=count==buffer.Length ? buffer : buffer[..count];
        SpeechChunks.Normalize(audio);
        return audio;
    }
}

internal sealed class DraftPace(TimeSpan period)
{
    private bool slow;
    internal TimeSpan Delay { get; private set; }=TimeSpan.FromMilliseconds(Math.Min(1500,period.TotalMilliseconds));

    internal bool Continue(TimeSpan elapsed)
    {
        // A single slow first decode can be GPU kernel preparation. Do not let
        // an accumulated timer tick immediately launch another expensive pass.
        bool wasSlow=slow;
        slow=elapsed.TotalSeconds>3;
        Delay=TimeSpan.FromMilliseconds(Math.Max(Math.Min(400,period.TotalMilliseconds),period.TotalMilliseconds-elapsed.TotalMilliseconds));
        return !slow || !wasSlow;
    }
}

public partial class MainWindow
{
    private Task _draftWorker=Task.CompletedTask;
    private CancellationTokenSource? _draft;
    private volatile bool _draftVisible;

    private void StartDraft(CaptionAudio ring)
    {
        var cancel=CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _draft=cancel;
        LiveDraft.Text="Listening…";
        DraftPanel.Visibility=Visibility.Visible;
        DraftPanel.BringIntoView();
        HomePage.IsVisibleChanged+=DraftPageChanged;
        StateChanged+=DraftWindowChanged;
        UpdateDraftVisibility();
        _draftWorker=PreviewSpeech(ring,cancel);
    }

    private void DraftPageChanged(object sender,DependencyPropertyChangedEventArgs e)=>UpdateDraftVisibility();
    private void DraftWindowChanged(object? sender,EventArgs e)=>UpdateDraftVisibility();
    private void UpdateDraftVisibility()
    {
        if(_draft==null) return;
        _draftVisible=HomePage.IsVisible && IsVisible && WindowState!=WindowState.Minimized;
        if(!_draftVisible) LiveDraft.Text="Listening…";
    }

    private void StopDraft()
    {
        _draft?.Cancel();
        _draft=null;
        DraftPanel.Visibility=Visibility.Collapsed;
        LiveDraft.Text="";
    }

    private async Task PreviewSpeech(CaptionAudio ring,CancellationTokenSource cancel)
    {
        var token=cancel.Token;
        try
        {
            // An idle model load can be reused by final transcription, even on a quick release.
            await WakeSpeech(_shutdown.Token);
            var model=_model!;
            var language=RecognitionLanguage;
            var prompt=TextRules.BuildWhisperPrompt(_settings.Spellings);
            await Task.Run(()=>RunDraft(model,ring,language,prompt,text=>
                Dispatcher.InvokeAsync(()=>{
                    if(!token.IsCancellationRequested && _draftVisible && _state==State.Recording) LiveDraft.Text=text;
                }).Task,TimeSpan.FromSeconds(2),token,()=>_draftVisible),token);
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested) { }
        catch(Exception)
        {
            if(!token.IsCancellationRequested) LiveDraft.Text="Preview unavailable. Your dictation is still recording.";
        }
        finally
        {
            HomePage.IsVisibleChanged-=DraftPageChanged;
            StateChanged-=DraftWindowChanged;
            if(_draft==cancel) _draft=null;
            cancel.Dispose();
        }
    }

    // Bounded preview only. Re-decode the most recent six seconds instead of
    // concatenating fragments, so words cut at the tick can be revised.
    internal static async Task RunDraft(IDisposable model,CaptionAudio ring,string language,string? prompt,
        Func<string,Task> publish,TimeSpan period,CancellationToken token,Func<bool>? visible=null)
    {
        var pace=new DraftPace(period);
        using var processor=model is WhisperFactory whisper ? CreateCaptionProcessor(whisper,language,prompt) : null;
        var input=new DraftAudio(ring);
        string previous="";
        while(true)
        {
            await Task.Delay(pace.Delay,token);
            if(visible?.Invoke()==false)
            {
                previous="";
                pace.Continue(TimeSpan.Zero);
                continue;
            }
            var samples=input.Next();
            if(samples==null)
            {
                pace.Continue(TimeSpan.Zero);
                continue;
            }
            var clock=Stopwatch.StartNew();
            string text;
            if(model is ISpeechRecognizer recognizer)
            {
                if(model is ParakeetSpeech) samples=PreviewSignal.PadParakeet(samples);
                text=string.Join(" ",(await recognizer.Decode(samples,token)).Select(s=>s.Text));
            }
            else
            {
                var parts=new List<string>();
                await foreach(var segment in processor!.ProcessAsync(samples,token)) parts.Add(segment.Text);
                text=TextRules.CollapseRepeatedSegments(parts);
            }
            token.ThrowIfCancellationRequested();
            text=text.Trim();
            if(previous!=text && TranscriptClipboard.HasWords(text))
            {
                await publish(text);
                previous=text;
            }
            token.ThrowIfCancellationRequested();
            if(!pace.Continue(clock.Elapsed))
            {
                await publish((previous.Length>0?previous+Environment.NewLine:"")+"Preview paused to keep dictation responsive. Recording continues.");
                return;
            }
        }
    }
}
