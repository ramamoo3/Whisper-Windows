using System.Threading;
using System.Windows;
using System.Windows.Interop;

namespace WhisperWindows;

public partial class App : System.Windows.Application
{
    // The WPF checks pump the dispatcher for real async editor callbacks.
    // Loading resources must not start a tray instance or touch the user's profile.
    internal bool ResourcesOnly { get; init; }

    private Mutex? _instance;
    private bool _ownsInstance;
    private EventWaitHandle? _activateEvent;
    private EventWaitHandle? _shutdownEvent;
    private RegisteredWaitHandle? _activateWait;
    private RegisteredWaitHandle? _shutdownWait;
    private bool _handlingFatal;

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        if(ResourcesOnly) return;
        base.OnStartup(e);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            AppLog.Write("AppDomain", ex, args.IsTerminating ? "Terminating unhandled exception." : "Unhandled exception.");
            if (args.IsTerminating)
                try { (MainWindow as MainWindow)?.HandleSessionEnding(); } catch (Exception) { }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Write("TaskScheduler", args.Exception, "Unobserved background task exception.");
            args.SetObserved();
        };
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Write("Dispatcher", args.Exception, "Unhandled UI exception.");
            if (_handlingFatal) { args.Handled = true; return; }
            _handlingFatal = true;
            try { (MainWindow as MainWindow)?.HandleSessionEnding(); } catch (Exception) { }
            try
            {
                System.Windows.MessageBox.Show(
                    "Whisper Windows hit an unexpected error and needs to close. Active meeting audio was preserved.\n\nDetails were saved to:\n" + AppLog.LogPath,
                    "Whisper Windows", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception) { }
            args.Handled = true;
            Shutdown(1);
        };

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
        bool startInBackground = e.Args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        var window = new MainWindow();
        MainWindow = window;
        if (startInBackground && window.CanStartHidden)
        {
            new WindowInteropHelper(window).EnsureHandle();
            window.StartInBackground();
        }
        else
        {
            window.Show();
        }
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
