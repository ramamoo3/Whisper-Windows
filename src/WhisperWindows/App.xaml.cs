using System.Threading;

namespace WhisperWindows;

public partial class App : System.Windows.Application
{
    private Mutex? _instance;
    private bool _ownsInstance;
    private EventWaitHandle? _activateEvent;
    private EventWaitHandle? _shutdownEvent;
    private RegisteredWaitHandle? _activateWait;
    private RegisteredWaitHandle? _shutdownWait;

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);
        _instance = new Mutex(true, @"Local\WhisperWindows.Dictation", out _ownsInstance);
        if (!_ownsInstance)
        {
            if (EventWaitHandle.TryOpenExisting(@"Local\WhisperWindows.Activate", out var activate))
            {
                using (activate) activate.Set();
            }
            else
            {
                System.Windows.MessageBox.Show("Whisper Windows is already running. Open it from the notification area.",
                    "Whisper Windows", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }

        try
        {
            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WhisperWindows.Activate");
            _shutdownEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\WhisperWindows.Shutdown");
            _activateWait = ThreadPool.RegisterWaitForSingleObject(_activateEvent, (_, _) =>
                Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.BringToFront()), null, Timeout.Infinite, false);
            _shutdownWait = ThreadPool.RegisterWaitForSingleObject(_shutdownEvent, (_, _) =>
                Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.RequestExternalQuit()), null, Timeout.Infinite, false);
        }
        catch (Exception) { }

        SessionEnding += (_, _) => (MainWindow as MainWindow)?.HandleSessionEnding();
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(System.Windows.ExitEventArgs e)
    {
        _activateWait?.Unregister(null);
        _shutdownWait?.Unregister(null);
        _activateEvent?.Dispose();
        _shutdownEvent?.Dispose();
        if (_ownsInstance) _instance?.ReleaseMutex();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
