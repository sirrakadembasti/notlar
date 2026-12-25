using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    /// <summary>Bu bilgisayara özgüdür; yedeğe ve dışa aktarıma girmez.</summary>
    internal const string LastPrinterKey = "LastPrinter";

    private readonly INoteRepository _noteRepo;
    private readonly INotebookRepository _notebookRepo;
    private readonly ITagRepository _tagRepo;
    private readonly IReminderRepository _reminderRepo;
    private readonly ISettingsRepository _settingsRepo;
    private readonly IThemeRepository _themeRepo;
    private readonly IAutoSaveService _autoSaveService;
    private readonly IAttachmentService _attachmentService;
    private readonly ITemplateRepository? _templateRepo;
    private readonly IBackupService? _backupService;
    private readonly IMarkdownImportService? _markdownImportService;
    private readonly IBulkNoteOperationsService _bulkOps;
    private readonly DashboardLockCoordinator _lockCoordinator;
    private readonly IDispatcherService _dispatcher;

    private bool _initialSettingsApplied;
    private int _notesQueryVersion;
    private (NavigationFilter, long?, string?, ArchiveSubFilter, NoteSortOption)? _lastNotesQuery;
    private bool _disposed;
    internal PasswordAttemptThrottle DashboardUnlockThrottle
    {
        get => _lockCoordinator.Throttle;
        set => _lockCoordinator.Throttle = value;
    }

    [ObservableProperty] private bool _isCommandPaletteOpen;
    [ObservableProperty] private bool _isNotificationsOpen;
    [ObservableProperty] private bool _isCalendarViewOpen;
    [ObservableProperty] private int _dueNotificationCount;
    [ObservableProperty] private bool _minimizeToTray = true;
    [ObservableProperty] private bool _isDashboardLockEnabled;
    [ObservableProperty] private bool _isDashboardLocked;
    [ObservableProperty] private bool _dashboardLockOnStartup = true;
    [ObservableProperty] private bool _dashboardLockOnTrayRestore = true;
    [ObservableProperty] private string _dashboardUnlockError = string.Empty;
    [ObservableProperty] private string _dashboardLockHint = string.Empty;

    public SidebarViewModel Sidebar { get; }
    public StatsHeaderViewModel StatsHeader { get; }
    public NoteWorkspaceViewModel Workspace { get; }
    public CalendarAgendaViewModel CalendarAgenda { get; }
    public CommandPaletteViewModel CommandPalette { get; }
    public ShortcutMap Shortcuts { get; } = new();
    public IExportService ExportService { get; }
    public IThemeRepository ThemeRepository => _themeRepo;
    public ISettingsRepository SettingsRepository => _settingsRepo;
    public INotebookRepository NotebookRepository => _notebookRepo;
    public ITagRepository TagRepository => _tagRepo;
    public ITemplateRepository? TemplateRepository => _templateRepo;
    public IBackupService? BackupService => _backupService;
    public IMarkdownImportService? MarkdownImportService => _markdownImportService;

    public ObservableCollection<Reminder> UpcomingReminders { get; } = [];

    public bool HasDueNotifications => DueNotificationCount > 0;
    public bool HasUpcomingReminders => UpcomingReminders.Count > 0;
    public bool HasPendingAutoSave => _autoSaveService.HasPending;
    public bool CanShowQuickLockButton => IsDashboardLockEnabled && !IsDashboardLocked;
    public bool HasDashboardLockHint => !string.IsNullOrWhiteSpace(DashboardLockHint);

    private Func<string, string, bool>? _confirmAction;
    public Func<string, string, bool>? ConfirmAction
    {
        get => _confirmAction;
        set
        {
            _confirmAction = value;
            Workspace.Editor.ConfirmAction = value;
            _attachmentService.ConfirmOpenDangerousFile = value;
        }
    }

    private Action<string>? _showWarningMessage;
    public Action<string>? ShowWarningMessage
    {
        get => _showWarningMessage;
        set
        {
            _showWarningMessage = value;
            Workspace.Editor.ShowWarningMessage = value;
        }
    }

    // UI Dialog Hooks (DI service + legacy test hooks)
    public IDialogService? DialogService { get; set; }
    public IFileDialogService? FileDialogService { get; set; }
    public Func<Notebook?, IReadOnlyList<string>, Task<(bool Confirmed, string Name, string ColorHex)>>? ShowNotebookDialog { get; set; }
    public Func<Note, Task<(bool Confirmed, string Title, DateTime RemindAt, string Recurrence)>>? ShowReminderDialog { get; set; }
    public Func<Task>? ShowSettingsDialog { get; set; }
    public Func<int, Task>? ShowSettingsDialogWithTab { get; set; }
    public Func<Task<NoteTemplate?>>? ShowTemplatePickerDialog { get; set; }
    public Func<string?>? ShowBulkExportSavePath { get; set; }
    public Action? FocusEditorTitleRequested { get; set; }

    /// <summary>Shared with the About tab of the settings window; does nothing in tests, where no update service is given.</summary>
    public UpdateViewModel Updates { get; init; } = new();

    [RelayCommand]
    private Task ShowUpdateAsync() => ShowSettingsDialogWithTab?.Invoke(SettingsViewModel.AboutTabIndex) ?? Task.CompletedTask;

    public MainViewModel(
        INoteRepository noteRepo,
        INotebookRepository notebookRepo,
        ITagRepository tagRepo,
        IReminderRepository reminderRepo,
        IAttachmentRepository attachmentRepo,
        ISettingsRepository settingsRepo,
        IThemeRepository themeRepo,
        IAutoSaveService autoSaveService,
        IAttachmentService attachmentService,
        IExportService exportService,
        IDispatcherService? dispatcher = null,
        ITemplateRepository? templateRepo = null,
        IBackupService? backupService = null,
        IMarkdownImportService? markdownImportService = null)
    {
        _noteRepo = noteRepo;
        _notebookRepo = notebookRepo;
        _tagRepo = tagRepo;
        _reminderRepo = reminderRepo;
        _settingsRepo = settingsRepo;
        _themeRepo = themeRepo;
        _autoSaveService = autoSaveService;
        _attachmentService = attachmentService;
        ExportService = exportService;
        _templateRepo = templateRepo;
        _backupService = backupService;
        _markdownImportService = markdownImportService;
        _bulkOps = new BulkNoteOperationsService(noteRepo, tagRepo, exportService);
        _lockCoordinator = new DashboardLockCoordinator(settingsRepo);
        _dispatcher = dispatcher ?? new WpfDispatcherService();

        Sidebar = new SidebarViewModel();
        StatsHeader = new StatsHeaderViewModel();
        var editor = new NoteEditorViewModel(noteRepo, tagRepo, attachmentRepo, reminderRepo, attachmentService, autoSaveService, _dispatcher) { Shortcuts = Shortcuts };
        Workspace = new NoteWorkspaceViewModel(editor);
        CalendarAgenda = new CalendarAgendaViewModel(noteRepo, reminderRepo);
        CommandPalette = new CommandPaletteViewModel(noteRepo, _dispatcher) { Shortcuts = Shortcuts };

        WireEvents();
    }

    private void RunEventAsync(Func<Task> action, string context)
    {
        _ = AppLogger.RunSafeAsync(action, context, msg =>
            _dispatcher.Post(() => ShowWarningMessage?.Invoke(L.F($"İşlem sırasında bir hata oluştu: {msg}"))));
    }

    private void WireEvents()
    {
        void SyncAutoSaveUi(AutoSaveState state)
        {
            Workspace.UpdateAutoSaveState(state, _autoSaveService.LastSavedAt, _autoSaveService.RemainingSeconds, _autoSaveService.DelaySeconds);
            Workspace.Editor.UpdateAutoSaveState(state);
            if (state == AutoSaveState.Saved)
            {
                StatsHeader.UpdateSyncTime(_autoSaveService.LastSavedAt);
            }
        }

        _autoSaveService.StateChanged += (_, state) => _dispatcher.Post(() => SyncAutoSaveUi(state));
        _autoSaveService.CountdownChanged += (_, _) => _dispatcher.Post(() => SyncAutoSaveUi(_autoSaveService.State));

        Sidebar.NewNoteRequested += (_, _) => RunEventAsync(CreateNewNoteAsync, "Sidebar.NewNoteRequested");
        Sidebar.NavigationChanged += (_, args) => RunEventAsync(async () =>
        {
            await _autoSaveService.FlushAsync();
            IsCalendarViewOpen = false;
            if (Workspace.ViewMode != WorkspaceViewMode.SplitEditor)
            {
                Workspace.IsEditorOpen = false;
                Workspace.SelectedNote = null;
            }
            if (args.Filter == NavigationFilter.Notebook && !string.IsNullOrWhiteSpace(Workspace.ActiveTagFilter))
            {
                Workspace.ActiveTagFilter = null;
                Sidebar.ActiveTagFilter = string.Empty;
            }
            Workspace.IsArchiveView = args.Filter == NavigationFilter.ArchiveTrash;
            StatsHeader.UpdateHeader(args.Filter, args.Notebook);
            await RefreshNotesListAsync();
            await SyncSplitEditorAfterFilterChangeAsync();
        }, "Sidebar.NavigationChanged");
        Sidebar.AddNotebookRequested += (_, _) => RunEventAsync(HandleAddNotebookAsync, "Sidebar.AddNotebookRequested");
        Sidebar.EditNotebookRequested += (_, nb) => RunEventAsync(() => HandleEditNotebookAsync(nb), "Sidebar.EditNotebookRequested");
        Sidebar.DeleteNotebookRequested += (_, nb) => RunEventAsync(() => HandleDeleteNotebookAsync(nb), "Sidebar.DeleteNotebookRequested");
        Sidebar.TagFilterClicked += (_, tagName) => RunEventAsync(async () =>
        {
            await _autoSaveService.FlushAsync();
            if (IsCalendarViewOpen)
            {
                IsCalendarViewOpen = false;
                Sidebar.ActiveFilter = NavigationFilter.AllNotes;
                StatsHeader.UpdateHeader(NavigationFilter.AllNotes, null);
            }
            if (Workspace.ViewMode != WorkspaceViewMode.SplitEditor)
            {
                Workspace.IsEditorOpen = false;
                Workspace.SelectedNote = null;
            }
            if (string.Equals(Workspace.ActiveTagFilter, tagName, StringComparison.OrdinalIgnoreCase))
            {
                Workspace.ActiveTagFilter = null;
                Sidebar.ActiveTagFilter = string.Empty;
            }
            else
            {
                Workspace.ActiveTagFilter = tagName;
                Sidebar.ActiveTagFilter = tagName;
            }
            await RefreshNotesListAsync();
            await SyncSplitEditorAfterFilterChangeAsync();
        }, "Sidebar.TagFilterClicked");
        Sidebar.OpenCalendarDateRequested += (_, date) => RunEventAsync(() => OpenCalendarDateAsync(date), "Sidebar.OpenCalendarDateRequested");
        Sidebar.OpenSettingsRequested += (_, _) => RunEventAsync(async () =>
        {
            if (ShowSettingsDialogWithTab is not null) await ShowSettingsDialogWithTab(0);
            else if (ShowSettingsDialog is not null) await ShowSettingsDialog();
        }, "Sidebar.OpenSettingsRequested");
        Sidebar.NoteDroppedOnNotebookRequested += (_, args) => RunEventAsync(async () =>
        {
            await _autoSaveService.FlushAsync();
            await _noteRepo.MoveToNotebookAsync(args.NoteId, args.Target.Id);
            await RefreshAllAsync(reloadEditor: Workspace.Editor.CurrentNote?.Id == args.NoteId);
        }, "Sidebar.NoteDroppedOnNotebookRequested");

        CalendarAgenda.OpenNoteRequested += (_, note) => RunEventAsync(() => OpenNoteByIdAsync(note.Id), "CalendarAgenda.OpenNoteRequested");
        CalendarAgenda.OpenNoteByIdRequested += (_, noteId) => RunEventAsync(() => OpenNoteByIdAsync(noteId), "CalendarAgenda.OpenNoteByIdRequested");
        CalendarAgenda.CreateNoteForDateRequested += (_, date) => RunEventAsync(() => CreateNewNoteForDateAsync(date), "CalendarAgenda.CreateNoteForDateRequested");
        CalendarAgenda.TogglePinRequested += (_, note) => RunEventAsync(async () =>
        {
            await _noteRepo.TogglePinAsync(note.Id);
            await RefreshAllAsync(reloadEditor: false);
            await CalendarAgenda.RefreshMonthAsync();
        }, "CalendarAgenda.TogglePinRequested");
        CalendarAgenda.DuplicateNoteRequested += (_, note) => RunEventAsync(() => DuplicateNoteFromListAsync(note.Id), "CalendarAgenda.DuplicateNoteRequested");
        CalendarAgenda.DeleteNoteRequested += (_, note) => RunEventAsync(() => DeleteNoteFromListAsync(note.Id), "CalendarAgenda.DeleteNoteRequested");
        CalendarAgenda.ToggleReminderRequested += (_, reminder) => RunEventAsync(async () =>
        {
            await _reminderRepo.ToggleCompleteAsync(reminder.Id);
            await RefreshAllAsync(reloadEditor: false);
            await RefreshNotificationsAsync();
            await CalendarAgenda.RefreshMonthAsync();
        }, "CalendarAgenda.ToggleReminderRequested");

        StatsHeader.SortChanged += (_, _) => RunEventAsync(RefreshNotesListAsync, "StatsHeader.SortChanged");

        Workspace.NoteSelected += (_, note) => RunEventAsync(() => Workspace.Editor.LoadNoteAsync(note), "Workspace.NoteSelected");

        Workspace.TogglePinRequested += (_, note) => RunEventAsync(async () =>
        {
            await _noteRepo.TogglePinAsync(note.Id);
            if (Workspace.Editor.CurrentNote?.Id == note.Id)
            {
                Workspace.Editor.IsPinned = !note.IsPinned;
                Workspace.Editor.CurrentNote.IsPinned = Workspace.Editor.IsPinned;
            }
            await RefreshAllAsync(reloadEditor: false);
        }, "Workspace.TogglePinRequested");
        Workspace.DuplicateNoteRequested += (_, note) => RunEventAsync(() => DuplicateNoteFromListAsync(note.Id), "Workspace.DuplicateNoteRequested");
        Workspace.DeleteNoteRequested += (_, note) => RunEventAsync(() => DeleteNoteFromListAsync(note.Id), "Workspace.DeleteNoteRequested");

        Workspace.QuickAddSubmitted += (_, title) => RunEventAsync(() => CreateQuickNoteAsync(title), "Workspace.QuickAddSubmitted");
        Workspace.ClearTagFilterRequested += (_, _) => RunEventAsync(async () =>
        {
            Sidebar.ActiveTagFilter = string.Empty;
            await RefreshNotesListAsync();
            await SyncSplitEditorAfterFilterChangeAsync();
        }, "Workspace.ClearTagFilterRequested");
        Workspace.ArchiveSubFilterChanged += (_, _) => RunEventAsync(async () =>
        {
            await _autoSaveService.FlushAsync();
            await RefreshNotesListAsync();
            await SyncSplitEditorAfterFilterChangeAsync();
        }, "Workspace.ArchiveSubFilterChanged");
        Workspace.EmptyTrashRequested += (_, _) => RunEventAsync(async () =>
        {
            if (ConfirmAction is not null && !ConfirmAction(
                L.T("Çöp Kutusunu Boşalt"),
                L.T("Çöp kutusundaki tüm notlar ve ek dosyaları kalıcı olarak silinecek. Bu işlem geri alınamaz.")))
            {
                return;
            }
            await _noteRepo.EmptyTrashAsync();
            await RefreshAllAsync(reloadEditor: false);
            await SyncSplitEditorAfterFilterChangeAsync();
        }, "Workspace.EmptyTrashRequested");

        Workspace.Editor.NoteSaved += (_, _) => RunEventAsync(() => _dispatcher.InvokeAsync(async () =>
        {
            await RefreshAllAsync(reloadEditor: false);
            await RefreshNotificationsAsync();
        }), "Workspace.Editor.NoteSaved");
        Workspace.Editor.SpellCheckToggled += (_, isOn) => RunEventAsync(() => _settingsRepo.SetAsync(Services.ExportService.SpellCheckKey, isOn ? "true" : "false"), "Workspace.Editor.SpellCheckToggled");
        Workspace.Editor.PrinterUsed += (_, name) => RunEventAsync(() => _settingsRepo.SetAsync(LastPrinterKey, name), "Workspace.Editor.PrinterUsed");
        Workspace.Editor.AddReminderRequested += (_, note) => RunEventAsync(() => HandleAddReminderAsync(note), "Workspace.Editor.AddReminderRequested");
        Workspace.Editor.NoteRemoved += (_, _) => RunEventAsync(() => RefreshAfterRemovalAsync(activeNoteRemoved: true), "Workspace.Editor.NoteRemoved");

        CommandPalette.NoteChosen += (_, note) => RunEventAsync(async () =>
        {
            IsCommandPaletteOpen = false;
            await OpenNoteByIdAsync(note.Id);
        }, "CommandPalette.NoteChosen");
        CommandPalette.ActionChosen += (_, action) => RunEventAsync(() => ExecutePaletteActionAsync(action.Id), "CommandPalette.ActionChosen");
        CommandPalette.CloseRequested += (_, _) => IsCommandPaletteOpen = false;

        Workspace.TemplatePickerRequested += (_, _) => RunEventAsync(OpenTemplateAndCreateNoteAsync, "Workspace.TemplatePickerRequested");
        Workspace.BulkMoveRequested += (_, args) => RunEventAsync(() => BulkMoveNotesAsync(args.NoteIds, args.NotebookId), "Workspace.BulkMoveRequested");
        Workspace.BulkTagRequested += (_, args) => RunEventAsync(() => BulkTagNotesAsync(args.NoteIds, args.TagName), "Workspace.BulkTagRequested");
        Workspace.BulkArchiveRequested += (_, ids) => RunEventAsync(() => BulkArchiveNotesAsync(ids), "Workspace.BulkArchiveRequested");
        Workspace.BulkExportRequested += (_, ids) => RunEventAsync(async () =>
        {
            var path = ShowBulkExportSavePath?.Invoke();
            if (!string.IsNullOrWhiteSpace(path))
            {
                await BulkExportNotesAsync(ids, path);
            }
        }, "Workspace.BulkExportRequested");
        Workspace.BulkDeleteRequested += (_, ids) => RunEventAsync(() => BulkDeleteNotesAsync(ids), "Workspace.BulkDeleteRequested");

        Workspace.Editor.WikiLinkNavigationRequested += (_, title) => RunEventAsync(() => OpenOrCreateWikiLinkAsync(title), "Editor.WikiLinkNavigationRequested");
        Workspace.Editor.NoteDuplicated += (_, copy) => RunEventAsync(async () =>
        {
            await RefreshAllAsync(reloadEditor: false);
            await OpenNoteByIdAsync(copy.Id);
        }, "Editor.NoteDuplicated");
        Workspace.Editor.SaveAsTemplateRequested += (_, note) => RunEventAsync(() => SaveNoteAsTemplateAsync(note), "Editor.SaveAsTemplateRequested");
    }

    public async Task OpenCalendarDateAsync(DateTime date)
    {
        if (IsDashboardLocked) return;
        await _autoSaveService.FlushAsync();
        bool wasOpen = IsCalendarViewOpen;
        Sidebar.SelectedNotebook = null;
        Sidebar.ActiveFilter = NavigationFilter.Calendar;
        Workspace.IsArchiveView = false;
        IsCalendarViewOpen = true;
        StatsHeader.UpdateHeader(NavigationFilter.Calendar, null);
        await CalendarAgenda.SelectDateAndRefreshAsync(date, forceRefreshMonth: !wasOpen);
    }

    private async Task RefreshAfterRemovalAsync(bool activeNoteRemoved)
    {
        await RefreshAllAsync(reloadEditor: false);
        await RefreshNotificationsAsync();
        if (!activeNoteRemoved) return;

        if (Workspace.ViewMode == WorkspaceViewMode.SplitEditor)
        {
            var next = Workspace.PagedNotes.FirstOrDefault();
            Workspace.SelectedNote = next;
            Workspace.IsEditorOpen = true;
            await Workspace.Editor.LoadNoteAsync(next);
        }
        else
        {
            Workspace.IsEditorOpen = false;
            Workspace.SelectedNote = null;
            await Workspace.Editor.LoadNoteAsync(null);
        }
    }

    public async Task DuplicateNoteFromListAsync(long noteId)
    {
        if (IsDashboardLocked) return;
        await _autoSaveService.FlushAsync();
        var copy = await _noteRepo.DuplicateAsync(noteId);
        await RefreshAllAsync(reloadEditor: false);
        Workspace.RevealNote(copy.Id);
    }

    /// <summary>Moves the note to the trash, where it can still be restored.</summary>
    public async Task DeleteNoteFromListAsync(long noteId)
    {
        if (IsDashboardLocked) return;
        await _autoSaveService.FlushAsync();
        await _noteRepo.SoftDeleteAsync(noteId);
        await RefreshAfterRemovalAsync(activeNoteRemoved: Workspace.Editor.CurrentNote?.Id == noteId);
    }

    /// <summary>Refreshes the screen after old notes in the trash were deleted for good.</summary>
    public Task OnTrashPurgedAsync(IReadOnlyList<long> noteIds) =>
        RefreshAfterRemovalAsync(activeNoteRemoved: Workspace.Editor.CurrentNote is { } open && noteIds.Contains(open.Id));

    private async Task SyncSplitEditorAfterFilterChangeAsync()
    {
        if (Workspace.ViewMode != WorkspaceViewMode.SplitEditor) return;
        var activeId = Workspace.Editor.CurrentNote?.Id;
        var match = activeId.HasValue ? Workspace.Notes.FirstOrDefault(n => n.Id == activeId.Value) : null;
        if (match is null)
        {
            var next = Workspace.PagedNotes.FirstOrDefault();
            Workspace.SelectedNote = next;
            await Workspace.Editor.LoadNoteAsync(next);
        }
        else
        {
            Workspace.SelectedNote = match;
        }
    }

    partial void OnDueNotificationCountChanged(int value)
    {
        OnPropertyChanged(nameof(HasDueNotifications));
    }

    partial void OnIsDashboardLockEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(CanShowQuickLockButton));
    }

    partial void OnIsDashboardLockedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanShowQuickLockButton));
    }

    partial void OnDashboardLockHintChanged(string value)
    {
        OnPropertyChanged(nameof(HasDashboardLockHint));
    }

    [RelayCommand]
    public void LockDashboard()
    {
        if (!_lockCoordinator.LockNow()) return;
        IsCommandPaletteOpen = false;
        IsNotificationsOpen = false;
        DashboardUnlockError = string.Empty;
        IsDashboardLocked = true;
        if (_autoSaveService.HasPending)
        {
            _ = AppLogger.RunSafeAsync(() => _autoSaveService.FlushAsync(), "MainViewModel.LockDashboard.Flush");
        }
        Workspace.Editor.ClosePrintPreview();
        Workspace.Editor.SealSessionImmediately();
    }

    public bool TryUnlockDashboard(string? password)
    {
        if (!IsDashboardLocked)
        {
            DashboardUnlockError = string.Empty;
            return true;
        }

        if (_lockCoordinator.TryUnlock(password, out var error))
        {
            DashboardUnlockError = string.Empty;
            IsDashboardLocked = false;
            return true;
        }

        DashboardUnlockError = error;
        return false;
    }

    public void OnRestoredFromTray()
    {
        if (_lockCoordinator.ApplyTrayRestorePolicy())
        {
            LockDashboard();
        }
    }

    /// <summary>
    /// Windows oturumu kilitlendiğinde çağrılır: açık Gizlilik Kasası oturumu Dashboard Kilidi'nden bağımsız
    /// olarak her zaman mühürlenir; Dashboard Kilidi etkinse ve tercih açıksa arayüz de kilitlenir.
    /// </summary>
    public void OnWindowsSessionLocked()
    {
        SealVaultSession("MainViewModel.SessionLock.Flush");
        if (_lockCoordinator.ApplySessionLockPolicy())
        {
            LockDashboard();
        }
    }

    /// <summary>
    /// Boşta kalma süresi ayarlanan eşiği aştıysa dashboard'ı kilitler; Dashboard Kilidi kapalıysa yalnızca
    /// açık Gizlilik Kasası oturumunu mühürler. Bir işlem yapıldıysa <c>true</c> döner.
    /// </summary>
    public bool HandleIdleTime(TimeSpan idleTime)
    {
        if (IsDashboardLocked || !_lockCoordinator.IsIdleThresholdReached(idleTime)) return false;
        if (_lockCoordinator.ShouldLockForIdle(idleTime))
        {
            LockDashboard();
            return true;
        }

        if (!Workspace.Editor.IsNoteUnlockedInSession) return false;
        SealVaultSession("MainViewModel.IdleSeal.Flush");
        return true;
    }

    private void SealVaultSession(string flushContext)
    {
        if (_autoSaveService.HasPending)
        {
            _ = AppLogger.RunSafeAsync(() => _autoSaveService.FlushAsync(), flushContext);
        }
        Workspace.Editor.SealSessionImmediately();
    }

    public async Task InitializeAsync()
    {
        await LoadSettingsAsync();
        await RefreshAllAsync();
        await SyncSplitEditorAfterFilterChangeAsync();
        await RefreshNotificationsAsync();
        Workspace.UpdateAutoSaveState(_autoSaveService.State, _autoSaveService.LastSavedAt, _autoSaveService.RemainingSeconds, _autoSaveService.DelaySeconds);
        Workspace.Editor.UpdateAutoSaveState(_autoSaveService.State);
    }

    public async Task LoadSettingsAsync()
    {
        var all = await _settingsRepo.GetAllAsync();

        if (int.TryParse(all.GetValueOrDefault("AutoSaveDelayMs", "10000"), out var delay))
        {
            _autoSaveService.UpdateDelay(delay);
            Workspace.UpdateAutoSaveState(_autoSaveService.State, _autoSaveService.LastSavedAt, _autoSaveService.RemainingSeconds, _autoSaveService.DelaySeconds);
            Workspace.Editor.UpdateAutoSaveState(_autoSaveService.State);
        }
        if (double.TryParse(all.GetValueOrDefault("EditorFontSize", "14"), NumberStyles.Float, CultureInfo.InvariantCulture, out var fontSize))
        {
            Workspace.Editor.EditorFontSize = Math.Clamp(fontSize, 10, 28);
        }

        var fontFamily = all.GetValueOrDefault("EditorFontFamily", "Segoe UI Variable");
        if (!string.IsNullOrWhiteSpace(fontFamily))
        {
            Workspace.Editor.EditorFontFamily = fontFamily;
        }

        Workspace.Editor.LastPrinter = all.GetValueOrDefault(LastPrinterKey);
        Workspace.Editor.IsSpellCheckEnabled = !string.Equals(all.GetValueOrDefault(Services.ExportService.SpellCheckKey), "false", StringComparison.OrdinalIgnoreCase);

        if (double.TryParse(all.GetValueOrDefault("MaxAttachmentSizeMb", "3"), NumberStyles.Float, CultureInfo.InvariantCulture, out var maxMb))
        {
            _attachmentService.UpdateMaxFileSizeMb(maxMb);
        }

        MinimizeToTray = string.Equals(all.GetValueOrDefault("MinimizeToTray", "true"), "true", StringComparison.OrdinalIgnoreCase);
        Workspace.IsTrashAutoDeleteEnabled = RetentionService.IsTrashAutoDeleteEnabled(all);
        Shortcuts.Load(all.GetValueOrDefault(ShortcutMap.SettingKey));

        await _lockCoordinator.ReloadSettingsAsync(applyStartupLock: false);
        IsDashboardLockEnabled = _lockCoordinator.IsEnabled;
        DashboardLockOnStartup = _lockCoordinator.LockOnStartup;
        DashboardLockOnTrayRestore = _lockCoordinator.LockOnTrayRestore;
        DashboardLockHint = _lockCoordinator.Hint;

        if (!IsDashboardLockEnabled)
        {
            IsDashboardLocked = false;
            DashboardUnlockError = string.Empty;
        }

        if (!_initialSettingsApplied)
        {
            _initialSettingsApplied = true;
            Workspace.ViewMode = Enum.TryParse<WorkspaceViewMode>(all.GetValueOrDefault("DefaultViewMode", "SplitEditor"), out var defaultMode)
                ? defaultMode
                : WorkspaceViewMode.SplitEditor;
            if (Enum.TryParse<NoteSortOption>(all.GetValueOrDefault("DefaultSortOption", "LastModifiedDesc"), out var defaultSort))
            {
                StatsHeader.SetSortOption(defaultSort);
            }
            if (IsDashboardLockEnabled && DashboardLockOnStartup)
            {
                IsDashboardLocked = true;
            }
        }

        if (long.TryParse(all.GetValueOrDefault("ActiveThemeId", "1"), out var themeId))
        {
            var theme = await _themeRepo.GetByIdAsync(themeId) ?? (await _themeRepo.GetAllAsync()).FirstOrDefault();
            if (theme is not null)
            {
                ThemeService.ApplyTheme(theme);
            }
        }
    }

    public async Task RefreshAllAsync(bool reloadEditor = true)
    {
        var notebooks = await _notebookRepo.GetAllWithCountsAsync();
        Sidebar.SetNotebooks(notebooks);
        Workspace.UpdateBulkNotebooks(notebooks);
        Workspace.Editor.UpdateNotebooks(notebooks);

        var tags = await _tagRepo.GetAllWithCountsAsync();
        Sidebar.SetTags(tags);

        bool filterReset = false;
        if (Sidebar.ActiveFilter == NavigationFilter.Notebook)
        {
            if (Sidebar.SelectedNotebook is null)
            {
                Sidebar.ActiveFilter = NavigationFilter.AllNotes;
                StatsHeader.UpdateHeader(NavigationFilter.AllNotes, null);
                filterReset = true;
            }
            else if (Sidebar.SelectedNotebook.Id == 0)
            {
                Sidebar.SelectedNotebook = NoteEditorViewModel.NoneNotebook;
                StatsHeader.UpdateHeader(NavigationFilter.Notebook, NoteEditorViewModel.NoneNotebook);
            }
            else
            {
                StatsHeader.UpdateHeader(NavigationFilter.Notebook, Sidebar.SelectedNotebook);
            }
        }

        if (!string.IsNullOrWhiteSpace(Workspace.ActiveTagFilter)
            && !tags.Any(t => string.Equals(t.Name, Workspace.ActiveTagFilter, StringComparison.OrdinalIgnoreCase)))
        {
            Workspace.ActiveTagFilter = null;
            Sidebar.ActiveTagFilter = string.Empty;
            filterReset = true;
        }

        var stats = await _noteRepo.GetSidebarCountsAsync();
        Sidebar.UpdateCounts(stats);

        await RefreshNotesListAsync();
        await RefreshSidebarInsightsAsync();

        if (filterReset)
        {
            await SyncSplitEditorAfterFilterChangeAsync();
        }
        else if (reloadEditor && Workspace.SelectedNote is not null && Workspace.IsEditorOpen)
        {
            await Workspace.Editor.LoadNoteAsync(Workspace.SelectedNote);
        }
    }

    public async Task RefreshNotesListAsync()
    {
        int queryVersion = Interlocked.Increment(ref _notesQueryVersion);
        var query = (
            Filter: Sidebar.ActiveFilter == NavigationFilter.Calendar ? NavigationFilter.AllNotes : Sidebar.ActiveFilter,
            NotebookId: Sidebar.SelectedNotebook?.Id,
            Tag: Workspace.ActiveTagFilter,
            Archive: Workspace.ArchiveSubFilter,
            Sort: StatsHeader.SelectedSortItem.Option);
        var notes = await _noteRepo.QueryNotesAsync(query.Filter, query.NotebookId, query.Tag, query.Archive, query.Sort);

        if (queryVersion != _notesQueryVersion)
        {
            return;
        }

        Workspace.SetNotes(notes, resetPage: query != _lastNotesQuery);
        _lastNotesQuery = query;
    }

    private async Task RefreshSidebarInsightsAsync()
    {
        if (!IsCalendarViewOpen) return;
        await CalendarAgenda.RefreshMonthAsync();
    }

    public async Task RefreshNotificationsAsync()
    {
        var upcoming = await _reminderRepo.GetUpcomingAsync(8);
        UpcomingReminders.Clear();
        foreach (var r in upcoming) UpcomingReminders.Add(r);
        OnPropertyChanged(nameof(HasUpcomingReminders));

        DueNotificationCount = await _reminderRepo.GetDueActiveCountAsync();
    }

    [RelayCommand]
    public async Task CreateNewNoteAsync()
    {
        if (IsDashboardLocked) return;
        await _autoSaveService.FlushAsync();
        IsCalendarViewOpen = false;

        long? nbId = Sidebar.ActiveFilter == NavigationFilter.Notebook && Sidebar.SelectedNotebook?.Id > 0
            ? Sidebar.SelectedNotebook.Id
            : null;
        if (Sidebar.ActiveFilter is NavigationFilter.ArchiveTrash or NavigationFilter.WithReminders or NavigationFilter.Calendar)
        {
            Sidebar.ActiveFilter = NavigationFilter.AllNotes;
            Workspace.IsArchiveView = false;
            StatsHeader.UpdateHeader(NavigationFilter.AllNotes, null);
        }

        if (!string.IsNullOrWhiteSpace(Workspace.ActiveTagFilter))
        {
            Workspace.ActiveTagFilter = null;
            Sidebar.ActiveTagFilter = string.Empty;
        }

        var created = await _noteRepo.CreateAsync(
            NoteEditorViewModel.DefaultNewNoteTitle,
            "",
            nbId,
            isPinned: Sidebar.ActiveFilter == NavigationFilter.Pinned,
            isFavorite: Sidebar.ActiveFilter == NavigationFilter.Favorites);

        await RefreshAllAsync(reloadEditor: false);
        Workspace.SelectedNote = Workspace.Notes.FirstOrDefault(n => n.Id == created.Id) ?? created;
        Workspace.IsEditorOpen = true;
        await Workspace.Editor.LoadNoteAsync(created);
        FocusEditorTitleRequested?.Invoke();
    }

    public async Task CreateNewNoteForDateAsync(DateTime targetDate)
    {
        if (IsDashboardLocked) return;
        if (targetDate.Date <= DateTime.Today)
        {
            await CreateNewNoteAsync();
            return;
        }

        await _autoSaveService.FlushAsync();
        IsCalendarViewOpen = false;

        if (!string.IsNullOrWhiteSpace(Workspace.ActiveTagFilter))
        {
            Workspace.ActiveTagFilter = null;
            Sidebar.ActiveTagFilter = string.Empty;
        }

        var created = await _noteRepo.CreateAsync(NoteEditorViewModel.DefaultNewNoteTitle, "");
        await _reminderRepo.CreateAsync(
            created.Id,
            L.F($"Planlı Hatırlatıcı ({targetDate:dd.MM.yyyy})"),
            targetDate.Date.AddHours(9));

        Sidebar.SelectedNotebook = null;
        Sidebar.ActiveFilter = NavigationFilter.WithReminders;
        Workspace.IsArchiveView = false;
        StatsHeader.UpdateHeader(NavigationFilter.WithReminders, null);

        await RefreshAllAsync(reloadEditor: false);
        await RefreshNotificationsAsync();
        Workspace.SelectedNote = Workspace.Notes.FirstOrDefault(n => n.Id == created.Id) ?? created;
        Workspace.IsEditorOpen = true;
        await Workspace.Editor.LoadNoteAsync(created);
        FocusEditorTitleRequested?.Invoke();
    }

    public async Task CreateQuickNoteAsync(string title)
    {
        if (IsDashboardLocked) return;
        await _autoSaveService.FlushAsync();
        IsCalendarViewOpen = false;

        long? nbId = Sidebar.ActiveFilter == NavigationFilter.Notebook && Sidebar.SelectedNotebook?.Id > 0
            ? Sidebar.SelectedNotebook.Id
            : null;
        if (Sidebar.ActiveFilter is NavigationFilter.ArchiveTrash or NavigationFilter.WithReminders or NavigationFilter.Calendar)
        {
            Sidebar.ActiveFilter = NavigationFilter.AllNotes;
            Workspace.IsArchiveView = false;
            StatsHeader.UpdateHeader(NavigationFilter.AllNotes, null);
        }

        if (!string.IsNullOrWhiteSpace(Workspace.ActiveTagFilter))
        {
            Workspace.ActiveTagFilter = null;
            Sidebar.ActiveTagFilter = string.Empty;
        }

        var created = await _noteRepo.CreateAsync(
            title,
            "",
            nbId,
            isPinned: Sidebar.ActiveFilter == NavigationFilter.Pinned,
            isFavorite: Sidebar.ActiveFilter == NavigationFilter.Favorites);

        await RefreshAllAsync(reloadEditor: false);
        Workspace.SelectedNote = Workspace.Notes.FirstOrDefault(n => n.Id == created.Id) ?? created;
        if (Workspace.ViewMode == WorkspaceViewMode.SplitEditor)
        {
            await Workspace.Editor.LoadNoteAsync(created);
        }
    }

    public async Task OpenNoteByIdAsync(long noteId)
    {
        if (IsDashboardLocked) return;
        await _autoSaveService.FlushAsync();
        IsCalendarViewOpen = false;

        var note = await _noteRepo.GetByIdAsync(noteId);
        if (note is null) return;

        if (note.IsDeleted || note.IsArchived)
        {
            Sidebar.SelectedNotebook = null;
            Sidebar.ActiveFilter = NavigationFilter.ArchiveTrash;
            Workspace.IsArchiveView = true;
            Workspace.ArchiveSubFilter = note.IsDeleted ? ArchiveSubFilter.Trash : ArchiveSubFilter.Archived;
            StatsHeader.UpdateHeader(NavigationFilter.ArchiveTrash, null);
        }
        else if (Sidebar.ActiveFilter is NavigationFilter.ArchiveTrash or NavigationFilter.Calendar)
        {
            Sidebar.SelectedNotebook = null;
            Sidebar.ActiveFilter = NavigationFilter.AllNotes;
            Workspace.IsArchiveView = false;
            StatsHeader.UpdateHeader(NavigationFilter.AllNotes, null);
        }

        await RefreshNotesListAsync();
        Workspace.SelectedNote = Workspace.Notes.FirstOrDefault(n => n.Id == note.Id) ?? note;
        Workspace.RevealNote(note.Id);
        Workspace.IsEditorOpen = true;
        await Workspace.Editor.LoadNoteAsync(note);
    }

    [RelayCommand]
    public async Task ToggleCommandPaletteAsync()
    {
        if (IsDashboardLocked) return;
        IsNotificationsOpen = false;
        if (IsCommandPaletteOpen)
        {
            IsCommandPaletteOpen = false;
            return;
        }
        await CommandPalette.InitializeAsync();
        IsCommandPaletteOpen = true;
    }

    [RelayCommand]
    public async Task SaveActiveNoteAsync()
    {
        if (IsDashboardLocked || Workspace.Editor.CurrentNote is null) return;
        await Workspace.Editor.SaveNowAsync();
    }

    [RelayCommand]
    private async Task ToggleNotificationsAsync()
    {
        if (IsDashboardLocked) return;
        await RefreshNotificationsAsync();
        IsNotificationsOpen = !IsNotificationsOpen;
    }

    [RelayCommand]
    private async Task OpenNotificationNoteAsync(long noteId)
    {
        if (IsDashboardLocked) return;
        IsNotificationsOpen = false;
        await OpenNoteByIdAsync(noteId);
    }

    [RelayCommand]
    private async Task HandleEscapeAsync()
    {
        if (IsDashboardLocked) return;
        if (IsCommandPaletteOpen)
        {
            IsCommandPaletteOpen = false;
        }
        else if (IsNotificationsOpen)
        {
            IsNotificationsOpen = false;
        }
        else if (Workspace.ShowEditorOnly)
        {
            await Workspace.Editor.CloseEditorCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand]
    private async Task TriggerNewNoteShortcutAsync()
    {
        if (IsDashboardLocked || IsCommandPaletteOpen) return;
        IsNotificationsOpen = false;
        await CreateNewNoteAsync();
    }

    private async Task HandleAddNotebookAsync()
    {
        if (ShowNotebookDialog is null) return;
        if (Sidebar.Notebooks.Count >= CollectionLimits.MaxNotebooks)
        {
            ShowWarningMessage?.Invoke(LimitReachedException.ForNotebooks().Message);
            return;
        }
        var existingNames = Sidebar.Notebooks.Select(n => n.Name).ToList();
        var (confirmed, name, color) = await ShowNotebookDialog(null, existingNames);
        if (!confirmed || string.IsNullOrWhiteSpace(name)) return;
        try
        {
            await _notebookRepo.CreateAsync(name, color);
            await RefreshAllAsync(reloadEditor: false);
        }
        catch (SqliteException)
        {
            ShowWarningMessage?.Invoke(L.F($"\"{name}\" adında bir klasör zaten mevcut."));
        }
    }

    private async Task HandleEditNotebookAsync(Notebook nb)
    {
        if (ShowNotebookDialog is null) return;
        var existingNames = Sidebar.Notebooks.Select(n => n.Name).ToList();
        var (confirmed, name, color) = await ShowNotebookDialog(nb, existingNames);
        if (!confirmed || string.IsNullOrWhiteSpace(name)) return;
        try
        {
            await _notebookRepo.UpdateAsync(nb.Id, name, color);
            if (Sidebar.SelectedNotebook?.Id == nb.Id)
            {
                nb.Name = name;
                nb.ColorHex = color;
                StatsHeader.UpdateHeader(NavigationFilter.Notebook, nb);
            }
            await RefreshAllAsync(reloadEditor: false);
        }
        catch (SqliteException)
        {
            ShowWarningMessage?.Invoke(L.F($"\"{name}\" adında bir klasör zaten mevcut."));
        }
    }

    private async Task HandleDeleteNotebookAsync(Notebook nb)
    {
        if (ConfirmAction is not null && !ConfirmAction(
            L.T("Klasörü Sil"),
            L.F($"\"{nb.Name}\" klasörü silinecek. İçindeki notlar silinmez, 'Klasör Yok' olarak korunur.")))
        {
            return;
        }
        await _notebookRepo.DeleteAsync(nb.Id);
        if (Sidebar.SelectedNotebook?.Id == nb.Id)
        {
            Sidebar.SelectedNotebook = null;
            Sidebar.ActiveFilter = NavigationFilter.AllNotes;
            StatsHeader.UpdateHeader(NavigationFilter.AllNotes, null);
        }
        await RefreshAllAsync(reloadEditor: false);
        await SyncSplitEditorAfterFilterChangeAsync();
    }

    private async Task HandleAddReminderAsync(Note note)
    {
        if (ShowReminderDialog is null) return;
        if ((await _reminderRepo.GetByNoteIdAsync(note.Id)).Count(r => !r.IsCompleted) >= CollectionLimits.MaxActiveRemindersPerNote)
        {
            ShowWarningMessage?.Invoke(LimitReachedException.ForReminders().Message);
            return;
        }
        var (confirmed, title, remindAt, recurrence) = await ShowReminderDialog(note);
        if (!confirmed || string.IsNullOrWhiteSpace(title)) return;
        await _reminderRepo.CreateAsync(note.Id, title, remindAt, recurrence);
        await Workspace.Editor.RefreshRemindersAsync();
        await RefreshAllAsync(reloadEditor: false);
        await RefreshNotificationsAsync();
    }

    [RelayCommand]
    public async Task SnoozeReminderAsync(object? parameter)
    {
        if (IsDashboardLocked || parameter is not Reminder reminder) return;
        await _reminderRepo.SnoozeAsync(reminder.Id, TimeSpan.FromMinutes(15));
        await Workspace.Editor.RefreshRemindersAsync();
        await RefreshAllAsync(reloadEditor: false);
        await RefreshNotificationsAsync();
    }

    [RelayCommand]
    public async Task SnoozeReminderHourAsync(object? parameter)
    {
        if (IsDashboardLocked || parameter is not Reminder reminder) return;
        await _reminderRepo.SnoozeAsync(reminder.Id, TimeSpan.FromHours(1));
        await Workspace.Editor.RefreshRemindersAsync();
        await RefreshAllAsync(reloadEditor: false);
        await RefreshNotificationsAsync();
    }

    [RelayCommand]
    public void NavigateByShortcut(string slot)
    {
        if (IsDashboardLocked) return;
        IsCommandPaletteOpen = false;
        IsNotificationsOpen = false;
        switch (slot)
        {
            case "1":
                Sidebar.SelectFilterCommand.Execute(nameof(NavigationFilter.AllNotes));
                break;
            case "2":
                Sidebar.SelectFilterCommand.Execute(nameof(NavigationFilter.Pinned));
                break;
            case "3":
                Sidebar.SelectFilterCommand.Execute(nameof(NavigationFilter.Favorites));
                break;
            case "4":
                Sidebar.SelectFilterCommand.Execute(nameof(NavigationFilter.WithReminders));
                break;
            case "5":
                Sidebar.OpenCalendarCommand.Execute(null);
                break;
            case "6":
                Sidebar.SelectFilterCommand.Execute(nameof(NavigationFilter.ArchiveTrash));
                break;
        }
    }

    /// <summary>Uygulama genelindeki bir kısayol eylemini (<see cref="ShortcutMap.Definitions"/>) çalıştırır.</summary>
    public void ExecuteShortcut(string shortcutId) =>
        RunEventAsync(() => ExecuteShortcutAsync(shortcutId), $"Shortcut.{shortcutId}");

    internal async Task ExecuteShortcutAsync(string shortcutId)
    {
        if (IsDashboardLocked) return;

        switch (shortcutId)
        {
            case "new-note": await TriggerNewNoteShortcutAsync(); return;
            case "command-palette": await ToggleCommandPaletteAsync(); return;
            case "save-note": await SaveActiveNoteAsync(); return;
            case "notifications": await ToggleNotificationsAsync(); return;
            case "lock-dashboard": LockDashboard(); return;
            case "from-template": await ExecutePaletteActionAsync("from-template"); return;
            case "open-settings": await ExecutePaletteActionAsync("open-settings"); return;
            case "next-theme": await ExecutePaletteActionAsync("toggle-theme"); return;
            case "nav-all": NavigateByShortcut("1"); return;
            case "nav-pinned": NavigateByShortcut("2"); return;
            case "nav-favorites": NavigateByShortcut("3"); return;
            case "nav-reminders": NavigateByShortcut("4"); return;
            case "nav-calendar": NavigateByShortcut("5"); return;
            case "nav-archive": NavigateByShortcut("6"); return;
        }

        // The rest act on the workspace, so they must not run while something else covers it.
        if (IsCommandPaletteOpen || IsCalendarViewOpen) return;
        if (shortcutId is "view-card" or "view-split")
        {
            await Workspace.SwitchViewModeCommand.ExecuteAsync(shortcutId == "view-card" ? "Card" : "SplitEditor");
            return;
        }

        var editor = Workspace.Editor;
        if (!Workspace.ShowEditorPane || editor.CurrentNote is null) return;
        switch (shortcutId)
        {
            case "note-pin" when editor.CanEditActiveContent: await editor.TogglePinCommand.ExecuteAsync(null); break;
            case "note-favorite" when editor.CanEditActiveContent: await editor.ToggleFavoriteCommand.ExecuteAsync(null); break;
            case "note-reminder" when editor.CanEditActiveContent: editor.RequestAddReminderCommand.Execute(null); break;
            case "note-archive" when editor.CanEditActiveContent: await editor.ToggleArchiveCommand.ExecuteAsync(null); break;
            case "note-duplicate" when editor.IsEditable: await editor.DuplicateNoteCommand.ExecuteAsync(null); break;
            case "note-print" when editor.CanPrint: editor.PrintCommand.Execute(false); break;
            case "note-lock" when editor.IsEditable: await editor.ToggleLockCommand.ExecuteAsync(null); break;
        }
    }

    public async Task<Note> CreateNoteFromTemplateAsync(NoteTemplate template)
    {
        await _autoSaveService.FlushAsync();
        IsCalendarViewOpen = false;

        long? nbId = Sidebar.ActiveFilter == NavigationFilter.Notebook && Sidebar.SelectedNotebook?.Id > 0
            ? Sidebar.SelectedNotebook.Id
            : null;
        if (Sidebar.ActiveFilter is NavigationFilter.ArchiveTrash or NavigationFilter.WithReminders or NavigationFilter.Calendar)
        {
            Sidebar.ActiveFilter = NavigationFilter.AllNotes;
            Workspace.IsArchiveView = false;
            StatsHeader.UpdateHeader(NavigationFilter.AllNotes, null);
        }

        var todayStr = DateTime.Now.ToString(L.T("dd.MM.yyyy"), L.Culture);
        var renderedContent = (template.Content ?? string.Empty).Replace("{{DATE}}", todayStr, StringComparison.Ordinal);

        var created = await _noteRepo.CreateAsync(template.Name, renderedContent, nbId);
        await RefreshAllAsync(reloadEditor: false);
        Workspace.SelectedNote = Workspace.Notes.FirstOrDefault(n => n.Id == created.Id) ?? created;
        Workspace.IsEditorOpen = true;
        await Workspace.Editor.LoadNoteAsync(created);
        FocusEditorTitleRequested?.Invoke();
        return created;
    }

    private async Task OpenTemplateAndCreateNoteAsync()
    {
        if (IsDashboardLocked || ShowTemplatePickerDialog is null) return;
        var chosen = await ShowTemplatePickerDialog();
        if (chosen is not null)
        {
            await CreateNoteFromTemplateAsync(chosen);
        }
    }

    private async Task SaveNoteAsTemplateAsync(Note note)
    {
        if (_templateRepo is null) return;
        // Room for the suffixes below keeps the name within the limit.
        var cleanTitle = NoteEditorViewModel.IsDefaultPlaceholderTitle(note.Title)
            ? L.T("Yeni Şablon")
            : CollectionLimits.Shorten(note.Title, CollectionLimits.MaxNameLength - L.T(" Şablonu (HHmmss)").Length);
        var content = Workspace.Editor.Content;
        try
        {
            await _templateRepo.CreateAsync(L.F($"{cleanTitle} Şablonu"), L.T("Özel"), content);
            ShowWarningMessage?.Invoke(L.F($"\"{cleanTitle} Şablonu\" kaydedildi."));
        }
        catch (LimitReachedException ex)
        {
            ShowWarningMessage?.Invoke(ex.Message);
        }
        catch (SqliteException)
        {
            await _templateRepo.CreateAsync(L.F($"{cleanTitle} Şablonu ({DateTime.Now:HHmmss})"), L.T("Özel"), content);
            ShowWarningMessage?.Invoke(L.T("Şablon kaydedildi."));
        }
    }

    public async Task OpenOrCreateWikiLinkAsync(string targetTitle)
    {
        if (IsDashboardLocked) return;
        var clean = targetTitle.Trim();
        if (string.IsNullOrWhiteSpace(clean)) return;

        var match = await _noteRepo.FindByTitleAsync(clean);
        if (match is not null)
        {
            await OpenNoteByIdAsync(match.Id);
            return;
        }

        if (clean.Length > CollectionLimits.MaxNoteTitleLength)
        {
            ShowWarningMessage?.Invoke(L.F($"Not başlığı en fazla {CollectionLimits.MaxNoteTitleLength} karakter olabilir. Bağlantıdaki adı kısaltın."));
            return;
        }

        await _autoSaveService.FlushAsync();
        var created = await _noteRepo.CreateAsync(clean, $"# {clean}\n\n");
        await RefreshAllAsync(reloadEditor: false);
        await OpenNoteByIdAsync(created.Id);
    }

    public async Task BulkMoveNotesAsync(IReadOnlyList<long> noteIds, long? notebookId)
    {
        if (IsDashboardLocked || noteIds.Count == 0) return;
        await _autoSaveService.FlushAsync();
        await _bulkOps.MoveNotesAsync(noteIds, notebookId);
        Workspace.ExitMultiSelectMode();
        await RefreshAllAsync(reloadEditor: false);
    }

    public async Task BulkTagNotesAsync(IReadOnlyList<long> noteIds, string rawTag)
    {
        if (IsDashboardLocked || noteIds.Count == 0 || string.IsNullOrWhiteSpace(rawTag)) return;
        await _autoSaveService.FlushAsync();
        try
        {
            await _bulkOps.AddTagToNotesAsync(noteIds, rawTag);
        }
        catch (LimitReachedException ex)
        {
            ShowWarningMessage?.Invoke(ex.Message);
            return;
        }
        Workspace.ExitMultiSelectMode();
        await RefreshAllAsync(reloadEditor: false);
    }

    public async Task BulkArchiveNotesAsync(IReadOnlyList<long> noteIds)
    {
        if (IsDashboardLocked || noteIds.Count == 0) return;
        await _autoSaveService.FlushAsync();
        await _bulkOps.ArchiveNotesAsync(noteIds);
        Workspace.ExitMultiSelectMode();
        await RefreshAllAsync(reloadEditor: false);
        await SyncSplitEditorAfterFilterChangeAsync();
    }

    public async Task BulkExportNotesAsync(IReadOnlyList<long> noteIds, string filePath)
    {
        if (IsDashboardLocked || noteIds.Count == 0 || string.IsNullOrWhiteSpace(filePath)) return;
        await _autoSaveService.FlushAsync();
        var exported = await _bulkOps.ExportNotesToMarkdownAsync(noteIds, filePath);
        if (exported == 0) return;
        Workspace.ExitMultiSelectMode();
    }

    public async Task BulkDeleteNotesAsync(IReadOnlyList<long> noteIds)
    {
        if (IsDashboardLocked || noteIds.Count == 0) return;
        if (ConfirmAction is not null && !ConfirmAction(
            L.T("Seçili Notları Çöpe Taşı"),
            L.F($"{noteIds.Count} not çöp kutusuna taşınacak. Devam etmek istiyor musunuz?")))
        {
            return;
        }
        await _autoSaveService.FlushAsync();
        await _bulkOps.SoftDeleteNotesAsync(noteIds);
        Workspace.ExitMultiSelectMode();
        await RefreshAllAsync(reloadEditor: false);
        await SyncSplitEditorAfterFilterChangeAsync();
    }

    private async Task ExecutePaletteActionAsync(string actionId)
    {
        if (IsDashboardLocked) return;
        IsCommandPaletteOpen = false;
        switch (actionId)
        {
            case "new-note":
                await CreateNewNoteAsync();
                break;
            case "from-template":
                await OpenTemplateAndCreateNoteAsync();
                break;
            case "open-calendar":
                await OpenCalendarDateAsync(DateTime.Today);
                break;
            case "open-export":
                if (ShowSettingsDialogWithTab is not null) await ShowSettingsDialogWithTab(4);
                else if (DialogService is not null) await DialogService.ShowSettingsDialogAsync(4);
                break;
            case "backup-zip":
                if (_backupService is not null)
                {
                    var path = await _backupService.RunScheduledBackupIfDueAsync(force: true);
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        ShowWarningMessage?.Invoke(L.F($"Tam ZIP yedeği oluşturuldu:\n{path}"));
                    }
                }
                break;
            case "open-settings":
                if (ShowSettingsDialogWithTab is not null) await ShowSettingsDialogWithTab(0);
                else if (ShowSettingsDialog is not null) await ShowSettingsDialog();
                break;
            case "toggle-theme":
                await CycleNextThemeAsync();
                break;
        }
    }

    private async Task CycleNextThemeAsync()
    {
        var themes = await _themeRepo.GetAllAsync();
        if (themes.Count == 0) return;
        var currentStr = await _settingsRepo.GetAsync("ActiveThemeId", "1");
        long.TryParse(currentStr, out var currentId);
        int idx = themes.FindIndex(t => t.Id == currentId);
        var next = themes[(idx + 1) % themes.Count];
        await _settingsRepo.SetAsync("ActiveThemeId", next.Id.ToString(CultureInfo.InvariantCulture));
        ThemeService.ApplyTheme(next);
    }

    internal const string AttachmentReminderKey = "UnprotectedAttachmentReminderShown";

    /// <summary>1.7.0'dan önce kilitlenen notların ekleri ancak parola girilince şifrelenebilir; bunu bir kez söyler.</summary>
    public async Task RemindUnprotectedAttachmentsOnceAsync()
    {
        if (await _settingsRepo.GetAsync(AttachmentReminderKey) == "true") return;
        int count = await _attachmentService.CountNotesAwaitingEncryptionAsync();
        await _settingsRepo.SetAsync(AttachmentReminderKey, "true");
        if (count == 0) return;
        ShowWarningMessage?.Invoke(
            L.F($"Notum artık kilitli notların eklerini de şifreliyor.\n\nDaha önce kilitlediğiniz {count} notun ekleri henüz şifresiz. ") +
            L.T("Bu notların her birini parolasıyla bir kez açın; ekleri o anda şifrelenir. Hangileri olduğunu kilit ekranındaki yazıdan görebilirsiniz."));
    }

    public async Task OnClosingAsync()
    {
        await _autoSaveService.FlushAsync();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CommandPalette.Dispose();
        Workspace.Editor.Dispose();
        GC.SuppressFinalize(this);
    }
}
