using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

[Collection("WpfUi")]
public class ThemeAndSettingsCrudTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly ThemeRepository _themeRepo;
    private readonly NotebookRepository _folderRepo;
    private readonly TagRepository _tagRepo;
    private readonly SettingsRepository _settingsRepo;

    public ThemeAndSettingsCrudTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumThemeTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "theme_test.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _themeRepo = new ThemeRepository(_factory);
        _folderRepo = new NotebookRepository(_factory);
        _tagRepo = new TagRepository(_factory);
        _settingsRepo = new SettingsRepository(_factory);
    }

    [Fact]
    public async Task ThemeRepository_Seeds5BuiltInThemes_AndSupportsCustomCrudWithDeleteProtection()
    {
        var all = await _themeRepo.GetAllAsync();
        Assert.Equal(5, all.Count);
        Assert.Contains(all, t => t.Name == "Gece Aurora" && t.IsBuiltIn);
        Assert.Contains(all, t => t.Name == "Açık Cam" && t.IsLightTheme);

        // Built-in theme cannot be deleted
        Assert.False(await _themeRepo.DeleteAsync(all[0].Id));

        // Create custom theme
        var custom = await _themeRepo.CreateAsync(new AppTheme
        {
            Name = "Özel Kehribar",
            BgPrimaryHex = "#1A120B",
            BgPanelHex = "#241910",
            BgSurfaceHex = "#2D2015",
            AccentPrimaryHex = "#F59E0B",
            AccentSecondaryHex = "#EA580C",
            TextPrimaryHex = "#FFFBEB",
            TextSecondaryHex = "#FDE68A",
            IsLightTheme = false
        });
        Assert.False(custom.IsBuiltIn);

        // Update custom theme
        custom.Name = "Özel Kehribar v2";
        await _themeRepo.UpdateAsync(custom);
        var fetched = await _themeRepo.GetByIdAsync(custom.Id);
        Assert.Equal("Özel Kehribar v2", fetched?.Name);

        // Delete custom theme
        Assert.True(await _themeRepo.DeleteAsync(custom.Id));
        Assert.Null(await _themeRepo.GetByIdAsync(custom.Id));
    }

    [Fact]
    public async Task SettingsViewModel_ManagesGeneralSettingsThemesFoldersAndTagsCrud()
    {
        bool appCallbackCalled = false;
        var settingsVm = new SettingsViewModel(
            _settingsRepo,
            _themeRepo,
            _folderRepo,
            _tagRepo,
            _factory.DatabasePath,
            () => { appCallbackCalled = true; return Task.CompletedTask; });

        await settingsVm.InitializeAsync();

        Assert.Equal(2, settingsVm.ViewModeOptions.Count);
        Assert.Equal(WorkspaceViewMode.SplitEditor, settingsVm.SelectedDefaultViewMode.Mode);
        Assert.DoesNotContain(settingsVm.ViewModeOptions, v => v.Label.Contains("Liste", StringComparison.OrdinalIgnoreCase));

        // 1. General Settings
        settingsVm.EditorFontSize = 16;
        settingsVm.SelectedFontFamily = "Cascadia Code";
        settingsVm.AutoSaveSeconds = 15;
        await settingsVm.SaveGeneralSettingsAsync();
        Assert.True(appCallbackCalled);
        Assert.Equal("16", await _settingsRepo.GetAsync("EditorFontSize"));
        Assert.Equal("Cascadia Code", await _settingsRepo.GetAsync("EditorFontFamily"));
        Assert.Equal("15000", await _settingsRepo.GetAsync("AutoSaveDelayMs"));

        // 2. Folder (Klasör) CRUD
        settingsVm.NewFolderCommand.Execute(null);
        settingsVm.FolderName = "Proje Arşivi";
        settingsVm.FolderColorHex = "#10B981";
        await settingsVm.SaveFolderAsync();
        Assert.Contains(settingsVm.Folders, f => f.Name == "Proje Arşivi");

        settingsVm.FolderName = "Proje Arşivi Güncel";
        await settingsVm.SaveFolderAsync();
        Assert.Contains(settingsVm.Folders, f => f.Name == "Proje Arşivi Güncel");

        await settingsVm.DeleteFolderAsync();
        Assert.DoesNotContain(settingsVm.Folders, f => f.Name == "Proje Arşivi Güncel");

        // 3. Tag CRUD
        settingsVm.NewTagCommand.Execute(null);
        settingsVm.TagName = "#sprint";
        settingsVm.TagColorHex = "#F59E0B";
        await settingsVm.SaveTagAsync();
        Assert.Contains(settingsVm.Tags, t => t.Name == "sprint");

        settingsVm.TagName = "sprint-v2";
        await settingsVm.SaveTagAsync();
        Assert.Contains(settingsVm.Tags, t => t.Name == "sprint-v2");

        await settingsVm.DeleteTagAsync();
        Assert.DoesNotContain(settingsVm.Tags, t => t.Name == "sprint-v2");
    }

    [Fact]
    public Task ThemeService_AppliesLightAndDarkThemesLiveInWpfResources() => WpfTestHost.RunAsync(async () =>
    {
        var themes = await _themeRepo.GetAllAsync();
        var lightTheme = themes.First(t => t.IsLightTheme);
        var darkTheme = themes.First(t => !t.IsLightTheme);

        ThemeService.ApplyTheme(lightTheme);
        var bgBrush = Assert.IsType<SolidColorBrush>(Application.Current.Resources["BgPrimaryBrush"]);
        Assert.Equal(Color.FromRgb(0xEE, 0xF2, 0xF7), bgBrush.Color);

        // Switch back to dark default theme so subsequent tests see standard dark palette
        ThemeService.ApplyTheme(darkTheme);
        bgBrush = Assert.IsType<SolidColorBrush>(Application.Current.Resources["BgPrimaryBrush"]);
        Assert.Equal(Color.FromRgb(0x0B, 0x10, 0x1D), bgBrush.Color);
    });

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
