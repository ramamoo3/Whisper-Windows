using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace WhisperWindows;

public partial class MeetingIndicator : Window
{
    private readonly Action _stop;
    private bool _finished;

    internal MeetingIndicator(Action stop)
    {
        _stop = stop;
        InitializeComponent();
        if (SystemParameters.HighContrast)
        {
            Stop.Foreground = System.Windows.SystemColors.ControlTextBrush;
            Stop.Background = System.Windows.SystemColors.ControlBrush;
            Stop.BorderBrush = System.Windows.SystemColors.ControlTextBrush;
            Shadow.Visibility = Visibility.Collapsed;
            Surface.Background = System.Windows.SystemColors.WindowBrush;
            Surface.BorderBrush = System.Windows.SystemColors.WindowTextBrush;
            Foreground = System.Windows.SystemColors.WindowTextBrush;
        }
    }

    internal void SetTime(string time)
    {
        Clock.Text = time;
        Title = "Recording meeting · " + time;
    }

    internal void Place()
    {
        var work = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        const uint flags = 0x0015; // Keep size, z order and keyboard focus.
        SetWindowPos(handle,IntPtr.Zero,work.Left,work.Top,0,0,flags);
        var scale = GetDpiForWindow(handle)/96d;
        SetWindowPos(handle,IntPtr.Zero,work.Right-(int)((Width+20)*scale),
            work.Bottom-(int)((Height+20)*scale),0,0,flags);
    }

    private void Drag(object sender,MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Stop_Click(object sender,RoutedEventArgs e) => _stop();

    // Closing just the indicator would leave an invisible recording running.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_finished) e.Cancel = true;
    }

    internal void Finish()
    {
        _finished = true;
        Close();
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window,IntPtr after,
        int x,int y,int width,int height,uint flags);
}
