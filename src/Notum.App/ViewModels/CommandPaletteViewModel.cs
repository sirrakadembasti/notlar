using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.ViewModels;

public partial class CommandPaletteViewModel : ObservableObject
{
    private readonly NoteRepository _noteRepo;
    private CancellationTokenSource? _searchCts;

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private Note? _selectedResult;
    [ObservableProperty] private bool _hasSearched;

    public ObservableCollection<Note> Results { get; } = [];

    public bool HasResults => Results.Count > 0;
    public bool ShowEmptyState => HasSearched && Results.Count == 0;

    public event EventHandler<Note>? NoteChosen;
    public event EventHandler? CloseRequested;

    public CommandPaletteViewModel(NoteRepository noteRepo)
    {
        _noteRepo = noteRepo;
    }

    public async Task InitializeAsync()
    {
        _searchCts?.Cancel();
        SearchQuery = string.Empty;
        HasSearched = false;
        var recent = await _noteRepo.GetRecentOpenedAsync(6);
        Results.Clear();
        foreach (var note in recent) Results.Add(note);
        SelectedResult = Results.FirstOrDefault();
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    partial void OnSearchQueryChanged(string value)
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(90, token);
                if (token.IsCancellationRequested) return;
                if (System.Windows.Application.Current?.Dispatcher is { } disp)
                {
                    await disp.InvokeAsync(async () =>
                    {
                        if (!token.IsCancellationRequested)
                        {
                            await RunSearchAsync(value, token);
                        }
                    });
                }
                else
                {
                    await RunSearchAsync(value, token);
                }
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer keystroke
            }
        }, token);
    }

    public async Task RunSearchAsync(string query, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            HasSearched = false;
            var recent = await _noteRepo.GetRecentOpenedAsync(6);
            if (token.IsCancellationRequested) return;
            Results.Clear();
            foreach (var note in recent) Results.Add(note);
        }
        else
        {
            HasSearched = true;
            var matches = await _noteRepo.SearchAsync(query, 20);
            if (token.IsCancellationRequested) return;
            Results.Clear();
            foreach (var note in matches) Results.Add(note);
        }

        SelectedResult = Results.FirstOrDefault();
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    [RelayCommand]
    private void MoveUp()
    {
        if (Results.Count == 0) return;
        int idx = SelectedResult is null ? 0 : Results.IndexOf(SelectedResult);
        SelectedResult = idx > 0 ? Results[idx - 1] : Results[^1];
    }

    [RelayCommand]
    private void MoveDown()
    {
        if (Results.Count == 0) return;
        int idx = SelectedResult is null ? -1 : Results.IndexOf(SelectedResult);
        SelectedResult = idx < Results.Count - 1 ? Results[idx + 1] : Results[0];
    }

    [RelayCommand]
    private void ConfirmSelection(Note? explicitNote = null)
    {
        var chosen = explicitNote ?? SelectedResult;
        if (chosen is not null)
        {
            NoteChosen?.Invoke(this, chosen);
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);
}
