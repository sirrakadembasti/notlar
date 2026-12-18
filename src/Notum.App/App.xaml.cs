using System.Runtime.InteropServices;
using System.Windows;
using Notum.App.Services;

namespace Notum.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\Notum_SingleInstance_Mutex_v1";
    private AppCompositionRoot? _root;
    private ITrayNotificationService? _trayService;
    private Mutex? _instanceMutex;
    private bool _allowRealClose;

    protected override void OnStartup(StartupEventArgs e)
    {
        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            ActivateExistingWindow();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.LogCrash("DispatcherUnhandledException", args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            AppLogger.LogCrash("AppDomain.UnhandledException", args.ExceptionObject as Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLogger.LogCrash("TaskScheduler.UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        base.OnStartup(e);

        _root = AppCompositionRoot.Create();
        _root.NotificationService.Start();
        _root.BackupService.Start();

        var mainWindow = _root.CreateMainWindow();
        MainWindow = mainWindow;

        _trayService = new TrayNotificationService();
        _trayService.Initialize();
        _trayService.OpenRequested += (_, _) => RestoreMainWindowFromTray(mainWindow);
        _trayService.NewNoteRequested += (_, _) =>
        {
            RestoreMainWindowFromTray(mainWindow);
            if (_root.MainViewModel.IsDashboardLocked) return;
            _ = AppLogger.RunSafeAsync(() => _root.MainViewModel.CreateNewNoteAsync(), "Tray.NewNote");
        };
        _trayService.ReminderClicked += (_, noteId) =>
        {
            RestoreMainWindowFromTray(mainWindow);
            if (_root.MainViewModel.IsDashboardLocked) return;
            _ = AppLogger.RunSafeAsync(() => _root.MainViewModel.OpenNoteByIdAsync(noteId), "Tray.OpenReminder");
        };
        _trayService.ExitRequested += (_, _) =>
        {
            _allowRealClose = true;
            mainWindow.Close();
        };

        _root.NotificationService.NewDueRemindersArrived += (_, dueList) =>
        {
            if (dueList.Count == 0 || _trayService is null) return;
            var first = dueList[0];
            var body = dueList.Count == 1
                ? $"{first.NoteTitle} — {first.Title}"
                : $"{first.Title} ve {dueList.Count - 1} hatırlatıcı daha";
            _trayService.ShowReminderToast("Notum Hatırlatıcısı", body, first.NoteId);
        };

        mainWindow.StateChanged += (_, _) =>
        {
            if (mainWindow.WindowState == WindowState.Minimized && _root.MainViewModel.MinimizeToTray)
            {
                mainWindow.Hide();
            }
        };
        mainWindow.ShouldHideToTrayOnClose = () => !_allowRealClose && _root.MainViewModel.MinimizeToTray;

        mainWindow.Show();
    }

    private void RestoreMainWindowFromTray(MainWindow window)
    {
        window.Dispatcher.Invoke(() =>
        {
            _root?.MainViewModel.OnRestoredFromTray();
            window.Show();
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }
            window.Activate();
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayService?.Dispose();
        _root?.Dispose();
        if (_instanceMutex is not null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
        }
        base.OnExit(e);
    }

    private static void ActivateExistingWindow()
    {
        try
        {
            var hwnd = FindWindow(null, "Notum — Yaz. Düzenle. Hatırla.");
            if (hwnd != IntPtr.Zero)
            {
                ShowWindow(hwnd, 9); // SW_RESTORE
                SetForegroundWindow(hwnd);
            }
        }
        catch
        {
            // Ignore window activation errors.
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
