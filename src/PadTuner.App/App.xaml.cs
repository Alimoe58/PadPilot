using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace PadTuner.App;

public partial class App : Application
{
    // One PadTuner per Windows user session: two copies would fight over the controller, HidHide and the mod port.
    private const string InstanceName = @"Local\PadTuner.SingleInstance";
    private const string ShowWindowSignal = @"Local\PadTuner.ShowWindow";

    // Up to 1.4 the app was called PadPilot. Holding its name too keeps an old copy from running beside this one.
    private const string OldInstanceName = @"Local\PadPilot.SingleInstance";

    private Mutex? _instance;
    private Mutex? _oldInstance;
    private EventWaitHandle? _showWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnUiException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                CrashLog.Write(ex, "background thread");
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLog.Write(args.Exception, "task");
            args.SetObserved();
        };

        bool fromAutostart = e.Args.Contains(Autostart.Argument);
        bool afterUpdate = e.Args.Contains(UpdateViewModel.UpdatedArgument);
        // Right after an update the old version is still closing: wait for it instead of giving up.
        var patience = afterUpdate ? TimeSpan.FromSeconds(20) : TimeSpan.Zero;
        _instance = Acquire(InstanceName, patience);
        if (_instance == null)
        {
            // Already running: bring that window up (unless Windows is just starting us automatically) and leave.
            if (!fromAutostart && EventWaitHandle.TryOpenExisting(ShowWindowSignal, out var signal))
            {
                signal.Set();
                signal.Dispose();
            }
            Shutdown();
            return;
        }

        while ((_oldInstance = Acquire(OldInstanceName, patience)) == null)
        {
            if (fromAutostart || MessageBox.Show(Loc.Get("Rename_StillRunning"), "PadTuner",
                    MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK)
            {
                Shutdown();
                return;
            }
            patience = TimeSpan.FromSeconds(3); // it may still be closing
        }
        // Only now: PadPilot saves its settings when it closes.
        bool renamed = AppSettings.TakeOverFromPadPilot();

        // The window may live hidden in the tray, so the app ends only when MainWindow says so.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        Autostart.RefreshPath();

        var window = new MainWindow();
        MainWindow = window;
        if (AppSettings.Current.StartMinimized || fromAutostart)
            window.HideToTray();
        else
            window.Show();

        if (afterUpdate)
            window.UpdateFinished();
        else
            _ = PadTuner.Core.Updates.Updater.CleanUpAsync(Environment.ProcessPath ?? "", TimeSpan.Zero); // leftovers of an interrupted update
        if (renamed)
            window.ShowInfo(Loc.Get("Rename_Done"));

        _showWindow = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowSignal);
        var waiter = new Thread(() =>
        {
            try
            {
                while (_showWindow.WaitOne())
                    Dispatcher.BeginInvoke(window.ShowFromTray);
            }
            catch (ObjectDisposedException)
            {
                // PadTuner is closing.
            }
        }) { IsBackground = true, Name = "Second start" };
        waiter.Start();
    }

    /// <summary>The mutex if this process owns it now, null if another one still does.</summary>
    private static Mutex? Acquire(string name, TimeSpan patience)
    {
        var mutex = new Mutex(false, name);
        try
        {
            if (mutex.WaitOne(patience))
                return mutex;
        }
        catch (AbandonedMutexException)
        {
            return mutex; // the previous owner ended without letting go; it's ours now
        }
        mutex.Dispose();
        return null;
    }

    private static void Release(Mutex? mutex)
    {
        if (mutex == null)
            return;
        try
        {
            mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Not owned (closing after a failed start); nothing to release.
        }
        mutex.Dispose();
    }

    /// <summary>
    /// An error on the UI thread: write it to the crash log, tell the user, and close cleanly so the
    /// controller is released (triggers off, HidHide undone) instead of the process just vanishing.
    /// </summary>
    private void OnUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        CrashLog.Write(e.Exception, "UI");
        DispatcherUnhandledException -= OnUiException; // one report is enough if closing fails too
        try
        {
            MessageBox.Show(Loc.Format("Crash_Message", CrashLog.FilePath), "PadTuner", MessageBoxButton.OK, MessageBoxImage.Error);
            (MainWindow as MainWindow)?.Exit();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "closing after an error");
        }
        Shutdown(1);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWindow?.Dispose();
        Release(_oldInstance);
        Release(_instance);
        base.OnExit(e);
    }
}
