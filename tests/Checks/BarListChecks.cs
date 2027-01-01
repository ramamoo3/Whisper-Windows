using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WhisperWindows;

// Opens the real dictation bar lists and points at their entries. The preview has
// to follow, and nothing may be chosen or saved until an entry is selected.
static class BarListChecks
{
    internal static void Run(Action<bool,string> check)
    {
        Exception? failure=null;
        var results=new List<(bool Passed,string Name)>();
        var worker=new Thread(()=>
        {
            try { Exercise((passed,name)=>results.Add((passed,name))); }
            catch(Exception ex) { failure=ex; }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        worker.Join();
        if(failure!=null) throw new Exception("Dictation bar lists",failure);
        foreach(var (passed,name) in results) check(passed,name);
    }

    private static void Settle(int milliseconds=120)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=(_,_)=>{ timer.Stop(); frame.Continue=false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    // Other windows on a busy PC can take focus and close the list. Entries are pointed at right after this returns.
    private static void Open(ComboBox list)
    {
        for(int attempt=0;attempt<20;attempt++)
        {
            list.IsDropDownOpen=true;
            Settle(60);
            if(list.IsDropDownOpen && list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count-1)!=null) return;
        }
        throw new Exception($"{list.Name} does not stay open");
    }

    private static void Point(ComboBox list,int index)
    {
        var row=(ComboBoxItem?)list.ItemContainerGenerator.ContainerFromIndex(index) ?? throw new Exception($"{list.Name} has no entry {index}");
        // Start from the deepest element, as the real pointer does.
        DependencyObject target=row;
        while(System.Windows.Media.VisualTreeHelper.GetChildrenCount(target)>0) target=System.Windows.Media.VisualTreeHelper.GetChild(target,0);
        ((UIElement)target).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=UIElement.MouseMoveEvent});
    }

    private static void Picture(FrameworkElement element,string name)
    {
        var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        image.Render(element);
        var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        Directory.CreateDirectory(".local-build");
        using var file=File.Create($".local-build/bar-{name}.png");
        png.Save(file);
    }

    private static void Exercise(Action<bool,string> check)
    {
        const BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        var app=new App {ResourcesOnly=true,ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.InitializeComponent();
#pragma warning disable WPF0001
        app.ThemeMode=ThemeMode.Light;
#pragma warning restore WPF0001
        // Layout-only windows never write the user's preferences.
        var window=new MainWindow(true){ShowInTaskbar=false,ShowActivated=false,Opacity=0};
        var settings=(MainWindow.UserSettings)typeof(MainWindow).GetField("_settings",hidden)!.GetValue(window)!;
        var overlay=(RecordingOverlay)typeof(MainWindow).GetField("_overlay",hidden)!.GetValue(window)!;
        try
        {
            window.Show();
            window.SettingsNavButton.IsChecked=true;
            window.OpenSettingsGroup(window.GoAppearancePanel);
            Settle();
            string before=System.Text.Json.JsonSerializer.Serialize(settings);
            var style=window.OverlayStyleChoice;
            int chosen=style.SelectedIndex;
            var barStyle=overlay.StylePreset;
            double width=window.OverlayPreviewFrame.Width;

            Open(style);
            int followed=0;
            foreach(var option in Enum.GetValues<OverlayStyle>())
            {
                Point(style,(int)option);
                if(window.OverlayPreviewFrame.Width==RecordingOverlay.DimensionsFor(option).Item1 && style.SelectedIndex==chosen && overlay.StylePreset==barStyle)
                    followed++;
            }
            check(followed==7,$"pointing at each of the 7 bar styles previews it beside the list ({followed})");
            Point(style,(int)OverlayStyle.Halo);
            Settle(300); // Let the list finish opening and the preview redraw before the pictures.
            Picture((FrameworkElement)window.Content,"page");
            Picture((FrameworkElement)((System.Windows.Controls.Primitives.Popup)style.Template.FindName("PART_Popup",style)).Child,"list");
            style.IsDropDownOpen=false;
            Settle();
            check(window.OverlayPreviewFrame.Width==width && style.SelectedIndex==chosen,"closing the style list brings the chosen bar back");
            // Layout-only windows skip the animation, so start it here. An open list closes when another
            // window takes focus, so report the pointer directly while the animation runs.
            window.HoverStyle((int)OverlayStyle.Halo);
            typeof(MainWindow).GetMethod("PreviewIndicator",hidden)!.Invoke(window,[false]);
            Settle(400);
            check(window.OverlayPreviewCustom.StylePreset==OverlayStyle.Halo && window.OverlayPreviewFrame.Width==RecordingOverlay.DimensionsFor(OverlayStyle.Halo).Item1 &&
                overlay.StylePreset==barStyle,"the preview animation plays in the style under the pointer");
            window.HoverStyle(null);

            var theme=window.AnimationChoice;
            var appTheme=window.HeroArt.Preset;
            Open(theme);
            Point(theme,(int)FeedbackTheme.Aurora);
            check(window.SampleArt.Preset==FeedbackTheme.Aurora && window.HeroArt.Preset==appTheme,"pointing at an app theme changes only its sample");
            theme.IsDropDownOpen=false;
            Settle();
            check(window.SampleArt.Preset==appTheme,"closing the theme list brings the chosen sample back");

            var colors=window.IndicatorThemeChoice;
            window.SetOverlayStyleSelection(OverlayStyle.Studio);
            var barColors=window.OverlayPreviewCustom.ThemePreset;
            var liveColors=overlay.IndicatorTheme;
            Open(colors);
            Point(colors,MainWindow.IndicatorThemeIndex("Aurora"));
            check(window.OverlayPreviewCustom.ThemePreset==FeedbackTheme.Aurora && overlay.IndicatorTheme==liveColors,"pointing at bar colors changes only the preview");
            colors.IsDropDownOpen=false;
            Settle();
            check(window.OverlayPreviewCustom.ThemePreset==barColors,"closing the color list brings the chosen colors back");
            window.SetOverlayStyleSelection((OverlayStyle)chosen);

            check(System.Text.Json.JsonSerializer.Serialize(settings)==before,"pointing at entries saves nothing");
            style.SelectedIndex=(int)OverlayStyle.Halo;
            check(overlay.StylePreset==OverlayStyle.Halo && window.OverlayPreviewFrame.Width==RecordingOverlay.DimensionsFor(OverlayStyle.Halo).Item1,
                "selecting a style applies it to the real bar");
            window.OverlayPositionChoice.SelectedIndex=(int)OverlayPosition.BottomCenter;
            var slider=window.BarSizeChoice;
            check(slider.Value==100 && overlay.BarScale==1 && window.BarSizeLabel.Text=="100%","the size slider starts at the normal size");
            slider.Focus();
            void Press(Key key) => slider.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(slider)!,Environment.TickCount,key)
                {RoutedEvent=Keyboard.KeyDownEvent});
            Press(Key.Right);
            check(slider.Value==110 && overlay.BarScale==1.1 && window.BarSizeLabel.Text=="110%",$"one arrow key press makes the real bar 10% larger ({slider.Value})");
            Press(Key.End);
            double largest=overlay.BarScale;
            Press(Key.Home);
            check(largest==2 && overlay.BarScale==.8,"the slider stops at 80% and 200%");
            slider.Value=137;
            check(slider.Value==137 && overlay.BarScale==1.4,"sizes between steps are rounded");
            slider.Value=100;
            check(overlay.PositionMode==OverlayPosition.BottomCenter && window.OverlayPreviewHint.Text.Contains("bottom center"),"selecting a position applies it to the real bar");
        }
        finally { window.Hide(); }
    }
}
