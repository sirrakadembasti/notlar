using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.ViewModels;

/// <summary>One numbered button of the note list pager. A gap means page numbers were skipped before it.</summary>
public sealed record NotePageItem(int Number, bool IsCurrent, bool HasGapBefore);

public partial class NoteWorkspaceViewModel : ObservableObject
{
    [ObservableProperty] private WorkspaceViewMode _viewMode = WorkspaceViewMode.SplitEditor;
    [ObservableProperty] private bool _isEditorOpen = true;
    [ObservableProperty] private Note? _selectedNote;
    [ObservableProperty] private string _quickAddText = string.Empty;
    [ObservableProperty] private string? _activeTagFilter;
    [ObservableProperty] private ArchiveSubFilter _archiveSubFilter = ArchiveSubFilter.Archived;
    [ObservableProperty] private bool _isArchiveView;

    [ObservableProperty] private string _statusSummaryText = L.T("0 not • 0 sabitlenen");
    [ObservableProperty] private string _autoSaveStatusText = L.T("Otomatik kayıt aktif (10 sn) • Yerel Veritabanı");
    [ObservableProperty] private string _autoSaveStatusColorHex = "#34D399";
    [ObservableProperty] private bool _isMultiSelectMode;
    [ObservableProperty] private Notebook? _bulkTargetNotebook;
    [ObservableProperty] private string _bulkTagText = string.Empty;

