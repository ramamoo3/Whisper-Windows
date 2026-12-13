using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WhisperWindows;

static class AnimationChecks
{
    public static void Run()
    {
        var app=new App();
        app.InitializeComponent();
        if (MainWindow.ParseAnimation(null)!=FeedbackTheme.Default ||
            MainWindow.ParseAnimation("Unknown")!=FeedbackTheme.Default)
            throw new Exception("Legacy settings must use default");
        var pcm=new NAudio.Wave.WaveFormat(16000,16,1);
        var stereo=NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
        if(Meeting.Peak(new byte[4],pcm)!=0 || Meeting.Peak(BitConverter.GetBytes(short.MinValue),pcm)!=1 ||
            Meeting.Peak([..BitConverter.GetBytes(float.NaN),..BitConverter.GetBytes(-.125f)],stereo)!=.5f)
            throw new Exception("Meter failed PCM, silence or stereo float test");
        var page=new MainWindow(true);
        var views=new List<(VoiceRibbon art,RecordingOverlay overlay,MeetingIndicator indicator)>();
        var panel=new StackPanel { Background=new SolidColorBrush(Color.FromRgb(17,19,28)) };
        var size=new Size(820,88*Enum.GetValues<FeedbackTheme>().Length);
        foreach(var preset in Enum.GetValues<FeedbackTheme>())
        {
            page.AnimationChoice.SelectedIndex=(int)preset;
            if(page.SampleArt.Preset!=preset || MainWindow.ParseAnimation(preset.ToString())!=preset)
                throw new Exception("Picker mismatch");
            var overlay=new RecordingOverlay();
            overlay.Ribbon.Preset=preset;
            overlay.Readouts.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,Brushes.White);
            var indicator=new MeetingIndicator(()=>{});
            var art=new VoiceRibbon {Width=108,Height=70, Preset=preset};
            views.Add((art,overlay,indicator));
            var row=new StackPanel { Orientation=Orientation.Horizontal,Height=88,Margin=new Thickness(18,0,0,0) };
            row.Children.Add(new TextBlock {Text=page.AnimationChoice.SelectedItem.ToString(),FontSize=19,
                FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,Width=128});
            row.Children.Add(art);
            void Attach(Window window)
            {
                var content=(FrameworkElement)window.Content;
                window.Content=null;
                content.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,Brushes.White);
                row.Children.Add(new Border { Width=window.Width, Height=window.Height, Child=content,
                    VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(22,0,0,0) });
            }
            Attach(overlay);
            Attach(indicator);
            panel.Children.Add(row);
        }
        var clock=(System.Windows.Threading.DispatcherTimer)typeof(MainWindow)
            .GetField("_animationClock",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(page)!;
        if(clock.IsEnabled) throw new Exception("Idle animation clock running");
        foreach(var (art,_,_) in views)
        foreach(var phase in new[]{RibbonPhase.Listening,RibbonPhase.Processing})
        {
            var sizeTest=new Size(78,54);
            var test=new VoiceRibbon {Preset=art.Preset};
            test.Measure(sizeTest);
            test.Arrange(new Rect(sizeTest));
            var bitmap=new RenderTargetBitmap(78,54,96,96,PixelFormats.Pbgra32);
            void Paint(int i)
            {
                test.Update(phase,i/25.0,.6,true);
                test.UpdateLayout();
                bitmap.Clear();
                bitmap.Render(test);
            }
            for(int i=0;i<20;i++) Paint(i);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<250;i++) Paint(i);
            Console.WriteLine($"{art.Preset} {phase} {watch.Elapsed.TotalMilliseconds/250:F3} ms per offscreen frame");
        }
        byte[] Render()
        {
            panel.Measure(size);
            panel.Arrange(new Rect(size));
            panel.UpdateLayout();
            var bmp=new RenderTargetBitmap(1640,(int)size.Height*2,192,192,PixelFormats.Pbgra32);
            bmp.Render(panel);
            var buffer=new byte[1640*bmp.PixelHeight*4];
            bmp.CopyPixels(buffer,1640*4,0);
            return buffer;
        }
        byte[] Update(int step,bool motion)
        {
            double t=step/25.0;
            bool listening=step<75;
            foreach(var (art,overlay,indicator) in views)
            {
                indicator.SetTime(motion ? $"00:05:{12+(int)t:00}" : "00:05:12");
                indicator.DrawFeedback(art.Preset,t,motion);
                overlay.Time.Text="00:0"+(motion?(int)t:0);
                overlay.Time.Visibility=listening ? Visibility.Visible : Visibility.Collapsed;
                overlay.Outcome.Text="Transcribing";
                overlay.Outcome.Visibility=listening ? Visibility.Collapsed : Visibility.Visible;
                overlay.Signal.Fill=listening ? Brushes.Tomato : Brushes.DeepSkyBlue;
                foreach(var target in new[]{art,overlay.Ribbon})
                    target.Update(listening ? RibbonPhase.Listening : RibbonPhase.Processing,
                        listening?t:t-3,.15+.69*Math.Pow(Math.Sin(t*5),2),motion);
            }
            return Render();
        }
        if(!Update(12,false).SequenceEqual(Update(44,false))) throw new Exception("Reduced motion changed");
        var initial=Update(0,true);
        byte[]? later=null,ring=null,turned=null;
        using Stream stream=Environment.GetEnvironmentVariable("WHISPER_RENDER_THEMES")=="1"
            ? File.Create(".local-build/feedback.bgra") : Stream.Null;
        for(int i=0;i<150;i++)
        {
            if(stream==Stream.Null && i!=45 && i!=95 && i!=106) continue;
            var frame=Update(i,true);
            if(i==45) later=frame;
            if(i==95) ring=frame;
            if(i==106) turned=frame;
            stream.Write(frame);
        }
        Directory.CreateDirectory(".local-build");
        if(!SystemParameters.HighContrast)
        for(int i=0;i<views.Count;i++)
        {
            // Compare only the VoiceRibbon pixel column (x=146..254 logical => 292..508 at 192 DPI)
            // so changing timer text cannot mask a frozen animation.
            bool moved=false;
            for(int row=i*176;row<(i+1)*176;row++)
            {
                int start=(row*1640+292)*4;
                if(!initial.AsSpan(start,216*4).SequenceEqual(later!.AsSpan(start,216*4))) { moved=true; break; }
            }
            if(!moved) throw new Exception("Static preset "+i);
            for(int row=i*176;row<(i+1)*176;row++)
            {
                int start=(row*1640+300)*4;
                if(!ring!.AsSpan(start,202*4).SequenceEqual(turned!.AsSpan(start,202*4))) break;
                if(row==(i+1)*176-1) throw new Exception("Static processing art "+i);
            }
        }
        var status=new MeetingIndicator(()=>throw new Exception("Stop called twice"));
        var host=(FrameworkElement)status.Content;
        var bounds=new Size(status.Width,status.Height);
        void Inspect(string name)
        {
            host.Measure(bounds);
            host.Arrange(new Rect(bounds));
            host.UpdateLayout();
            if(status.RedDot.Visibility!=Visibility.Collapsed || status.Stop.Visibility!=Visibility.Collapsed ||
                status.Stage.ActualWidth<status.Stage.DesiredSize.Width-1)
                throw new Exception("Incorrect processing indicator "+name);
            int pxW=(int)Math.Round(status.Width*2), pxH=(int)Math.Round(status.Height*2);
            var image=new RenderTargetBitmap(pxW,pxH,192,192,PixelFormats.Pbgra32);
            image.Render(host);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var file=File.Create(".local-build/indicator-"+name+".png");
            png.Save(file);
        }
        status.Processing("Transcribing","45%");
        Inspect("transcribing");
        status.Processing("Summarizing","2 of 3 sections");
        status.DrawFeedback(FeedbackTheme.TheOG,1,true);
        Inspect("summarizing");
        status.Saved(Path.GetFullPath("example.md"),"Summary saved");
        if(status.OpenSaved.Visibility!=Visibility.Visible || status.MeetingArt.Visibility!=Visibility.Collapsed)
            throw new Exception("Saved folder action missing");
        Inspect("saved");
        status.Finish();
        foreach(var (_,overlay,indicator) in views) { overlay.Close(); indicator.Finish(); }
        page.Close();
        Console.WriteLine($"PASS {views.Count} animation presets, floating progress, fallback and reduced motion");
    }
}
