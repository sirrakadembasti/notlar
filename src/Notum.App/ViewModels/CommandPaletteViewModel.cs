using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.ViewModels;

public record PaletteActionItem(string Id, string Title, string Subtitle, string ShortcutId = "", string ShortcutHint = "");

public partial class CommandPaletteViewModel : ObservableObject, IDisposable
{
    private static readonly CompareInfo TurkishCompareInfo = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
    private static readonly Regex OperatorTokenRegex = new(
        @"(?:(?<k>[a-zA-ZçğıöşüÇĞİÖŞÜ]+):)?(?:""(?<q>[^""]*)""|(?<v>\S+))",
        RegexOptions.Compiled);

    private readonly INoteRepository _noteRepo;
    private readonly IDispatcherService _dispatcher;
    private CancellationTokenSource? _searchCts;
    private bool _suppressSearchDebounce;
    private bool _disposed;

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _highlightQuery = string.Empty;
    [ObservableProperty] private Note? _selectedResult;
    [ObservableProperty] private PaletteActionItem? _selectedAction;
    [ObservableProperty] private bool _hasSearched;
    [ObservableProperty] private bool _isCommandMode;

    public ObservableCollection<Note> Results { get; } = [];
    public ObservableCollection<PaletteActionItem> QuickCommands { get; } = [];
    public ShortcutMap Shortcuts { get; init; } = new();

    private static readonly IReadOnlyList<PaletteActionItem> AllQuickCommands =
    [
        new("new-note", L.T("Yeni Not Oluştur"), L.T("Boş bir not aç ve yazmaya başla"), "new-note"),
        new("from-template", L.T("Şablondan Yeni Not"), L.T("Hazır veya özel bir not şablonu seç"), "from-template"),
        new("open-calendar", L.T("Takvim & Ajanda"), L.T("Aylık takvim ve hatırlatıcı görünümünü aç"), "nav-calendar"),
        new("open-export", L.T("Dışa Aktar & Yedekle"), L.T("Markdown, PDF, JSON veya ZIP yedeği oluştur")),
        new("backup-zip", L.T("Tam Yedek (.zip) Al"), L.T("Otomatik/bulut yedek klasörüne hemen yedekle")),
        new("open-settings", L.T("Ayarlar & Temalar"), L.T("Editör, tema, yedekleme ve tepsi ayarlarını aç"), "open-settings"),
        new("toggle-theme", L.T("Sonraki Temaya Geç"), L.T("Kayıtlı bir sonraki canlı temayı uygula"), "next-theme")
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
        _suppressSearchDebounce = true;
        try
        {
            SearchQuery = string.Empty;
        }
        finally
        {
            _suppressSearchDebounce = false;
        }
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
        if (_disposed || _suppressSearchDebounce) return;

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
                         || TurkishCompareInfo.IndexOf(c.Title, filter, CompareOptions.IgnoreCase) >= 0
                         || TurkishCompareInfo.IndexOf(c.Subtitle, filter, CompareOptions.IgnoreCase) >= 0))
            {
                QuickCommands.Add(cmd with { ShortcutHint = Shortcuts.GetLabel(cmd.ShortcutId) });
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
                25,
                parsed.TagFilters);
            if (token.IsCancellationRequested) return;
            Results.Clear();
            foreach (var note in matches) Results.Add(note);
        }

        SelectedResult = Results.FirstOrDefault();
        NotifyVisibilityFlags();
    }

    internal sealed record ParsedSearchQuery(
        string? FreeText,
        string? TagFilter,
        string? FolderFilter,
        bool? PinnedOnly,
        bool? FavoriteOnly,
        bool? LockedOnly,
        IReadOnlyList<string> TagFilters);

    internal static ParsedSearchQuery ParseSearchOperators(string input)
    {
        var tags = new List<string>();
        string? folder = null;
        bool? pinned = null;
        bool? fav = null;
        bool? locked = null;

        var freeTokens = new List<string>();
        foreach (Match m in OperatorTokenRegex.Matches(input))
        {
            var key = m.Groups["k"].Success ? m.Groups["k"].Value.ToLower(CultureInfo.GetCultureInfo("tr-TR")) : string.Empty;
            var val = m.Groups["q"].Success ? m.Groups["q"].Value : m.Groups["v"].Value;

            if (key is "tag" or "etiket")
            {
                var cleanedTag = val.Trim().TrimStart('#');
                if (!string.IsNullOrWhiteSpace(cleanedTag) && !tags.Any(t => TurkishCompareInfo.Compare(t, cleanedTag, CompareOptions.IgnoreCase) == 0))
                {
                    tags.Add(cleanedTag);
                }
            }
            else if (key is "folder" or "notebook" or "klasör" or "klasor")
            {
                var cleanedFolder = val.Trim();
                if (!string.IsNullOrWhiteSpace(cleanedFolder))
                {
                    folder = cleanedFolder;
                }
            }
            else if (key == "is")
            {
                var normalizedVal = val.Trim().ToLowerInvariant();
                if (normalizedVal == "pinned") pinned = true;
                else if (normalizedVal is "favorite" or "fav") fav = true;
                else if (normalizedVal == "locked") locked = true;
                else freeTokens.Add(m.Value.Trim('"'));
            }
            else if (!string.IsNullOrEmpty(key))
            {
                // Preserve unknown key:value tokens as free text (e.g. URLs or timestamps).
                freeTokens.Add(m.Value.Trim('"'));
            }
            else if (!string.IsNullOrWhiteSpace(val))
            {
                freeTokens.Add(val);
            }
        }

        var freeText = freeTokens.Count > 0 ? string.Join(' ', freeTokens) : null;
        return new ParsedSearchQuery(freeText, tags.FirstOrDefault(), folder, pinned, fav, locked, tags);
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
