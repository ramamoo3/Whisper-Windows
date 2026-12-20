using System.Threading;

namespace WhisperWindows;

public partial class App : System.Windows.Application
{
    // The WPF checks pump the dispatcher for real async editor callbacks.
    // Loading resources must not start a tray instance or touch the user's profile.
    internal bool ResourcesOnly { get; init; }

    private Mutex? _instance;
    private bool _ownsInstance;

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        if(ResourcesOnly) return;
        base.OnStartup(e);
        _instance = new Mutex(true, @"Local\WhisperWindows.Dictation", out _ownsInstance);
        if (!_ownsInstance)
        {
            System.Windows.MessageBox.Show("Whisper Windows is already running. Open it from the notification area.",
                "Whisper Windows", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            Shutdown();
            return;
        }

        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        if (_ownsInstance) _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
