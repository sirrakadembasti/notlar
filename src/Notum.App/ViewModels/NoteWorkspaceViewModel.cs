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

    public ObservableCollection<Note> Notes { get; } = [];
    public NoteEditorViewModel Editor { get; }

    public bool ShowListOnly => !IsEditorOpen && ViewMode != WorkspaceViewMode.SplitEditor;
    public bool ShowEditorOnly => IsEditorOpen && ViewMode != WorkspaceViewMode.SplitEditor;
    public bool ShowSplitView => ViewMode == WorkspaceViewMode.SplitEditor;
    public bool ShowListPane => ShowListOnly || ShowSplitView;
    public bool ShowEditorPane => ShowEditorOnly || ShowSplitView;
    public bool ShowQuickAddBar => ShowListOnly || ShowSplitView;
    public bool IsCardGridMode => ViewMode == WorkspaceViewMode.Card;
    public bool HasActiveTagFilter => !string.IsNullOrWhiteSpace(ActiveTagFilter);
    public bool HasNotes => Notes.Count > 0;
    public bool IsTrashTab => ArchiveSubFilter == ArchiveSubFilter.Trash;

    public event EventHandler<Note>? NoteSelected;
    public event EventHandler<Note>? TogglePinRequested;
    public event EventHandler<string>? QuickAddSubmitted;
    public event EventHandler? ClearTagFilterRequested;
    public event EventHandler<ArchiveSubFilter>? ArchiveSubFilterChanged;
    public event EventHandler? EmptyTrashRequested;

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
    }

    partial void OnArchiveSubFilterChanged(ArchiveSubFilter value)
    {
        OnPropertyChanged(nameof(IsTrashTab));
    }

    public void SetNotes(IEnumerable<Note> notes)
    {
        var prevId = SelectedNote?.Id;
        Notes.Clear();
        foreach (var note in notes)
        {
            Notes.Add(note);
        }

        if (prevId.HasValue)
        {
            SelectedNote = Notes.FirstOrDefault(n => n.Id == prevId.Value);
        }

        int pinned = Notes.Count(n => n.IsPinned);
        StatusSummaryText = $"{Notes.Count} not • {pinned} sabitlenen";
        OnPropertyChanged(nameof(HasNotes));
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
}
