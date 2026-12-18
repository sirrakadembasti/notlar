using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.ViewModels;

public partial class NoteEditorViewModel : ObservableObject
{
    public const string DefaultNewNoteTitle = "Yeni Not Başlığı";

    public static bool IsDefaultPlaceholderTitle(string? title) =>
        string.IsNullOrWhiteSpace(title)
        || string.Equals(title.Trim(), DefaultNewNoteTitle, StringComparison.OrdinalIgnoreCase)
        || string.Equals(title.Trim(), "Yeni Not", StringComparison.OrdinalIgnoreCase);

    public static readonly Notebook NoneNotebook = new()
    {
        Id = 0,
        Name = "Klasör Yok",
        ColorHex = "#64748B"
    };

    private readonly NoteRepository _noteRepo;
    private readonly TagRepository _tagRepo;
    private readonly AttachmentRepository _attachmentRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly AttachmentService _attachmentService;
    private readonly AutoSaveService _autoSaveService;

    private bool _suppressAutoSave;
    private int _loadVersion;

    [ObservableProperty] private Note? _currentNote;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private Notebook? _selectedNotebook = NoneNotebook;
    [ObservableProperty] private bool _isPinned;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private bool _isArchived;
    [ObservableProperty] private bool _isDeleted;

    [ObservableProperty] private string _newTagText = string.Empty;
    [ObservableProperty] private double _editorFontSize = 14;
    [ObservableProperty] private string _editorFontFamily = "Segoe UI Variable";

    // Live document metrics
    [ObservableProperty] private int _wordCount;
    [ObservableProperty] private int _charCount;
    [ObservableProperty] private int _readingMinutes = 1;
    [ObservableProperty] private int _checklistTotal;
    [ObservableProperty] private int _checklistCompleted;
    [ObservableProperty] private string _createdAtDisplay = "-";
    [ObservableProperty] private string _updatedAtDisplay = "-";
    [ObservableProperty] private string _liveStatsText = "0 kelime • 1 dk okuma";

    // Auto-save pending highlight for editor Save button
    [ObservableProperty] private bool _isSavePending;

    public ObservableCollection<Notebook> AvailableNotebooks { get; } = [NoneNotebook];
    public ObservableCollection<Tag> Tags { get; } = [];
    public ObservableCollection<Attachment> Attachments { get; } = [];
    public ObservableCollection<Reminder> Reminders { get; } = [];
    public ObservableCollection<ChecklistItemInfo> ChecklistItems { get; } = [];

    public bool HasNote => CurrentNote is not null;
    public bool HasChecklist => ChecklistTotal > 0;
    public bool HasAttachments => Attachments.Count > 0;
    public bool HasReminders => Reminders.Count > 0;
    public bool IsEditable => !IsDeleted;
    public bool ShowFormattingToolbar => HasNote && IsEditable;
    public string ChecklistSummaryHeader => $"Kontrol Listesi ({ChecklistCompleted}/{ChecklistTotal} tamamlandı)";

    public Func<string, string, bool>? ConfirmAction { get; set; }

    public event EventHandler? NoteSaved;
    public event EventHandler? NoteRemoved;
    public event EventHandler? LiveMetricsChanged;
    public event EventHandler? CloseRequested;
    public event EventHandler<Note>? AddReminderRequested;
    public event EventHandler<string>? ToolbarInsertRequested;

    public NoteEditorViewModel(
        NoteRepository noteRepo,
        TagRepository tagRepo,
        AttachmentRepository attachmentRepo,
        ReminderRepository reminderRepo,
        AttachmentService attachmentService,
        AutoSaveService autoSaveService)
    {
        _noteRepo = noteRepo;
        _tagRepo = tagRepo;
        _attachmentRepo = attachmentRepo;
        _reminderRepo = reminderRepo;
        _attachmentService = attachmentService;
        _autoSaveService = autoSaveService;
    }

