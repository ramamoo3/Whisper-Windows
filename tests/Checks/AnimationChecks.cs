using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WhisperWindows;

static class AnimationChecks
{
    public static void Run()
    {
        var app=new App { ResourcesOnly=true };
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
        StandbyChecks.Hidden(page);
        var compact=new RecordingOverlay { StylePreset=OverlayStyle.Frosted, IndicatorTheme=FeedbackTheme.TheOG };
        var sizeCompact=RecordingOverlay.DimensionsFor(OverlayStyle.Frosted);
        compact.Scene.Measure(new Size(sizeCompact.Width,sizeCompact.Height));
        compact.Scene.Arrange(new Rect(0,0,sizeCompact.Width,sizeCompact.Height));
        if(compact.Scene.Width!=sizeCompact.Width || compact.Scene.Height!=sizeCompact.Height ||
            compact.Signal.Visibility!=Visibility.Collapsed || compact.Ribbon.ActualWidth<80 || compact.TextHost.ActualWidth<80)
            throw new Exception("Compact indicator must overlay the waveform");
        compact.StylePreset=OverlayStyle.Classic;
        if(compact.Signal.Visibility!=Visibility.Visible || Grid.GetColumnSpan(compact.TextHost)!=1)
            throw new Exception("Restore standard indicator");
        var views=new List<(VoiceRibbon art,RecordingOverlay overlay,MeetingIndicator indicator)>();
        var panel=new StackPanel { Background=new SolidColorBrush(Color.FromRgb(17,19,28)) };
        var size=new Size(820,88*Enum.GetValues<FeedbackTheme>().Length);
        foreach(var preset in Enum.GetValues<FeedbackTheme>())
        {
            page.AnimationChoice.SelectedIndex=(int)preset;
            if(page.SampleArt.Preset!=preset || MainWindow.ParseAnimation(preset.ToString())!=preset)
                throw new Exception("Picker mismatch");
            var overlay=new RecordingOverlay { StylePreset = OverlayStyle.Frosted, ProcessingOverride = null };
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
        void Inspect(string name)
        {
            var bounds=new Size(status.Width,status.Height);
            host.Measure(bounds);
            host.Arrange(new Rect(bounds));
            host.UpdateLayout();
            if(status.RedDot.Visibility!=Visibility.Collapsed || status.Stop.Visibility!=Visibility.Collapsed ||
                status.Stage.ActualWidth+9<status.Stage.DesiredSize.Width)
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
        bool opened=false;
        status.OfferNote(()=>opened=true);
        status.Processing("Summarizing","00:00:20 · 219 of 302 turns");
        status.DrawFeedback(FeedbackTheme.TheOG,1,true);
        Inspect("summarizing");
        status.OpenNote.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        if(!opened || status.OpenNote.Visibility!=Visibility.Visible || status.Detail.ActualWidth+9<status.Detail.DesiredSize.Width)
            throw new Exception("Open note unavailable during summary");
        status.Saved(Path.GetFullPath("example.md"),"Summary saved");
        if(status.OpenSaved.Visibility!=Visibility.Visible || status.MeetingArt.Visibility!=Visibility.Collapsed)
            throw new Exception("Saved folder action missing");
        Inspect("saved");
        status.Finish();
        RenderOverlayGallery();
        RenderProcessingGallery();
        foreach(var (_,overlay,indicator) in views) { overlay.Close(); indicator.Finish(); }
        page.Close();
        Console.WriteLine($"PASS {views.Count} animation presets, floating progress, fallback and reduced motion");
    }

    private static void RenderOverlayGallery()
    {
        Directory.CreateDirectory(".local-build");
        foreach(var style in new[]{OverlayStyle.Studio,OverlayStyle.Halo,OverlayStyle.Island,OverlayStyle.Helix,OverlayStyle.Stream})
        {
            var (sw,sh,_)=RecordingOverlay.DimensionsFor(style);
            byte[] RenderVisual(double sec,double level,bool motion,double width,FeedbackTheme theme=FeedbackTheme.Default)
            {
                var v=new OverlayVisual { Width=width, Height=sh, StylePreset=style, ThemePreset=theme };
                v.SeedPreview();
                v.SetPreviewState(RibbonPhase.Listening,sec,sec,level,"",motion,180);
                v.Measure(new Size(width,sh));
                v.Arrange(new Rect(0,0,width,sh));
                var b=new RenderTargetBitmap((int)width,(int)sh,96,96,PixelFormats.Pbgra32);
                b.Render(v);
                var px=new byte[(int)width*(int)sh*4];
                b.CopyPixels(px,(int)width*4,0);
                return px;
            }
            if(style is OverlayStyle.Studio or OverlayStyle.Helix or OverlayStyle.Stream && !RenderVisual(1.2,0.4,false,sw).SequenceEqual(RenderVisual(1.8,0.9,false,sw)))
                throw new Exception($"{style} reduced motion changed");
            if(RenderVisual(1.0,0.8,true,sw).SequenceEqual(RenderVisual(1.4,0.2,true,sw)))
                throw new Exception($"Static OverlayVisual {style}");
            if(RenderVisual(14.0,0.6,false,sw,FeedbackTheme.Default).SequenceEqual(RenderVisual(14.0,0.6,false,sw,FeedbackTheme.TheOG)))
                throw new Exception($"OverlayVisual {style} ignored Visual theme palette");
            if(style==OverlayStyle.Island) _=RenderVisual(10.0,0.5,true,68);
            if(style==OverlayStyle.Stream)
            {
                var swClock=System.Diagnostics.Stopwatch.StartNew();
                for(int f=0;f<60;f++) _=RenderVisual(f*0.04,0.55,true,sw);
                Console.WriteLine($"Stream Listening {swClock.Elapsed.TotalMilliseconds/60:F3} ms per offscreen frame");
            }
        }
        var root=new StackPanel { Background=new SolidColorBrush(Color.FromRgb(22,25,34)), Width=780 };
        root.Children.Add(new TextBlock
        {
            Text="Compact Recording Indicators — Listening · Transcribing · Done (Default + Themed)",
            Foreground=new SolidColorBrush(Color.FromRgb(235,238,246)),
            FontSize=14, FontWeight=FontWeights.SemiBold, Margin=new Thickness(24,18,24,12)
        });

        void AddRow(string label, OverlayStyle style, bool lightCard, FeedbackTheme theme=FeedbackTheme.Default)
        {
            var (w, h, r)=RecordingOverlay.DimensionsFor(style);
            var rowBg=lightCard ? new SolidColorBrush(Color.FromRgb(236,240,247)) : new SolidColorBrush(Color.FromRgb(30,34,46));
            var ink=lightCard ? new SolidColorBrush(Color.FromRgb(24,30,44)) : new SolidColorBrush(Color.FromRgb(230,234,242));
            var card=new Border { Background=rowBg, CornerRadius=new CornerRadius(12), Margin=new Thickness(18,0,18,9), Padding=new Thickness(18,10,18,10) };
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(196) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
            grid.Children.Add(new TextBlock { Text=label, Foreground=ink, FontSize=12.5, FontWeight=FontWeights.SemiBold, VerticalAlignment=VerticalAlignment.Center });

            (RibbonPhase phase, double sec, double level, string text)[] states=
            [
                (RibbonPhase.Listening, 14, 0.62, ""),
                (RibbonPhase.Processing, 14, 0.40, style==OverlayStyle.Frosted ? "Working…" : "Transcribing"),
                (RibbonPhase.Complete, 14, 0.0, "Done")
            ];
            for(int c=0;c<states.Length;c++)
            {
                var st=states[c];
                FrameworkElement pill;
                if(OverlayVisual.IsCustom(style))
                {
                    var vis=new OverlayVisual { Width=w, Height=h, StylePreset=style, ThemePreset=theme, LightTheme=lightCard };
                    vis.SeedPreview();
                    vis.SetPreviewState(st.phase, style is OverlayStyle.Helix or OverlayStyle.Stream ? 1.35 : st.sec, st.phase==RibbonPhase.Processing ? 0.6 : 0.12, st.level, st.text, true, 180);
                    pill=vis;
                }
                else
                {
                    var colors=FeedbackPalette.For(theme);
                    bool themed=theme!=FeedbackTheme.Default;
                    var frame=new Border
                    {
                        Width=w, Height=h, CornerRadius=new CornerRadius(r), ClipToBounds=true,
                        BorderThickness=new Thickness(0.75),
                        BorderBrush=themed ? FeedbackPalette.Paint(colors.First,26) : FeedbackPalette.Paint(lightCard ? 0x162036 : 0xffffff, 16),
                        Background=style==OverlayStyle.Frosted
                            ? FeedbackPalette.Paint(lightCard ? 0xf2f5fc : 0x161820, lightCard ? (byte)215 : (byte)204)
                            : (themed ? colors.Panel(false,228) : FeedbackPalette.Paint(lightCard ? 0xf5f7fc : 0x11131a, 228))
                    };
                    var host=new Grid();
                    if(style==OverlayStyle.Frosted)
                    {
                        host.Children.Add(new Border
                        {
                            CornerRadius=new CornerRadius(r),
                            Background=new LinearGradientBrush
                            {
                                StartPoint=new Point(0,0),
                                EndPoint=new Point(.18,1),
                                GradientStops={new(Color.FromArgb(0x14,255,255,255),0),new(Color.FromArgb(0x04,255,255,255),.36),new(Color.FromArgb(0x14,8,13,22),1)}
                            }
                        });
                        var rib=new VoiceRibbon { Margin=new Thickness(3,1,3,1), Preset=theme, LightTheme=lightCard && !themed };
                        for(int k=0;k<12;k++) rib.Update(st.phase, k*0.07, 0.25+0.55*Math.Pow(Math.Sin(k*0.7),2), true);
                        host.Children.Add(rib);
                        var wc=lightCard ? Color.FromArgb(0xC4,0xFA,0xF8,0xFF) : Color.FromArgb(0xCB,0x14,0x12,0x20);
                        host.Children.Add(new System.Windows.Shapes.Ellipse
                        {
                            Width=50, Height=18, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center,
                            Fill=new RadialGradientBrush { GradientStops={new(wc,.18),new(Color.FromArgb(0,wc.R,wc.G,wc.B),1)} }
                        });
                        host.Children.Add(new TextBlock
                        {
                            Text=st.phase==RibbonPhase.Listening ? "00:14" : st.text,
                            FontSize=10.5, FontWeight=FontWeights.SemiBold,
                            Foreground=lightCard ? FeedbackPalette.Paint(0x161b2a) : Brushes.White,
                            HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center
                        });
                    }
                    else
                    {
                        var inner=new Grid { Margin=new Thickness(10,0,10,0) };
                        inner.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(11) });
                        inner.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
                        inner.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(66) });
                        var dot=new System.Windows.Shapes.Ellipse
                        {
                            Width=7, Height=7, HorizontalAlignment=HorizontalAlignment.Left,
                            Fill=st.phase==RibbonPhase.Listening ? (themed ? FeedbackPalette.Paint(colors.First) : FeedbackPalette.Paint(0xec484e))
                                : st.phase==RibbonPhase.Processing ? (themed ? FeedbackPalette.Paint(colors.Last) : Brushes.DeepSkyBlue)
                                : Brushes.MediumSeaGreen
                        };
                        var rib=new VoiceRibbon { Margin=new Thickness(2,4,0,4), Preset=theme, LightTheme=lightCard && !themed };
                        for(int k=0;k<12;k++) rib.Update(st.phase, k*0.07, 0.22+0.55*Math.Pow(Math.Sin(k*0.7),2), true);
                        Grid.SetColumn(rib,1);
                        var lbl=new TextBlock
                        {
                            Text=st.phase==RibbonPhase.Listening ? "00:14" : st.text,
                            FontSize=st.phase==RibbonPhase.Listening ? 12 : 10.5, FontWeight=FontWeights.SemiBold,
                            Foreground=lightCard && !themed ? FeedbackPalette.Paint(0x181f30) : Brushes.White,
                            HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center
                        };
                        Grid.SetColumn(lbl,2);
                        inner.Children.Add(dot); inner.Children.Add(rib); inner.Children.Add(lbl);
                        host.Children.Add(inner);
                    }
                    frame.Child=host;
                    pill=frame;
                }
                pill.HorizontalAlignment=HorizontalAlignment.Center;
                pill.VerticalAlignment=VerticalAlignment.Center;
                Grid.SetColumn(pill,c+1);
                grid.Children.Add(pill);
            }
            card.Child=grid;
            root.Children.Add(card);
        }

        AddRow("Frosted · Default Light", OverlayStyle.Frosted, true);
        AddRow("Frosted · The OG Dark", OverlayStyle.Frosted, false, FeedbackTheme.TheOG);
        AddRow("Studio · Default", OverlayStyle.Studio, false);
        AddRow("Studio · The OG", OverlayStyle.Studio, false, FeedbackTheme.TheOG);
        AddRow("Halo · Default", OverlayStyle.Halo, false);
        AddRow("Halo · Aurora", OverlayStyle.Halo, false, FeedbackTheme.Aurora);
        AddRow("Island · Default", OverlayStyle.Island, false);
        AddRow("Island · The OG", OverlayStyle.Island, false, FeedbackTheme.TheOG);
        AddRow("Classic · The OG", OverlayStyle.Classic, false, FeedbackTheme.TheOG);
        AddRow("Helix · Muted", OverlayStyle.Helix, false);
        AddRow("Helix · Aurora", OverlayStyle.Helix, false, FeedbackTheme.Aurora);
        AddRow("Stream · Muted", OverlayStyle.Stream, false);
        AddRow("Stream · Cyberpunk", OverlayStyle.Stream, false, FeedbackTheme.Cyberpunk);

        root.Measure(new Size(780, double.PositiveInfinity));
        root.Arrange(new Rect(0,0,780,root.DesiredSize.Height));
        root.UpdateLayout();
        int pxW=780*2, pxH=(int)Math.Ceiling(root.DesiredSize.Height)*2;
        var bmp=new RenderTargetBitmap(pxW,pxH,192,192,PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs=File.Create(".local-build/overlay-styles.png");
        enc.Save(fs);
        RenderMutedShowcase();
    }

    private static void RenderMutedShowcase()
    {
        var root=new StackPanel { Background=new SolidColorBrush(Color.FromRgb(14,15,20)), Width=780 };
        root.Children.Add(new TextBlock
        {
            Text="Muted Text-Free Indicators (3× Zoom) — Helix & Stream",
            Foreground=new SolidColorBrush(Color.FromRgb(236,238,244)),
            FontSize=14, FontWeight=FontWeights.SemiBold, Margin=new Thickness(24,18,24,10)
        });
        string[] cols=["Listening", "Silent mic", "Transcribing", "Done"];
        var hdr=new Grid { Margin=new Thickness(20,0,20,6) };
        hdr.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(136) });
        foreach(var _ in cols) hdr.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
        for(int i=0;i<cols.Length;i++)
        {
            var t=new TextBlock { Text=cols[i], Foreground=new SolidColorBrush(Color.FromRgb(150,158,176)), FontSize=11, HorizontalAlignment=HorizontalAlignment.Center };
            Grid.SetColumn(t,i+1);
            hdr.Children.Add(t);
        }
        root.Children.Add(hdr);

        void Add(string label, OverlayStyle style, FeedbackTheme theme, bool lightBg=false)
        {
            var (w,h,_)=RecordingOverlay.DimensionsFor(style);
            var card=new Border
            {
                Background=lightBg ? new SolidColorBrush(Color.FromRgb(242,244,248)) : new SolidColorBrush(Color.FromRgb(22,24,31)),
                CornerRadius=new CornerRadius(12), Margin=new Thickness(18,0,18,10), Padding=new Thickness(14,14,14,14)
            };
            var g=new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(136) });
            for(int i=0;i<4;i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
            g.Children.Add(new TextBlock
            {
                Text=label, Foreground=lightBg ? new SolidColorBrush(Color.FromRgb(26,30,42)) : new SolidColorBrush(Color.FromRgb(224,228,236)),
                FontSize=12, FontWeight=FontWeights.SemiBold, VerticalAlignment=VerticalAlignment.Center
            });
            (RibbonPhase p, double t, double pt, double lvl, bool silent)[] states=
            [
                (RibbonPhase.Listening, 1.35, 0, 0.72, false),
                (RibbonPhase.Listening, 1.35, 0, 0.0, true),
                (RibbonPhase.Processing, 1.35, 0.65, 0.45, false),
                (RibbonPhase.Complete, 1.35, 0.16, 0.0, false)
            ];
            for(int i=0;i<states.Length;i++)
            {
                var s=states[i];
                var vis=new OverlayVisual { Width=w, Height=h, StylePreset=style, ThemePreset=theme, LightTheme=lightBg };
                vis.Update(s.p, s.t, s.pt, s.lvl, s.silent, "", true, 180);
                var vb=new Viewbox { Width=w*1.18, Child=vis, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
                Grid.SetColumn(vb,i+1);
                g.Children.Add(vb);
            }
            card.Child=g;
            root.Children.Add(card);
        }

        Add("Helix · Muted Dark", OverlayStyle.Helix, FeedbackTheme.Default, false);
        Add("Helix · Muted Light", OverlayStyle.Helix, FeedbackTheme.Default, true);
        Add("Helix · Snow Globe", OverlayStyle.Helix, FeedbackTheme.SnowGlobe, false);
        Add("Stream · Muted Dark", OverlayStyle.Stream, FeedbackTheme.Default, false);
        Add("Stream · Muted Light", OverlayStyle.Stream, FeedbackTheme.Default, true);
        Add("Stream · Aurora", OverlayStyle.Stream, FeedbackTheme.Aurora, false);
        Add("Stream · Cyberpunk", OverlayStyle.Stream, FeedbackTheme.Cyberpunk, false);

        root.Measure(new Size(780, double.PositiveInfinity));
        root.Arrange(new Rect(0,0,780,root.DesiredSize.Height));
        root.UpdateLayout();
        int pxW=780*3, pxH=(int)Math.Ceiling(root.DesiredSize.Height)*3;
        var bmp=new RenderTargetBitmap(pxW,pxH,288,288,PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs=File.Create(".local-build/muted-indicators.png");
        enc.Save(fs);
    }

    private static void RenderProcessingGallery()
    {
        Directory.CreateDirectory(".local-build");
        foreach(var style in new[]{OverlayStyle.Studio,OverlayStyle.Halo,OverlayStyle.Island,OverlayStyle.Helix,OverlayStyle.Stream})
        {
            var (sw,sh,_)=RecordingOverlay.DimensionsFor(style);
            byte[] RenderProc(bool external, FeedbackTheme procTheme, double phaseSec)
            {
                var host=new Grid { Width=sw, Height=sh };
                var vis=new OverlayVisual
                {
                    Width=sw, Height=sh, StylePreset=style, ThemePreset=FeedbackTheme.Default,
                    ExternalProcessingVisual=external
                };
                vis.SetPreviewState(RibbonPhase.Processing, 14, phaseSec, 0.45, style==OverlayStyle.Halo ? "Working…" : "Transcribing", true, 180);
                host.Children.Add(vis);
                if(external)
                {
                    var rib=new VoiceRibbon { Preset=procTheme, LightTheme=false, ClipToBounds=true };
                    RecordingOverlay.LayoutProcessRibbon(rib, style);
                    rib.Update(RibbonPhase.Processing, phaseSec, 0.45, true);
                    host.Children.Add(rib);
                }
                host.Measure(new Size(sw,sh));
                host.Arrange(new Rect(0,0,sw,sh));
                host.UpdateLayout();
                var b=new RenderTargetBitmap((int)sw,(int)sh,96,96,PixelFormats.Pbgra32);
                b.Render(host);
                var px=new byte[(int)sw*(int)sh*4];
                b.CopyPixels(px,(int)sw*4,0);
                return px;
            }
            var plain=RenderProc(false, FeedbackTheme.Default, 0.4);
            var ringA=RenderProc(true, FeedbackTheme.Psychedelic, 0.4);
            var ringB=RenderProc(true, FeedbackTheme.Psychedelic, 0.9);
            if(plain.SequenceEqual(ringA)) throw new Exception($"Processing override did not change {style}");
            if(ringA.SequenceEqual(ringB)) throw new Exception($"Processing override ring did not animate in {style}");
        }

        var root=new StackPanel { Background=new SolidColorBrush(Color.FromRgb(22,25,34)), Width=960 };
        root.Children.Add(new TextBlock
        {
            Text="Transcribing Animations — Custom Processing Themes Across All 7 Styles",
            Foreground=new SolidColorBrush(Color.FromRgb(235,238,246)),
            FontSize=14, FontWeight=FontWeights.SemiBold, Margin=new Thickness(24,18,24,12)
        });

        FeedbackTheme[] procThemes=[FeedbackTheme.SnowGlobe, FeedbackTheme.Aurora, FeedbackTheme.Cyberpunk, FeedbackTheme.Psychedelic, FeedbackTheme.TheOG];
        string[] headers=["Snow Globe", "Aurora", "Cyberpunk", "Psychedelic", "The OG"];
        var headerGrid=new Grid { Margin=new Thickness(18,0,18,6) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(136) });
        foreach(var _ in headers) headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
        for(int i=0;i<headers.Length;i++)
        {
            var h=new TextBlock
            {
                Text=headers[i], Foreground=new SolidColorBrush(Color.FromRgb(166,174,194)),
                FontSize=11, FontWeight=FontWeights.SemiBold, HorizontalAlignment=HorizontalAlignment.Center
            };
            Grid.SetColumn(h, i+1);
            headerGrid.Children.Add(h);
        }
        root.Children.Add(headerGrid);

        void AddProcRow(string label, OverlayStyle style, bool lightCard)
        {
            var (w, h, r)=RecordingOverlay.DimensionsFor(style);
            var rowBg=lightCard ? new SolidColorBrush(Color.FromRgb(236,240,247)) : new SolidColorBrush(Color.FromRgb(30,34,46));
            var ink=lightCard ? new SolidColorBrush(Color.FromRgb(24,30,44)) : new SolidColorBrush(Color.FromRgb(230,234,242));
            var card=new Border { Background=rowBg, CornerRadius=new CornerRadius(12), Margin=new Thickness(18,0,18,9), Padding=new Thickness(14,10,14,10) };
            var grid=new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(136) });
            for(int i=0;i<procThemes.Length;i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
            grid.Children.Add(new TextBlock { Text=label, Foreground=ink, FontSize=12, FontWeight=FontWeights.SemiBold, VerticalAlignment=VerticalAlignment.Center });

            for(int c=0;c<procThemes.Length;c++)
            {
                var pt=procThemes[c];
                FrameworkElement pill;
                if(OverlayVisual.IsCustom(style))
                {
                    var host=new Grid { Width=w, Height=h };
                    var vis=new OverlayVisual
                    {
                        Width=w, Height=h, StylePreset=style, ThemePreset=FeedbackTheme.Default,
                        LightTheme=lightCard, ExternalProcessingVisual=true
                    };
                    vis.SetPreviewState(RibbonPhase.Processing, 14, 0.45+c*0.25, 0.45, style is OverlayStyle.Helix or OverlayStyle.Stream ? "" : (style==OverlayStyle.Halo ? "Working…" : "Transcribing"), true, 180);
                    var rib=new VoiceRibbon { Preset=pt, LightTheme=false, ClipToBounds=true };
                    RecordingOverlay.LayoutProcessRibbon(rib, style);
                    rib.Update(RibbonPhase.Processing, 0.45+c*0.25, 0.45, true);
                    host.Children.Add(vis);
                    host.Children.Add(rib);
                    pill=host;
                }
                else
                {
                    bool frostedDarkGlass=style==OverlayStyle.Frosted && lightCard && pt is not (FeedbackTheme.Default or FeedbackTheme.TheOG);
                    var frame=new Border
                    {
                        Width=w, Height=h, CornerRadius=new CornerRadius(r), ClipToBounds=true,
                        BorderThickness=new Thickness(0.75),
                        BorderBrush=frostedDarkGlass ? FeedbackPalette.Paint(FeedbackPalette.For(pt).First,26)
                            : FeedbackPalette.Paint(lightCard ? 0x162036 : 0xffffff, 16),
                        Background=style==OverlayStyle.Frosted
                            ? (frostedDarkGlass ? FeedbackPalette.For(pt).Panel(false,220)
                                : FeedbackPalette.Paint(lightCard ? 0xf2f5fc : 0x161820, lightCard ? (byte)215 : (byte)204))
                            : FeedbackPalette.Paint(lightCard ? 0xf5f7fc : 0x11131a, 228)
                    };
                    var host=new Grid();
                    if(style==OverlayStyle.Frosted)
                    {
                        var rib=new VoiceRibbon { Margin=new Thickness(3,1,3,1), Preset=pt, LightTheme=lightCard && !frostedDarkGlass };
                        rib.Update(RibbonPhase.Processing, 0.45+c*0.25, 0.45, true);
                        host.Children.Add(rib);
                        var wc=frostedDarkGlass || !lightCard ? Color.FromArgb(0xCB,0x14,0x12,0x20) : Color.FromArgb(0xC4,0xFA,0xF8,0xFF);
                        host.Children.Add(new System.Windows.Shapes.Ellipse
                        {
                            Width=50, Height=18, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center,
                            Fill=new RadialGradientBrush { GradientStops={new(wc,.18),new(Color.FromArgb(0,wc.R,wc.G,wc.B),1)} }
                        });
                        host.Children.Add(new TextBlock
                        {
                            Text="Working…", FontSize=10.5, FontWeight=FontWeights.SemiBold,
                            Foreground=frostedDarkGlass || !lightCard ? Brushes.White : FeedbackPalette.Paint(0x161b2a),
                            HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center
                        });
                    }
                    else
                    {
                        var inner=new Grid { Margin=new Thickness(10,0,10,0) };
                        inner.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(11) });
                        inner.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1,GridUnitType.Star) });
                        inner.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(66) });
                        inner.Children.Add(new System.Windows.Shapes.Ellipse { Width=7, Height=7, HorizontalAlignment=HorizontalAlignment.Left, Fill=Brushes.DeepSkyBlue });
                        var rib=new VoiceRibbon { Margin=new Thickness(2,4,0,4), Preset=pt, LightTheme=lightCard };
                        rib.Update(RibbonPhase.Processing, 0.45+c*0.25, 0.45, true);
                        Grid.SetColumn(rib,1);
                        var lbl=new TextBlock
                        {
                            Text="Transcribing", FontSize=10.5, FontWeight=FontWeights.SemiBold,
                            Foreground=lightCard ? FeedbackPalette.Paint(0x181f30) : Brushes.White,
                            HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center
                        };
                        Grid.SetColumn(lbl,2);
                        inner.Children.Add(rib); inner.Children.Add(lbl);
                        host.Children.Add(inner);
                    }
                    frame.Child=host;
                    pill=frame;
                }
                pill.HorizontalAlignment=HorizontalAlignment.Center;
                pill.VerticalAlignment=VerticalAlignment.Center;
                Grid.SetColumn(pill, c+1);
                grid.Children.Add(pill);
            }
            card.Child=grid;
            root.Children.Add(card);
        }

        AddProcRow("Studio (Dark)", OverlayStyle.Studio, false);
        AddProcRow("Halo (Dark)", OverlayStyle.Halo, false);
        AddProcRow("Island (Dark)", OverlayStyle.Island, false);
        AddProcRow("Frosted (Light)", OverlayStyle.Frosted, true);
        AddProcRow("Frosted (Dark)", OverlayStyle.Frosted, false);
        AddProcRow("Classic (Dark)", OverlayStyle.Classic, false);
        AddProcRow("Helix (Dark)", OverlayStyle.Helix, false);
        AddProcRow("Stream (Dark)", OverlayStyle.Stream, false);

        root.Measure(new Size(960, double.PositiveInfinity));
        root.Arrange(new Rect(0,0,960,root.DesiredSize.Height));
        root.UpdateLayout();
        int pxW=960*2, pxH=(int)Math.Ceiling(root.DesiredSize.Height)*2;
        var bmp=new RenderTargetBitmap(pxW,pxH,192,192,PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs=File.Create(".local-build/processing-animations.png");
        enc.Save(fs);
    }
}
