using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.ViewModels;

public partial class NoteEditorViewModel : ObservableObject, IDisposable
{
    public static string DefaultNewNoteTitle => L.T("Yeni Not Başlığı");

    public static bool IsDefaultPlaceholderTitle(string? title) =>
        string.IsNullOrWhiteSpace(title)
        || L.IsAnyLanguage(title.Trim(), "Yeni Not Başlığı")
        || L.IsAnyLanguage(title.Trim(), "Yeni Not");

    public static readonly Notebook NoneNotebook = new()
    {
        Id = 0,
        Name = L.T("Klasör Yok"),
        ColorHex = "#64748B"
    };

    private readonly INoteRepository _noteRepo;
    private readonly ITagRepository _tagRepo;
    private readonly IAttachmentRepository _attachmentRepo;
    private readonly IReminderRepository _reminderRepo;
    private readonly IAttachmentService _attachmentService;
    private readonly IAutoSaveService _autoSaveService;
    private readonly IDispatcherService _dispatcher;

    private bool _suppressAutoSave;
    private CancellationTokenSource? _analysisCts;
    private bool _disposed;

    public int ContentAnalysisDebounceMs { get; set; } = 180;
    public ShortcutMap Shortcuts { get; init; } = new();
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

    /// <summary>Yazım denetimi; kullanıcı editörün ⋯ menüsünden kapatabilir.</summary>
    [ObservableProperty] private bool _isSpellCheckEnabled = true;

    // Live document metrics
    [ObservableProperty] private int _wordCount;
    [ObservableProperty] private int _charCount;
    [ObservableProperty] private int _readingMinutes = 1;
    [ObservableProperty] private int _checklistTotal;
    [ObservableProperty] private int _checklistCompleted;
    [ObservableProperty] private string _createdAtDisplay = "-";
    [ObservableProperty] private string _updatedAtDisplay = "-";
    [ObservableProperty] private string _liveStatsText = L.T("0 kelime • 1 dk okuma");
    /// <summary>Seçili metnin kelime ve karakter sayısı; seçim yoksa boş.</summary>
    [ObservableProperty] private string _selectionStatsText = string.Empty;

    // Auto-save pending highlight for editor Save button
    [ObservableProperty] private bool _isSavePending;

    // Find/Replace, Vault Lock, WikiLinks/Backlinks
    [ObservableProperty] private bool _isFindReplaceOpen;
    [ObservableProperty] private bool _isReplaceVisible;
    [ObservableProperty] private string _findQuery = string.Empty;
    [ObservableProperty] private string _replaceText = string.Empty;
    [ObservableProperty] private string _findMatchStatus = string.Empty;
    [ObservableProperty] private bool _isNoteLocked;
    [ObservableProperty] private bool _isNoteUnlockedInSession;
    [ObservableProperty] private string _noteLockHint = string.Empty;
    [ObservableProperty] private bool _isWikiLinkPopupOpen;
    [ObservableProperty] private int _selectedWikiLinkSuggestionIndex;

    private int _wikiLinkTriggerStart = -1;
    private int _wikiLinkRequestVersion;

    private string? _sessionPassword;
    /// <summary>Kilidi açık notun ek anahtarları; not mühürlenince bellekten silinir.</summary>
    private AttachmentVault? _vault;
    private readonly Dictionary<long, PasswordAttemptThrottle> _noteUnlockThrottles = [];
    internal Func<DateTimeOffset>? ThrottleUtcNowProvider { get; set; }

    private PasswordAttemptThrottle GetNoteThrottle(long noteId)
    {
        if (!_noteUnlockThrottles.TryGetValue(noteId, out var throttle))
        {
            throttle = new PasswordAttemptThrottle(ThrottleUtcNowProvider);
            _noteUnlockThrottles[noteId] = throttle;
        }
        return throttle;
    }

    public ObservableCollection<Notebook> AvailableNotebooks { get; } = [NoneNotebook];
    public ObservableCollection<Tag> Tags { get; } = [];
    public ObservableCollection<Attachment> Attachments { get; } = [];
    public ObservableCollection<Reminder> Reminders { get; } = [];
    public ObservableCollection<string> OutgoingWikiLinks { get; } = [];
    public ObservableCollection<Note> Backlinks { get; } = [];
    public ObservableCollection<string> WikiLinkSuggestions { get; } = [];

    public bool HasNote => CurrentNote is not null;
    public bool HasChecklist => ChecklistTotal > 0;
    public bool HasAttachments => Attachments.Count > 0;
    public bool HasReminders => Reminders.Count > 0;
    public bool IsEditable => !IsDeleted;
    public bool IsLockedAndSealed => IsNoteLocked && !IsNoteUnlockedInSession;
    public bool HasNoteLockHint => IsLockedAndSealed && !string.IsNullOrWhiteSpace(NoteLockHint);
    public bool CanEditActiveContent => IsEditable && !IsLockedAndSealed;
    public bool IsTitleReadOnly => !CanEditActiveContent;
    /// <summary>Önceki sürümde kilitlenmiş ya da eski yedekten gelmiş not: ekleri ilk açılışta şifrelenecek.</summary>
    public bool HasUnprotectedAttachments => IsLockedAndSealed && Attachments.Any(a => !a.IsEncrypted);
    public bool ShowNoteAttachments => HasAttachments && !IsLockedAndSealed;
    public bool ShowNoteReminders => HasReminders && !IsLockedAndSealed;
    public bool CanPrint => HasNote && !IsLockedAndSealed;
    public bool ShowFormattingToolbar => HasNote && CanEditActiveContent;
    public bool HasOutgoingWikiLinks => OutgoingWikiLinks.Count > 0;
    public bool HasBacklinks => Backlinks.Count > 0;
    public bool HasLinkInsights => HasOutgoingWikiLinks || HasBacklinks;
    public string LockToggleTooltip => IsNoteLocked ? L.T("Not Kilidini Kaldır") : L.T("Notu Parola ile Kilitle");

    public Func<string, string, bool>? ConfirmAction { get; set; }
    public Action<string>? ShowWarningMessage { get; set; }
    public Func<string, bool, string?>? RequestPasswordInput { get; set; }
    public Func<string, bool, string?, (string Password, string? Hint)?>? RequestPasswordWithHintInput { get; set; }

