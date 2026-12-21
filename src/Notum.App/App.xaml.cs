using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "Local\\Notum_SingleInstance_Mutex_v1";
    private const string ActivatePipeCommand = "ACTIVATE";
    private static readonly string SingleInstancePipeName = BuildPipeName();

    private AppCompositionRoot? _root;
    private ITrayNotificationService? _trayService;
    private Mutex? _instanceMutex;
    private CancellationTokenSource? _pipeCts;
    private bool _allowRealClose;

    private static string BuildPipeName()
    {
        var rawUser = Environment.UserName ?? "default";
        var invalid = Path.GetInvalidFileNameChars();
        var cleanUser = new string(rawUser.Where(c => !invalid.Contains(c) && c != '\\' && c != '/').ToArray());
        return $"Notum_SingleInstance_Pipe_v1_{(string.IsNullOrWhiteSpace(cleanUser) ? "default" : cleanUser)}";
    }

    internal static string FormatReminderToastBody(IReadOnlyList<Reminder> dueList, bool isDashboardLocked)
    {
        if (dueList.Count == 0)
        {
            return "Zamanı gelen bir hatırlatıcınız var.";
        }

        if (isDashboardLocked)
        {
            return dueList.Count == 1
                ? "Zamanı gelen 1 hatırlatıcınız var. Detaylar için kilidi açın."
                : $"Zamanı gelen {dueList.Count} hatırlatıcınız var. Detaylar için kilidi açın.";
        }

        var first = dueList[0];
        return dueList.Count == 1
            ? $"{first.NoteTitle} — {first.Title}"
            : $"{first.Title} ve {dueList.Count - 1} hatırlatıcı daha";
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            SignalExistingInstance();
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

        _pipeCts = new CancellationTokenSource();
        StartSingleInstancePipeServer(mainWindow, _pipeCts.Token);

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
            var isLocked = _root.MainViewModel.IsDashboardLocked;
            var body = FormatReminderToastBody(dueList, isLocked);
            _trayService.ShowReminderToast("Notum Hatırlatıcısı", body, isLocked ? 0 : dueList[0].NoteId);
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

    private void StartSingleInstancePipeServer(MainWindow mainWindow, CancellationToken token)
    {
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        SingleInstancePipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 128, leaveOpen: true);
                    var msg = await reader.ReadLineAsync(token);
                    if (string.Equals(msg?.Trim(), ActivatePipeCommand, StringComparison.Ordinal))
                    {
                        RestoreMainWindowFromTray(mainWindow);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    AppLogger.LogError("App.SingleInstancePipeServer", ex);
                    try { await Task.Delay(250, token); } catch (OperationCanceledException) { break; }
                }
            }
        }, token);
    }

    private static void SignalExistingInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", SingleInstancePipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(1500);
            using var writer = new StreamWriter(client, Encoding.UTF8, bufferSize: 128, leaveOpen: true) { AutoFlush = true };
            writer.WriteLine(ActivatePipeCommand);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("App.SignalExistingInstance", ex);
        }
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
        if (_pipeCts is not null)
        {
            try { _pipeCts.Cancel(); } catch { }
            _pipeCts.Dispose();
            _pipeCts = null;
        }
        _trayService?.Dispose();
        _root?.Dispose();
        if (_instanceMutex is not null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
        }
        base.OnExit(e);
    }
}
