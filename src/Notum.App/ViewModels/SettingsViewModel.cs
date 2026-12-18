using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.ViewModels;

public record ViewModeOptionItem(WorkspaceViewMode Mode, string Label)
{
    public override string ToString() => Label;
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsRepository _settingsRepo;
    private readonly IThemeRepository _themeRepo;
    private readonly INotebookRepository _notebookRepo;
    private readonly ITagRepository _tagRepo;
    private readonly IBackupService? _backupService;
    private readonly Func<Task> _onAppDataChanged;

    public string DatabasePath { get; }

    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isErrorMessage;

    // Tab 1: General & Editor & Backup/Tray
    [ObservableProperty] private double _editorFontSize = 14;
    [ObservableProperty] private string _selectedFontFamily = "Segoe UI Variable";
    [ObservableProperty] private int _autoSaveSeconds = 10;
    [ObservableProperty] private int _maxAttachmentSizeMb = 3;
    [ObservableProperty] private bool _minimizeToTray;
    [ObservableProperty] private bool _autoBackupEnabled;
    [ObservableProperty] private int _autoBackupIntervalHours = 24;
    [ObservableProperty] private string _autoBackupFolder = string.Empty;
    [ObservableProperty] private ViewModeOptionItem _selectedDefaultViewMode;
    [ObservableProperty] private SortOptionItem _selectedDefaultSort;

    public IReadOnlyList<string> AvailableFontFamilies { get; } =
    [
        "Segoe UI Variable",
        "Segoe UI",
        "Cascadia Code",
        "Consolas",
        "Georgia"
    ];

    public IReadOnlyList<ViewModeOptionItem> ViewModeOptions { get; } =
    [
        new(WorkspaceViewMode.SplitEditor, "Önizlemeli Görünüm"),
        new(WorkspaceViewMode.Card, "Kart Görünümü")
    ];

    public IReadOnlyList<SortOptionItem> SortOptions { get; } =
    [
        new(NoteSortOption.LastModifiedDesc, "Son Düzenlenen ↓"),
        new(NoteSortOption.TitleAsc, "A-Z"),
        new(NoteSortOption.CreatedDesc, "Oluşturma Tarihi")
    ];

    public IReadOnlyList<string> ColorPalette { get; } =
    [
        "#3B82F6", "#8B5CF6", "#10B981", "#F59E0B", "#EF4444", "#EC4899", "#06B6D4", "#6366F1"
    ];

    // Tab 2: Themes CRUD
    public ObservableCollection<AppTheme> Themes { get; } = [];
    [ObservableProperty] private AppTheme? _selectedTheme;
    [ObservableProperty] private long _editingThemeId;
    [ObservableProperty] private long _activeThemeId = 1;
    [ObservableProperty] private string _themeName = string.Empty;
    [ObservableProperty] private string _bgPrimaryHex = "#0B101D";
    [ObservableProperty] private string _bgPanelHex = "#0E1525";
    [ObservableProperty] private string _bgSurfaceHex = "#131A2A";
    [ObservableProperty] private string _accentPrimaryHex = "#4F7BFF";
    [ObservableProperty] private string _accentSecondaryHex = "#9353FF";
    [ObservableProperty] private string _textPrimaryHex = "#F8FAFC";
    [ObservableProperty] private string _textSecondaryHex = "#94A3B8";
    [ObservableProperty] private bool _isLightTheme;
    [ObservableProperty] private bool _isEditingBuiltInTheme;

    // Tab 3: Folders (Klasörler) CRUD
    public ObservableCollection<Notebook> Folders { get; } = [];
    [ObservableProperty] private Notebook? _selectedFolder;
    [ObservableProperty] private long _editingFolderId;
    [ObservableProperty] private string _folderName = string.Empty;
    [ObservableProperty] private string _folderColorHex = "#3B82F6";

    // Tab 4: Tags (Etiketler) CRUD
    public ObservableCollection<Tag> Tags { get; } = [];
    [ObservableProperty] private Tag? _selectedTag;
    [ObservableProperty] private long _editingTagId;
    [ObservableProperty] private string _tagName = string.Empty;
    [ObservableProperty] private string _tagColorHex = "#60A5FA";

