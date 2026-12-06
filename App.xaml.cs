using System;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace KomariWidget;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wakeEvent;
    private Thread? _wakeListenerThread;
    private MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Keep memory footprint minimal (~60MB instead of ~490MB from D3D9 shader driver)
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        base.OnStartup(e);

        var desktopKey = NativeMethods.GetCurrentDesktopName();
        var mutexName = $"Local\\KomariDesktopWidget_Mutex_{desktopKey}";
        var wakeEventName = $"Local\\KomariDesktopWidget_Wake_{desktopKey}";

        _singleInstanceMutex = new Mutex(true, mutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            try
            {
                using var existingWake = EventWaitHandle.OpenExisting(wakeEventName);
                existingWake.Set();
            }
            catch
            {
                // Ignore if event not ready
            }
            Shutdown();
            return;
        }

        _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, wakeEventName);
        _wakeListenerThread = new Thread(ListenForWake)
        {
            IsBackground = true,
            Name = "WakeListener"
        };
        _wakeListenerThread.Start();

        DispatcherUnhandledException += (_, args) =>
        {
            LogError("DispatcherUnhandledException: " + args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            LogError("UnhandledException: " + args.ExceptionObject);
        };

        _mainWindow = new MainWindow();
        _mainWindow.ShowAndRefresh();
    }

    private static void LogError(string msg)
    {
        try
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KomariWidget");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "error.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}\n");
        }
        catch { }
    }

    private void ListenForWake()
    {
        try
        {
            while (_wakeEvent is not null && _wakeEvent.WaitOne())
            {
                Dispatcher.BeginInvoke(() => _mainWindow?.ShowAndRefresh());
            }
        }
        catch
        {
            // Shutting down
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _wakeEvent?.Dispose(); } catch { }
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        try { _singleInstanceMutex?.Dispose(); } catch { }
        base.OnExit(e);
    }
}