    public const int NotesPerPage = 6;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _currentPage = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMultiplePages))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _pageCount = 1;

    [ObservableProperty] private string _pageRangeText = string.Empty;

    private bool _suppressReveal;

    /// <summary>Every note of the active filter; bulk selection and counters work on this list.</summary>
    public ObservableCollection<Note> Notes { get; } = [];
    /// <summary>The slice of <see cref="Notes"/> the list and card views show.</summary>
    public ObservableCollection<Note> PagedNotes { get; } = [];
    public ObservableCollection<NotePageItem> PageItems { get; } = [];
    public bool HasMultiplePages => PageCount > 1;
    public ObservableCollection<long> SelectedNoteIds { get; } = [];
    public ObservableCollection<Notebook> AvailableNotebooks { get; } = [];
    public NoteEditorViewModel Editor { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTrashRetentionHint))]
    private bool _isTrashAutoDeleteEnabled = true;

    public int BulkSelectedCount => SelectedNoteIds.Count;
    public bool HasBulkSelection => SelectedNoteIds.Count > 0;
    public bool AreAllNotesBulkSelected => Notes.Count > 0 && Notes.All(n => SelectedNoteIds.Contains(n.Id));
    public string SelectAllBulkButtonText => AreAllNotesBulkSelected ? L.T("Seçimi Kaldır") : L.T("Tümünü Seç");
    public string BulkSelectionLabel => L.F($"{SelectedNoteIds.Count} not seçildi");

    public bool ShowListOnly => !IsEditorOpen && ViewMode != WorkspaceViewMode.SplitEditor;
    public bool ShowEditorOnly => IsEditorOpen && ViewMode != WorkspaceViewMode.SplitEditor;
    public bool ShowSplitView => ViewMode == WorkspaceViewMode.SplitEditor;
    public bool ShowListPane => ShowListOnly || ShowSplitView;
    public bool ShowEditorPane => ShowEditorOnly || ShowSplitView;
    public bool ShowQuickAddBar => ShowListOnly || ShowSplitView;
    public bool IsCardGridMode => ViewMode == WorkspaceViewMode.Card;
    public bool HasActiveTagFilter => !string.IsNullOrWhiteSpace(ActiveTagFilter);
    public bool ShowContextualBar => HasActiveTagFilter || IsArchiveView;
    public bool HasNotes => Notes.Count > 0;
    public bool IsTrashTab => ArchiveSubFilter == ArchiveSubFilter.Trash;
    public bool ShowTrashRetentionHint => IsTrashTab && IsTrashAutoDeleteEnabled;
    public string TrashRetentionHint { get; } = L.F($"{CollectionLimits.TrashRetentionDays} gün sonra kalıcı silinir");

    public event EventHandler<Note>? NoteSelected;
    public event EventHandler<Note>? TogglePinRequested;
    public event EventHandler<Note>? DuplicateNoteRequested;
    public event EventHandler<Note>? DeleteNoteRequested;
    public event EventHandler<string>? QuickAddSubmitted;
    public event EventHandler? ClearTagFilterRequested;
    public event EventHandler<ArchiveSubFilter>? ArchiveSubFilterChanged;
    public event EventHandler? EmptyTrashRequested;
    public event EventHandler? TemplatePickerRequested;
    public event EventHandler<(IReadOnlyList<long> NoteIds, long? NotebookId)>? BulkMoveRequested;
    public event EventHandler<(IReadOnlyList<long> NoteIds, string TagName)>? BulkTagRequested;
    public event EventHandler<IReadOnlyList<long>>? BulkArchiveRequested;
    public event EventHandler<IReadOnlyList<long>>? BulkExportRequested;
    public event EventHandler<IReadOnlyList<long>>? BulkDeleteRequested;

    public NoteWorkspaceViewModel(NoteEditorViewModel editor)
    {
        Editor = editor;
        Editor.CloseRequested += (_, _) =>
        {
            // Going back to the list must not change the view the user picked: the split view
            // keeps its list and only empties the editor pane.
            IsEditorOpen = false;
            SelectedNote = null;
            if (ViewMode == WorkspaceViewMode.SplitEditor)
            {
                _ = AppLogger.RunSafeAsync(() => Editor.LoadNoteAsync(null), "Workspace.CloseSplitEditor");
            }
        };
    }

    partial void OnViewModeChanged(WorkspaceViewMode value)
    {
        if (value == WorkspaceViewMode.SplitEditor)
        {
            IsEditorOpen = true;
        }
        else
        {
            IsEditorOpen = false;
        }

        NotifyLayoutProperties();
    }

    partial void OnIsEditorOpenChanged(bool value)
    {
        NotifyLayoutProperties();
    }

    private void NotifyLayoutProperties()
    {
        OnPropertyChanged(nameof(ShowListOnly));
        OnPropertyChanged(nameof(ShowEditorOnly));
        OnPropertyChanged(nameof(ShowSplitView));
        OnPropertyChanged(nameof(ShowListPane));
        OnPropertyChanged(nameof(ShowEditorPane));
        OnPropertyChanged(nameof(ShowQuickAddBar));
        OnPropertyChanged(nameof(IsCardGridMode));
    }

    partial void OnActiveTagFilterChanged(string? value)
    {
        OnPropertyChanged(nameof(HasActiveTagFilter));
        OnPropertyChanged(nameof(ShowContextualBar));
    }

    partial void OnIsArchiveViewChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowContextualBar));
    }

    partial void OnArchiveSubFilterChanged(ArchiveSubFilter value)
    {
        OnPropertyChanged(nameof(IsTrashTab));
        OnPropertyChanged(nameof(ShowTrashRetentionHint));
    }

    partial void OnSelectedNoteChanged(Note? value)
    {
        if (value is not null && !_suppressReveal) RevealNote(value.Id);
    }

    /// <summary>Turns to the page that holds the note, if the active filter lists it.</summary>
    public void RevealNote(long noteId)
    {
        if (PageOf(noteId) is { } page) ShowPage(page);
    }

    private int? PageOf(long noteId)
    {
        for (int i = 0; i < Notes.Count; i++)
        {
            if (Notes[i].Id == noteId) return i / NotesPerPage + 1;
        }
        return null;
    }

    private void ShowPage(int page)
    {
        PageCount = Math.Max(1, (Notes.Count + NotesPerPage - 1) / NotesPerPage);
        page = Math.Clamp(page, 1, PageCount);
        int first = (page - 1) * NotesPerPage;
        var slice = Notes.Skip(first).Take(NotesPerPage).ToList();
        SyncNotes(PagedNotes, slice);
        CurrentPage = page;
        PageRangeText = slice.Count == 0 ? string.Empty : L.F($"{first + 1}–{first + slice.Count} / {Notes.Count} not");

        // At most five numbers so the pager also fits the narrowest list: first, last and the ones around the current page.
        int from = Math.Clamp(page - 1, 1, Math.Max(1, PageCount - 3));
        int to = Math.Clamp(page + 1, Math.Min(4, PageCount), PageCount);
        var numbers = Enumerable.Range(from, to - from + 1).Append(1).Append(PageCount).Distinct().Order().ToList();
        var items = numbers.Select((n, i) => new NotePageItem(n, n == page, i > 0 && n - numbers[i - 1] > 1)).ToList();
        if (!items.SequenceEqual(PageItems))
        {
            PageItems.Clear();
            foreach (var item in items) PageItems.Add(item);
        }
    }

    private bool CanGoToPreviousPage() => CurrentPage > 1;
    private bool CanGoToNextPage() => CurrentPage < PageCount;

    [RelayCommand(CanExecute = nameof(CanGoToPreviousPage))]
    private void PreviousPage() => ShowPage(CurrentPage - 1);

    [RelayCommand(CanExecute = nameof(CanGoToNextPage))]
    private void NextPage() => ShowPage(CurrentPage + 1);

    [RelayCommand]
    private void GoToPage(int page) => ShowPage(page);

    private static void SyncNotes(ObservableCollection<Note> current, IReadOnlyList<Note> incoming)
    {
        if (current.Count == 0)
        {
            foreach (var note in incoming)
            {
                current.Add(note);
            }
        }
        else
        {
            var incomingIds = incoming.Select(n => n.Id).ToHashSet();

            // 1. Remove deleted/filtered-out items without triggering CollectionChanged.Reset
            for (int i = current.Count - 1; i >= 0; i--)
            {
                if (!incomingIds.Contains(current[i].Id))
                {
                    current.RemoveAt(i);
                }
            }

            // 2. Align order & update only changed items in-place so scroll position stays stable
            for (int i = 0; i < incoming.Count; i++)
            {
                var target = incoming[i];
                int existingIdx = -1;
                for (int j = i; j < current.Count; j++)
                {
                    if (current[j].Id == target.Id)
                    {
                        existingIdx = j;
                        break;
                    }
                }

                if (existingIdx < 0)
                {
                    current.Insert(i, target);
                }
                else
                {
                    if (existingIdx != i)
                    {
                        current.Move(existingIdx, i);
                    }
                    if (!AreNoteListFieldsEqual(current[i], target))
                    {
                        current[i] = target;
                    }
                }
            }
        }

    }

    /// <param name="notes">Every note of the active filter, in display order.</param>
    /// <param name="resetPage">True when the filter or the order changed, so the list starts over at page one.</param>
    public void SetNotes(IEnumerable<Note> notes, bool resetPage = false)
    {
        var prevId = SelectedNote?.Id;
        bool selectionWasVisible = prevId.HasValue && PagedNotes.Any(n => n.Id == prevId.Value);
        SyncNotes(Notes, notes.ToList());

        // Saving can move the open note to another page; follow it only if it was in sight.
        int? followed = selectionWasVisible && prevId.HasValue ? PageOf(prevId.Value) : null;
        ShowPage(resetPage ? 1 : followed ?? CurrentPage);

        if (prevId.HasValue)
        {
            _suppressReveal = true;
            try
            {
                SelectedNote = Notes.FirstOrDefault(n => n.Id == prevId.Value);
            }
            finally
            {
                _suppressReveal = false;
            }
        }

        int pinned = Notes.Count(n => n.IsPinned);
        StatusSummaryText = L.F($"{Notes.Count} not • {pinned} sabitlenen");
        OnPropertyChanged(nameof(HasNotes));

        if (SelectedNoteIds.Count > 0)
        {
            var validIds = Notes.Select(n => n.Id).ToHashSet();
            for (int i = SelectedNoteIds.Count - 1; i >= 0; i--)
            {
                if (!validIds.Contains(SelectedNoteIds[i]))
                {
                    SelectedNoteIds.RemoveAt(i);
                }
            }
        }
        NotifyBulkSelectionChanged();
    }

    private static bool AreNoteListFieldsEqual(Note a, Note b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Id != b.Id
            || !string.Equals(a.Title, b.Title, StringComparison.Ordinal)
            || !string.Equals(a.Excerpt, b.Excerpt, StringComparison.Ordinal)
            || !string.Equals(a.NoteType, b.NoteType, StringComparison.Ordinal)
            || a.IsPinned != b.IsPinned
            || a.IsFavorite != b.IsFavorite
            || a.IsArchived != b.IsArchived
            || a.IsDeleted != b.IsDeleted
            || a.IsLocked != b.IsLocked
            || a.NextReminderAt != b.NextReminderAt
            || !string.Equals(a.LockHint, b.LockHint, StringComparison.Ordinal)
            || a.NotebookId != b.NotebookId
            || !string.Equals(a.NotebookName, b.NotebookName, StringComparison.Ordinal)
            || !string.Equals(a.NotebookColorHex, b.NotebookColorHex, StringComparison.OrdinalIgnoreCase)
            || a.AttachmentCount != b.AttachmentCount
            || a.ChecklistTotal != b.ChecklistTotal
            || a.ChecklistCompleted != b.ChecklistCompleted
            || a.ReadingMinutes != b.ReadingMinutes
            || a.UpdatedAt != b.UpdatedAt
            || a.Tags.Count != b.Tags.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Tags.Count; i++)
        {
            if (!string.Equals(a.Tags[i].Name, b.Tags[i].Name, StringComparison.Ordinal)
                || !string.Equals(a.Tags[i].ColorHex, b.Tags[i].ColorHex, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    public void UpdateAutoSaveState(AutoSaveState state, DateTime? lastSavedAt, int remainingSeconds = 0, int delaySeconds = 10)
    {
        switch (state)
        {
            case AutoSaveState.Pending:
                AutoSaveStatusText = remainingSeconds > 0
                    ? L.F($"Değişiklikler {remainingSeconds} sn içinde otomatik kaydedilecek...")
                    : L.T("Değişiklikler kaydedilmeyi bekliyor...");
                AutoSaveStatusColorHex = "#FBBF24";
                break;
            case AutoSaveState.Saving:
                AutoSaveStatusText = L.T("Kaydediliyor...");
                AutoSaveStatusColorHex = "#60A5FA";
                break;
            case AutoSaveState.Error:
                AutoSaveStatusText = L.T("Kayıt hatası!");
                AutoSaveStatusColorHex = "#F87171";
                break;
            default:
                var timeSuffix = lastSavedAt.HasValue ? $" ({lastSavedAt.Value:HH:mm:ss})" : string.Empty;
                AutoSaveStatusText = L.F($"Otomatik kaydedildi{timeSuffix} • {delaySeconds} sn otomatik kayıt");
                AutoSaveStatusColorHex = "#34D399";
                break;
        }
    }

    [RelayCommand]
    private async Task SwitchViewModeAsync(string modeName)
    {
        if (Enum.TryParse<WorkspaceViewMode>(modeName, out var mode))
        {
            if (mode != WorkspaceViewMode.SplitEditor)
            {
                await Editor.FlushPendingAsync();
            }

            if (ViewMode == mode)
            {
                // Re-clicking Card or List while in Full Editor returns cleanly to the list
                if (mode != WorkspaceViewMode.SplitEditor && IsEditorOpen)
                {
                    IsEditorOpen = false;
                    SelectedNote = null;
                }
                return;
            }

            ViewMode = mode;
            if (mode == WorkspaceViewMode.SplitEditor)
            {
                var target = SelectedNote ?? PagedNotes.FirstOrDefault();
                if (target is not null)
                {
                    OpenNote(target);
                }
            }
            else
            {
                IsEditorOpen = false;
                SelectedNote = null;
            }
        }
    }

    [RelayCommand]
    private void OpenNote(Note? note)
    {
        if (note is null) return;
        SelectedNote = note;
        IsEditorOpen = true;
        NoteSelected?.Invoke(this, note);
    }

    [RelayCommand]
    private void TogglePin(Note? note)
    {
        if (note is not null)
        {
            TogglePinRequested?.Invoke(this, note);
        }
    }

    [RelayCommand]
    private void DuplicateNote(Note? note)
    {
        if (note is not null) DuplicateNoteRequested?.Invoke(this, note);
    }

    [RelayCommand]
    private void DeleteNote(Note? note)
    {
        if (note is not null) DeleteNoteRequested?.Invoke(this, note);
    }

    [RelayCommand]
    private void SubmitQuickAdd()
    {
        if (string.IsNullOrWhiteSpace(QuickAddText)) return;
        var text = QuickAddText.Trim();
        QuickAddText = string.Empty;
        QuickAddSubmitted?.Invoke(this, text);
    }

    [RelayCommand]
    private void ClearTagFilter()
    {
        ActiveTagFilter = null;
        ClearTagFilterRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SwitchArchiveTab(string tabName)
    {
        if (Enum.TryParse<ArchiveSubFilter>(tabName, out var sub) && sub != ArchiveSubFilter)
        {
            ArchiveSubFilter = sub;
            ArchiveSubFilterChanged?.Invoke(this, sub);
        }
    }

    [RelayCommand]
    private void EmptyTrash() => EmptyTrashRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void RequestTemplatePicker() => TemplatePickerRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ToggleMultiSelectMode()
    {
        IsMultiSelectMode = !IsMultiSelectMode;
        if (!IsMultiSelectMode)
        {
            ClearBulkSelection();
        }
    }

    [RelayCommand]
    public void ToggleNoteBulkSelection(Note? note)
    {
        if (note is null) return;
        if (SelectedNoteIds.Contains(note.Id))
        {
            SelectedNoteIds.Remove(note.Id);
        }
        else
        {
            SelectedNoteIds.Add(note.Id);
        }
        NotifyBulkSelectionChanged();
    }

    [RelayCommand]
    public void SelectAllNotesForBulk()
    {
        if (AreAllNotesBulkSelected)
        {
            SelectedNoteIds.Clear();
        }
        else
        {
            SelectedNoteIds.Clear();
            foreach (var n in Notes)
            {
                SelectedNoteIds.Add(n.Id);
            }
        }
        NotifyBulkSelectionChanged();
    }

    [RelayCommand]
    public void ClearBulkSelection()
    {
        SelectedNoteIds.Clear();
        NotifyBulkSelectionChanged();
    }

    [RelayCommand]
    private void ExecuteBulkMove()
    {
        if (SelectedNoteIds.Count == 0) return;
        long? nbId = BulkTargetNotebook?.Id > 0 ? BulkTargetNotebook.Id : null;
        BulkMoveRequested?.Invoke(this, (SelectedNoteIds.ToList(), nbId));
    }

    [RelayCommand]
    private void ExecuteBulkAddTag()
    {
        if (SelectedNoteIds.Count == 0 || string.IsNullOrWhiteSpace(BulkTagText)) return;
        var tag = BulkTagText.Trim();
        BulkTagText = string.Empty;
        BulkTagRequested?.Invoke(this, (SelectedNoteIds.ToList(), tag));
    }

    [RelayCommand]
    private void ExecuteBulkArchive()
    {
        if (SelectedNoteIds.Count == 0) return;
        BulkArchiveRequested?.Invoke(this, SelectedNoteIds.ToList());
    }

    [RelayCommand]
    private void ExecuteBulkExport()
    {
        if (SelectedNoteIds.Count == 0) return;
        BulkExportRequested?.Invoke(this, SelectedNoteIds.ToList());
    }

    [RelayCommand]
    private void ExecuteBulkDelete()
    {
        if (SelectedNoteIds.Count == 0) return;
        BulkDeleteRequested?.Invoke(this, SelectedNoteIds.ToList());
    }

    public void UpdateBulkNotebooks(IEnumerable<Notebook> notebooks)
    {
        var prevBulkTargetId = BulkTargetNotebook?.Id;

        AvailableNotebooks.Clear();
        AvailableNotebooks.Add(NoteEditorViewModel.NoneNotebook);
        foreach (var nb in notebooks)
        {
            AvailableNotebooks.Add(nb);
        }
        BulkTargetNotebook = prevBulkTargetId.HasValue
            ? AvailableNotebooks.FirstOrDefault(n => n.Id == prevBulkTargetId.Value) ?? AvailableNotebooks[0]
            : AvailableNotebooks[0];
    }

    public void ExitMultiSelectMode()
    {
        IsMultiSelectMode = false;
        ClearBulkSelection();
    }

    private void NotifyBulkSelectionChanged()
    {
        OnPropertyChanged(nameof(BulkSelectedCount));
        OnPropertyChanged(nameof(HasBulkSelection));
        OnPropertyChanged(nameof(AreAllNotesBulkSelected));
        OnPropertyChanged(nameof(SelectAllBulkButtonText));
        OnPropertyChanged(nameof(BulkSelectionLabel));
    }
}
