using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly NoteRepository _noteRepo;
    private readonly NotebookRepository _notebookRepo;
    private readonly TagRepository _tagRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly SettingsRepository _settingsRepo;
    private readonly ThemeRepository _themeRepo;
    private readonly AutoSaveService _autoSaveService;
    private readonly AttachmentService _attachmentService;

    private bool _initialSettingsApplied;

    [ObservableProperty] private bool _isCommandPaletteOpen;
    [ObservableProperty] private bool _isNotificationsOpen;
    [ObservableProperty] private bool _isCalendarViewOpen;
    [ObservableProperty] private int _dueNotificationCount;

    public SidebarViewModel Sidebar { get; }
    public StatsHeaderViewModel StatsHeader { get; }
    public NoteWorkspaceViewModel Workspace { get; }
    public CalendarAgendaViewModel CalendarAgenda { get; }
    public CommandPaletteViewModel CommandPalette { get; }
    public ExportService ExportService { get; }
    public ThemeRepository ThemeRepository => _themeRepo;
    public SettingsRepository SettingsRepository => _settingsRepo;
    public NotebookRepository NotebookRepository => _notebookRepo;
    public TagRepository TagRepository => _tagRepo;

    public ObservableCollection<Reminder> UpcomingReminders { get; } = [];

    public bool HasDueNotifications => DueNotificationCount > 0;
    public bool HasUpcomingReminders => UpcomingReminders.Count > 0;
    public bool HasPendingAutoSave => _autoSaveService.HasPending;

    private Func<string, string, bool>? _confirmAction;
    public Func<string, string, bool>? ConfirmAction
    {
        get => _confirmAction;
        set
        {
            _confirmAction = value;
            Workspace.Editor.ConfirmAction = value;
        }
    }

    // UI Dialog Hooks (set by MainWindow)
    public Func<Notebook?, IReadOnlyList<string>, Task<(bool Confirmed, string Name, string ColorHex)>>? ShowNotebookDialog { get; set; }
    public Func<Note, Task<(bool Confirmed, string Title, DateTime RemindAt)>>? ShowReminderDialog { get; set; }
    public Func<Task>? ShowExportDialog { get; set; }
    public Func<Task>? ShowSettingsDialog { get; set; }
    public Action<string>? ShowWarningMessage { get; set; }
    public Action? FocusQuickAddRequested { get; set; }
    public Action? FocusEditorTitleRequested { get; set; }

    public MainViewModel(
        NoteRepository noteRepo,
        NotebookRepository notebookRepo,
        TagRepository tagRepo,
        ReminderRepository reminderRepo,
        AttachmentRepository attachmentRepo,
        SettingsRepository settingsRepo,
        ThemeRepository themeRepo,
        AutoSaveService autoSaveService,
        AttachmentService attachmentService,
        ExportService exportService)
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

        Sidebar = new SidebarViewModel();
        StatsHeader = new StatsHeaderViewModel();
        var editor = new NoteEditorViewModel(noteRepo, tagRepo, attachmentRepo, reminderRepo, attachmentService, autoSaveService);
        Workspace = new NoteWorkspaceViewModel(editor);
        CalendarAgenda = new CalendarAgendaViewModel(noteRepo, reminderRepo);
        CommandPalette = new CommandPaletteViewModel(noteRepo);

        WireEvents();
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

        _autoSaveService.StateChanged += (_, state) =>
        {
            if (Application.Current?.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } disp && !disp.CheckAccess())
            {
                disp.BeginInvoke(() => SyncAutoSaveUi(state));
            }
            else
            {
                SyncAutoSaveUi(state);
            }
        };

        _autoSaveService.CountdownChanged += (_, _) =>
        {
            if (Application.Current?.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } disp && !disp.CheckAccess())
            {
                disp.BeginInvoke(() => SyncAutoSaveUi(_autoSaveService.State));
            }
            else
            {
                SyncAutoSaveUi(_autoSaveService.State);
            }
        };

        Sidebar.NewNoteRequested += async (_, _) => await CreateNewNoteAsync();
        Sidebar.NavigationChanged += async (_, args) =>
        {
            await _autoSaveService.FlushAsync();
            IsCalendarViewOpen = false;
            if (Workspace.ViewMode != WorkspaceViewMode.SplitEditor)
            {
                Workspace.IsEditorOpen = false;
                Workspace.SelectedNote = null;
            }
            Workspace.IsArchiveView = args.Filter == NavigationFilter.ArchiveTrash;
            StatsHeader.UpdateHeader(args.Filter, args.Notebook);
            await RefreshNotesListAsync();
            await SyncSplitEditorAfterFilterChangeAsync();
        };
        Sidebar.AddNotebookRequested += async (_, _) => await HandleAddNotebookAsync();
        Sidebar.EditNotebookRequested += async (_, nb) => await HandleEditNotebookAsync(nb);
        Sidebar.DeleteNotebookRequested += async (_, nb) => await HandleDeleteNotebookAsync(nb);
        Sidebar.TagFilterClicked += async (_, tagName) =>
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
        };
        Sidebar.OpenCalendarDateRequested += async (_, date) => await OpenCalendarDateAsync(date);
        Sidebar.ExportRequested += async (_, _) =>
        {
            await _autoSaveService.FlushAsync();
            if (ShowExportDialog is not null) await ShowExportDialog();
        };
        Sidebar.OpenSettingsRequested += async (_, _) =>
        {
            if (ShowSettingsDialog is not null) await ShowSettingsDialog();
        };

        CalendarAgenda.OpenNoteRequested += async (_, note) =>
        {
            await OpenNoteByIdAsync(note.Id);
        };
        CalendarAgenda.OpenNoteByIdRequested += async (_, noteId) =>
        {
            await OpenNoteByIdAsync(noteId);
        };
        CalendarAgenda.CreateNoteForDateRequested += async (_, date) =>
        {
            await CreateNewNoteForDateAsync(date);
        };
        CalendarAgenda.TogglePinRequested += async (_, note) =>
        {
            await _noteRepo.TogglePinAsync(note.Id);
            await RefreshAllAsync(reloadEditor: false);
            await CalendarAgenda.RefreshMonthAsync();
        };
        CalendarAgenda.ToggleReminderRequested += async (_, reminder) =>
        {
            await _reminderRepo.ToggleCompleteAsync(reminder.Id);
            await RefreshAllAsync(reloadEditor: false);
            await RefreshNotificationsAsync();
            await CalendarAgenda.RefreshMonthAsync();
        };

        StatsHeader.SortChanged += async (_, _) => await RefreshNotesListAsync();

        Workspace.NoteSelected += async (_, note) =>
        {
            await Workspace.Editor.LoadNoteAsync(note);
        };

        Workspace.TogglePinRequested += async (_, note) =>
        {
            await _noteRepo.TogglePinAsync(note.Id);
            if (Workspace.Editor.CurrentNote?.Id == note.Id)
            {
                Workspace.Editor.IsPinned = !note.IsPinned;
                Workspace.Editor.CurrentNote.IsPinned = Workspace.Editor.IsPinned;
            }
            await RefreshAllAsync(reloadEditor: false);
        };

        Workspace.QuickAddSubmitted += async (_, title) => await CreateQuickNoteAsync(title);
        Workspace.ClearTagFilterRequested += async (_, _) =>
        {
            Sidebar.ActiveTagFilter = string.Empty;
            await RefreshNotesListAsync();
            await SyncSplitEditorAfterFilterChangeAsync();
        };
        Workspace.ArchiveSubFilterChanged += async (_, _) =>
        {
            await _autoSaveService.FlushAsync();
            await RefreshNotesListAsync();
            await SyncSplitEditorAfterFilterChangeAsync();
        };
        Workspace.EmptyTrashRequested += async (_, _) =>
        {
            if (ConfirmAction is not null && !ConfirmAction(
                "Çöp Kutusunu Boşalt",
                "Çöp kutusundaki tüm notlar ve ek dosyaları kalıcı olarak silinecek. Bu işlem geri alınamaz."))
            {
                return;
            }
            await _noteRepo.EmptyTrashAsync();
            await RefreshAllAsync(reloadEditor: false);
            await SyncSplitEditorAfterFilterChangeAsync();
        };

        Workspace.Editor.NoteSaved += async (_, _) =>
        {
            var action = async () =>
            {
                await RefreshAllAsync(reloadEditor: false);
                await RefreshNotificationsAsync();
            };
            if (Application.Current?.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } disp && !disp.CheckAccess())
            {
                await await disp.InvokeAsync(action);
            }
            else
            {
                await action();
            }
        };
        Workspace.Editor.AddReminderRequested += async (_, note) => await HandleAddReminderAsync(note);
        Workspace.Editor.NoteRemoved += async (_, _) =>
        {
            await RefreshAllAsync(reloadEditor: false);
            await RefreshNotificationsAsync();
            if (Workspace.ViewMode == WorkspaceViewMode.SplitEditor)
            {
                var next = Workspace.Notes.FirstOrDefault();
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
        };

        CommandPalette.NoteChosen += async (_, note) =>
        {
            IsCommandPaletteOpen = false;
            await OpenNoteByIdAsync(note.Id);
        };
        CommandPalette.CloseRequested += (_, _) => IsCommandPaletteOpen = false;
    }

    public async Task OpenCalendarDateAsync(DateTime date)
    {
        await _autoSaveService.FlushAsync();
        Sidebar.SelectedNotebook = null;
        Sidebar.ActiveFilter = NavigationFilter.Calendar;
        Workspace.IsArchiveView = false;
        IsCalendarViewOpen = true;
        StatsHeader.UpdateHeader(NavigationFilter.Calendar, null);
        await CalendarAgenda.SelectDateAndRefreshAsync(date);
    }

    private async Task SyncSplitEditorAfterFilterChangeAsync()
    {
        if (Workspace.ViewMode != WorkspaceViewMode.SplitEditor) return;
        var activeId = Workspace.Editor.CurrentNote?.Id;
        var match = activeId.HasValue ? Workspace.Notes.FirstOrDefault(n => n.Id == activeId.Value) : null;
        if (match is null)
        {
            var next = Workspace.Notes.FirstOrDefault();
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

        if (double.TryParse(all.GetValueOrDefault("MaxAttachmentSizeMb", "3"), NumberStyles.Float, CultureInfo.InvariantCulture, out var maxMb))
        {
            _attachmentService.UpdateMaxFileSizeMb(maxMb);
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

        var stats = await _noteRepo.GetDashboardStatsAsync();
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
        var notes = await _noteRepo.QueryNotesAsync(
            Sidebar.ActiveFilter == NavigationFilter.Calendar ? NavigationFilter.AllNotes : Sidebar.ActiveFilter,
            Sidebar.SelectedNotebook?.Id,
            Workspace.ActiveTagFilter,
            Workspace.ArchiveSubFilter,
            StatsHeader.SelectedSortItem.Option);

        Workspace.SetNotes(notes);
    }

    private async Task RefreshSidebarInsightsAsync()
    {
        await CalendarAgenda.RefreshMonthAsync();
    }

    public async Task RefreshNotificationsAsync()
    {
        var upcoming = await _reminderRepo.GetUpcomingAsync(8);
        UpcomingReminders.Clear();
        foreach (var r in upcoming) UpcomingReminders.Add(r);
        OnPropertyChanged(nameof(HasUpcomingReminders));

        var due = await _reminderRepo.GetDueUnnotifiedAsync();
        DueNotificationCount = due.Count;
    }

    [RelayCommand]
    public async Task CreateNewNoteAsync()
    {
        await _autoSaveService.FlushAsync();
        IsCalendarViewOpen = false;

        long? nbId = Sidebar.ActiveFilter == NavigationFilter.Notebook ? Sidebar.SelectedNotebook?.Id : null;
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
            $"Planlı Hatırlatıcı ({targetDate:dd.MM.yyyy})",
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
        await _autoSaveService.FlushAsync();
        IsCalendarViewOpen = false;

        long? nbId = Sidebar.ActiveFilter == NavigationFilter.Notebook ? Sidebar.SelectedNotebook?.Id : null;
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
        Workspace.IsEditorOpen = true;
        await Workspace.Editor.LoadNoteAsync(note);
    }

    [RelayCommand]
    public async Task ToggleCommandPaletteAsync()
    {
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
        if (Workspace.Editor.CurrentNote is null) return;
        await Workspace.Editor.SaveNowAsync();
    }

    [RelayCommand]
    private async Task ToggleNotificationsAsync()
    {
        await RefreshNotificationsAsync();
        IsNotificationsOpen = !IsNotificationsOpen;
    }

    [RelayCommand]
    private async Task OpenNotificationNoteAsync(long noteId)
    {
        IsNotificationsOpen = false;
        await OpenNoteByIdAsync(noteId);
    }

    [RelayCommand]
    private async Task HandleEscapeAsync()
    {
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
        if (IsCommandPaletteOpen) return;
        IsNotificationsOpen = false;
        await CreateNewNoteAsync();
    }

    private async Task HandleAddNotebookAsync()
    {
        if (ShowNotebookDialog is null) return;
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
            ShowWarningMessage?.Invoke($"\"{name}\" adında bir klasör zaten mevcut.");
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
            ShowWarningMessage?.Invoke($"\"{name}\" adında bir klasör zaten mevcut.");
        }
    }

    private async Task HandleDeleteNotebookAsync(Notebook nb)
    {
        if (ConfirmAction is not null && !ConfirmAction(
            "Klasörü Sil",
            $"\"{nb.Name}\" klasörü silinecek. İçindeki notlar silinmez, 'Klasör Yok' olarak korunur."))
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
        var (confirmed, title, remindAt) = await ShowReminderDialog(note);
        if (!confirmed || string.IsNullOrWhiteSpace(title)) return;
        await _reminderRepo.CreateAsync(note.Id, title, remindAt);
        await Workspace.Editor.RefreshRemindersAsync();
        await RefreshAllAsync(reloadEditor: false);
        await RefreshNotificationsAsync();
    }

    public async Task OnClosingAsync()
    {
        await _autoSaveService.FlushAsync();
    }
}