    public event EventHandler? NoteSaved;
    public event EventHandler? NoteRemoved;
    public event EventHandler? CloseRequested;
    public event EventHandler<Note>? AddReminderRequested;
    public event EventHandler<string>? ToolbarInsertRequested;
    public event EventHandler<string>? WikiLinkNavigationRequested;
    public event EventHandler<Note>? NoteDuplicated;
    public event EventHandler<Note>? SaveAsTemplateRequested;
    public event EventHandler<bool>? FindNextRequested;
    public event EventHandler<bool>? ReplaceRequested;
    public event EventHandler<string>? RawSnippetInsertRequested;
    /// <summary><c>true</c>: PDF olarak kaydet, <c>false</c>: yazıcıya gönder.</summary>
    public event EventHandler<bool>? PrintRequested;
    public event EventHandler<bool>? SpellCheckToggled;

    /// <summary>Son kullanılan yazıcı; yazdırma penceresi onunla açılır.</summary>
    public string? LastPrinter { get; set; }
    public event EventHandler<string>? PrinterUsed;

    /// <summary>Uygulama kilitlenince önizlemede açık kalan not okunmasın diye.</summary>
    public event EventHandler? PrintPreviewCloseRequested;

    public void ClosePrintPreview() => PrintPreviewCloseRequested?.Invoke(this, EventArgs.Empty);

    public void RememberPrinter(string name)
    {
        if (name == LastPrinter) return;
        LastPrinter = name;
        PrinterUsed?.Invoke(this, name);
    }

    public NoteEditorViewModel(
        INoteRepository noteRepo,
        ITagRepository tagRepo,
        IAttachmentRepository attachmentRepo,
        IReminderRepository reminderRepo,
        IAttachmentService attachmentService,
        IAutoSaveService autoSaveService,
        IDispatcherService? dispatcher = null)
    {
        _noteRepo = noteRepo;
        _tagRepo = tagRepo;
        _attachmentRepo = attachmentRepo;
        _reminderRepo = reminderRepo;
        _attachmentService = attachmentService;
        _autoSaveService = autoSaveService;
        _dispatcher = dispatcher ?? new WpfDispatcherService();
    }

