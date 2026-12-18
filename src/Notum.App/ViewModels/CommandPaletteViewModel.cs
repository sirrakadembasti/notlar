using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.ViewModels;

public record PaletteActionItem(string Id, string Title, string Subtitle, string ShortcutHint = "");

public partial class CommandPaletteViewModel : ObservableObject, IDisposable
{
    private readonly INoteRepository _noteRepo;
    private readonly IDispatcherService _dispatcher;
    private CancellationTokenSource? _searchCts;
    private bool _disposed;

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _highlightQuery = string.Empty;
    [ObservableProperty] private Note? _selectedResult;
    [ObservableProperty] private PaletteActionItem? _selectedAction;
    [ObservableProperty] private bool _hasSearched;
    [ObservableProperty] private bool _isCommandMode;

    public ObservableCollection<Note> Results { get; } = [];
    public ObservableCollection<PaletteActionItem> QuickCommands { get; } = [];

    private static readonly IReadOnlyList<PaletteActionItem> AllQuickCommands =
    [
        new("new-note", "Yeni Not Oluştur", "Boş bir not aç ve yazmaya başla", "Ctrl + N"),
        new("from-template", "Şablondan Yeni Not", "Hazır veya özel bir not şablonu seç", ""),
        new("open-calendar", "Takvim & Ajanda", "Aylık takvim ve hatırlatıcı görünümünü aç", "Ctrl + 5"),
        new("open-export", "Dışa Aktar & Yedekle", "Markdown, PDF, JSON veya ZIP yedeği oluştur", ""),
        new("backup-zip", "Tam Yedek (.zip) Al", "Otomatik/bulut yedek klasörüne hemen yedekle", ""),
        new("open-settings", "Ayarlar & Temalar", "Editör, tema, yedekleme ve tepsi ayarlarını aç", ""),
        new("toggle-theme", "Sonraki Temaya Geç", "Kayıtlı bir sonraki canlı temayı uygula", "")
    ];

    public bool HasResults => !IsCommandMode && Results.Count > 0;
    public bool HasActions => IsCommandMode && QuickCommands.Count > 0;
    public bool ShowEmptyState => HasSearched && !IsCommandMode && Results.Count == 0;
    public bool ShowEmptyCommandState => IsCommandMode && QuickCommands.Count == 0;

    public event EventHandler<Note>? NoteChosen;
    public event EventHandler<PaletteActionItem>? ActionChosen;
    public event EventHandler? CloseRequested;

    public CommandPaletteViewModel(INoteRepository noteRepo, IDispatcherService? dispatcher = null)
    {
        _noteRepo = noteRepo;
        _dispatcher = dispatcher ?? new WpfDispatcherService();
    }

    public async Task InitializeAsync()
    {
        _searchCts?.Cancel();
        SearchQuery = string.Empty;
        HighlightQuery = string.Empty;
        HasSearched = false;
        IsCommandMode = false;
        QuickCommands.Clear();
        var recent = await _noteRepo.GetRecentOpenedAsync(6);
        Results.Clear();
        foreach (var note in recent) Results.Add(note);
        SelectedResult = Results.FirstOrDefault();
        NotifyVisibilityFlags();
    }

