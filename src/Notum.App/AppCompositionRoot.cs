using Notum.App.Data;
using Notum.App.Services;
using Notum.App.ViewModels;

namespace Notum.App;

public sealed class AppCompositionRoot : IDisposable
{
    public SqliteConnectionFactory ConnectionFactory { get; }
    public ISettingsRepository SettingsRepository { get; }
    public ITemplateRepository TemplateRepository { get; }
    public IAutoSaveService AutoSaveService { get; }
    public IReminderNotificationService NotificationService { get; }
    public IBackupService BackupService { get; }
    public IMarkdownImportService MarkdownImportService { get; }
    public IDatabaseMaintenanceService MaintenanceService { get; }
    public RetentionService RetentionService { get; }
    public UpdateService UpdateService { get; }
    public AttachmentService AttachmentService { get; }
    public MainViewModel MainViewModel { get; }
    public (bool IsHealthy, string Details) StartupHealth { get; }

    private AppCompositionRoot(
        SqliteConnectionFactory connectionFactory,
        ISettingsRepository settingsRepository,
        ITemplateRepository templateRepository,
        IAutoSaveService autoSaveService,
        IReminderNotificationService notificationService,
        IBackupService backupService,
        IMarkdownImportService markdownImportService,
        IDatabaseMaintenanceService maintenanceService,
        RetentionService retentionService,
        UpdateService updateService,
        AttachmentService attachmentService,
        MainViewModel mainViewModel,
        (bool IsHealthy, string Details) startupHealth)
    {
        ConnectionFactory = connectionFactory;
        SettingsRepository = settingsRepository;
        TemplateRepository = templateRepository;
        AutoSaveService = autoSaveService;
        NotificationService = notificationService;
        BackupService = backupService;
        MarkdownImportService = markdownImportService;
        MaintenanceService = maintenanceService;
        RetentionService = retentionService;
        UpdateService = updateService;
        AttachmentService = attachmentService;
        MainViewModel = mainViewModel;
        StartupHealth = startupHealth;
    }

    public static AppCompositionRoot Create(string? databasePath = null, IDispatcherService? dispatcher = null)
    {
        var factory = new SqliteConnectionFactory(databasePath);
        var initializer = new DatabaseInitializer(factory);
        initializer.Initialize();
        var startupHealth = initializer.RunQuickCheck();
        if (startupHealth.IsHealthy)
        {
            initializer.PurgeLockedNoteResidueOnce();
        }

        ITagRepository tagRepo = new TagRepository(factory);
        INoteRepository noteRepo = new NoteRepository(factory, tagRepo);
        INotebookRepository notebookRepo = new NotebookRepository(factory);
        IReminderRepository reminderRepo = new ReminderRepository(factory);
        IAttachmentRepository attachmentRepo = new AttachmentRepository(factory);
        ISettingsRepository settingsRepo = new SettingsRepository(factory);
        IThemeRepository themeRepo = new ThemeRepository(factory);
        ITemplateRepository templateRepo = new TemplateRepository(factory);
        IDatabaseMaintenanceService maintenanceService = new DatabaseMaintenanceService(factory);

        IAutoSaveService autoSaveService = new AutoSaveService(10_000);
        var attachmentService = new AttachmentService(factory, attachmentRepo);
        attachmentService.CloseOpenedCopies();
        if (startupHealth.IsHealthy)
        {
            _ = AppLogger.RunSafeAsync(attachmentService.CleanUpLeftoversAsync, "AttachmentService.Startup");
        }
        IExportService exportService = new ExportService(
            noteRepo,
            notebookRepo,
            tagRepo,
            reminderRepo,
            settingsRepo,
            themeRepo,
            attachmentRepo,
            templateRepo,
            factory);
        IBackupService backupService = new BackupService(factory, exportService, settingsRepo);
        IMarkdownImportService markdownImportService = new MarkdownImportService(noteRepo, notebookRepo, tagRepo);
        IDispatcherService effectiveDispatcher = dispatcher ?? new WpfDispatcherService();

        var updateService = new UpdateService(System.IO.Path.GetDirectoryName(factory.DatabasePath)!);
        var updates = new UpdateViewModel(updateService, settingsRepo, async () =>
        {
            await autoSaveService.FlushAsync();
            await Task.Run(initializer.BackupBeforeUpdate);
        });

        var mainVm = new MainViewModel(
            noteRepo,
            notebookRepo,
            tagRepo,
            reminderRepo,
            attachmentRepo,
            settingsRepo,
            themeRepo,
            autoSaveService,
            attachmentService,
            exportService,
            effectiveDispatcher,
            templateRepo,
            backupService,
            markdownImportService)
        {
            Updates = updates
        };

        IReminderNotificationService notificationService = new ReminderNotificationService(reminderRepo);
        notificationService.DueRemindersUpdated += (_, _) =>
            _ = AppLogger.RunSafeAsync(() => mainVm.RefreshNotificationsAsync(), "NotificationService.DueRemindersUpdated");

        var retentionService = new RetentionService(noteRepo, settingsRepo, factory);
        retentionService.TrashPurged += (_, ids) =>
            _ = AppLogger.RunSafeAsync(() => effectiveDispatcher.InvokeAsync(() => mainVm.OnTrashPurgedAsync(ids)), "RetentionService.TrashPurged");

        return new AppCompositionRoot(
            factory,
            settingsRepo,
            templateRepo,
            autoSaveService,
            notificationService,
            backupService,
            markdownImportService,
            maintenanceService,
            retentionService,
            updateService,
            attachmentService,
            mainVm,
            startupHealth);
    }

    public MainWindow CreateMainWindow() =>
        new(MainViewModel, SettingsRepository, ConnectionFactory.DatabasePath, MaintenanceService);

    public void Dispose()
    {
        RetentionService.Dispose();
        UpdateService.Dispose();
        BackupService.Dispose();
        NotificationService.Dispose();
        MainViewModel.Dispose();
        AttachmentService.Dispose();
        AutoSaveService.Dispose();
    }
}
