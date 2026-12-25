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
    private const string UpdatedArgument = "--guncellendi"; // Passed by the installer (kurulum/Notum.iss) after an update.
    private static readonly string SingleInstancePipeName = BuildPipeName();

    private AppCompositionRoot? _root;
    private ITrayNotificationService? _trayService;
    private IdleLockMonitor? _idleLockMonitor;
    private System.Windows.Threading.DispatcherTimer? _updateTimer;
    private Mutex? _instanceMutex;
    private CancellationTokenSource? _pipeCts;
    private bool _allowRealClose;
    private bool _restartAfterExit;
    private int _handlingDispatcherError;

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
            return L.T("Zamanı gelen bir hatırlatıcınız var.");
        }

        if (isDashboardLocked)
        {
            return dueList.Count == 1
                ? L.T("Zamanı gelen 1 hatırlatıcınız var. Detaylar için kilidi açın.")
                : L.F($"Zamanı gelen {dueList.Count} hatırlatıcınız var. Detaylar için kilidi açın.");
        }

        var first = dueList[0];
        return dueList.Count == 1
            ? $"{first.NoteTitle} — {first.Title}"
            : L.F($"{first.Title} ve {dueList.Count - 1} hatırlatıcı daha");
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        bool startedAtSignIn = e.Args.Contains(AutoStartService.StartupArgument);
        if (startedAtSignIn && new AutoStartService().ShouldStayClosedAtSignIn())
        {
            Shutdown();
            return;
        }

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            if (!startedAtSignIn) SignalExistingInstance();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.LogCrash("DispatcherUnhandledException", args.Exception);
            if (args.Exception is not OutOfMemoryException and not StackOverflowException)
            {
                args.Handled = true;
                if (Interlocked.CompareExchange(ref _handlingDispatcherError, 1, 0) == 0)
                {
                    try
                    {
                        var logPath = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "Notum",
                            "crash.log");
                        MessageBox.Show(
                            L.F($"Beklenmeyen bir arayüz hatası oluştu ve günlüğe kaydedildi:\n{args.Exception.Message}\n\nGünlük: {logPath}"),
                            "Notum",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _handlingDispatcherError, 0);
                    }
                }
            }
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
        SessionEnding += OnSessionEnding;

        base.OnStartup(e);

        try
        {
            var databasePath = new Data.SqliteConnectionFactory().DatabasePath;
            L.Use(LanguageSetting.Read(databasePath, System.Globalization.CultureInfo.CurrentUICulture));
            _root = AppCompositionRoot.Create(databasePath);
            if (_root.StartupHealth.IsHealthy) LanguageSetting.SaveIfMissing(databasePath, L.Current.Code);
            if (!_root.StartupHealth.IsHealthy)
            {
                AppLogger.LogError("App.StartupQuickCheck", new InvalidOperationException(_root.StartupHealth.Details));
                MessageBox.Show(
                    L.F($"Veritabanı açılış sağlık kontrolünde sorun tespit edildi:\n{_root.StartupHealth.Details}\n\n") +
                    L.T("Veri kaybını önlemek için Ayarlar > Yedekle / Dışa Aktar bölümünden son yedeğinizi geri yüklemeniz veya Bütünlük Denetimi çalıştırmanız önerilir."),
                    L.T("Notum — Veritabanı Sağlık Uyarısı"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            _root.NotificationService.Start();
            _root.BackupService.Start();
            if (_root.StartupHealth.IsHealthy)
            {
                _root.RetentionService.Start();
            }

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
                _trayService.ShowReminderToast(L.T("Notum Hatırlatıcısı"), body, isLocked ? 0 : dueList[0].NoteId);
            };

            mainWindow.StateChanged += (_, _) =>
            {
                if (mainWindow.IsLoaded && mainWindow.WindowState == WindowState.Minimized && _root.MainViewModel.MinimizeToTray)
                {
                    // Minimizing keeps the taskbar button; only closing hides the window to the tray.
                    // The "lock when back from the tray" choice still covers a minimized window.
                    _ = AppLogger.RunSafeAsync(async () =>
                    {
                        await _root.MainViewModel.OnClosingAsync();
                        _root.MainViewModel.OnRestoredFromTray();
                    }, "App.MinimizeFlush");
                }
            };
            mainWindow.RestartRequested = () =>
            {
                _restartAfterExit = true;
                CloseForGood(mainWindow);
            };
            mainWindow.ShouldHideToTrayOnClose = () => !_allowRealClose && _root.MainViewModel.MinimizeToTray;

            _idleLockMonitor = new IdleLockMonitor();
            _idleLockMonitor.SessionLocked += (_, _) => mainWindow.Dispatcher.BeginInvoke(() =>
            {
                try { _root?.MainViewModel.OnWindowsSessionLocked(); }
                catch (Exception ex) { AppLogger.LogError("App.SessionLocked", ex); }
            });
            _idleLockMonitor.IdleTick += (_, idle) =>
            {
                if (_root?.MainViewModel.HandleIdleTime(idle) == true)
                {
                    _idleLockMonitor?.MarkIdleLockHandled();
                }
            };
            _idleLockMonitor.Start();

            // At sign-in Notum waits on the taskbar instead of covering the user's screen.
            if (startedAtSignIn) mainWindow.WindowState = WindowState.Minimized;
            mainWindow.Show();
            StartUpdateChecks(_root, mainWindow);
            if (e.Args.Contains(UpdatedArgument))
            {
                _trayService.ShowReminderToast(L.T("Notum güncellendi"), L.F($"Artık {AppInfo.Version} sürümünü kullanıyorsunuz."), 0);
            }
            // Not at sign-in: a message box would cover the user's screen. The next normal start shows it.
            if (!startedAtSignIn)
            {
                _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
                    _ = AppLogger.RunSafeAsync(_root.MainViewModel.RemindUnprotectedAttachmentsOnceAsync, "App.AttachmentReminder"));
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogCrash("App.OnStartup", ex);
            var logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Notum",
                "crash.log");
            MessageBox.Show(
                L.F($"Notum başlatılırken kritik bir hata oluştu:\n{ex.Message}\n\nLütfen veritabanı dosyasını ve günlük kaydını kontrol edin:\n{logPath}"),
                L.T("Notum — Başlatma Hatası"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void StartUpdateChecks(AppCompositionRoot root, MainWindow mainWindow)
    {
        var updates = root.MainViewModel.Updates;
        // The installer is waiting for Notum to close and opens the new version itself.
        updates.ShutdownRequested += (_, _) => CloseForGood(mainWindow);
        // Notum can stay open for days, so the due date is looked at again from time to time.
        _updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(3) };
        _updateTimer.Tick += (_, _) => _ = AppLogger.RunSafeAsync(updates.CheckIfDueAsync, "App.UpdateCheck");
        _updateTimer.Start();
        _ = AppLogger.RunSafeAsync(async () =>
        {
            await Task.Run(root.UpdateService.DeleteDownloads);
            await updates.LoadAsync();
            await Task.Delay(TimeSpan.FromSeconds(5)); // The first screen comes first.
            await updates.CheckIfDueAsync();
        }, "App.UpdateCheck");
    }

    /// <summary>Closes the window with its dialogs instead of hiding it to the tray; the open note is saved as on every close.</summary>
    private void CloseForGood(MainWindow mainWindow)
    {
        _allowRealClose = true;
        foreach (var dialog in mainWindow.OwnedWindows.Cast<Window>().ToList()) dialog.Close();
        mainWindow.Close();
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        try
        {
            _root?.MainViewModel.OnClosingAsync().Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            AppLogger.LogError("App.SessionEnding", ex);
        }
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
        _updateTimer?.Stop();
        _idleLockMonitor?.Dispose();
        _trayService?.Dispose();
        _root?.Dispose();
        if (_instanceMutex is not null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
        }
        if (_restartAfterExit) // The mutex is free now, so the new instance does not take this one for a running Notum.
        {
            try { System.Diagnostics.Process.Start(Environment.ProcessPath!)?.Dispose(); }
            catch (Exception ex) { AppLogger.LogError("App.Restart", ex); }
        }
        base.OnExit(e);
    }
}