    partial void OnSearchQueryChanged(string value)
    {
        if (_disposed) return;

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var token = _searchCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(90, token);
                if (token.IsCancellationRequested || _disposed) return;
                await _dispatcher.InvokeAsync(async () =>
                {
                    if (!token.IsCancellationRequested && !_disposed)
                    {
                        await RunSearchAsync(value, token);
                    }
                });
            }
            catch (OperationCanceledException)
            {
                // Superseded by newer keystroke
            }
            catch (Exception ex)
            {
                AppLogger.LogError("CommandPaletteViewModel.Search", ex);
            }
        }, token);
    }

    public async Task RunSearchAsync(string query, CancellationToken token = default)
    {
        var trimmed = query?.Trim() ?? string.Empty;

        if (trimmed.StartsWith('>'))
        {
            IsCommandMode = true;
            HasSearched = false;
            HighlightQuery = string.Empty;
            var filter = trimmed[1..].Trim();
            QuickCommands.Clear();
            foreach (var cmd in AllQuickCommands.Where(c =>
                         string.IsNullOrEmpty(filter)
                         || c.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)
                         || c.Subtitle.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            {
                QuickCommands.Add(cmd);
            }
            Results.Clear();
            SelectedAction = QuickCommands.FirstOrDefault();
            NotifyVisibilityFlags();
            return;
        }

        IsCommandMode = false;
        QuickCommands.Clear();

        if (string.IsNullOrWhiteSpace(trimmed))
        {
            HasSearched = false;
            HighlightQuery = string.Empty;
            var recent = await _noteRepo.GetRecentOpenedAsync(6);
            if (token.IsCancellationRequested) return;
            Results.Clear();
            foreach (var note in recent) Results.Add(note);
        }
        else
        {
            HasSearched = true;
            var parsed = ParseSearchOperators(trimmed);
            HighlightQuery = parsed.FreeText ?? string.Empty;
            var matches = await _noteRepo.SearchAdvancedAsync(
                parsed.FreeText,
                parsed.TagFilter,
                parsed.FolderFilter,
                parsed.PinnedOnly,
                parsed.FavoriteOnly,
                parsed.LockedOnly,
                25);
            if (token.IsCancellationRequested) return;
            Results.Clear();
            foreach (var note in matches) Results.Add(note);
        }

        SelectedResult = Results.FirstOrDefault();
        NotifyVisibilityFlags();
    }

    internal static (string? FreeText, string? TagFilter, string? FolderFilter, bool? PinnedOnly, bool? FavoriteOnly, bool? LockedOnly)
        ParseSearchOperators(string input)
    {
        string? tag = null;
        string? folder = null;
        bool? pinned = null;
        bool? fav = null;
        bool? locked = null;

        var freeTokens = new List<string>();
        foreach (Match m in Regex.Matches(input, @"[^\s""]+|""([^""]*)"""))
        {
            var token = m.Value;
            if (token.StartsWith("tag:", StringComparison.OrdinalIgnoreCase))
            {
                tag = token[4..].Trim('"', '#');
            }
            else if (token.StartsWith("folder:", StringComparison.OrdinalIgnoreCase))
            {
                folder = token[7..].Trim('"');
            }
            else if (token.StartsWith("klasör:", StringComparison.OrdinalIgnoreCase)
                     || token.StartsWith("klasor:", StringComparison.OrdinalIgnoreCase))
            {
                folder = token[7..].Trim('"');
            }
            else if (token.Equals("is:pinned", StringComparison.OrdinalIgnoreCase))
            {
                pinned = true;
            }
            else if (token.Equals("is:favorite", StringComparison.OrdinalIgnoreCase)
                     || token.Equals("is:fav", StringComparison.OrdinalIgnoreCase))
            {
                fav = true;
            }
            else if (token.Equals("is:locked", StringComparison.OrdinalIgnoreCase))
            {
                locked = true;
            }
            else
            {
                freeTokens.Add(token.Trim('"'));
            }
        }

        var freeText = freeTokens.Count > 0 ? string.Join(' ', freeTokens) : null;
        return (freeText, tag, folder, pinned, fav, locked);
    }

    private void NotifyVisibilityFlags()
    {
        OnPropertyChanged(nameof(HasResults));
        OnPropertyChanged(nameof(HasActions));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowEmptyCommandState));
    }

    [RelayCommand]
    private void MoveUp()
    {
        if (IsCommandMode)
        {
            if (QuickCommands.Count == 0) return;
            int idx = SelectedAction is null ? 0 : QuickCommands.IndexOf(SelectedAction);
            SelectedAction = idx > 0 ? QuickCommands[idx - 1] : QuickCommands[^1];
            return;
        }

        if (Results.Count == 0) return;
        int noteIdx = SelectedResult is null ? 0 : Results.IndexOf(SelectedResult);
        SelectedResult = noteIdx > 0 ? Results[noteIdx - 1] : Results[^1];
    }

    [RelayCommand]
    private void MoveDown()
    {
        if (IsCommandMode)
        {
            if (QuickCommands.Count == 0) return;
            int idx = SelectedAction is null ? -1 : QuickCommands.IndexOf(SelectedAction);
            SelectedAction = idx < QuickCommands.Count - 1 ? QuickCommands[idx + 1] : QuickCommands[0];
            return;
        }

        if (Results.Count == 0) return;
        int noteIdx = SelectedResult is null ? -1 : Results.IndexOf(SelectedResult);
        SelectedResult = noteIdx < Results.Count - 1 ? Results[noteIdx + 1] : Results[0];
    }

    [RelayCommand]
    private void ConfirmSelection(Note? explicitNote = null)
    {
        if (IsCommandMode)
        {
            var action = SelectedAction;
            if (action is not null) ActionChosen?.Invoke(this, action);
            return;
        }

        var chosen = explicitNote ?? SelectedResult;
        if (chosen is not null)
        {
            NoteChosen?.Invoke(this, chosen);
        }
    }

    [RelayCommand]
    private void ExecuteAction(PaletteActionItem? action)
    {
        if (action is not null)
        {
            ActionChosen?.Invoke(this, action);
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
        GC.SuppressFinalize(this);
    }
}