    public bool CanDeleteSelectedTheme => EditingThemeId > 0 && !IsEditingBuiltInTheme;
    public bool CanDuplicateSelectedTheme => SelectedTheme is not null;
    public bool CanSaveSelectedTheme => EditingThemeId == 0 || !IsEditingBuiltInTheme;
    public bool CanDeleteSelectedFolder => EditingFolderId > 0;
    public bool CanDeleteSelectedTag => EditingTagId > 0;

    public Func<string, string, bool>? ConfirmAction { get; set; }
    public Func<string?>? BrowseBackupFolderAction { get; set; }

    public SettingsViewModel(
        ISettingsRepository settingsRepo,
        IThemeRepository themeRepo,
        INotebookRepository notebookRepo,
        ITagRepository tagRepo,
        string databasePath,
        Func<Task> onAppDataChanged,
        IBackupService? backupService = null)
    {
        _settingsRepo = settingsRepo;
        _themeRepo = themeRepo;
        _notebookRepo = notebookRepo;
        _tagRepo = tagRepo;
        DatabasePath = databasePath;
        _onAppDataChanged = onAppDataChanged;
        _backupService = backupService;

        _selectedDefaultViewMode = ViewModeOptions[0];
        _selectedDefaultSort = SortOptions[0];
    }

    partial void OnEditingThemeIdChanged(long value)
    {
        OnPropertyChanged(nameof(CanDeleteSelectedTheme));
        OnPropertyChanged(nameof(CanSaveSelectedTheme));
    }

    partial void OnIsEditingBuiltInThemeChanged(bool value)
    {
        OnPropertyChanged(nameof(CanDeleteSelectedTheme));
        OnPropertyChanged(nameof(CanSaveSelectedTheme));
    }
    partial void OnEditingFolderIdChanged(long value) => OnPropertyChanged(nameof(CanDeleteSelectedFolder));
    partial void OnEditingTagIdChanged(long value) => OnPropertyChanged(nameof(CanDeleteSelectedTag));

    partial void OnSelectedThemeChanged(AppTheme? value)
    {
        OnPropertyChanged(nameof(CanDuplicateSelectedTheme));
        if (value is null) return;
        EditingThemeId = value.Id;
        IsEditingBuiltInTheme = value.IsBuiltIn;
        ThemeName = value.Name;
        BgPrimaryHex = value.BgPrimaryHex;
        BgPanelHex = value.BgPanelHex;
        BgSurfaceHex = value.BgSurfaceHex;
        AccentPrimaryHex = value.AccentPrimaryHex;
        AccentSecondaryHex = value.AccentSecondaryHex;
        TextPrimaryHex = value.TextPrimaryHex;
        TextSecondaryHex = value.TextSecondaryHex;
        IsLightTheme = value.IsLightTheme;
    }

    partial void OnSelectedFolderChanged(Notebook? value)
    {
        if (value is null) return;
        EditingFolderId = value.Id;
        FolderName = value.Name;
        FolderColorHex = value.ColorHex;
    }

    partial void OnSelectedTagChanged(Tag? value)
    {
        if (value is null) return;
        EditingTagId = value.Id;
        TagName = value.Name;
        TagColorHex = value.ColorHex;
    }

