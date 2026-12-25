using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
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

public record IdleLockOptionItem(int Minutes, string Label)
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
    private readonly IExportService? _exportService;
    private readonly IMarkdownImportService? _markdownImportService;
    private readonly IDatabaseMaintenanceService? _maintenanceService;
    private readonly Note? _selectedNoteForExport;
    private readonly Action? _onDashboardLockNowRequested;
    private readonly Func<Task> _onAppDataChanged;

    private string _dashboardLockSalt = string.Empty;
    private string _dashboardLockHash = string.Empty;

    public const int AboutTabIndex = 7;

    public string DatabasePath { get; }

    // Tab 8: About
    public UpdateViewModel Updates { get; init; } = new();

    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isErrorMessage;

    // Tab 1: General & Editor & Tray
    [ObservableProperty] private double _editorFontSize = 14;
    [ObservableProperty] private string _selectedFontFamily = "Segoe UI Variable";
    [ObservableProperty] private int _autoSaveSeconds = 10;
    [ObservableProperty] private int _maxAttachmentSizeMb = 3;
    [ObservableProperty] private bool _trashAutoDeleteEnabled = true;
    public string TrashAutoDeleteLabel { get; } = L.F($"Çöp kutusundaki notları {CollectionLimits.TrashRetentionDays} gün sonra kalıcı olarak sil");
    [ObservableProperty] private bool _minimizeToTray = true;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _isManualStartupAddOffered;
    // Kept by Windows, not in the database: a restored backup must not change how this computer starts.
    public IAutoStartService? AutoStart { get; init; }
    public Action? RestartRequested { get; init; }

    public IReadOnlyList<AppLanguage> LanguageOptions => L.Languages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRestartNeeded))]
    [NotifyPropertyChangedFor(nameof(RestartNeededText))]
    [NotifyPropertyChangedFor(nameof(RestartNowText))]
    private AppLanguage _selectedLanguage = L.Current;

    public bool IsRestartNeeded => SelectedLanguage != L.Current;

    // Yeni seçilen dilde yazılır; Türkçe bilmeyen biri de ne yapacağını görür.
    public string RestartNeededText => L.In(SelectedLanguage.Code, "Dil, Notum yeniden açılınca değişir. Açık notunuz kaydedilir.");
    public string RestartNowText => L.In(SelectedLanguage.Code, "Şimdi yeniden başlat");
    [ObservableProperty] private ViewModeOptionItem _selectedDefaultViewMode;
    [ObservableProperty] private SortOptionItem _selectedDefaultSort;

    // Tab 5: Backup & Export (Yedekle / Dışa Aktar)
    [ObservableProperty] private bool _autoBackupEnabled;
    [ObservableProperty] private int _autoBackupIntervalHours = 24;
    [ObservableProperty] private string _autoBackupFolder = string.Empty;
    [ObservableProperty] private bool _exportScopeAll = true;
    [ObservableProperty] private bool _exportScopeSelected;
    [ObservableProperty] private bool _isBackupEncryptionEnabled;

    public string BackupEncryptionStatusText => IsBackupEncryptionEnabled
        ? L.T("Yedek şifreleme etkin — tam yedekler AES-256-GCM ile .notumbak olarak kaydedilir.")
        : L.T("Yedek şifreleme kapalı — tam yedekler şifresiz .zip olarak kaydedilir.");

    // Tab 6: Security (Güvenlik - Dashboard Kilidi)
    [ObservableProperty] private bool _isDashboardLockEnabled;
    [ObservableProperty] private bool _dashboardLockOnStartup = true;
    [ObservableProperty] private bool _dashboardLockOnTrayRestore = true;
    [ObservableProperty] private string _dashboardLockHint = string.Empty;
    [ObservableProperty] private bool _dashboardLockOnSessionLock = true;
    [ObservableProperty] private IdleLockOptionItem _selectedIdleLockOption;

    public IReadOnlyList<IdleLockOptionItem> IdleLockOptions { get; } =
    [
        new(0, L.T("Kapalı")),
        new(1, L.T("1 dakika")),
        new(5, L.T("5 dakika")),
        new(15, L.T("15 dakika")),
        new(30, L.T("30 dakika"))
    ];

    public bool HasSelectedNoteForExport => _selectedNoteForExport is not null;
    public string DashboardLockStatusText => IsDashboardLockEnabled ? L.T("Dashboard Kilidi Aktif") : L.T("Dashboard Kilidi Devre Dışı");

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
        new(WorkspaceViewMode.SplitEditor, L.T("Önizlemeli Görünüm")),
        new(WorkspaceViewMode.Card, L.T("Kart Görünümü"))
    ];

    public IReadOnlyList<SortOptionItem> SortOptions { get; } =
    [
        new(NoteSortOption.LastModifiedDesc, L.T("Son Düzenlenen ↓")),
        new(NoteSortOption.TitleAsc, "A-Z"),
        new(NoteSortOption.CreatedDesc, L.T("Oluşturma Tarihi"))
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
    public Func<string, string, string?>? PickSaveFileAction { get; set; }
    public Func<string, bool, string[]?>? PickOpenFileAction { get; set; }
    public Func<string, string?>? PickOpenFolderAction { get; set; }

    public Func<string, string?>? RequestBackupPasswordAction { get; set; }

    public event EventHandler? CloseDialogRequested;

    public SettingsViewModel(
        ISettingsRepository settingsRepo,
        IThemeRepository themeRepo,
        INotebookRepository notebookRepo,
        ITagRepository tagRepo,
        string databasePath,
        Func<Task> onAppDataChanged,
        IBackupService? backupService = null,
        IExportService? exportService = null,
        IMarkdownImportService? markdownImportService = null,
        Note? selectedNoteForExport = null,
        Action? onDashboardLockNowRequested = null,
        IDatabaseMaintenanceService? maintenanceService = null)
    {
        _settingsRepo = settingsRepo;
        _themeRepo = themeRepo;
        _notebookRepo = notebookRepo;
        _tagRepo = tagRepo;
        DatabasePath = databasePath;
        _onAppDataChanged = onAppDataChanged;
        _backupService = backupService;
        _exportService = exportService;
        _markdownImportService = markdownImportService;
        _maintenanceService = maintenanceService;
        _selectedNoteForExport = selectedNoteForExport;
        _onDashboardLockNowRequested = onDashboardLockNowRequested;

        _selectedDefaultViewMode = ViewModeOptions[0];
        _selectedDefaultSort = SortOptions[0];
        _selectedIdleLockOption = IdleLockOptions[0];
    }

    partial void OnIsBackupEncryptionEnabledChanged(bool value) => OnPropertyChanged(nameof(BackupEncryptionStatusText));

    partial void OnIsDashboardLockEnabledChanged(bool value) => OnPropertyChanged(nameof(DashboardLockStatusText));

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
        SelectedLanguage = LanguageOptions.FirstOrDefault(l => l.Code == all.GetValueOrDefault(LanguageSetting.Key)) ?? L.Current;
        var fontFam = all.GetValueOrDefault("EditorFontFamily", "Segoe UI Variable");
        SelectedFontFamily = AvailableFontFamilies.FirstOrDefault(f => f == fontFam) ?? AvailableFontFamilies[0];

        if (int.TryParse(all.GetValueOrDefault("AutoSaveDelayMs", "10000"), out var delayMs))
        {
            AutoSaveSeconds = Math.Clamp((int)Math.Round(delayMs / 1000.0), 5, 60);
        }

        if (double.TryParse(all.GetValueOrDefault("MaxAttachmentSizeMb", "3"), NumberStyles.Float, CultureInfo.InvariantCulture, out var maxMb))
        {
            MaxAttachmentSizeMb = Math.Clamp((int)Math.Round(maxMb), 1, CollectionLimits.MaxAttachmentMegabytesPerNote);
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

        MinimizeToTray = string.Equals(all.GetValueOrDefault("MinimizeToTray", "true"), "true", StringComparison.OrdinalIgnoreCase);
        TrashAutoDeleteEnabled = RetentionService.IsTrashAutoDeleteEnabled(all);
        StartWithWindows = AutoStart?.IsEnabled() == true;
        AutoBackupEnabled = string.Equals(all.GetValueOrDefault("AutoBackupEnabled", "false"), "true", StringComparison.OrdinalIgnoreCase);
        if (int.TryParse(all.GetValueOrDefault("AutoBackupIntervalHours", "24"), out var backupHrs))
        {
            AutoBackupIntervalHours = Math.Clamp(backupHrs, 1, 720);
        }
        AutoBackupFolder = all.GetValueOrDefault("AutoBackupFolder", string.Empty);

        _dashboardLockSalt = all.GetValueOrDefault("DashboardLockSalt", string.Empty);
        _dashboardLockHash = all.GetValueOrDefault("DashboardLockHash", string.Empty);
        IsDashboardLockEnabled = string.Equals(all.GetValueOrDefault("DashboardLockEnabled", "false"), "true", StringComparison.OrdinalIgnoreCase)
                                 && !string.IsNullOrWhiteSpace(_dashboardLockSalt)
                                 && !string.IsNullOrWhiteSpace(_dashboardLockHash);
        DashboardLockOnStartup = string.Equals(all.GetValueOrDefault("DashboardLockOnStartup", "true"), "true", StringComparison.OrdinalIgnoreCase);
        DashboardLockOnTrayRestore = string.Equals(all.GetValueOrDefault("DashboardLockOnTrayRestore", "true"), "true", StringComparison.OrdinalIgnoreCase);
        DashboardLockHint = IsDashboardLockEnabled
            ? all.GetValueOrDefault("DashboardLockHint", string.Empty).Trim()
            : string.Empty;
        DashboardLockOnSessionLock = !string.Equals(all.GetValueOrDefault(DashboardLockCoordinator.OnSessionLockKey, "true"), "false", StringComparison.OrdinalIgnoreCase);
        int idleMinutes = int.TryParse(all.GetValueOrDefault(DashboardLockCoordinator.IdleMinutesKey, "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var im) ? im : 0;
        SelectedIdleLockOption = IdleLockOptions.FirstOrDefault(o => o.Minutes == idleMinutes) ?? IdleLockOptions[0];
        IsBackupEncryptionEnabled = string.Equals(all.GetValueOrDefault(BackupService.EncryptionEnabledKey, "false"), "true", StringComparison.OrdinalIgnoreCase);

        LoadShortcuts(all.GetValueOrDefault(ShortcutMap.SettingKey));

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

    public void ReportError(string message) => SetError(message);

    // --- Tab 1: General Settings ---
    [RelayCommand]
    public async Task SaveGeneralSettingsAsync()
    {
        var clampedSize = Math.Clamp(EditorFontSize, 10, 28);
        var clampedSec = Math.Clamp(AutoSaveSeconds, 5, 60);
        var clampedMaxMb = Math.Clamp(MaxAttachmentSizeMb, 1, CollectionLimits.MaxAttachmentMegabytesPerNote);

        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["EditorFontSize"] = clampedSize.ToString("0.#", CultureInfo.InvariantCulture),
            ["EditorFontFamily"] = SelectedFontFamily,
            [LanguageSetting.Key] = SelectedLanguage.Code,
            ["AutoSaveDelayMs"] = (clampedSec * 1000).ToString(CultureInfo.InvariantCulture),
            ["MaxAttachmentSizeMb"] = clampedMaxMb.ToString(CultureInfo.InvariantCulture),
            ["DefaultViewMode"] = SelectedDefaultViewMode.Mode.ToString(),
            ["DefaultSortOption"] = SelectedDefaultSort.Option.ToString(),
            ["MinimizeToTray"] = MinimizeToTray ? "true" : "false",
            [RetentionService.TrashAutoDeleteKey] = TrashAutoDeleteEnabled ? "true" : "false"
        });

        await _onAppDataChanged();
        if (AutoStart is not null && AutoStart.IsEnabled() != StartWithWindows && !AutoStart.SetEnabled(StartWithWindows))
        {
            StartWithWindows = AutoStart.IsEnabled();
            IsManualStartupAddOffered = !StartWithWindows && File.Exists(AutoStart.PreparedShortcutPath);
            SetError(IsManualStartupAddOffered
                ? L.T("Diğer ayarlar kaydedildi. Güvenlik ayarları başlangıca eklemeyi size bırakıyor: Başlangıca ekle düğmesine basın.")
                : L.T("Diğer ayarlar kaydedildi, ancak bu bilgisayarın güvenlik ayarları Windows başlangıç ayarını değiştirmeye izin vermedi."));
            return;
        }
        IsManualStartupAddOffered = false;
        SetSuccess(L.T("Genel, editör ve sistem tepsisi ayarları kaydedildi."));
    }

    [RelayCommand]
    private async Task RestartForLanguageAsync()
    {
        await _settingsRepo.SetAsync(LanguageSetting.Key, SelectedLanguage.Code);
        RestartRequested?.Invoke();
    }

    [RelayCommand]
    private void AddToStartupByHand()
    {
        if (AutoStart is null) return;
        if (AutoStart.PrepareManualAdd())
        {
            SetSuccess(L.T("Açılan klasörde boş bir yere tıklayıp Ctrl+V'ye basın, sonra bu pencereye dönün."));
        }
        else
        {
            SetError(L.F($"Kısayol kopyalanamadı. {AutoStart.PreparedShortcutPath} dosyasını kopyalayın, Windows+R'ye shell:startup yazıp açılan klasöre yapıştırın."));
        }
    }

    /// <summary>Called when the user comes back to the window, possibly after pasting the shortcut.</summary>
    public void CheckManualStartupAdd()
    {
        if (!IsManualStartupAddOffered || AutoStart?.IsEnabled() != true) return;
        IsManualStartupAddOffered = false;
        StartWithWindows = true;
        SetSuccess(L.T("Tamam, Notum Windows ile birlikte açılacak."));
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

    internal bool ValidateBackupFolder(string? rawFolder, out string normalized, out string error)
    {
        normalized = string.Empty;
        error = string.Empty;

        var trimmed = rawFolder?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            return true;
        }

        if (trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            error = L.T("Yedekleme klasörü yolunda geçersiz karakterler bulunuyor.");
            return false;
        }

        if (!Path.IsPathFullyQualified(trimmed))
        {
            error = L.T("Yedekleme klasörü tam (mutlak) bir klasör yolu olmalıdır.");
            return false;
        }

        try
        {
            var candidateFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed));
            var dbDir = Path.GetDirectoryName(DatabasePath);
            if (!string.IsNullOrWhiteSpace(dbDir))
            {
                var dbDirFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dbDir));
                var attDirFull = Path.TrimEndingDirectorySeparator(Path.Combine(dbDirFull, "attachments"));

                if (string.Equals(candidateFull, dbDirFull, StringComparison.OrdinalIgnoreCase)
                    || candidateFull.StartsWith(attDirFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(candidateFull, attDirFull, StringComparison.OrdinalIgnoreCase))
                {
                    error = L.T("Yedekleme klasörü uygulama veritabanı veya ekler klasörü ile aynı olamaz.");
                    return false;
                }
            }

            Directory.CreateDirectory(candidateFull);
            var probeFile = Path.Combine(candidateFull, $".notum_write_test_{Guid.NewGuid():N}");
            using (var fs = new FileStream(probeFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.WriteByte(0);
            }
            File.Delete(probeFile);

            normalized = candidateFull;
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.ValidateBackupFolder", ex);
            error = L.T("Belirtilen yedekleme klasörü oluşturulamadı veya yazma izni yok.");
            return false;
        }
    }

    [RelayCommand]
    public async Task RunBackupNowAsync()
    {
        if (_backupService is null) return;
        try
        {
            if (!ValidateBackupFolder(AutoBackupFolder, out var normalizedFolder, out var folderError))
            {
                SetError(folderError);
                return;
            }
            await _settingsRepo.SetAsync("AutoBackupFolder", normalizedFolder);
            AutoBackupFolder = normalizedFolder;
            var zipPath = await _backupService.RunScheduledBackupIfDueAsync(force: true);
            if (!string.IsNullOrWhiteSpace(zipPath))
            {
                SetSuccess(IsBackupEncryptionEnabled
                    ? L.F($"Şifreli tam yedek (.notumbak) oluşturuldu: {Path.GetFileName(zipPath)}")
                    : L.F($"Tam yedek (.zip) oluşturuldu: {Path.GetFileName(zipPath)}"));
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.RunBackupNow", ex);
            SetError(L.F($"Yedekleme hatası: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    // --- Tab 5: Backup & Export / Import ---
    private Note? GetExportTargetNote() =>
        ExportScopeSelected && _selectedNoteForExport is not null ? _selectedNoteForExport : null;

    private static string SanitizeFileName(string? rawName, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return fallback;
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(rawName.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    [RelayCommand]
    public async Task SaveBackupSettingsAsync()
    {
        if (!ValidateBackupFolder(AutoBackupFolder, out var normalizedFolder, out var folderError))
        {
            SetError(folderError);
            return;
        }
        AutoBackupFolder = normalizedFolder;

        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["AutoBackupEnabled"] = AutoBackupEnabled ? "true" : "false",
            ["AutoBackupIntervalHours"] = Math.Clamp(AutoBackupIntervalHours, 1, 720).ToString(CultureInfo.InvariantCulture),
            ["AutoBackupFolder"] = normalizedFolder
        });
        await _onAppDataChanged();
        SetSuccess(L.T("Otomatik yedekleme ayarları kaydedildi."));
    }

    [RelayCommand]
    public async Task ExportMarkdownAsync()
    {
        if (_exportService is null)
        {
            SetError(L.T("Dışa aktarma servisi kullanılabilir değil."));
            return;
        }
        try
        {
            var defaultName = SanitizeFileName(GetExportTargetNote()?.Title, L.F($"Notum_Yedek_{DateTime.Now:yyyyMMdd}"));
            var path = PickSaveFileAction?.Invoke(L.T("Markdown Dosyası (*.md)|*.md"), defaultName);
            if (string.IsNullOrWhiteSpace(path)) return;
            await _exportService.ExportMarkdownAsync(path, GetExportTargetNote());
            SetSuccess(L.F($"Markdown başarıyla dışa aktarıldı: {Path.GetFileName(path)}"));
        }
        catch (Exception ex)
        {
            SetError(L.F($"Markdown dışa aktarma hatası: {ex.Message}"));
        }
    }

    [RelayCommand]
    public async Task ExportPdfAsync()
    {
        if (_exportService is null)
        {
            SetError(L.T("Dışa aktarma servisi kullanılabilir değil."));
            return;
        }
        try
        {
            var defaultName = SanitizeFileName(GetExportTargetNote()?.Title, L.F($"Notum_Yedek_{DateTime.Now:yyyyMMdd}"));
            var path = PickSaveFileAction?.Invoke(L.T("PDF Belgesi (*.pdf)|*.pdf"), defaultName);
            if (string.IsNullOrWhiteSpace(path)) return;
            await _exportService.ExportPdfAsync(path, GetExportTargetNote());
            SetSuccess(L.F($"PDF başarıyla oluşturuldu: {Path.GetFileName(path)}"));
        }
        catch (Exception ex)
        {
            SetError(L.F($"PDF oluşturma hatası: {ex.Message}"));
        }
    }

    [RelayCommand]
    public async Task ExportJsonAsync()
    {
        if (_exportService is null)
        {
            SetError(L.T("Dışa aktarma servisi kullanılabilir değil."));
            return;
        }
        try
        {
            var defaultName = L.F($"Notum_Yedek_{DateTime.Now:yyyyMMdd_HHmm}");
            var path = PickSaveFileAction?.Invoke(L.T("JSON Yedeği (*.json)|*.json"), defaultName);
            if (string.IsNullOrWhiteSpace(path)) return;
            await _exportService.ExportJsonAsync(path, GetExportTargetNote());
            SetSuccess(L.F($"JSON yedeği kaydedildi: {Path.GetFileName(path)}"));
        }
        catch (Exception ex)
        {
            SetError(L.F($"JSON yedekleme hatası: {ex.Message}"));
        }
    }

    [RelayCommand]
    public async Task ImportJsonAsync()
    {
        if (_exportService is null)
        {
            SetError(L.T("İçe aktarma servisi kullanılabilir değil."));
            return;
        }
        try
        {
            var files = PickOpenFileAction?.Invoke(L.T("JSON Yedeği (*.json)|*.json"), false);
            var path = files?.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(path)) return;
            var count = await _exportService.ImportJsonBackupAsync(path);
            await _onAppDataChanged();
            await RefreshThemesAsync();
            await RefreshFoldersAsync();
            await RefreshTagsAsync();
            LoadShortcuts(await _settingsRepo.GetAsync(ShortcutMap.SettingKey));
            SetSuccess(L.F($"{count} not JSON yedeğinden içe aktarıldı."));
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.ImportJson", ex);
            SetError(L.F($"JSON geri yükleme hatası: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    [RelayCommand]
    public async Task ExportZipAsync()
    {
        if (_backupService is null)
        {
            SetError(L.T("Tam yedekleme servisi kullanılabilir değil."));
            return;
        }
        try
        {
            var defaultName = L.F($"Notum_TamYedek_{DateTime.Now:yyyyMMdd_HHmm}");
            var filter = IsBackupEncryptionEnabled
                ? L.T("Notum Şifreli Yedek (*.notumbak)|*.notumbak")
                : L.T("Notum Tam Yedek (*.zip)|*.zip");
            var path = PickSaveFileAction?.Invoke(filter, defaultName);
            if (string.IsNullOrWhiteSpace(path)) return;
            await _backupService.CreateFullZipBackupAsync(path);
            SetSuccess(IsBackupEncryptionEnabled
                ? L.F($"Şifreli tam yedek oluşturuldu: {Path.GetFileName(path)}")
                : L.F($"Tam ZIP yedeği oluşturuldu: {Path.GetFileName(path)}"));
        }
        catch (Exception ex)
        {
            SetError(L.F($"ZIP yedekleme hatası: {ex.Message}"));
        }
    }

    [RelayCommand]
    public async Task ImportZipAsync()
    {
        if (_backupService is null)
        {
            SetError(L.T("Tam yedekleme servisi kullanılabilir değil."));
            return;
        }
        try
        {
            var files = PickOpenFileAction?.Invoke(L.T("Notum Yedekleri (*.zip;*.notumbak)|*.zip;*.notumbak|Notum Tam Yedek (*.zip)|*.zip|Notum Şifreli Yedek (*.notumbak)|*.notumbak"), false);
            var path = files?.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(path)) return;
            var count = await RestoreWithPasswordPromptAsync(path);
            if (count is null) return;
            await _onAppDataChanged();
            await RefreshThemesAsync();
            await RefreshFoldersAsync();
            await RefreshTagsAsync();
            LoadShortcuts(await _settingsRepo.GetAsync(ShortcutMap.SettingKey));
            SetSuccess(L.F($"{count} not ve ekleri ZIP yedeğinden geri yüklendi."));
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.ImportZip", ex);
            SetError(L.F($"ZIP geri yükleme hatası: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    [RelayCommand]
    public async Task ImportMarkdownFilesAsync()
    {
        if (_markdownImportService is null)
        {
            SetError(L.T("Markdown içe aktarma servisi kullanılabilir değil."));
            return;
        }
        try
        {
            var files = PickOpenFileAction?.Invoke(L.T("Markdown Dosyaları (*.md)|*.md"), true);
            if (files is null || files.Length == 0) return;
            var res = await _markdownImportService.ImportMarkdownFilesAsync(files);
            await _onAppDataChanged();
            await RefreshThemesAsync();
            await RefreshFoldersAsync();
            await RefreshTagsAsync();
            var failedSuffix = res.FailedCount > 0 ? L.F($", {res.FailedCount} dosya hatalı/atlandı") : string.Empty;
            SetSuccess(L.F($"{res.ImportedCount} Markdown notu içe aktarıldı ({res.SkippedDuplicateCount} mükerrer atlandı{failedSuffix}).{DescribeSkippedByLimit(res)}"));
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.ImportMarkdownFiles", ex);
            SetError(L.F($"Markdown içe aktarma hatası: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    [RelayCommand]
    public async Task ImportMarkdownFolderAsync()
    {
        if (_markdownImportService is null)
        {
            SetError(L.T("Markdown içe aktarma servisi kullanılabilir değil."));
            return;
        }
        try
        {
            var folder = PickOpenFolderAction?.Invoke(L.T("Markdown Klasörü Seçin"));
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
            var files = await Task.Run(() => Directory.EnumerateFiles(
                folder,
                "*.md",
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToArray());
            var res = await _markdownImportService.ImportMarkdownFilesAsync(files, folder);
            await _onAppDataChanged();
            await RefreshThemesAsync();
            await RefreshFoldersAsync();
            await RefreshTagsAsync();
            var failedSuffix = res.FailedCount > 0 ? L.F($", {res.FailedCount} dosya hatalı/atlandı") : string.Empty;
            SetSuccess(L.F($"{res.ImportedCount} Markdown notu klasörden içe aktarıldı ({res.SkippedDuplicateCount} mükerrer atlandı{failedSuffix}).{DescribeSkippedByLimit(res)}"));
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.ImportMarkdownFolder", ex);
            SetError(L.F($"Klasörden içe aktarma hatası: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    private static string DescribeSkippedByLimit(MarkdownImportResult result)
    {
        var parts = new List<string>();
        if (result.SkippedNotebooks.Count > 0) parts.Add(L.F($"{result.SkippedNotebooks.Count} klasör (en fazla {CollectionLimits.MaxNotebooks})"));
        if (result.SkippedTags.Count > 0) parts.Add(L.F($"{result.SkippedTags.Count} etiket (en fazla {CollectionLimits.MaxTags})"));
        var text = parts.Count == 0 ? string.Empty : L.F($" Sınır dolduğu için oluşturulmadı: {string.Join(", ", parts)}.");
        return result.TooLongCount == 0
            ? text
            : L.F($"{text} {result.TooLongCount} dosya {CollectionLimits.MaxNoteContentLength} karakterden uzun olduğu için alınmadı.");
    }

    /// <summary>
    /// Şifreli yedekte kayıtlı parola yoksa/uyuşmuyorsa kullanıcıdan parola ister (en fazla 3 deneme).
    /// Kullanıcı vazgeçerse <c>null</c> döner.
    /// </summary>
    private async Task<int?> RestoreWithPasswordPromptAsync(string path)
    {
        if (_backupService is null) return null;
        string? password = null;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                return await _backupService.RestoreFromZipBackupAsync(path, password);
            }
            catch (BackupPasswordRequiredException ex)
            {
                if (attempt == 3 || RequestBackupPasswordAction is null)
                {
                    SetError(ex.Message);
                    return null;
                }

                var prompt = ex.WasPasswordRejected
                    ? L.T("Parola hatalı. Şifreli yedeğin parolasını yeniden girin.")
                    : L.T("Bu yedek şifreli. Geri yüklemek için yedek parolasını girin.");
                password = RequestBackupPasswordAction(prompt);
                if (string.IsNullOrEmpty(password))
                {
                    SetError(L.T("Şifreli yedek geri yükleme iptal edildi."));
                    return null;
                }
            }
        }
        return null;
    }

    public async Task<bool> EnableBackupEncryptionAsync(string? newPassword, string? confirmPassword)
    {
        if (_backupService is null)
        {
            SetError(L.T("Tam yedekleme servisi kullanılabilir değil."));
            return false;
        }

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < PasswordSecurityPolicy.MinNewPasswordLength)
        {
            SetError(L.F($"Yedek parolası en az {PasswordSecurityPolicy.MinNewPasswordLength} karakter olmalıdır."));
            return false;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            SetError(L.T("Girilen yedek parolaları birbiriyle eşleşmiyor."));
            return false;
        }

        try
        {
            await _backupService.EnableEncryptionAsync(newPassword);
            IsBackupEncryptionEnabled = true;
            SetSuccess(L.T("Yedek şifreleme etkinleştirildi. Parolayı unutursanız şifreli yedekler kurtarılamaz."));
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.EnableBackupEncryption", ex);
            SetError(L.F($"Yedek şifreleme etkinleştirilemedi: {AppLogger.FormatUserFriendlyError(ex)}"));
            return false;
        }
    }

    [RelayCommand]
    public async Task DisableBackupEncryptionAsync()
    {
        if (_backupService is null || !IsBackupEncryptionEnabled) return;
        if (ConfirmAction is not null && !ConfirmAction(
            L.T("Yedek Şifrelemeyi Kapat"),
            L.T("Bundan sonraki tam yedekler şifresiz .zip olarak kaydedilecek. Mevcut .notumbak yedeklerini geri yüklemek için eski parolanız gerekecek.")))
        {
            return;
        }

        await _backupService.DisableEncryptionAsync();
        IsBackupEncryptionEnabled = false;
        SetSuccess(L.T("Yedek şifreleme kapatıldı."));
    }

    // --- Tab 6: Security (Dashboard Lock) ---
    public async Task<bool> EnableDashboardLockAsync(string? newPassword, string? confirmPassword, string? hint = null)
    {
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < PasswordSecurityPolicy.MinNewPasswordLength)
        {
            SetError(L.F($"Parola en az {PasswordSecurityPolicy.MinNewPasswordLength} karakter olmalıdır."));
            return false;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            SetError(L.T("Girilen parolalar birbiriyle eşleşmiyor."));
            return false;
        }

        var (salt, hash) = NoteEncryptionService.CreatePasswordHash(newPassword);
        var cleanHint = (hint ?? DashboardLockHint ?? string.Empty).Trim();

        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["DashboardLockEnabled"] = "true",
            ["DashboardLockSalt"] = salt,
            ["DashboardLockHash"] = hash,
            ["DashboardLockHint"] = cleanHint,
            ["DashboardLockOnStartup"] = DashboardLockOnStartup ? "true" : "false",
            ["DashboardLockOnTrayRestore"] = DashboardLockOnTrayRestore ? "true" : "false"
        });

        _dashboardLockSalt = salt;
        _dashboardLockHash = hash;
        DashboardLockHint = cleanHint;
        IsDashboardLockEnabled = true;

        await _onAppDataChanged();

        SetSuccess(L.T("Dashboard kilidi başarıyla etkinleştirildi."));
        return true;
    }

    public async Task<bool> ChangeDashboardLockPasswordAsync(string? currentPassword, string? newPassword, string? confirmPassword, string? hint = null)
    {
        if (!IsDashboardLockEnabled)
        {
            SetError(L.T("Dashboard kilidi henüz etkin değil."));
            return false;
        }

        if (!NoteEncryptionService.VerifyPassword(_dashboardLockSalt, _dashboardLockHash, currentPassword))
        {
            SetError(L.T("Mevcut parola hatalı."));
            return false;
        }

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < PasswordSecurityPolicy.MinNewPasswordLength)
        {
            SetError(L.F($"Yeni parola en az {PasswordSecurityPolicy.MinNewPasswordLength} karakter olmalıdır."));
            return false;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            SetError(L.T("Yeni parolalar birbiriyle eşleşmiyor."));
            return false;
        }

        var (salt, hash) = NoteEncryptionService.CreatePasswordHash(newPassword);
        var cleanHint = (hint ?? DashboardLockHint ?? string.Empty).Trim();

        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["DashboardLockSalt"] = salt,
            ["DashboardLockHash"] = hash,
            ["DashboardLockHint"] = cleanHint
        });

        _dashboardLockSalt = salt;
        _dashboardLockHash = hash;
        DashboardLockHint = cleanHint;

        await _onAppDataChanged();

        SetSuccess(L.T("Dashboard kilidi parolası güncellendi."));
        return true;
    }

    public async Task<bool> DisableDashboardLockAsync(string? currentPassword)
    {
        if (!IsDashboardLockEnabled)
        {
            return true;
        }

        if (!NoteEncryptionService.VerifyPassword(_dashboardLockSalt, _dashboardLockHash, currentPassword))
        {
            SetError(L.T("Mevcut parola doğrulanamadı."));
            return false;
        }

        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["DashboardLockEnabled"] = "false",
            ["DashboardLockSalt"] = string.Empty,
            ["DashboardLockHash"] = string.Empty,
            ["DashboardLockHint"] = string.Empty
        });

        _dashboardLockSalt = string.Empty;
        _dashboardLockHash = string.Empty;
        DashboardLockHint = string.Empty;
        IsDashboardLockEnabled = false;

        await _onAppDataChanged();

        SetSuccess(L.T("Dashboard kilidi kaldırıldı."));
        return true;
    }

    [RelayCommand]
    public async Task SaveDashboardLockPreferencesAsync()
    {
        var cleanHint = DashboardLockHint?.Trim() ?? string.Empty;
        DashboardLockHint = cleanHint;
        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["DashboardLockOnStartup"] = DashboardLockOnStartup ? "true" : "false",
            ["DashboardLockOnTrayRestore"] = DashboardLockOnTrayRestore ? "true" : "false",
            [DashboardLockCoordinator.OnSessionLockKey] = DashboardLockOnSessionLock ? "true" : "false",
            [DashboardLockCoordinator.IdleMinutesKey] = SelectedIdleLockOption.Minutes.ToString(CultureInfo.InvariantCulture),
            ["DashboardLockHint"] = cleanHint
        });
        await _onAppDataChanged();
        SetSuccess(L.T("Güvenlik tercihleri kaydedildi."));
    }

    [RelayCommand]
    public void LockDashboardNow()
    {
        if (!IsDashboardLockEnabled)
        {
            SetError(L.T("Önce Dashboard kilidi için bir parola belirleyin."));
            return;
        }

        _onDashboardLockNowRequested?.Invoke();
        CloseDialogRequested?.Invoke(this, EventArgs.Empty);
    }

    // --- Tab 2: Theme CRUD ---
    [RelayCommand]
    private void NewTheme()
    {
        SelectedTheme = null;
        EditingThemeId = 0;
        IsEditingBuiltInTheme = false;
        ThemeName = L.T("Yeni Özel Tema");
        BgPrimaryHex = "#0B101D";
        BgPanelHex = "#0E1525";
        BgSurfaceHex = "#131A2A";
        AccentPrimaryHex = "#3662E8";
        AccentSecondaryHex = "#7C3AED";
        TextPrimaryHex = "#F8FAFC";
        TextSecondaryHex = "#A8B7CC";
        IsLightTheme = false;
        SetSuccess(L.T("Yeni özel tema taslağı hazır."));
    }

    [RelayCommand]
    private void DuplicateSelectedTheme()
    {
        if (SelectedTheme is null) return;
        var source = SelectedTheme;
        SelectedTheme = null;
        EditingThemeId = 0;
        IsEditingBuiltInTheme = false;
        ThemeName = L.F($"{source.Name} (Özel)");
        BgPrimaryHex = source.BgPrimaryHex;
        BgPanelHex = source.BgPanelHex;
        BgSurfaceHex = source.BgSurfaceHex;
        AccentPrimaryHex = source.AccentPrimaryHex;
        AccentSecondaryHex = source.AccentSecondaryHex;
        TextPrimaryHex = source.TextPrimaryHex;
        TextSecondaryHex = source.TextSecondaryHex;
        IsLightTheme = source.IsLightTheme;
        SetSuccess(L.F($"\"{source.Name}\" kopyalandı. Düzenleyip kaydedebilirsiniz."));
    }

    [RelayCommand]
    public async Task SaveThemeAsync()
    {
        if (string.IsNullOrWhiteSpace(ThemeName))
        {
            SetError(L.T("Lütfen bir tema adı girin."));
            return;
        }

        if (EditingThemeId > 0 && IsEditingBuiltInTheme)
        {
            SetError(L.T("Yerleşik temalar doğrudan değiştirilemez. Özelleştirmek için 'Kopyala' butonunu kullanın."));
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
            SetError(L.T("Tüm renk alanları geçerli hex formatında (#RRGGBB veya #AARRGGBB) olmalıdır."));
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
                SetSuccess(L.F($"\"{created.Name}\" teması oluşturuldu ve uygulandı."));
            }
            else
            {
                var updated = await _themeRepo.UpdateAsync(draft);
                if (!updated)
                {
                    SetError(L.T("Yerleşik temalar doğrudan değiştirilemez."));
                    return;
                }
                if (ActiveThemeId == draft.Id)
                {
                    ThemeService.ApplyTheme(draft);
                }
                await RefreshThemesAsync();
                SelectedTheme = Themes.FirstOrDefault(t => t.Id == draft.Id);
                SetSuccess(L.F($"\"{draft.Name}\" teması güncellendi."));
            }
        }
        catch (LimitReachedException ex)
        {
            SetError(ex.Message);
        }
        catch (SqliteException)
        {
            SetError(L.T("Bu isimde bir tema zaten mevcut."));
        }
    }

    [RelayCommand]
    public async Task ApplySelectedThemeAsync()
    {
        if (SelectedTheme is null) return;
        ActiveThemeId = SelectedTheme.Id;
        await _settingsRepo.SetAsync("ActiveThemeId", SelectedTheme.Id.ToString(CultureInfo.InvariantCulture));
        ThemeService.ApplyTheme(SelectedTheme);
        SetSuccess(L.F($"\"{SelectedTheme.Name}\" teması etkinleştirildi."));
    }

    [RelayCommand]
    public async Task DeleteThemeAsync()
    {
        if (EditingThemeId <= 0 || IsEditingBuiltInTheme)
        {
            SetError(L.T("Yerleşik temalar silinemez."));
            return;
        }

        if (ConfirmAction is not null && !ConfirmAction(
            L.T("Özel Temayı Sil"),
            L.F($"\"{ThemeName}\" teması kalıcı olarak silinecek. Onaylıyor musunuz?")))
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
        SetSuccess(L.T("Özel tema silindi."));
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
            SetError(L.T("Lütfen bir klasör adı girin."));
            return;
        }

        if (!ThemeService.TryNormalizeHexColor(FolderColorHex, out var normColor))
        {
            SetError(L.T("Klasör rengi geçerli bir hex kodu (#RRGGBB) olmalıdır."));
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
                SetSuccess(L.F($"\"{created.Name}\" klasörü oluşturuldu."));
            }
            else
            {
                await _notebookRepo.UpdateAsync(EditingFolderId, FolderName, normColor);
                var updatedId = EditingFolderId;
                await RefreshFoldersAsync();
                SelectedFolder = Folders.FirstOrDefault(f => f.Id == updatedId);
                SetSuccess(L.F($"\"{FolderName.Trim()}\" klasörü güncellendi."));
            }
            await _onAppDataChanged();
        }
        catch (LimitReachedException ex)
        {
            SetError(ex.Message);
        }
        catch (SqliteException)
        {
            SetError(L.T("Bu isimde bir klasör zaten mevcut."));
        }
    }

    [RelayCommand]
    public async Task DeleteFolderAsync()
    {
        if (EditingFolderId <= 0) return;
        if (ConfirmAction is not null && !ConfirmAction(
            L.T("Klasörü Sil"),
            L.F($"\"{FolderName.Trim()}\" klasörü silinecek. İçindeki notlar silinmez, 'Klasör Yok' olarak korunur.")))
        {
            return;
        }
        await _notebookRepo.DeleteAsync(EditingFolderId);
        NewFolder();
        await RefreshFoldersAsync();
        await _onAppDataChanged();
        SetSuccess(L.T("Klasör silindi (içindeki notlar Klasör Yok olarak korundu)."));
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
            SetError(L.T("Lütfen bir etiket adı girin."));
            return;
        }

        if (!ThemeService.TryNormalizeHexColor(TagColorHex, out var normColor))
        {
            SetError(L.T("Etiket rengi geçerli bir hex kodu (#RRGGBB) olmalıdır."));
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
                SetSuccess(L.F($"#{created.Name} etiketi oluşturuldu."));
            }
            else
            {
                await _tagRepo.UpdateAsync(EditingTagId, clean, normColor);
                var updatedId = EditingTagId;
                await RefreshTagsAsync();
                SelectedTag = Tags.FirstOrDefault(t => t.Id == updatedId);
                SetSuccess(L.F($"#{TagRepository.NormalizeTagName(clean)} etiketi güncellendi."));
            }
            await _onAppDataChanged();
        }
        catch (LimitReachedException ex)
        {
            SetError(ex.Message);
        }
        catch (SqliteException)
        {
            SetError(L.T("Bu isimde bir etiket zaten mevcut."));
        }
    }

    [RelayCommand]
    public async Task DeleteTagAsync()
    {
        if (EditingTagId <= 0) return;
        if (ConfirmAction is not null && !ConfirmAction(
            L.T("Etiketi Sil"),
            L.F($"#{TagName.Trim().TrimStart('#')} etiketi tüm notlardan kaldırılacak ve silinecek. Onaylıyor musunuz?")))
        {
            return;
        }
        await _tagRepo.DeleteAsync(EditingTagId);
        NewTag();
        await RefreshTagsAsync();
        await _onAppDataChanged();
        SetSuccess(L.T("Etiket silindi."));
    }
}