    partial void OnIsDeletedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsEditable));
        OnPropertyChanged(nameof(ShowFormattingToolbar));
    }

    public void UpdateAutoSaveState(AutoSaveState state)
    {
        IsSavePending = state == AutoSaveState.Pending;
    }

    public void UpdateNotebooks(IEnumerable<Notebook> notebooks)
    {
        var currentNbId = SelectedNotebook?.Id > 0
            ? SelectedNotebook.Id
            : CurrentNote?.NotebookId;

        var prevSuppress = _suppressAutoSave;
        _suppressAutoSave = true;
        try
        {
            AvailableNotebooks.Clear();
            AvailableNotebooks.Add(NoneNotebook);
            foreach (var nb in notebooks)
            {
                AvailableNotebooks.Add(nb);
            }
            SelectedNotebook = currentNbId.HasValue
                ? AvailableNotebooks.FirstOrDefault(n => n.Id == currentNbId.Value) ?? NoneNotebook
                : NoneNotebook;
        }
        finally
        {
            _suppressAutoSave = prevSuppress;
        }
    }

    public async Task FlushPendingAsync()
    {
        await _autoSaveService.FlushAsync();
    }

    public async Task LoadNoteAsync(Note? note)
    {
        int myVersion = Interlocked.Increment(ref _loadVersion);
        await _autoSaveService.FlushAsync();
        if (myVersion != _loadVersion) return;

        _suppressAutoSave = true;
        try
        {
            if (note is null)
            {
                CurrentNote = null;
                Title = string.Empty;
                Content = string.Empty;
                SelectedNotebook = NoneNotebook;
                IsPinned = false;
                IsFavorite = false;
                IsArchived = false;
                IsDeleted = false;
                Tags.Clear();
                Attachments.Clear();
                Reminders.Clear();
                ChecklistItems.Clear();
                WordCount = 0;
                CharCount = 0;
                ReadingMinutes = 1;
                ChecklistTotal = 0;
                ChecklistCompleted = 0;
                CreatedAtDisplay = "-";
                UpdatedAtDisplay = "-";
                LiveStatsText = "0 kelime • 1 dk okuma";
                NotifyCollectionFlags();
                OnPropertyChanged(nameof(HasNote));
                OnPropertyChanged(nameof(ShowFormattingToolbar));
                OnPropertyChanged(nameof(ChecklistSummaryHeader));
                LiveMetricsChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            await _noteRepo.TouchLastOpenedAsync(note.Id);
            if (myVersion != _loadVersion) return;

            var fresh = await _noteRepo.GetByIdAsync(note.Id) ?? note;
            if (myVersion != _loadVersion) return;

            var attachments = await _attachmentRepo.GetByNoteIdAsync(fresh.Id);
            if (myVersion != _loadVersion) return;

            var reminders = await _reminderRepo.GetByNoteIdAsync(fresh.Id);
            if (myVersion != _loadVersion) return;

            CurrentNote = fresh;
            Title = IsDefaultPlaceholderTitle(fresh.Title) ? string.Empty : fresh.Title;
            Content = fresh.Content;
            SelectedNotebook = fresh.NotebookId.HasValue
                ? AvailableNotebooks.FirstOrDefault(n => n.Id == fresh.NotebookId.Value) ?? NoneNotebook
                : NoneNotebook;
            IsPinned = fresh.IsPinned;
            IsFavorite = fresh.IsFavorite;
            IsArchived = fresh.IsArchived;
            IsDeleted = fresh.IsDeleted;
            CreatedAtDisplay = fresh.FormattedCreatedDate;
            UpdatedAtDisplay = fresh.FormattedUpdatedTime;

            Tags.Clear();
            foreach (var tag in fresh.Tags) Tags.Add(tag);

            Attachments.Clear();
            foreach (var att in attachments) Attachments.Add(att);

            Reminders.Clear();
            foreach (var rem in reminders) Reminders.Add(rem);

            RecalculateLiveMetrics(fresh.Content);
            NotifyCollectionFlags();
            OnPropertyChanged(nameof(HasNote));
            OnPropertyChanged(nameof(ShowFormattingToolbar));
            OnPropertyChanged(nameof(ChecklistSummaryHeader));
        }
        finally
        {
            if (myVersion == _loadVersion)
            {
                _suppressAutoSave = false;
            }
        }
    }

    partial void OnTitleChanged(string value) => TriggerDebouncedSave();

    partial void OnContentChanged(string value)
    {
        RecalculateLiveMetrics(value);
        TriggerDebouncedSave();
    }

    partial void OnSelectedNotebookChanged(Notebook? value) => TriggerDebouncedSave();

    public void ClearPlaceholderTitleSilently()
    {
        if (!IsDefaultPlaceholderTitle(Title)) return;
        bool prev = _suppressAutoSave;
        _suppressAutoSave = true;
        try
        {
            Title = string.Empty;
        }
        finally
        {
            _suppressAutoSave = prev;
        }
    }

    private long? ResolveSelectedNotebookId() => SelectedNotebook?.Id > 0 ? SelectedNotebook.Id : null;

    private void RecalculateLiveMetrics(string markdown)
    {
        var metrics = MarkdownMetricsService.Analyze(markdown);
        WordCount = metrics.WordCount;
        CharCount = metrics.CharCount;
        ReadingMinutes = metrics.ReadingMinutes;
        ChecklistTotal = metrics.ChecklistTotal;
        ChecklistCompleted = metrics.ChecklistCompleted;

        LiveStatsText = ChecklistTotal > 0
            ? $"{WordCount} kelime • {CharCount} krk • {ReadingMinutes} dk • Liste {ChecklistCompleted}/{ChecklistTotal}"
            : $"{WordCount} kelime • {CharCount} karakter • ~{ReadingMinutes} dk okuma";

        ChecklistItems.Clear();
        foreach (var item in metrics.ChecklistItems)
        {
            ChecklistItems.Add(item);
        }

        OnPropertyChanged(nameof(HasChecklist));
        OnPropertyChanged(nameof(ChecklistSummaryHeader));
        LiveMetricsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TriggerDebouncedSave()
    {
        if (_suppressAutoSave || CurrentNote is null || IsDeleted) return;

        var noteId = CurrentNote.Id;
        var titleSnapshot = string.IsNullOrWhiteSpace(Title) ? DefaultNewNoteTitle : Title.Trim();
        var contentSnapshot = Content;
        var notebookIdSnapshot = ResolveSelectedNotebookId();

        _autoSaveService.ScheduleSave(async () =>
        {
            var updated = await _noteRepo.UpdateContentAsync(noteId, titleSnapshot, contentSnapshot, notebookIdSnapshot);
            if (updated is not null)
            {
                void ApplyUpdated()
                {
                    if (CurrentNote?.Id == noteId)
                    {
                        CurrentNote = updated;
                        UpdatedAtDisplay = updated.FormattedUpdatedTime;
                    }
                }

                if (Application.Current?.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } disp && !disp.CheckAccess())
                {
                    await disp.InvokeAsync(ApplyUpdated);
                }
                else
                {
                    ApplyUpdated();
                }
            }
            NoteSaved?.Invoke(this, EventArgs.Empty);
        });
    }

    [RelayCommand]
    public async Task SaveNowAsync()
    {
        if (CurrentNote is null || IsDeleted) return;

        var noteId = CurrentNote.Id;
        var titleSnapshot = string.IsNullOrWhiteSpace(Title) ? DefaultNewNoteTitle : Title.Trim();
        var contentSnapshot = Content;
        var notebookIdSnapshot = ResolveSelectedNotebookId();

        await _autoSaveService.RunImmediateSaveAsync(async () =>
        {
            var updated = await _noteRepo.UpdateContentAsync(noteId, titleSnapshot, contentSnapshot, notebookIdSnapshot);
            if (updated is not null)
            {
                void ApplyUpdated()
                {
                    if (CurrentNote?.Id == noteId)
                    {
                        CurrentNote = updated;
                        UpdatedAtDisplay = updated.FormattedUpdatedTime;
                    }
                }

                if (Application.Current?.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } disp && !disp.CheckAccess())
                {
                    await disp.InvokeAsync(ApplyUpdated);
                }
                else
                {
                    ApplyUpdated();
                }
            }
        });

        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task TogglePinAsync()
    {
        if (CurrentNote is null || IsDeleted) return;
        await _noteRepo.TogglePinAsync(CurrentNote.Id);
        IsPinned = !IsPinned;
        CurrentNote.IsPinned = IsPinned;
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        if (CurrentNote is null || IsDeleted) return;
        await _noteRepo.ToggleFavoriteAsync(CurrentNote.Id);
        IsFavorite = !IsFavorite;
        CurrentNote.IsFavorite = IsFavorite;
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task AddTagAsync()
    {
        if (CurrentNote is null || IsDeleted || string.IsNullOrWhiteSpace(NewTagText)) return;
        var updatedTags = await _tagRepo.AddTagToNoteAsync(CurrentNote.Id, NewTagText);
        Tags.Clear();
        foreach (var t in updatedTags) Tags.Add(t);
        CurrentNote.Tags = updatedTags;
        NewTagText = string.Empty;
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task RemoveTagAsync(Tag? tag)
    {
        if (CurrentNote is null || IsDeleted || tag is null) return;
        var updatedTags = await _tagRepo.RemoveTagFromNoteAsync(CurrentNote.Id, tag.Id);
        Tags.Clear();
        foreach (var t in updatedTags) Tags.Add(t);
        CurrentNote.Tags = updatedTags;
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleChecklistItem(int lineIndex, bool isChecked)
    {
        if (IsDeleted) return;
        var updatedMarkdown = MarkdownMetricsService.ToggleChecklistLine(Content, lineIndex, isChecked);
        if (!string.Equals(updatedMarkdown, Content, StringComparison.Ordinal))
        {
            Content = updatedMarkdown;
        }
    }

    [RelayCommand]
    private void ToggleChecklistEntry(ChecklistItemInfo? item)
    {
        if (item is null) return;
        ToggleChecklistItem(item.LineIndex, !item.IsChecked);
    }

    public async Task AttachFileFromPathAsync(string filePath)
    {
        if (CurrentNote is null || IsDeleted) return;
        var att = await _attachmentService.AttachFileAsync(CurrentNote.Id, filePath);
        Attachments.Insert(0, att);
        NotifyCollectionFlags();
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void OpenAttachment(Attachment? attachment)
    {
        if (attachment is not null) _attachmentService.OpenAttachment(attachment);
    }

    [RelayCommand]
    private async Task RemoveAttachmentAsync(Attachment? attachment)
    {
        if (CurrentNote is null || IsDeleted || attachment is null) return;
        await _attachmentService.RemoveAttachmentAsync(attachment);
        Attachments.Remove(attachment);
        NotifyCollectionFlags();
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void RequestAddReminder()
    {
        if (CurrentNote is not null && !IsDeleted)
        {
            AddReminderRequested?.Invoke(this, CurrentNote);
        }
    }

    public async Task RefreshRemindersAsync()
    {
        if (CurrentNote is null) return;
        Reminders.Clear();
        foreach (var r in await _reminderRepo.GetByNoteIdAsync(CurrentNote.Id))
        {
            Reminders.Add(r);
        }
        NotifyCollectionFlags();
    }

    [RelayCommand]
    private async Task ToggleReminderCompleteAsync(Reminder? reminder)
    {
        if (CurrentNote is null || IsDeleted || reminder is null) return;
        await _reminderRepo.ToggleCompleteAsync(reminder.Id);
        await RefreshRemindersAsync();
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task DeleteReminderAsync(Reminder? reminder)
    {
        if (CurrentNote is null || IsDeleted || reminder is null) return;
        await _reminderRepo.DeleteAsync(reminder.Id);
        await RefreshRemindersAsync();
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task ToggleArchiveAsync()
    {
        if (CurrentNote is null || IsDeleted) return;
        await _autoSaveService.FlushAsync();
        var target = !IsArchived;
        await _noteRepo.SetArchivedAsync(CurrentNote.Id, target);
        IsArchived = target;
        NoteRemoved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task MoveToTrashAsync()
    {
        if (CurrentNote is null || IsDeleted) return;
        _autoSaveService.CancelPending();
        await _noteRepo.SoftDeleteAsync(CurrentNote.Id);
        NoteRemoved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task RestoreNoteAsync()
    {
        if (CurrentNote is null) return;
        await _noteRepo.RestoreAsync(CurrentNote.Id);
        IsDeleted = false;
        IsArchived = false;
        NoteRemoved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task PermanentDeleteAsync()
    {
        if (CurrentNote is null) return;
        if (ConfirmAction is not null && !ConfirmAction(
            "Notu Kalıcı Olarak Sil",
            $"\"{CurrentNote.Title}\" notu ve bağlı ek dosyaları kalıcı olarak silinecek. Bu işlem geri alınamaz."))
        {
            return;
        }
        _autoSaveService.CancelPending();
        await _noteRepo.PermanentDeleteAsync(CurrentNote.Id);
        NoteRemoved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task CloseEditorAsync()
    {
        await _autoSaveService.FlushAsync();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void InsertSnippet(string token)
    {
        if (CurrentNote is null || IsDeleted) return;
        ToolbarInsertRequested?.Invoke(this, token);
    }

    private void NotifyCollectionFlags()
    {
        OnPropertyChanged(nameof(HasAttachments));
        OnPropertyChanged(nameof(HasReminders));
    }
}