    public async Task InitializeAsync()
    {
        var all = await _settingsRepo.GetAllAsync();

        if (double.TryParse(all.GetValueOrDefault("EditorFontSize", "14"), NumberStyles.Float, CultureInfo.InvariantCulture, out var fs))
        {
            EditorFontSize = Math.Clamp(fs, 10, 28);
        }
        var fontFam = all.GetValueOrDefault("EditorFontFamily", "Segoe UI Variable");
        SelectedFontFamily = AvailableFontFamilies.FirstOrDefault(f => f == fontFam) ?? AvailableFontFamilies[0];

        if (int.TryParse(all.GetValueOrDefault("AutoSaveDelayMs", "10000"), out var delayMs))
        {
            AutoSaveSeconds = Math.Clamp((int)Math.Round(delayMs / 1000.0), 5, 60);
        }

        if (double.TryParse(all.GetValueOrDefault("MaxAttachmentSizeMb", "3"), NumberStyles.Float, CultureInfo.InvariantCulture, out var maxMb))
        {
            MaxAttachmentSizeMb = Math.Clamp((int)Math.Round(maxMb), 1, 100);
        }

        if (Enum.TryParse<WorkspaceViewMode>(all.GetValueOrDefault("DefaultViewMode", "SplitEditor"), out var vmMode))
        {
            SelectedDefaultViewMode = ViewModeOptions.FirstOrDefault(v => v.Mode == vmMode) ?? ViewModeOptions[0];
        }
        else
        {
            SelectedDefaultViewMode = ViewModeOptions[0];
        }

        if (Enum.TryParse<NoteSortOption>(all.GetValueOrDefault("DefaultSortOption", "LastModifiedDesc"), out var sortOpt))
        {
            SelectedDefaultSort = SortOptions.FirstOrDefault(s => s.Option == sortOpt) ?? SortOptions[0];
        }

        if (long.TryParse(all.GetValueOrDefault("ActiveThemeId", "1"), out var themeId))
        {
            ActiveThemeId = themeId;
        }

        MinimizeToTray = string.Equals(all.GetValueOrDefault("MinimizeToTray", "false"), "true", StringComparison.OrdinalIgnoreCase);
        AutoBackupEnabled = string.Equals(all.GetValueOrDefault("AutoBackupEnabled", "false"), "true", StringComparison.OrdinalIgnoreCase);
        if (int.TryParse(all.GetValueOrDefault("AutoBackupIntervalHours", "24"), out var backupHrs))
        {
            AutoBackupIntervalHours = Math.Clamp(backupHrs, 1, 720);
        }
        AutoBackupFolder = all.GetValueOrDefault("AutoBackupFolder", string.Empty);

        await RefreshThemesAsync();
        await RefreshFoldersAsync();
        await RefreshTagsAsync();
    }

    private async Task RefreshThemesAsync()
    {
        var list = await _themeRepo.GetAllAsync();
        Themes.Clear();
        foreach (var t in list) Themes.Add(t);
        SelectedTheme = Themes.FirstOrDefault(t => t.Id == ActiveThemeId) ?? Themes.FirstOrDefault();
    }

    private async Task RefreshFoldersAsync()
    {
        var list = await _notebookRepo.GetAllWithCountsAsync();
        Folders.Clear();
        foreach (var f in list) Folders.Add(f);
    }

    private async Task RefreshTagsAsync()
    {
        var list = await _tagRepo.GetAllWithCountsAsync();
        Tags.Clear();
        foreach (var t in list) Tags.Add(t);
    }

    private void SetSuccess(string msg)
    {
        IsErrorMessage = false;
        StatusMessage = msg;
    }

    private void SetError(string msg)
    {
        IsErrorMessage = true;
        StatusMessage = msg;
    }

    // --- Tab 1: General Settings ---
    [RelayCommand]
    public async Task SaveGeneralSettingsAsync()
    {
        var clampedSize = Math.Clamp(EditorFontSize, 10, 28);
        var clampedSec = Math.Clamp(AutoSaveSeconds, 5, 60);
        var clampedMaxMb = Math.Clamp(MaxAttachmentSizeMb, 1, 100);

        await _settingsRepo.SetAsync("EditorFontSize", clampedSize.ToString("0.#", CultureInfo.InvariantCulture));
        await _settingsRepo.SetAsync("EditorFontFamily", SelectedFontFamily);
        await _settingsRepo.SetAsync("AutoSaveDelayMs", (clampedSec * 1000).ToString(CultureInfo.InvariantCulture));
        await _settingsRepo.SetAsync("MaxAttachmentSizeMb", clampedMaxMb.ToString(CultureInfo.InvariantCulture));
        await _settingsRepo.SetAsync("DefaultViewMode", SelectedDefaultViewMode.Mode.ToString());
        await _settingsRepo.SetAsync("DefaultSortOption", SelectedDefaultSort.Option.ToString());
        await _settingsRepo.SetAsync("MinimizeToTray", MinimizeToTray ? "true" : "false");
        await _settingsRepo.SetAsync("AutoBackupEnabled", AutoBackupEnabled ? "true" : "false");
        await _settingsRepo.SetAsync("AutoBackupIntervalHours", Math.Clamp(AutoBackupIntervalHours, 1, 720).ToString(CultureInfo.InvariantCulture));
        await _settingsRepo.SetAsync("AutoBackupFolder", AutoBackupFolder?.Trim() ?? string.Empty);

        await _onAppDataChanged();
        SetSuccess("Genel, editör, yedekleme ve tepsi ayarları kaydedildi.");
    }

