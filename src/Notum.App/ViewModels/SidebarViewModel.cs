using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Models;

namespace Notum.App.ViewModels;

public partial class SidebarViewModel : ObservableObject
{
    [ObservableProperty] private NavigationFilter _activeFilter = NavigationFilter.AllNotes;
    [ObservableProperty] private Notebook? _selectedNotebook;

    [ObservableProperty] private int _allNotesCount;
    [ObservableProperty] private int _pinnedCount;
    [ObservableProperty] private int _favoritesCount;
    [ObservableProperty] private int _remindersCount;
    [ObservableProperty] private int _archiveTrashCount;

    [ObservableProperty] private string _activeTagFilter = string.Empty;

    public ObservableCollection<Notebook> Notebooks { get; } = [];
    public ObservableCollection<Tag> TagCloud { get; } = [];

    public bool IsAllNotesSelected => ActiveFilter == NavigationFilter.AllNotes;
    public bool IsPinnedSelected => ActiveFilter == NavigationFilter.Pinned;
    public bool IsFavoritesSelected => ActiveFilter == NavigationFilter.Favorites;
    public bool IsRemindersSelected => ActiveFilter == NavigationFilter.WithReminders;
    public bool IsArchiveSelected => ActiveFilter == NavigationFilter.ArchiveTrash;
    public bool IsCalendarSelected => ActiveFilter == NavigationFilter.Calendar;

    public event EventHandler? NewNoteRequested;
    public event EventHandler<(NavigationFilter Filter, Notebook? Notebook)>? NavigationChanged;
    public event EventHandler? AddNotebookRequested;
    public event EventHandler<Notebook>? EditNotebookRequested;
    public event EventHandler<Notebook>? DeleteNotebookRequested;
    public event EventHandler<string>? TagFilterClicked;
    public event EventHandler? ExportRequested;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler<DateTime>? OpenCalendarDateRequested;
    public event EventHandler<(long NoteId, Notebook Target)>? NoteDroppedOnNotebookRequested;

    partial void OnActiveFilterChanged(NavigationFilter value)
    {
        OnPropertyChanged(nameof(IsAllNotesSelected));
        OnPropertyChanged(nameof(IsPinnedSelected));
        OnPropertyChanged(nameof(IsFavoritesSelected));
        OnPropertyChanged(nameof(IsRemindersSelected));
        OnPropertyChanged(nameof(IsArchiveSelected));
        OnPropertyChanged(nameof(IsCalendarSelected));
    }

    public void UpdateCounts(DashboardStats stats)
    {
        AllNotesCount = stats.AllNotesCount;
        PinnedCount = stats.PinnedCount;
        FavoritesCount = stats.FavoritesCount;
        RemindersCount = stats.RemindersNotesCount;
        ArchiveTrashCount = stats.ArchiveTrashCount;
    }

    public void SetNotebooks(IEnumerable<Notebook> notebooks)
    {
        var selectedId = SelectedNotebook?.Id;
        Notebooks.Clear();
        foreach (var nb in notebooks)
        {
            Notebooks.Add(nb);
        }
        if (selectedId.HasValue && ActiveFilter == NavigationFilter.Notebook)
        {
            SelectedNotebook = Notebooks.FirstOrDefault(n => n.Id == selectedId.Value);
        }
    }

    public void SetTags(IEnumerable<Tag> tags)
    {
        TagCloud.Clear();
        foreach (var t in tags)
        {
            TagCloud.Add(t);
        }
    }

    [RelayCommand]
    private void NewNote() => NewNoteRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void SelectFilter(string filterName)
    {
        if (Enum.TryParse<NavigationFilter>(filterName, out var filter))
        {
            SelectedNotebook = null;
            ActiveFilter = filter;
            NavigationChanged?.Invoke(this, (filter, null));
        }
    }

    [RelayCommand]
    private void SelectNotebook(Notebook? notebook)
    {
        if (notebook is null) return;
        SelectedNotebook = notebook;
        ActiveFilter = NavigationFilter.Notebook;
        NavigationChanged?.Invoke(this, (NavigationFilter.Notebook, notebook));
    }

    [RelayCommand]
    private void AddNotebook() => AddNotebookRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void EditNotebook(Notebook? notebook)
    {
        if (notebook is not null) EditNotebookRequested?.Invoke(this, notebook);
    }

    [RelayCommand]
    private void DeleteNotebook(Notebook? notebook)
    {
        if (notebook is not null) DeleteNotebookRequested?.Invoke(this, notebook);
    }

    [RelayCommand]
    private void FilterByTag(Tag? tag)
    {
        if (tag is null) return;
        TagFilterClicked?.Invoke(this, tag.Name);
    }

    [RelayCommand]
    private void OpenCalendar() => OpenCalendarDateRequested?.Invoke(this, DateTime.Today);

    [RelayCommand]
    private void RequestExport() => ExportRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenSettings() => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

    public void DropNoteOnNotebook(long noteId, Notebook target)
    {
        NoteDroppedOnNotebookRequested?.Invoke(this, (noteId, target));
    }
}
