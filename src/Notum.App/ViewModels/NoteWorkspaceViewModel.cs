using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Models;

namespace Notum.App.ViewModels;

public partial class NoteWorkspaceViewModel : ObservableObject
{
    [ObservableProperty] private WorkspaceViewMode _viewMode = WorkspaceViewMode.SplitEditor;
    [ObservableProperty] private bool _isEditorOpen = true;
    [ObservableProperty] private Note? _selectedNote;
    [ObservableProperty] private string _quickAddText = string.Empty;
    [ObservableProperty] private string? _activeTagFilter;
    [ObservableProperty] private ArchiveSubFilter _archiveSubFilter = ArchiveSubFilter.Archived;
    [ObservableProperty] private bool _isArchiveView;

    [ObservableProperty] private string _statusSummaryText = "0 not • 0 sabitlenen";
    [ObservableProperty] private string _autoSaveStatusText = "Otomatik kayıt aktif (10 sn) • Yerel Veritabanı";
    [ObservableProperty] private string _autoSaveStatusColorHex = "#34D399";
    [ObservableProperty] private bool _isMultiSelectMode;
    [ObservableProperty] private Notebook? _bulkTargetNotebook;
    [ObservableProperty] private string _bulkTagText = string.Empty;

    public ObservableCollection<Note> Notes { get; } = [];
    public ObservableCollection<long> SelectedNoteIds { get; } = [];
    public ObservableCollection<Notebook> AvailableNotebooks { get; } = [];
    public NoteEditorViewModel Editor { get; }

    public int BulkSelectedCount => SelectedNoteIds.Count;
    public bool HasBulkSelection => SelectedNoteIds.Count > 0;
    public bool AreAllNotesBulkSelected => Notes.Count > 0 && Notes.All(n => SelectedNoteIds.Contains(n.Id));
    public string SelectAllBulkButtonText => AreAllNotesBulkSelected ? "Seçimi Kaldır" : "Tümünü Seç";
    public string BulkSelectionLabel => $"{SelectedNoteIds.Count} not seçildi";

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

    public event EventHandler<Note>? NoteSelected;
    public event EventHandler<Note>? TogglePinRequested;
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
            if (ViewMode == WorkspaceViewMode.SplitEditor)
            {
                ViewMode = WorkspaceViewMode.Card;
            }
            IsEditorOpen = false;
            SelectedNote = null;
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
    }

    public void SetNotes(IEnumerable<Note> notes)
    {
        var prevId = SelectedNote?.Id;
        var incoming = notes.ToList();

        if (Notes.Count == 0)
        {
            foreach (var note in incoming)
            {
                Notes.Add(note);
            }
        }
        else
        {
            var incomingIds = incoming.Select(n => n.Id).ToHashSet();

            // 1. Remove deleted/filtered-out items without triggering CollectionChanged.Reset
            for (int i = Notes.Count - 1; i >= 0; i--)
            {
                if (!incomingIds.Contains(Notes[i].Id))
                {
                    Notes.RemoveAt(i);
                }
            }

            // 2. Align order & update only changed items in-place so scroll position stays stable
            for (int i = 0; i < incoming.Count; i++)
            {
                var target = incoming[i];
                int existingIdx = -1;
                for (int j = i; j < Notes.Count; j++)
                {
                    if (Notes[j].Id == target.Id)
                    {
                        existingIdx = j;
                        break;
                    }
                }

                if (existingIdx < 0)
                {
                    Notes.Insert(i, target);
                }
                else
                {
                    if (existingIdx != i)
                    {
                        Notes.Move(existingIdx, i);
                    }
                    if (!AreNoteListFieldsEqual(Notes[i], target))
                    {
                        Notes[i] = target;
                    }
                }
            }
        }

        if (prevId.HasValue)
        {
            SelectedNote = Notes.FirstOrDefault(n => n.Id == prevId.Value);
        }

        int pinned = Notes.Count(n => n.IsPinned);
        StatusSummaryText = $"{Notes.Count} not • {pinned} sabitlenen";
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
                    ? $"Değişiklikler {remainingSeconds} sn içinde otomatik kaydedilecek..."
                    : "Değişiklikler kaydedilmeyi bekliyor...";
                AutoSaveStatusColorHex = "#FBBF24";
                break;
            case AutoSaveState.Saving:
                AutoSaveStatusText = "Kaydediliyor...";
                AutoSaveStatusColorHex = "#60A5FA";
                break;
            case AutoSaveState.Error:
                AutoSaveStatusText = "Kayıt hatası!";
                AutoSaveStatusColorHex = "#F87171";
                break;
            default:
                var timeSuffix = lastSavedAt.HasValue ? $" ({lastSavedAt.Value:HH:mm:ss})" : string.Empty;
                AutoSaveStatusText = $"Otomatik kaydedildi{timeSuffix} • {delaySeconds} sn otomatik kayıt";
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
                var target = SelectedNote ?? Notes.FirstOrDefault();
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
