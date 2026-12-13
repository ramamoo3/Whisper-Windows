using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WhisperWindows;

static class Layout
{
    internal static void CheckScreens(string theme)
    {
        var app=new App();
        app.InitializeComponent();
#pragma warning disable WPF0001
        app.ThemeMode=theme=="light"? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
        var window=new MainWindow(true);
        // Illustrate the default bindings without registering global shortcuts.
        window.MeetingHint.Text=DictationShortcut.MeetingDefault.Display();
        window.HotkeyHint.Text=DictationShortcut.Default.Display();
        var content=(FrameworkElement)window.Content;
        foreach(var size in new[]{new Size(1280,720),new Size(968,720),new Size(720,440)})
        {
            window.Tour.Visibility=Visibility.Collapsed;
            window.Shell.Visibility=Visibility.Visible;
            Render("home");
            foreach(var preset in Enum.GetValues<FeedbackTheme>().Skip(1))
            {
                window.AnimationChoice.SelectedIndex=(int)preset;
                Render("theme-"+preset);
                var button=window.MeetingToggle;
                var label=button.Content?.ToString();
                if(label!="Record meeting" || button.ActualWidth<170 || button.ActualHeight<44 ||
                   button.TranslatePoint(new Point(),window.Stage).Y<window.Stage.ActualHeight)
                    throw new Exception($"Record button overlaps art or lost its label in {preset}");
                var glyph=(System.Windows.Controls.Border)button.Template.FindName("Glyph",button);
                if(glyph.Visibility!=Visibility.Visible || glyph.CornerRadius.TopLeft!=7)
                    throw new Exception("Missing record circle");
                button.Tag="stop";
                window.MeetingAction.Text="Stop meeting";
                content.UpdateLayout();
                if(glyph.CornerRadius.TopLeft!=2 || button.Content?.ToString()!="Stop meeting")
                    throw new Exception("Stop action did not update");
                foreach(double x in new[]{.15,.5,.85})
                {
                    var point=button.TranslatePoint(new Point(button.ActualWidth*x,button.ActualHeight/2),content);
                    // Raw visual hit tests also see the collapsed tour left by the previous size.
                    DependencyObject? hit=null;
                    VisualTreeHelper.HitTest(content,
                        element=>element is UIElement ui && (ui.Visibility!=Visibility.Visible || !ui.IsHitTestVisible)
                            ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
                        result=>{ hit=result.VisualHit; return HitTestResultBehavior.Stop; },
                        new PointHitTestParameters(point));
                    if(hit==null || (hit!=button && !button.IsAncestorOf(hit)))
                        throw new Exception($"Unreachable meeting control in {preset} at {size} {x} {point} hit={hit} {(hit as FrameworkElement)?.Name} enabled={button.IsEnabled}");
                }
                button.Tag="record";
                window.MeetingAction.Text="Record meeting";
            }
            window.AnimationChoice.SelectedIndex=0;
            content.UpdateLayout();
            if(window.Stage.Visibility==Visibility.Visible || window.LeftWave.Visibility!=Visibility.Visible ||
                window.MeetingAction.Visibility!=Visibility.Visible || window.MeetingToggle.Width!=80)
                throw new Exception("Default recorder not restored");
            if(window.MeetingOptions.ActualHeight>77) throw new Exception("Meeting options unexpectedly wrapped");
            window.HomePage.Visibility=Visibility.Collapsed;
            window.LibraryPage.Visibility=Visibility.Visible;
            window.LibraryResults.Visibility=Visibility.Visible;
            window.PageTitle.Text="Library";
            window.Files.ItemsSource=new[]{new MainWindow.Entry("","Meeting 2026-12-12 17-12-12",true),
                new MainWindow.Entry("","Dictation 2026-12-12 15-10-09",false)};
            window.ShowNote("# Meeting · Dec 12, 2026\n\n## Takeaways\n\n- The new release will support offline transcription.\n- The trial starts with a small group.\n\n## Summary\n\nThe team chose a smaller speech model for laptops after comparing memory use and speed. They will review feedback before expanding the trial.\n\n## Action items and reminders\n\n- Confirm the test schedule on Friday.\n\n## Transcript\n\n[00:00:00] Mic · Speaker 1: We decided to use a smaller model on the laptops.",true);
            Render("library");
            if(window.Files.ActualWidth>241 || window.Preview.ActualWidth<=window.Files.ActualWidth) throw new Exception("Library list too wide");
            var item1=new MainWindow.Dictation(DateTime.Today,"Test dictation",Guid.NewGuid());
            var item2=item1 with {Id=Guid.NewGuid()};
            window.Files.ItemsSource=new[]{new MainWindow.Entry(item1.FileName,"Dictation 2026-12-12 17-12-12",false,item1),
                new MainWindow.Entry(item2.FileName,"Dictation 2026-12-12 15-10-09",false,item2)};
            window.Files.SelectedIndex=0;
            if(!window.DeleteNotes.IsEnabled || window.SaveSession.Visibility!=Visibility.Visible) throw new Exception("Single selection unavailable");
            window.Files.SelectAll();
            if(!window.DeleteNotes.IsEnabled || window.DeleteNotes.Content.ToString()!="Delete (2)" ||
                window.SaveSession.Visibility==Visibility.Visible) throw new Exception("Multiple selection unavailable");
            window.Files.UnselectAll();
            if(window.DeleteNotes.IsEnabled) throw new Exception("Delete enabled without selection");
            window.LibraryPage.Visibility=Visibility.Collapsed;
            window.SettingsPage.Visibility=Visibility.Visible;
            window.PageTitle.Text="Settings";
            window.Suggestions.ItemsSource=Notes.Catalog;
            window.Suggestions.SelectedIndex=0;
            window.MoreModels.IsExpanded=true;
            window.SettingsPage.ScrollToTop();
            window.AnimationChoice.SelectedIndex=1;
            Render("settings");
            if(window.SampleArt.Preset!=FeedbackTheme.SnowGlobe || window.SampleArt.ActualHeight<38 ||
                window.AnimationChoice.ActualWidth<130) throw new Exception("Theme preview missing");
            window.AnimationChoice.SelectedIndex=0;
            window.SettingsPage.ScrollToVerticalOffset(window.SummaryCard.TranslatePoint(new Point(),window.SettingsPage).Y+window.SettingsPage.VerticalOffset);
            Render("summary");
            window.HomePage.Visibility=Visibility.Visible;
            window.SettingsPage.Visibility=Visibility.Collapsed;
            window.PageTitle.Text="Record";
            window.OpenTour();
            for(int i=0;i<7;i++)
            {
                window.ShowStep(i);
                Render("tour"+i);
                if(window.TourNext.ActualWidth<50 || window.TourNext.ActualHeight<15) throw new Exception("Missing tour action");
            }
            void Render(string page)
            {
                static void Reset(DependencyObject element)
                {
                    if(element is UIElement ui) ui.InvalidateMeasure();
                    for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++) Reset(VisualTreeHelper.GetChild(element,i));
                }
                Reset(content);
                ((System.Windows.Controls.Grid)content).Background=theme=="light"?Brushes.White: new SolidColorBrush(Color.FromRgb(24,25,31));
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                var image=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
                image.Render(content);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var file=File.Create($".local-build/{theme}-{size.Width}-{page}.png");
                png.Save(file);
            }
        }
        using var process=System.Diagnostics.Process.GetCurrentProcess();
        for(int batch=0;batch<4;batch++)
        {
            for(int i=0;i<50;i++)
            {
                window.OpenTour();
                for(int step=0;step<7;step++) window.ShowStep(step);
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            process.Refresh();
            Console.WriteLine($"{theme} {(batch+1)*50} tour cycles, managed heap {GC.GetTotalMemory(true)} bytes, {process.HandleCount} handles");
        }
        Console.WriteLine($"PASS {theme} layouts");
    }
}
