using System.IO;
using System.Windows;
using Notum.App.Data;
using Notum.App.Services;
using Notum.App.ViewModels;

namespace Notum.App;

public partial class App : Application
{
    private AutoSaveService? _autoSaveService;
    private ReminderNotificationService? _notificationService;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notum");
                Directory.CreateDirectory(logDir);
                File.WriteAllText(Path.Combine(logDir, "crash.log"), args.Exception.ToString());
            }
            catch
            {
                // Ignore logging errors
            }
        };

        base.OnStartup(e);

        var factory = new SqliteConnectionFactory();
        var initializer = new DatabaseInitializer(factory);
        initializer.Initialize(seedIfEmpty: true);

        var noteRepo = new NoteRepository(factory);
        var notebookRepo = new NotebookRepository(factory);
        var tagRepo = new TagRepository(factory);
        var reminderRepo = new ReminderRepository(factory);
        var attachmentRepo = new AttachmentRepository(factory);
        var settingsRepo = new SettingsRepository(factory);
        var themeRepo = new ThemeRepository(factory);

        _autoSaveService = new AutoSaveService(10_000);
        var attachmentService = new AttachmentService(factory, attachmentRepo);
        var exportService = new ExportService(noteRepo, notebookRepo, tagRepo, reminderRepo, settingsRepo, themeRepo);

        var mainVm = new MainViewModel(
            noteRepo,
            notebookRepo,
            tagRepo,
            reminderRepo,
            attachmentRepo,
            settingsRepo,
            themeRepo,
            _autoSaveService,
            attachmentService,
            exportService);

        _notificationService = new ReminderNotificationService(reminderRepo);
        _notificationService.DueRemindersUpdated += async (_, _) => await mainVm.RefreshNotificationsAsync();
        _notificationService.Start();

        var mainWindow = new MainWindow(mainVm, settingsRepo, factory.DatabasePath);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _notificationService?.Dispose();
        _autoSaveService?.Dispose();
        base.OnExit(e);
    }
}