    [RelayCommand]
    private void BrowseBackupFolder()
    {
        var picked = BrowseBackupFolderAction?.Invoke();
        if (!string.IsNullOrWhiteSpace(picked))
        {
            AutoBackupFolder = picked;
        }
    }

    [RelayCommand]
    private async Task RunBackupNowAsync()
    {
        if (_backupService is null) return;
        try
        {
            await _settingsRepo.SetAsync("AutoBackupFolder", AutoBackupFolder?.Trim() ?? string.Empty);
            var zipPath = await _backupService.RunScheduledBackupIfDueAsync(force: true);
            if (!string.IsNullOrWhiteSpace(zipPath))
            {
                SetSuccess($"Tam yedek (.zip) oluşturuldu: {System.IO.Path.GetFileName(zipPath)}");
            }
        }
        catch (Exception ex)
        {
            SetError($"Yedekleme hatası: {ex.Message}");
        }
    }

    // --- Tab 2: Theme CRUD ---
    [RelayCommand]
    private void NewTheme()
    {
        SelectedTheme = null;
        EditingThemeId = 0;
        IsEditingBuiltInTheme = false;
        ThemeName = "Yeni Özel Tema";
        BgPrimaryHex = "#0B101D";
        BgPanelHex = "#0E1525";
        BgSurfaceHex = "#131A2A";
        AccentPrimaryHex = "#3662E8";
        AccentSecondaryHex = "#7C3AED";
        TextPrimaryHex = "#F8FAFC";
        TextSecondaryHex = "#A8B7CC";
        IsLightTheme = false;
        SetSuccess("Yeni özel tema taslağı hazır.");
    }

    [RelayCommand]
    private void DuplicateSelectedTheme()
    {
        if (SelectedTheme is null) return;
        var source = SelectedTheme;
        SelectedTheme = null;
        EditingThemeId = 0;
        IsEditingBuiltInTheme = false;
        ThemeName = $"{source.Name} (Özel)";
        BgPrimaryHex = source.BgPrimaryHex;
        BgPanelHex = source.BgPanelHex;
        BgSurfaceHex = source.BgSurfaceHex;
        AccentPrimaryHex = source.AccentPrimaryHex;
        AccentSecondaryHex = source.AccentSecondaryHex;
        TextPrimaryHex = source.TextPrimaryHex;
        TextSecondaryHex = source.TextSecondaryHex;
        IsLightTheme = source.IsLightTheme;
        SetSuccess($"\"{source.Name}\" kopyalandı. Düzenleyip kaydedebilirsiniz.");
    }