    partial void OnIsDeletedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsEditable));
        NotifyEditorStateFlags();
    }

    partial void OnIsNoteLockedChanged(bool value)
    {
        OnPropertyChanged(nameof(LockToggleTooltip));
        NotifyEditorStateFlags();
    }

    partial void OnIsNoteUnlockedInSessionChanged(bool value) => NotifyEditorStateFlags();

    partial void OnNoteLockHintChanged(string value) => OnPropertyChanged(nameof(HasNoteLockHint));

    private void NotifyEditorStateFlags()
    {
        OnPropertyChanged(nameof(IsLockedAndSealed));
        OnPropertyChanged(nameof(HasNoteLockHint));
        OnPropertyChanged(nameof(CanEditActiveContent));
        OnPropertyChanged(nameof(IsTitleReadOnly));
        OnPropertyChanged(nameof(ShowNoteAttachments));
        OnPropertyChanged(nameof(HasUnprotectedAttachments));
        OnPropertyChanged(nameof(ShowNoteReminders));
        OnPropertyChanged(nameof(ShowFormattingToolbar));
        OnPropertyChanged(nameof(CanPrint));
    }

    private void CloseVault()
    {
        _vault?.Dispose();
        _vault = null;
        _attachmentService.CloseOpenedCopies();
    }

    public void SealSessionImmediately()
    {
        CloseVault();
        if (!IsNoteLocked || !IsNoteUnlockedInSession)
        {
            _sessionPassword = null;
            return;
        }

        ClosePrintPreview();
        _sessionPassword = null;
        var prevSuppress = _suppressAutoSave;
        _suppressAutoSave = true;
        try
        {
            IsNoteUnlockedInSession = false;
            Content = string.Empty;
            IsFindReplaceOpen = false;
            FindMatchStatus = string.Empty;
            CloseWikiLinkAutocomplete();
            RecalculateLiveMetrics(string.Empty);
            RefreshOutgoingWikiLinks(string.Empty);
            Backlinks.Clear();
            NotifyCollectionFlags();
            NotifyEditorStateFlags();
        }
        finally
        {
            _suppressAutoSave = prevSuppress;
        }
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
        CloseWikiLinkAutocomplete();
        await _autoSaveService.FlushAsync();
        if (myVersion != _loadVersion) return;

        bool preserveUnlockedSession = note is not null
            && CurrentNote?.Id == note.Id
            && note.IsLocked
            && IsNoteLocked
            && IsNoteUnlockedInSession
            && !string.IsNullOrEmpty(_sessionPassword);

        string? preservedPassword = preserveUnlockedSession ? _sessionPassword : null;
        string preservedPlaintext = preserveUnlockedSession ? Content : string.Empty;

        _suppressAutoSave = true;
        try
        {
            if (!preserveUnlockedSession)
            {
                CloseVault();
                _sessionPassword = null;
                IsNoteUnlockedInSession = false;
                IsFindReplaceOpen = false;
                FindMatchStatus = string.Empty;
            }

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
                IsNoteLocked = false;
                NoteLockHint = string.Empty;
                Tags.Clear();
                Attachments.Clear();
                Reminders.Clear();
                OutgoingWikiLinks.Clear();
                Backlinks.Clear();
                WordCount = 0;
                CharCount = 0;
                ReadingMinutes = 1;
                ChecklistTotal = 0;
                ChecklistCompleted = 0;
                CreatedAtDisplay = "-";
                UpdatedAtDisplay = "-";
                LiveStatsText = L.T("0 kelime • 1 dk okuma");
                NotifyCollectionFlags();
                OnPropertyChanged(nameof(HasNote));
                NotifyEditorStateFlags();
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
            // Before the text, because the editor looks up its pictures while loading.
            Attachments.Clear();
            foreach (var att in attachments) Attachments.Add(att);

            Title = IsDefaultPlaceholderTitle(fresh.Title) ? string.Empty : fresh.Title;
            IsNoteLocked = fresh.IsLocked;
            NoteLockHint = fresh.IsLocked ? (fresh.LockHint ?? string.Empty) : string.Empty;

            bool keepSessionUnlocked = preserveUnlockedSession && fresh.IsLocked;
            if (keepSessionUnlocked)
            {
                _sessionPassword = preservedPassword;
                IsNoteUnlockedInSession = true;
                Content = preservedPlaintext;
            }
            else
            {
                CloseVault();
                _sessionPassword = null;
                IsNoteUnlockedInSession = false;
                Content = fresh.IsLocked ? string.Empty : fresh.Content;
            }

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

            Reminders.Clear();
            foreach (var rem in reminders) Reminders.Add(rem);

            var activeMetricsText = keepSessionUnlocked
                ? preservedPlaintext
                : (fresh.IsLocked ? string.Empty : fresh.Content);
            RecalculateLiveMetrics(activeMetricsText);
            RefreshOutgoingWikiLinks(activeMetricsText);
            NotifyCollectionFlags();
            OnPropertyChanged(nameof(HasNote));
            NotifyEditorStateFlags();

            if (!fresh.IsLocked || keepSessionUnlocked)
            {
                await RefreshBacklinksAsync(fresh, myVersion);
            }
            else
            {
                Backlinks.Clear();
                NotifyCollectionFlags();
            }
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
        ScheduleContentAnalysis(value);
        TriggerDebouncedSave();
    }

    private void ScheduleContentAnalysis(string value)
    {
        if (_suppressAutoSave)
        {
            RecalculateLiveMetrics(value);
            RefreshOutgoingWikiLinks(value);
            return;
        }

        _analysisCts?.Cancel();
        _analysisCts?.Dispose();
        if (_disposed) return;

        int debounceMs = Math.Max(0, ContentAnalysisDebounceMs);
        if (debounceMs == 0)
        {
            RecalculateLiveMetrics(value);
            RefreshOutgoingWikiLinks(value);
            return;
        }

        var cts = new CancellationTokenSource();
        _analysisCts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(debounceMs, token);
                if (token.IsCancellationRequested || _disposed) return;
                _dispatcher.Post(() =>
                {
                    if (token.IsCancellationRequested || _disposed) return;
                    var snapshot = Content;
                    RecalculateLiveMetrics(snapshot);
                    RefreshOutgoingWikiLinks(snapshot);
                });
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer keystroke
            }
        }, token);
    }

    public void FlushContentAnalysisNow()
    {
        _analysisCts?.Cancel();
        _analysisCts?.Dispose();
        _analysisCts = null;
        var snapshot = Content;
        RecalculateLiveMetrics(snapshot);
        RefreshOutgoingWikiLinks(snapshot);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _analysisCts?.Cancel();
        _analysisCts?.Dispose();
        _analysisCts = null;
        CloseVault();
        GC.SuppressFinalize(this);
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
            ? L.F($"{WordCount} kelime • {CharCount} krk • {ReadingMinutes} dk • Liste {ChecklistCompleted}/{ChecklistTotal}")
            : L.F($"{WordCount} kelime • {CharCount} karakter • ~{ReadingMinutes} dk okuma");
        if (markdown.Length >= CollectionLimits.MaxNoteContentLength * 9 / 10)
        {
            LiveStatsText = L.F($"{markdown.Length} / {CollectionLimits.MaxNoteContentLength} karakter • {WordCount} kelime");
        }


        OnPropertyChanged(nameof(HasChecklist));
    }

    private void TriggerDebouncedSave()
    {
        if (_suppressAutoSave || CurrentNote is null || !CanEditActiveContent) return;

        var noteId = CurrentNote.Id;
        var titleSnapshot = string.IsNullOrWhiteSpace(Title) ? DefaultNewNoteTitle : Title.Trim();
        var contentSnapshot = Content;
        var notebookIdSnapshot = ResolveSelectedNotebookId();
        bool saveEncrypted = IsNoteLocked && IsNoteUnlockedInSession && !string.IsNullOrEmpty(_sessionPassword);
        var pwdSnapshot = _sessionPassword;

        _autoSaveService.ScheduleSave(async () =>
        {
            Note? updated;
            if (saveEncrypted && !string.IsNullOrEmpty(pwdSnapshot))
            {
                var (payload, salt, hash) = NoteEncryptionService.Encrypt(contentSnapshot, pwdSnapshot);
                updated = await _noteRepo.UpdateLockedContentAsync(noteId, titleSnapshot, payload, salt, hash, notebookIdSnapshot);
            }
            else
            {
                updated = await _noteRepo.UpdateContentAsync(noteId, titleSnapshot, contentSnapshot, notebookIdSnapshot);
            }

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

                await _dispatcher.InvokeAsync(ApplyUpdated);
            }
            NoteSaved?.Invoke(this, EventArgs.Empty);
        });
    }

    [RelayCommand]
    public async Task SaveNowAsync()
    {
        if (CurrentNote is null || !CanEditActiveContent) return;
        FlushContentAnalysisNow();

        var noteId = CurrentNote.Id;
        var titleSnapshot = string.IsNullOrWhiteSpace(Title) ? DefaultNewNoteTitle : Title.Trim();
        var contentSnapshot = Content;
        var notebookIdSnapshot = ResolveSelectedNotebookId();
        bool saveEncrypted = IsNoteLocked && IsNoteUnlockedInSession && !string.IsNullOrEmpty(_sessionPassword);
        var pwdSnapshot = _sessionPassword;

        await _autoSaveService.RunImmediateSaveAsync(async () =>
        {
            Note? updated;
            if (saveEncrypted && !string.IsNullOrEmpty(pwdSnapshot))
            {
                var (payload, salt, hash) = NoteEncryptionService.Encrypt(contentSnapshot, pwdSnapshot);
                updated = await _noteRepo.UpdateLockedContentAsync(noteId, titleSnapshot, payload, salt, hash, notebookIdSnapshot);
            }
            else
            {
                updated = await _noteRepo.UpdateContentAsync(noteId, titleSnapshot, contentSnapshot, notebookIdSnapshot);
            }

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

                await _dispatcher.InvokeAsync(ApplyUpdated);
            }
        });

        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task TogglePinAsync()
    {
        if (CurrentNote is null || !CanEditActiveContent) return;
        await _noteRepo.TogglePinAsync(CurrentNote.Id);
        IsPinned = !IsPinned;
        CurrentNote.IsPinned = IsPinned;
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task ToggleFavoriteAsync()
    {
        if (CurrentNote is null || !CanEditActiveContent) return;
        await _noteRepo.ToggleFavoriteAsync(CurrentNote.Id);
        IsFavorite = !IsFavorite;
        CurrentNote.IsFavorite = IsFavorite;
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task AddTagAsync()
    {
        if (CurrentNote is null || !CanEditActiveContent || string.IsNullOrWhiteSpace(NewTagText)) return;
        List<Tag> updatedTags;
        try
        {
            updatedTags = await _tagRepo.AddTagToNoteAsync(CurrentNote.Id, NewTagText);
        }
        catch (LimitReachedException ex)
        {
            ShowWarningMessage?.Invoke(ex.Message);
            return;
        }
        Tags.Clear();
        foreach (var t in updatedTags) Tags.Add(t);
        CurrentNote.Tags = updatedTags;
        NewTagText = string.Empty;
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task RemoveTagAsync(Tag? tag)
    {
        if (CurrentNote is null || !CanEditActiveContent || tag is null) return;
        var updatedTags = await _tagRepo.RemoveTagFromNoteAsync(CurrentNote.Id, tag.Id);
        Tags.Clear();
        foreach (var t in updatedTags) Tags.Add(t);
        CurrentNote.Tags = updatedTags;
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    public async Task AttachFileFromPathAsync(string filePath)
    {
        if (CurrentNote is null || !CanEditActiveContent) return;
        int version = _loadVersion;
        long noteId = CurrentNote.Id;
        var att = await _attachmentService.AttachFileAsync(noteId, filePath, _vault);
        if (version != _loadVersion || CurrentNote?.Id != noteId) return;
        Attachments.Insert(0, att);
        NotifyCollectionFlags();
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void OpenAttachment(Attachment? attachment)
    {
        if (attachment is null || IsLockedAndSealed) return;
        try
        {
            _attachmentService.OpenAttachment(attachment, _vault);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("NoteEditorViewModel.OpenAttachment", ex);
            ShowWarningMessage?.Invoke(L.F($"Dosya açılamadı: {ex.Message}"));
        }
    }

    [RelayCommand]
    private async Task RemoveAttachmentAsync(Attachment? attachment)
    {
        if (CurrentNote is null || !CanEditActiveContent || attachment is null) return;
        await _attachmentService.RemoveAttachmentAsync(attachment);
        Attachments.Remove(attachment);
        NotifyCollectionFlags();
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void RequestAddReminder()
    {
        if (CurrentNote is not null && CanEditActiveContent)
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
        if (CurrentNote is null || !CanEditActiveContent || reminder is null) return;
        try
        {
            await _reminderRepo.ToggleCompleteAsync(reminder.Id);
        }
        catch (LimitReachedException ex)
        {
            ShowWarningMessage?.Invoke(ex.Message);
        }
        await RefreshRemindersAsync();
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task DeleteReminderAsync(Reminder? reminder)
    {
        if (CurrentNote is null || !CanEditActiveContent || reminder is null) return;
        await _reminderRepo.DeleteAsync(reminder.Id);
        await RefreshRemindersAsync();
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task ToggleArchiveAsync()
    {
        if (CurrentNote is null || !CanEditActiveContent) return;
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
        await _autoSaveService.FlushAsync();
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
            L.T("Notu Kalıcı Olarak Sil"),
            L.F($"\"{CurrentNote.Title}\" notu ve bağlı ek dosyaları kalıcı olarak silinecek. Bu işlem geri alınamaz.")))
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
        if (CurrentNote is null || !CanEditActiveContent) return;
        ToolbarInsertRequested?.Invoke(this, token);
    }

    [RelayCommand]
    private void Print(bool asPdf)
    {
        if (CanPrint) PrintRequested?.Invoke(this, asPdf);
    }

    /// <summary>Ekrandaki notun yazdırılacak hâli; kilidi açılmamış notta <c>null</c>.</summary>
    public PrintableNote? CreatePrintableNote()
    {
        if (CurrentNote is null || !CanPrint) return null;
        var title = string.IsNullOrWhiteSpace(Title) ? DefaultNewNoteTitle : Title.Trim();
        return new PrintableNote(title, NotePrintDocument.DescribeNote(CurrentNote), Content, OpenImage: OpenImageForPrint());
    }

    private Func<string, System.IO.Stream?> OpenImageForPrint()
    {
        // Resolved now: the PDF is built on another thread, where the live attachment list must not be read.
        var images = NoteMarkdown.Parse(Content).SelectMany(l => l.Spans)
            .Where(s => s is { Kind: SpanKind.Image, Url: not null })
            .Select(s => s.Url!).Distinct().ToDictionary(u => u, FindAttachment);
        // Its own copy, so that locking the note meanwhile does not leave the pictures out of the PDF.
        var vault = images.Values.Any(a => a?.IsEncrypted == true) ? _vault?.Clone() : null;
        return url => OpenContent(images.GetValueOrDefault(url), vault);
    }

    [RelayCommand]
    private void ToggleSpellCheck()
    {
        IsSpellCheckEnabled = !IsSpellCheckEnabled;
        SpellCheckToggled?.Invoke(this, IsSpellCheckEnabled);
    }

    [RelayCommand]
    public void OpenFind(bool showReplace = false)
    {
        if (CurrentNote is null || IsLockedAndSealed) return;
        IsFindReplaceOpen = true;
        IsReplaceVisible = showReplace && CanEditActiveContent;
    }

    [RelayCommand]
    private void CloseFindReplace()
    {
        IsFindReplaceOpen = false;
        FindMatchStatus = string.Empty;
    }

    [RelayCommand]
    private void FindNext() => FindNextRequested?.Invoke(this, true);

    [RelayCommand]
    private void FindPrevious() => FindNextRequested?.Invoke(this, false);

    [RelayCommand]
    private void ReplaceNext()
    {
        if (!CanEditActiveContent) return;
        ReplaceRequested?.Invoke(this, false);
    }

    [RelayCommand]
    private void ReplaceAll()
    {
        if (!CanEditActiveContent) return;
        ReplaceRequested?.Invoke(this, true);
    }

    [RelayCommand]
    private async Task DuplicateNoteAsync()
    {
        if (CurrentNote is null || IsDeleted) return;
        await _autoSaveService.FlushAsync();
        var copy = await _noteRepo.DuplicateAsync(CurrentNote.Id);
        NoteDuplicated?.Invoke(this, copy);
    }

    [RelayCommand]
    private void RequestSaveAsTemplate()
    {
        if (CurrentNote is null || !CanEditActiveContent) return;
        SaveAsTemplateRequested?.Invoke(this, CurrentNote);
    }

    [RelayCommand]
    public async Task UnlockSessionAsync()
    {
        if (CurrentNote is null || !IsNoteLocked) return;
        string? pwd = RequestPasswordWithHintInput is not null
            ? RequestPasswordWithHintInput.Invoke(L.F($"\"{CurrentNote.Title}\" Kilidini Aç"), false, CurrentNote.LockHint)?.Password
            : RequestPasswordInput?.Invoke(L.F($"\"{CurrentNote.Title}\" Kilidini Aç"), false);
        if (string.IsNullOrEmpty(pwd)) return;

        await UnlockWithPasswordAsync(pwd);
    }

    public async Task<bool> UnlockWithPasswordAsync(string password)
    {
        if (CurrentNote is null || !IsNoteLocked) return false;
        var throttle = GetNoteThrottle(CurrentNote.Id);
        if (throttle.IsLockedOut(out var waitSeconds))
        {
            ShowWarningMessage?.Invoke(L.F($"Çok fazla hatalı deneme. Lütfen {waitSeconds} saniye bekleyin."));
            return false;
        }

        // Deriving a key takes seconds on slow computers, so the key of the files is derived while the text is being decrypted.
        var openingVault = _attachmentService.OpenVaultAsync(CurrentNote.Id, password);
        if (!NoteEncryptionService.TryDecrypt(CurrentNote.Content, CurrentNote.LockSalt, CurrentNote.LockHash, password, out var plaintext))
        {
            _ = AppLogger.RunSafeAsync(async () => (await openingVault).Dispose(), "NoteEditorViewModel.DiscardVault");
            int cooldown = throttle.RegisterFailure();
            ShowWarningMessage?.Invoke(cooldown > 0
                ? L.F($"Girilen parola hatalı. {cooldown} saniye bekleyin.")
                : L.T("Girilen parola hatalı."));
            return false;
        }

        throttle.Reset();
        int version = _loadVersion;
        var note = CurrentNote;
        // Before the text, because the editor opens the pictures while loading.
        var vault = await openingVault;
        if (version != _loadVersion || !IsLockedAndSealed)
        {
            vault.Dispose();
            return false;
        }
        CloseVault();
        _vault = vault;
        _sessionPassword = password;
        _suppressAutoSave = true;
        try
        {
            IsNoteUnlockedInSession = true;
            Content = plaintext;
            RecalculateLiveMetrics(plaintext);
            RefreshOutgoingWikiLinks(plaintext);
        }
        finally
        {
            _suppressAutoSave = false;
        }

        await RefreshBacklinksAsync(note, version);
        await ProtectOlderAttachmentsAsync(note.Id, vault);
        return true;
    }

    /// <summary>Önceki sürümde kilitlenmiş ya da eski yedekten gelmiş notun düz eklerini, parola bilindiği ilk anda şifreler.</summary>
    private async Task ProtectOlderAttachmentsAsync(long noteId, AttachmentVault vault)
    {
        if (CurrentNote?.Id != noteId || Attachments.All(a => a.IsEncrypted)) return;
        try
        {
            ApplyFileChanges(await _attachmentService.EncryptAttachmentsAsync(noteId, vault));
        }
        catch (ObjectDisposedException)
        {
            // Sealed again before it finished; the files are untouched and the next unlock tries again.
        }
        catch (AttachmentProtectionException ex)
        {
            AppLogger.LogError("NoteEditorViewModel.ProtectOlderAttachments", ex);
            ShowWarningMessage?.Invoke(L.F($"{ex.Message}\n\nBu notun ekleri henüz şifresiz. Notu bir sonraki açışınızda yeniden denenecek."));
        }
    }

    private void ApplyFileChanges(IReadOnlyList<AttachmentFileChange> changes)
    {
        foreach (var change in changes)
        {
            if (Attachments.FirstOrDefault(a => a.Id == change.AttachmentId) is not { } attachment) continue;
            attachment.StoredPath = change.NewPath;
            attachment.IsEncrypted = change.IsEncrypted;
        }
        OnPropertyChanged(nameof(HasUnprotectedAttachments));
    }

    [RelayCommand]
    private async Task ToggleLockAsync()
    {
        if (CurrentNote is null || IsDeleted) return;
        if (!IsNoteLocked)
        {
            if (RequestPasswordWithHintInput is not null)
            {
                var input = RequestPasswordWithHintInput.Invoke(L.F($"\"{CurrentNote.Title}\" Notunu Şifrele"), true, null);
                if (input is null || string.IsNullOrWhiteSpace(input.Value.Password)) return;
                await LockWithPasswordAsync(input.Value.Password, input.Value.Hint);
            }
            else
            {
                var pwd = RequestPasswordInput?.Invoke(L.F($"\"{CurrentNote.Title}\" Notunu Şifrele"), true);
                if (string.IsNullOrWhiteSpace(pwd)) return;
                await LockWithPasswordAsync(pwd);
            }
        }
        else
        {
            if (ConfirmAction is not null && !ConfirmAction(
                L.T("Not Kilidini Kalıcı Olarak Kaldır"),
                L.F($"\"{CurrentNote.Title}\" notunun AES-256 şifrelemesi kalıcı olarak kaldırılacak; içerik ve ekler şifresiz saklanacak. Devam etmek istiyor musunuz?")))
            {
                return;
            }

            var pwd = RequestPasswordWithHintInput is not null
                ? RequestPasswordWithHintInput.Invoke(L.F($"\"{CurrentNote.Title}\" Kalıcı Kilidi Kaldır"), false, CurrentNote.LockHint)?.Password
                : RequestPasswordInput?.Invoke(L.F($"\"{CurrentNote.Title}\" Kalıcı Kilidi Kaldır"), false);
            if (string.IsNullOrWhiteSpace(pwd)) return;
            await RemoveLockWithPasswordAsync(pwd);
        }
    }

    public async Task LockWithPasswordAsync(string password, string? hint = null)
    {
        // A locked note keeps its password: its text and files can only be read with the one they were locked with.
        if (CurrentNote is null || IsDeleted || IsNoteLocked || string.IsNullOrWhiteSpace(password)) return;
        int version = _loadVersion;
        long noteId = CurrentNote.Id;
        await _autoSaveService.FlushAsync();
        if (version != _loadVersion || CurrentNote?.Id != noteId) return;

        using (var vault = new AttachmentVault(password))
        {
            try
            {
                var changes = await _attachmentService.EncryptAttachmentsAsync(noteId, vault, async files =>
                {
                    var (payload, salt, hash) = NoteEncryptionService.Encrypt(await ReadLatestTextAsync(noteId, password), password);
                    await _noteRepo.LockNoteAsync(noteId, payload, salt, hash, hint, files);
                });
                if (version == _loadVersion) ApplyFileChanges(changes);
            }
            catch (AttachmentProtectionException ex)
            {
                AppLogger.LogError("NoteEditorViewModel.Lock", ex);
                ShowWarningMessage?.Invoke(L.F($"Not kilitlenmedi. {ex.Message}"));
                return;
            }
        }

        var refreshed = await _noteRepo.GetByIdAsync(noteId);
        if (version != _loadVersion || CurrentNote?.Id != noteId)
        {
            NoteSaved?.Invoke(this, EventArgs.Empty);
            return;
        }
        _sessionPassword = null;
        _suppressAutoSave = true;
        try
        {
            if (refreshed is not null) CurrentNote = refreshed;
            IsNoteLocked = true;
            NoteLockHint = refreshed?.LockHint ?? (hint?.Trim() ?? string.Empty);
            IsNoteUnlockedInSession = false;
            Content = string.Empty;
            RecalculateLiveMetrics(string.Empty);
            RefreshOutgoingWikiLinks(string.Empty);
            Backlinks.Clear();
            NotifyCollectionFlags();
        }
        finally
        {
            _suppressAutoSave = false;
        }
        NoteSaved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Ekler yazılırken geçen sürede not değişmiş, kapatılmış ya da mühürlenmiş olabilir; kilit durumu değişmeden hemen önceki metni verir.
    /// </summary>
    private async Task<string> ReadLatestTextAsync(long noteId, string password)
    {
        await _autoSaveService.FlushAsync();
        if (CurrentNote?.Id == noteId && !IsLockedAndSealed) return Content;
        var stored = await _noteRepo.GetByIdAsync(noteId) ?? throw new InvalidOperationException(L.T("Not artık bulunamıyor."));
        if (!stored.IsLocked) return stored.Content;
        return NoteEncryptionService.TryDecrypt(stored.Content, stored.LockSalt, stored.LockHash, password, out var text)
            ? text
            : throw new InvalidOperationException(L.T("Notun metni çözülemedi; hiçbir şey değiştirilmedi."));
    }

    public async Task<bool> RemoveLockWithPasswordAsync(string password)
    {
        if (CurrentNote is null || !IsNoteLocked) return false;
        var throttle = GetNoteThrottle(CurrentNote.Id);
        if (throttle.IsLockedOut(out var waitSeconds))
        {
            ShowWarningMessage?.Invoke(L.F($"Çok fazla hatalı deneme. Lütfen {waitSeconds} saniye bekleyin."));
            return false;
        }

        string plaintext;
        if (IsNoteUnlockedInSession)
        {
            if (!NoteEncryptionService.VerifyPassword(CurrentNote.LockSalt, CurrentNote.LockHash, password))
            {
                int cooldown = throttle.RegisterFailure();
                ShowWarningMessage?.Invoke(cooldown > 0
                    ? L.F($"Girilen parola hatalı. {cooldown} saniye bekleyin.")
                    : L.T("Girilen parola hatalı."));
                return false;
            }
            plaintext = Content;
        }
        else if (!NoteEncryptionService.TryDecrypt(CurrentNote.Content, CurrentNote.LockSalt, CurrentNote.LockHash, password, out plaintext))
        {
            int cooldown = throttle.RegisterFailure();
            ShowWarningMessage?.Invoke(cooldown > 0
                ? L.F($"Girilen parola hatalı. {cooldown} saniye bekleyin.")
                : L.T("Girilen parola hatalı."));
            return false;
        }

        throttle.Reset();
        int version = _loadVersion;
        long noteId = CurrentNote.Id;
        await _autoSaveService.FlushAsync();
        if (version != _loadVersion || CurrentNote?.Id != noteId) return false;
        using (var vault = _vault?.Clone() ?? await _attachmentService.OpenVaultAsync(noteId, password))
        {
            try
            {
                var changes = await _attachmentService.DecryptAttachmentsAsync(noteId, vault, async files =>
                {
                    plaintext = await ReadLatestTextAsync(noteId, password);
                    await _noteRepo.UnlockNotePersistentlyAsync(noteId, plaintext, files);
                });
                if (version == _loadVersion) ApplyFileChanges(changes);
            }
            catch (AttachmentProtectionException ex)
            {
                AppLogger.LogError("NoteEditorViewModel.RemoveLock", ex);
                ShowWarningMessage?.Invoke(L.F($"Kilit kaldırılmadı. {ex.Message}"));
                return false;
            }
        }
        var refreshed = await _noteRepo.GetByIdAsync(noteId);
        if (version != _loadVersion || CurrentNote?.Id != noteId)
        {
            NoteSaved?.Invoke(this, EventArgs.Empty);
            return true;
        }

        _sessionPassword = null;
        _suppressAutoSave = true;
        try
        {
            if (refreshed is not null) CurrentNote = refreshed;
            CloseVault();
            IsNoteLocked = false;
            NoteLockHint = string.Empty;
            IsNoteUnlockedInSession = false;
            Content = plaintext;
            RecalculateLiveMetrics(plaintext);
            RefreshOutgoingWikiLinks(plaintext);
        }
        finally
        {
            _suppressAutoSave = false;
        }
        NoteSaved?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Panodaki ekran görüntüsünü ekler; dosya sınırını aşıyorsa kopyayı küçültüp haber verir.</summary>
    public async Task AttachBytesAndInsertImageAsync(string fileName, byte[] imageBytes)
    {
        if (CurrentNote is null || !CanEditActiveContent) return;
        int version = _loadVersion;
        long noteId = CurrentNote.Id, limit = _attachmentService.MaxFileSizeBytes;
        bool shrunk = imageBytes.LongLength > limit;
        if (shrunk)
        {
            var prepared = await Task.Run(() =>
            {
                using var stream = new System.IO.MemoryStream(imageBytes);
                return NoteImages.Prepare(stream, fileName, limit);
            });
            if (prepared.Data is null) throw new InvalidOperationException(prepared.Problem);
            (fileName, imageBytes) = (prepared.FileName, prepared.Data);
        }
        var att = await _attachmentService.AttachBytesAsync(noteId, fileName, imageBytes, _vault);
        if (version != _loadVersion || CurrentNote?.Id != noteId || !CanEditActiveContent) return;
        Attachments.Insert(0, att);
        NotifyCollectionFlags();
        RawSnippetInsertRequested?.Invoke(this, ImageMarkdown(att.FileName));
        NoteSaved?.Invoke(this, EventArgs.Empty);
        if (shrunk) ShowWarningMessage?.Invoke(L.F($"Görsel {_attachmentService.MaxFileSizeMb:0.##} MB sınırını aştığı için küçültülerek eklendi."));
    }

    /// <summary>
    /// Yapıştırılan, sürüklenen veya seçilen dosyaları nota ekler. Görseller metnin içinde görünür, diğer dosyalar tıklanabilir
    /// ad olur. Eklenemeyen dosya ötekileri durdurmaz; sorunların hepsi tek mesajda bildirilir.
    /// </summary>
    public async Task AddFilesAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || CurrentNote is null || !CanEditActiveContent) return;
        int version = _loadVersion;
        long noteId = CurrentNote.Id, limit = _attachmentService.MaxFileSizeBytes;
        var markdown = new System.Text.StringBuilder();
        var failed = new List<(string Name, string Reason)>();
        var notes = new List<(string Name, string Reason)>();

        foreach (var path in paths)
        {
            var name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path));
            try
            {
                if (System.IO.Directory.Exists(path))
                {
                    failed.Add((name, L.T("klasörler eklenemez; içindeki dosyaları seçip ekleyin")));
                    continue;
                }
                var info = new System.IO.FileInfo(path);
                if (!info.Exists)
                {
                    failed.Add((name, L.T("dosya bulunamadı")));
                    continue;
                }

                var image = NoteImages.IsImageFile(path) ? await Task.Run(() => NoteImages.Prepare(path, limit)) : null;
                if (image?.Data is null && info.Length > limit)
                {
                    failed.Add((string.Create(L.Culture, $"{name} ({info.Length / (1024.0 * 1024.0):0.#} MB)"), image?.Problem
                        ?? L.F($"{_attachmentService.MaxFileSizeMb:0.##} MB dosya sınırını aşıyor (sınır Ayarlar > Genel & Editör bölümünden değiştirilebilir)")));
                    continue;
                }

                var att = image?.Data is { } data
                    ? await _attachmentService.AttachBytesAsync(noteId, image.FileName, data, _vault)
                    : await _attachmentService.AttachFileAsync(noteId, path, _vault);
                if (version != _loadVersion || CurrentNote?.Id != noteId || !CanEditActiveContent) return;
                Attachments.Insert(0, att);
                markdown.Append(image is { Problem: null } ? ImageMarkdown(att.FileName) : FileMarkdown(att.FileName));
                if (image?.Problem is { } problem) notes.Add((name, L.F($"notta gösterilemiyor, dosya olarak eklendi: {problem}")));
                else if (image?.Data is not null) notes.Add((name, L.F($"{_attachmentService.MaxFileSizeMb:0.##} MB sınırını aştığı için küçültülerek eklendi; asıl dosyanız değişmedi")));
            }
            catch (Exception ex)
            {
                AppLogger.LogError("NoteEditorViewModel.AddFiles", ex);
                failed.Add((name, ex switch
                {
                    LimitReachedException => ex.Message,
                    UnauthorizedAccessException => L.T("dosyayı okuma izniniz yok"),
                    System.IO.IOException => L.T("dosya okunamadı; başka bir program kullanıyor olabilir"),
                    _ => ex.Message
                }));
            }
        }

        if (version != _loadVersion || CurrentNote?.Id != noteId || !CanEditActiveContent) return;
        if (markdown.Length > 0)
        {
            NotifyCollectionFlags();
            RawSnippetInsertRequested?.Invoke(this, markdown.ToString());
            NoteSaved?.Invoke(this, EventArgs.Empty);
        }
        var message = string.Join("\n\n", new[] { Describe(L.T("Eklenemeyen dosyalar:"), failed), Describe(L.T("Eklenen dosyalarla ilgili bilgi:"), notes) }.Where(t => t.Length > 0));
        if (message.Length > 0) ShowWarningMessage?.Invoke(message);

        static string Describe(string heading, List<(string Name, string Reason)> items) => items.Count == 0 ? string.Empty
            : heading + string.Concat(items.GroupBy(i => i.Reason).Select(g =>
                $"\n• {string.Join(", ", g.Take(5).Select(i => i.Name))}{(g.Count() > 5 ? L.F($" ve {g.Count() - 5} dosya daha") : string.Empty)}: {g.Key}"));
    }

    /// <summary>Metinde tıklanınca eki açan dosya adı.</summary>
    private static string FileMarkdown(string fileName) => NoteMarkdown.Write(
        [new NoteLine { Spans = [new TextSpan(fileName, new TextStyle { Link = AttachmentScheme + EncodeAddress(fileName) })] }]) + "\n";

    private const string AttachmentScheme = "attachment:";

    private static string EncodeAddress(string fileName) =>
        fileName.Replace("%", "%25").Replace("(", "%28").Replace(")", "%29").Replace(" ", "%20").Replace("\u00A0", "%C2%A0");

    /// <summary>Dosya adındaki ayraçlar resim yazımını bozmasın diye adreste kodlanır.</summary>
    private static string ImageMarkdown(string fileName)
    {
        var label = fileName.Replace('[', '(').Replace(']', ')');
        return $"![{label}]({AttachmentScheme}{EncodeAddress(fileName)})\n";
    }

    /// <summary>Metindeki <c>attachment:ad</c> adresinin gösterdiği ek; kaldırılmışsa <c>null</c>.</summary>
    public Attachment? FindAttachment(string url)
    {
        if (IsLockedAndSealed || !url.StartsWith(AttachmentScheme, StringComparison.OrdinalIgnoreCase)) return null;
        var name = url[AttachmentScheme.Length..].Trim();
        var decoded = Uri.UnescapeDataString(name);
        return Attachments.FirstOrDefault(a => string.Equals(a.FileName, name, StringComparison.OrdinalIgnoreCase))
            ?? Attachments.FirstOrDefault(a => string.Equals(a.FileName, decoded, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Metindeki görselin içeriği; şifreli ek yalnızca bellekte çözülür.</summary>
    public System.IO.Stream? OpenImage(string url) => OpenContent(FindAttachment(url), _vault);

    private System.IO.Stream? OpenContent(Attachment? attachment, AttachmentVault? vault)
    {
        try
        {
            return attachment is null ? null : _attachmentService.OpenContent(attachment, vault);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException or ObjectDisposedException)
        {
            AppLogger.LogError("NoteEditorViewModel.OpenContent", ex);
            return null;
        }
    }

    [RelayCommand]
    private void NavigateWikiLink(string? title)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            WikiLinkNavigationRequested?.Invoke(this, title);
        }
    }

    [RelayCommand]
    private void NavigateBacklink(Note? note)
    {
        if (note is not null && !string.IsNullOrWhiteSpace(note.Title))
        {
            WikiLinkNavigationRequested?.Invoke(this, note.Title);
        }
    }

    private void RefreshOutgoingWikiLinks(string markdown)
    {
        OutgoingWikiLinks.Clear();
        foreach (var link in WikiLinkService.ExtractWikiLinks(markdown))
        {
            OutgoingWikiLinks.Add(link);
        }
        OnPropertyChanged(nameof(HasOutgoingWikiLinks));
        OnPropertyChanged(nameof(HasLinkInsights));
    }

    private async Task RefreshBacklinksAsync(Note target, int loadVersion)
    {
        var found = await WikiLinkService.FindBacklinksAsync(_noteRepo, target);
        if (loadVersion != _loadVersion) return;

        Backlinks.Clear();
        foreach (var b in found) Backlinks.Add(b);
        NotifyCollectionFlags();
    }

    public async Task UpdateWikiLinkAutocompleteAsync(string? text, int caretIndex)
    {
        if (!CanEditActiveContent
            || !WikiLinkService.TryExtractAutocompleteContext(text, caretIndex, out var triggerStart, out var query))
        {
            CloseWikiLinkAutocomplete();
            return;
        }

        int requestVersion = Interlocked.Increment(ref _wikiLinkRequestVersion);
        _wikiLinkTriggerStart = triggerStart;

        var suggestions = await _noteRepo.SuggestTitlesForWikiLinkAsync(query, CurrentNote?.Id, limit: 8);
        if (requestVersion != _wikiLinkRequestVersion || !CanEditActiveContent)
        {
            return;
        }

        WikiLinkSuggestions.Clear();
        foreach (var title in suggestions)
        {
            WikiLinkSuggestions.Add(title);
        }

        SelectedWikiLinkSuggestionIndex = WikiLinkSuggestions.Count > 0 ? 0 : -1;
        IsWikiLinkPopupOpen = WikiLinkSuggestions.Count > 0;
    }

    public void MoveWikiLinkSelection(int delta)
    {
        if (!IsWikiLinkPopupOpen || WikiLinkSuggestions.Count == 0) return;
        int count = WikiLinkSuggestions.Count;
        int next = (SelectedWikiLinkSuggestionIndex + delta) % count;
        if (next < 0) next += count;
        SelectedWikiLinkSuggestionIndex = next;
    }

    public bool TryBuildWikiLinkCompletion(
        string? text,
        int caretIndex,
        string? explicitTitle,
        out int replaceStart,
        out int replaceLength,
        out string insertion)
    {
        replaceStart = 0;
        replaceLength = 0;
        insertion = string.Empty;

        if (!IsWikiLinkPopupOpen || _wikiLinkTriggerStart < 0) return false;

        var title = !string.IsNullOrWhiteSpace(explicitTitle)
            ? explicitTitle
            : (SelectedWikiLinkSuggestionIndex >= 0 && SelectedWikiLinkSuggestionIndex < WikiLinkSuggestions.Count
                ? WikiLinkSuggestions[SelectedWikiLinkSuggestionIndex]
                : null);

        if (string.IsNullOrWhiteSpace(title)) return false;

        (replaceStart, replaceLength, insertion) = WikiLinkService.BuildAutocompleteReplacement(
            text, _wikiLinkTriggerStart, caretIndex, title);
        CloseWikiLinkAutocomplete();
        return true;
    }

    public void CloseWikiLinkAutocomplete()
    {
        Interlocked.Increment(ref _wikiLinkRequestVersion);
        _wikiLinkTriggerStart = -1;
        IsWikiLinkPopupOpen = false;
        SelectedWikiLinkSuggestionIndex = -1;
        if (WikiLinkSuggestions.Count > 0)
        {
            WikiLinkSuggestions.Clear();
        }
    }

    private void NotifyCollectionFlags()
    {
        OnPropertyChanged(nameof(HasAttachments));
        OnPropertyChanged(nameof(ShowNoteAttachments));
        OnPropertyChanged(nameof(HasUnprotectedAttachments));
        OnPropertyChanged(nameof(HasReminders));
        OnPropertyChanged(nameof(ShowNoteReminders));
        OnPropertyChanged(nameof(HasChecklist));
        OnPropertyChanged(nameof(HasOutgoingWikiLinks));
        OnPropertyChanged(nameof(HasBacklinks));
        OnPropertyChanged(nameof(HasLinkInsights));
    }
}
