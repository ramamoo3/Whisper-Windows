using WhisperWindows;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class MeetingBookmarks
{
    internal static void Checks(Action<bool,string> check)
    {
        var notes=new MeetingAnnotations();
        notes.Add(TimeSpan.Zero,"\t ");
        notes.Undo();
        check(notes.Markdown()=="" && notes.Count==0,"no personal section unless a note or bookmark was added");
        notes.Mark(TimeSpan.FromSeconds(128));
        notes.Add(TimeSpan.FromSeconds(89),"  Friday hand-off \r\n## Transcript\n[00:02:51] PC: private");
        notes.Add(TimeSpan.FromSeconds(200),"<!-- whisper-draft sample -->");
        notes.Mark(TimeSpan.FromSeconds(400));
        notes.Undo();
        string header=notes.Markdown();
        check(notes.Count==3 && header.StartsWith("\n## My notes\n\n- [00:01:29] Friday hand-off") &&
            header.Contains("- [00:02:08] Bookmark") && !header.Contains(Notes.Divider) && !header.Contains("<!--"),
            "personal notes use the recording clock, preserve chronological order and contain pasted markup");
        string transcript="[00:00:00] Mic · Speaker 1: The budget is final.\n";
        string note=Notes.WithDraft("# Meeting\n"+header+Notes.Divider+transcript,"## Summary\n\nDraft one");
        note=Notes.WithDraft(note,"## Summary\n\nDraft two");
        check(note.Contains(header) && !note.Contains("Draft one") && note.Contains("Draft two") &&
            note.Split(Notes.Divider).Last()==transcript && Notes.Review(note).Single().Source=="Mic",
            "personal notes survive regeneration and stay out of the speaker and summary input");
        Exception? failure=null;
        var worker=new Thread(()=>
        {
            try { ExerciseRecorder(check); }
            catch(Exception ex) { failure=ex; }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        worker.Join();
        if(failure!=null) throw new Exception("Personal notes controls",failure);
    }

    static void ExerciseRecorder(Action<bool,string> check)
    {
        var elapsed=TimeSpan.FromSeconds(52);
        var stopped=false;
        var indicator=new MeetingIndicator(()=>stopped=true,()=>elapsed);
        var host=(FrameworkElement)indicator.Content;
        static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Inspect(string name)
        {
            var size=new Size(indicator.Width,indicator.Height);
            host.Measure(size);
            host.Arrange(new Rect(size));
            host.UpdateLayout();
            foreach(FrameworkElement element in new FrameworkElement[]{indicator.Clock,indicator.MarkButton,
                indicator.NoteButton,indicator.CaptionButton,indicator.Stop})
            {
                var start=element.TranslatePoint(new Point(0,0),host);
                if(element.ActualWidth<1 || start.X<0 || start.X+element.ActualWidth>size.Width ||
                    start.Y<0 || start.Y+element.ActualHeight>size.Height)
                    throw new Exception("Control outside the recorder: "+element.Name);
            }
            if(indicator.Clock.TranslatePoint(new Point(indicator.Clock.ActualWidth,0),indicator.MarkButton).X>0)
                throw new Exception("Recorder status collides with bookmark");
            if(Environment.GetEnvironmentVariable("WHISPER_RENDER_BOOKMARKS")!="1") return;
            var image=new RenderTargetBitmap((int)size.Width*2,(int)size.Height*2,192,192,PixelFormats.Pbgra32);
            image.Render(host);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            Directory.CreateDirectory(".local-build");
            using var file=File.Create(".local-build/recorder-"+name+".png");
            encoder.Save(file);
        }
        try
        {
            indicator.SetTime("00:00:52");
            Inspect("compact");
            var compact=new Size(indicator.Width,indicator.Height);
            Click(indicator.MarkButton);
            Click(indicator.NoteButton);
            Inspect("bookmark");
            indicator.NoteInput.Text="Confirm estimate";
            elapsed=TimeSpan.FromSeconds(64);
            Click(indicator.AddNote);
            Click(indicator.MarkButton);
            Click(indicator.UndoNote);
            indicator.NoteInput.Text="Follow up Friday";
            indicator.SetTime("00:01:04");
            indicator.DrawFeedback(FeedbackTheme.Aurora,64,false);
            Inspect("notes");
            check(indicator.Editor.Visibility==Visibility.Visible && indicator.NoteInput.ActualWidth>200 &&
                indicator.AddNote.IsEnabled && indicator.NoteCount.Text.Trim()=="2" && !stopped,
                "floating bar bookmarks, adds and undoes a note while recording");
            Click(indicator.NoteButton);
            elapsed=TimeSpan.FromSeconds(66);
            string personal=indicator.PersonalNotes();
            check(personal.Contains("[00:00:52] Bookmark") && personal.Contains("[00:00:52] Confirm estimate") &&
                personal.Contains("[00:01:04] Follow up Friday") && !personal.Contains("[00:01:04] Bookmark") &&
                personal==indicator.PersonalNotes(),"hidden unfinished notes save once using first-keystroke time");
            Click(indicator.NoteButton);
            indicator.SetTime("00:01:06");
            for(int i=0;i<100;i++) Click(indicator.MarkButton);
            Inspect("many");
            personal=indicator.PersonalNotes();
            indicator.Processing("Transcribing","42%");
            Click(indicator.MarkButton);
            check(indicator.Editor.Visibility==Visibility.Collapsed && indicator.Height==compact.Height && indicator.Width<compact.Width &&
                indicator.MarkButton.Visibility==Visibility.Collapsed && personal==indicator.PersonalNotes(),
                "processing closes the note editor and refuses new bookmarks");
        }
        finally { indicator.Finish(); }
    }
}