    [RelayCommand]
    public async Task SaveThemeAsync()
    {
        if (string.IsNullOrWhiteSpace(ThemeName))
        {
            SetError("Lütfen bir tema adı girin.");
            return;
        }

        if (EditingThemeId > 0 && IsEditingBuiltInTheme)
        {
            SetError("Yerleşik temalar doğrudan değiştirilemez. Özelleştirmek için 'Kopyala' butonunu kullanın.");
            return;
        }

        if (!ThemeService.TryNormalizeHexColor(BgPrimaryHex, out var normBgPrimary)
            || !ThemeService.TryNormalizeHexColor(BgPanelHex, out var normBgPanel)
            || !ThemeService.TryNormalizeHexColor(BgSurfaceHex, out var normBgSurface)
            || !ThemeService.TryNormalizeHexColor(AccentPrimaryHex, out var normAccent1)
            || !ThemeService.TryNormalizeHexColor(AccentSecondaryHex, out var normAccent2)
            || !ThemeService.TryNormalizeHexColor(TextPrimaryHex, out var normText1)
            || !ThemeService.TryNormalizeHexColor(TextSecondaryHex, out var normText2))
        {
            SetError("Tüm renk alanları geçerli hex formatında (#RRGGBB veya #AARRGGBB) olmalıdır.");
            return;
        }

        BgPrimaryHex = normBgPrimary;
        BgPanelHex = normBgPanel;
        BgSurfaceHex = normBgSurface;
        AccentPrimaryHex = normAccent1;
        AccentSecondaryHex = normAccent2;
        TextPrimaryHex = normText1;
        TextSecondaryHex = normText2;

        var bgPrimaryColor = ThemeService.ParseColorSafe(normBgPrimary, Color.FromRgb(0x0B, 0x10, 0x1D));
        var autoIsLight = ThemeService.IsLightColor(bgPrimaryColor);
        IsLightTheme = autoIsLight;

        var draft = new AppTheme
        {
            Id = EditingThemeId,
            Name = ThemeName.Trim(),
            IsBuiltIn = false,
            BgPrimaryHex = normBgPrimary,
            BgPanelHex = normBgPanel,
            BgSurfaceHex = normBgSurface,
            AccentPrimaryHex = normAccent1,
            AccentSecondaryHex = normAccent2,
            TextPrimaryHex = normText1,
            TextSecondaryHex = normText2,
            IsLightTheme = autoIsLight
        };

        try
        {
            if (EditingThemeId == 0)
            {
                var created = await _themeRepo.CreateAsync(draft);
                ActiveThemeId = created.Id;
                await _settingsRepo.SetAsync("ActiveThemeId", created.Id.ToString(CultureInfo.InvariantCulture));
                ThemeService.ApplyTheme(created);
                await RefreshThemesAsync();
                SelectedTheme = Themes.FirstOrDefault(t => t.Id == created.Id);
                SetSuccess($"\"{created.Name}\" teması oluşturuldu ve uygulandı.");
            }
            else
            {
                var updated = await _themeRepo.UpdateAsync(draft);
                if (!updated)
                {
                    SetError("Yerleşik temalar doğrudan değiştirilemez.");
                    return;
                }
                if (ActiveThemeId == draft.Id)
                {
                    ThemeService.ApplyTheme(draft);
                }
                await RefreshThemesAsync();
                SelectedTheme = Themes.FirstOrDefault(t => t.Id == draft.Id);
                SetSuccess($"\"{draft.Name}\" teması güncellendi.");
            }
        }
        catch (SqliteException)
        {
            SetError("Bu isimde bir tema zaten mevcut.");
        }
    }

    [RelayCommand]
    public async Task ApplySelectedThemeAsync()
    {
        if (SelectedTheme is null) return;
        ActiveThemeId = SelectedTheme.Id;
        await _settingsRepo.SetAsync("ActiveThemeId", SelectedTheme.Id.ToString(CultureInfo.InvariantCulture));
        ThemeService.ApplyTheme(SelectedTheme);
        SetSuccess($"\"{SelectedTheme.Name}\" teması etkinleştirildi.");
    }

    [RelayCommand]
    public async Task DeleteThemeAsync()
    {
        if (EditingThemeId <= 0 || IsEditingBuiltInTheme)
        {
            SetError("Yerleşik temalar silinemez.");
            return;
        }

        if (ConfirmAction is not null && !ConfirmAction(
            "Özel Temayı Sil",
            $"\"{ThemeName}\" teması kalıcı olarak silinecek. Onaylıyor musunuz?"))
        {
            return;
        }

        var deletedId = EditingThemeId;
        await _themeRepo.DeleteAsync(deletedId);
        if (ActiveThemeId == deletedId)
        {
            var remaining = await _themeRepo.GetAllAsync();
            var fallback = remaining.FirstOrDefault();
            if (fallback is not null)
            {
                ActiveThemeId = fallback.Id;
                await _settingsRepo.SetAsync("ActiveThemeId", fallback.Id.ToString(CultureInfo.InvariantCulture));
                ThemeService.ApplyTheme(fallback);
            }
        }

        await RefreshThemesAsync();
        SetSuccess("Özel tema silindi.");
    }

    // --- Tab 3: Folder (Klasör) CRUD ---
    [RelayCommand]
    private void NewFolder()
    {
        SelectedFolder = null;
        EditingFolderId = 0;
        FolderName = string.Empty;
        FolderColorHex = ColorPalette[0];
    }

    [RelayCommand]
    private void PickFolderColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex)) FolderColorHex = hex;
    }

    [RelayCommand]
    public async Task SaveFolderAsync()
    {
        if (string.IsNullOrWhiteSpace(FolderName))
        {
            SetError("Lütfen bir klasör adı girin.");
            return;
        }

        if (!ThemeService.TryNormalizeHexColor(FolderColorHex, out var normColor))
        {
            SetError("Klasör rengi geçerli bir hex kodu (#RRGGBB) olmalıdır.");
            return;
        }
        FolderColorHex = normColor;

        try
        {
            if (EditingFolderId == 0)
            {
                var created = await _notebookRepo.CreateAsync(FolderName, normColor);
                await RefreshFoldersAsync();
                SelectedFolder = Folders.FirstOrDefault(f => f.Id == created.Id);
                SetSuccess($"\"{created.Name}\" klasörü oluşturuldu.");
            }
            else
            {
                await _notebookRepo.UpdateAsync(EditingFolderId, FolderName, normColor);
                var updatedId = EditingFolderId;
                await RefreshFoldersAsync();
                SelectedFolder = Folders.FirstOrDefault(f => f.Id == updatedId);
                SetSuccess($"\"{FolderName.Trim()}\" klasörü güncellendi.");
            }
            await _onAppDataChanged();
        }
        catch (SqliteException)
        {
            SetError("Bu isimde bir klasör zaten mevcut.");
        }
    }

    [RelayCommand]
    public async Task DeleteFolderAsync()
    {
        if (EditingFolderId <= 0) return;
        if (ConfirmAction is not null && !ConfirmAction(
            "Klasörü Sil",
            $"\"{FolderName.Trim()}\" klasörü silinecek. İçindeki notlar silinmez, 'Klasör Yok' olarak korunur."))
        {
            return;
        }
        await _notebookRepo.DeleteAsync(EditingFolderId);
        NewFolder();
        await RefreshFoldersAsync();
        await _onAppDataChanged();
        SetSuccess("Klasör silindi (içindeki notlar Klasör Yok olarak korundu).");
    }

    // --- Tab 4: Tag (Etiket) CRUD ---
    [RelayCommand]
    private void NewTag()
    {
        SelectedTag = null;
        EditingTagId = 0;
        TagName = string.Empty;
        TagColorHex = ColorPalette[1];
    }

    [RelayCommand]
    private void PickTagColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex)) TagColorHex = hex;
    }

    [RelayCommand]
    public async Task SaveTagAsync()
    {
        var clean = TagName.Trim().TrimStart('#');
        if (string.IsNullOrWhiteSpace(clean))
        {
            SetError("Lütfen bir etiket adı girin.");
            return;
        }

        if (!ThemeService.TryNormalizeHexColor(TagColorHex, out var normColor))
        {
            SetError("Etiket rengi geçerli bir hex kodu (#RRGGBB) olmalıdır.");
            return;
        }
        TagColorHex = normColor;

        try
        {
            if (EditingTagId == 0)
            {
                var created = await _tagRepo.CreateAsync(clean, normColor);
                await RefreshTagsAsync();
                SelectedTag = Tags.FirstOrDefault(t => t.Id == created.Id);
                SetSuccess($"#{created.Name} etiketi oluşturuldu.");
            }
            else
            {
                await _tagRepo.UpdateAsync(EditingTagId, clean, normColor);
                var updatedId = EditingTagId;
                await RefreshTagsAsync();
                SelectedTag = Tags.FirstOrDefault(t => t.Id == updatedId);
                SetSuccess($"#{TagRepository.NormalizeTagName(clean)} etiketi güncellendi.");
            }
            await _onAppDataChanged();
        }
        catch (SqliteException)
        {
            SetError("Bu isimde bir etiket zaten mevcut.");
        }
    }

    [RelayCommand]
    public async Task DeleteTagAsync()
    {
        if (EditingTagId <= 0) return;
        if (ConfirmAction is not null && !ConfirmAction(
            "Etiketi Sil",
            $"#{TagName.Trim().TrimStart('#')} etiketi tüm notlardan kaldırılacak ve silinecek. Onaylıyor musunuz?"))
        {
            return;
        }
        await _tagRepo.DeleteAsync(EditingTagId);
        NewTag();
        await RefreshTagsAsync();
        await _onAppDataChanged();
        SetSuccess("Etiket silindi.");
    }
}
