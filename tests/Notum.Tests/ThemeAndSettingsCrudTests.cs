using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Notum.App.Controls;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views;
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
    public async Task ThemeRepository_Seeds8BuiltInThemes_AndSupportsCustomCrudWithDeleteProtection()
    {
        var all = await _themeRepo.GetAllAsync();
        Assert.Equal(8, all.Count);
        Assert.Contains(all, t => t.Name == "Gece Modu" && t.IsBuiltIn && !t.IsLightTheme);
        Assert.Contains(all, t => t.Name == "Gündüz Modu" && t.IsBuiltIn && t.IsLightTheme);
        Assert.Contains(all, t => t.Name == "Sıcak Kağıt" && t.IsBuiltIn && t.IsLightTheme);
        Assert.Contains(all, t => t.Name == "Zümrüt Orman" && t.IsBuiltIn && !t.IsLightTheme);
        Assert.Contains(all, t => t.Name == "Nord" && t.IsBuiltIn && !t.IsLightTheme);
        Assert.Contains(all, t => t.Name == "Catppuccin Mocha" && t.IsBuiltIn && !t.IsLightTheme);
        Assert.Contains(all, t => t.Name == "Kızıl Gece" && t.IsBuiltIn && !t.IsLightTheme);
        Assert.Contains(all, t => t.Name == "Saf Minimal" && t.IsBuiltIn && t.IsLightTheme);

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
    public async Task AllBuiltInThemes_MeetWcagAaContrast_AcrossSurfacesAndButtons()
    {
        const double minimumAaRatio = 4.5;
        var themes = await _themeRepo.GetAllAsync();

        foreach (var theme in themes)
        {
            Assert.True(
                ThemeService.CalculateContrastRatio(theme.TextPrimaryHex, theme.BgPrimaryHex) >= minimumAaRatio,
                $"{theme.Name}: TextPrimary/BgPrimary contrast < 4.5");
            Assert.True(
                ThemeService.CalculateContrastRatio(theme.TextPrimaryHex, theme.BgPanelHex) >= minimumAaRatio,
                $"{theme.Name}: TextPrimary/BgPanel contrast < 4.5");
            Assert.True(
                ThemeService.CalculateContrastRatio(theme.TextPrimaryHex, theme.BgSurfaceHex) >= minimumAaRatio,
                $"{theme.Name}: TextPrimary/BgSurface contrast < 4.5");
            Assert.True(
                ThemeService.CalculateContrastRatio(theme.TextSecondaryHex, theme.BgPrimaryHex) >= minimumAaRatio,
                $"{theme.Name}: TextSecondary/BgPrimary contrast < 4.5");

            var accentBg = ThemeService.ParseColorSafe(theme.AccentPrimaryHex, Colors.Blue);
            var accentFg = ThemeService.PickBestContrastForeground(accentBg);
            Assert.True(
                ThemeService.CalculateContrastRatio(accentFg, accentBg) >= minimumAaRatio,
                $"{theme.Name}: AccentForeground/AccentPrimary contrast < 4.5");
        }
    }

    [Fact]
    public void AllAppXamlFiles_UseDynamicResourceForBrushes_NeverStaticResource()
    {
        var repoRoot = FindRepoRoot();
        var appDir = Path.Combine(repoRoot, "src", "Notum.App");
        var xamlFiles = Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.EndsWith("Colors.xaml", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(xamlFiles);

        var staticBrushRegex = new Regex(@"\{StaticResource\s+[A-Za-z0-9_]*Brush\}", RegexOptions.Compiled);
        foreach (var file in xamlFiles)
        {
            var content = File.ReadAllText(file);
            var matches = staticBrushRegex.Matches(content);
            Assert.True(matches.Count == 0,
                $"File '{Path.GetRelativePath(appDir, file)}' contains StaticResource brush reference(s): {string.Join(", ", matches.Select(m => m.Value))}");
        }
    }

    [Fact]
    public void AllAppXamlFiles_AvoidHardcodedBrushHexColors()
    {
        var repoRoot = FindRepoRoot();
        var appDir = Path.Combine(repoRoot, "src", "Notum.App");
        var xamlFiles = Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.EndsWith("Colors.xaml", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var hexColorRegex = new Regex(@"#[0-9A-Fa-f]{6,8}", RegexOptions.Compiled);
        foreach (var file in xamlFiles)
        {
            var nonShadowLines = File.ReadAllLines(file)
                .Where(line => !line.Contains("DropShadowEffect", StringComparison.Ordinal))
                .ToList();
            var content = string.Join(Environment.NewLine, nonShadowLines);
            var matches = hexColorRegex.Matches(content);
            Assert.True(matches.Count == 0,
                $"File '{Path.GetRelativePath(appDir, file)}' contains hardcoded hex color(s): {string.Join(", ", matches.Select(m => m.Value))}");
        }
    }

    [Fact]
    public async Task EnsureReadableForeground_GuaranteesWcagAaContrast_AcrossAllThemesAndPaletteColors()
    {
        var themes = await _themeRepo.GetAllAsync();
        string[] paletteHexes = ["#3B82F6", "#8B5CF6", "#10B981", "#F59E0B", "#EC4899", "#06B6D4", "#EF4444", "#14B8A6"];

        foreach (var theme in themes)
        {
            var surface = ThemeService.ParseColorSafe(theme.BgSurfaceHex, Colors.Black);
            foreach (var hex in paletteHexes)
            {
                var raw = ThemeService.ParseColorSafe(hex, Colors.CornflowerBlue);
                var readable = ThemeService.EnsureReadableForeground(raw, surface, 4.5);
                double contrast = ThemeService.CalculateContrastRatio(readable, surface);
                Assert.True(contrast >= 4.5,
                    $"{theme.Name} / {hex}: readable color {readable} contrast on surface {surface} was {contrast:F2} < 4.5");
            }
        }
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
        Assert.Equal(3, settingsVm.MaxAttachmentSizeMb);
        settingsVm.EditorFontSize = 16;
        settingsVm.SelectedFontFamily = "Cascadia Code";
        settingsVm.AutoSaveSeconds = 15;
        settingsVm.MaxAttachmentSizeMb = 10;
        await settingsVm.SaveGeneralSettingsAsync();
        Assert.True(appCallbackCalled);
        Assert.Equal("16", await _settingsRepo.GetAsync("EditorFontSize"));
        Assert.Equal("Cascadia Code", await _settingsRepo.GetAsync("EditorFontFamily"));
        Assert.Equal("15000", await _settingsRepo.GetAsync("AutoSaveDelayMs"));
        Assert.Equal("10", await _settingsRepo.GetAsync("MaxAttachmentSizeMb"));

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
    public async Task ThemeProtection_PreventsBuiltInOverwrite_ValidatesHex_AndSupportsDuplicate()
    {
        var settingsVm = new SettingsViewModel(
            _settingsRepo,
            _themeRepo,
            _folderRepo,
            _tagRepo,
            _factory.DatabasePath,
            () => Task.CompletedTask);

        await settingsVm.InitializeAsync();

        var builtIn = settingsVm.Themes.First(t => t.IsBuiltIn);
        settingsVm.SelectedTheme = builtIn;
        Assert.True(settingsVm.IsEditingBuiltInTheme);
        Assert.False(settingsVm.CanSaveSelectedTheme);
        Assert.True(settingsVm.CanDuplicateSelectedTheme);

        // Attempting to save over built-in theme must fail without modifying DB
        string originalName = builtIn.Name;
        settingsVm.ThemeName = "Üzerine Yazılan";
        await settingsVm.SaveThemeAsync();
        Assert.True(settingsVm.IsErrorMessage);
        Assert.Equal(originalName, (await _themeRepo.GetByIdAsync(builtIn.Id))?.Name);

        // Repository layer also refuses built-in updates
        builtIn.Name = "RepoBypass";
        Assert.False(await _themeRepo.UpdateAsync(builtIn));
        Assert.Equal(originalName, (await _themeRepo.GetByIdAsync(builtIn.Id))?.Name);

        // Duplicate built-in theme -> creates new editable custom theme
        settingsVm.SelectedTheme = settingsVm.Themes.First(t => t.Id == builtIn.Id);
        settingsVm.DuplicateSelectedThemeCommand.Execute(null);
        Assert.Equal(0, settingsVm.EditingThemeId);
        Assert.False(settingsVm.IsEditingBuiltInTheme);

        // Invalid hex must be rejected cleanly
        settingsVm.BgPrimaryHex = "NOT_A_COLOR";
        await settingsVm.SaveThemeAsync();
        Assert.True(settingsVm.IsErrorMessage);

        // Valid hex (normalized) saves as custom theme
        settingsVm.BgPrimaryHex = "111827";
        await settingsVm.SaveThemeAsync();
        Assert.False(settingsVm.IsErrorMessage);
        Assert.True(settingsVm.EditingThemeId > 0);
        Assert.Equal("#111827", settingsVm.BgPrimaryHex);
    }

    [Fact]
    public async Task SettingsViewModel_DeleteCommands_RespectConfirmActionHook()
    {
        var settingsVm = new SettingsViewModel(
            _settingsRepo,
            _themeRepo,
            _folderRepo,
            _tagRepo,
            _factory.DatabasePath,
            () => Task.CompletedTask);

        await settingsVm.InitializeAsync();
        settingsVm.NewFolderCommand.Execute(null);
        settingsVm.FolderName = "Korumalı Klasör";
        await settingsVm.SaveFolderAsync();

        settingsVm.NewTagCommand.Execute(null);
        settingsVm.TagName = "korumalı-etiket";
        await settingsVm.SaveTagAsync();

        settingsVm.ConfirmAction = (_, _) => false;
        await settingsVm.DeleteFolderAsync();
        await settingsVm.DeleteTagAsync();

        Assert.Contains(settingsVm.Folders, f => f.Name == "Korumalı Klasör");
        Assert.Contains(settingsVm.Tags, t => t.Name == "korumalı-etiket");

        settingsVm.ConfirmAction = (_, _) => true;
        await settingsVm.DeleteFolderAsync();
        await settingsVm.DeleteTagAsync();

        Assert.DoesNotContain(settingsVm.Folders, f => f.Name == "Korumalı Klasör");
        Assert.DoesNotContain(settingsVm.Tags, t => t.Name == "korumalı-etiket");
    }

    [Fact]
    public Task ThemeService_UpdatesEveryLiveElementInMainWindow_AcrossAll8Themes() => WpfTestHost.RunAsync(async () =>
    {
        var themes = await _themeRepo.GetAllAsync();
        Assert.Equal(8, themes.Count);

        var noteRepo = new NoteRepository(_factory);
        var remRepo = new ReminderRepository(_factory);
        var attRepo = new AttachmentRepository(_factory);
        var autoSave = new AutoSaveService(10_000);
        var attService = new AttachmentService(_factory, attRepo);
        var expService = new ExportService(noteRepo, _folderRepo, _tagRepo, remRepo, _settingsRepo);
        var vm = new MainViewModel(noteRepo, _folderRepo, _tagRepo, remRepo, attRepo, _settingsRepo, _themeRepo, autoSave, attService, expService);

        var window = new Notum.App.MainWindow(vm, _settingsRepo, _factory.DatabasePath)
        {
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };

        try
        {
            await vm.InitializeAsync();
            window.Show();
            await Task.Delay(80);
            window.UpdateLayout();

            var aurora = FindVisualChildren<AuroraBackground>(window).Single();
            var auroraGrid = Assert.IsType<Grid>(aurora.FindName("AuroraRootGrid"));
            var titleBar = Assert.IsType<Border>(window.FindName("TitleBarBorder"));
            var sidebar = Assert.IsType<SidebarView>(window.FindName("LeftSidebar"));
            var sidebarBorder = Assert.IsType<Border>(sidebar.FindName("SidebarRootBorder"));
            var newNoteBtn = Assert.IsType<Button>(sidebar.FindName("SidebarTopButton"));
            var editorView = FindVisualChildren<NoteEditorView>(window).Single();
            var editorBorder = Assert.IsType<Border>(editorView.FindName("EditorRootBorder"));

            // Pick an unselected NoteCard to verify surface background updates live too
            var card = FindVisualChildren<NoteCard>(window).Where(c => c.IsVisible && !c.IsSelected).First();
            var cardRoot = Assert.IsType<Border>(card.FindName("CardRoot"));

            foreach (var theme in themes)
            {
                ThemeService.ApplyTheme(theme);
                window.UpdateLayout();

                var expPrimary = ThemeService.ParseColorSafe(theme.BgPrimaryHex, Colors.Black);
                var expPanel = ThemeService.ParseColorSafe(theme.BgPanelHex, Colors.Black);
                var expSurface = ThemeService.ParseColorSafe(theme.BgSurfaceHex, Colors.Black);
                var expAccent1 = ThemeService.ParseColorSafe(theme.AccentPrimaryHex, Colors.Blue);
                var expAccent2 = ThemeService.ParseColorSafe(theme.AccentSecondaryHex, Colors.Purple);
                var expAccentFg = ThemeService.PickBestContrastForeground(expAccent1);

                var actualAurora = Assert.IsType<SolidColorBrush>(auroraGrid.Background).Color;
                Assert.Equal(expPrimary, actualAurora);

                var actualTitleBar = Assert.IsType<SolidColorBrush>(titleBar.Background).Color;
                AssertSameRgb(expPanel, actualTitleBar, $"{theme.Name} TitleBar");

                var actualSidebar = Assert.IsType<SolidColorBrush>(sidebarBorder.Background).Color;
                AssertSameRgb(expPanel, actualSidebar, $"{theme.Name} Sidebar");

                var actualEditor = Assert.IsType<SolidColorBrush>(editorBorder.Background).Color;
                AssertSameRgb(expSurface, actualEditor, $"{theme.Name} Editor");

                var actualCard = Assert.IsType<SolidColorBrush>(cardRoot.Background).Color;
                AssertSameRgb(expSurface, actualCard, $"{theme.Name} NoteCard");

                var actualBtnGrad = Assert.IsType<LinearGradientBrush>(newNoteBtn.Background);
                Assert.Equal(expAccent1, actualBtnGrad.GradientStops[0].Color);
                Assert.Equal(expAccent2, actualBtnGrad.GradientStops[^1].Color);

                var actualBtnFg = Assert.IsType<SolidColorBrush>(newNoteBtn.Foreground).Color;
                Assert.Equal(expAccentFg, actualBtnFg);
            }

            // Switch back to default dark theme (Gece Modu)
            ThemeService.ApplyTheme(themes[0]);
            window.UpdateLayout();
        }
        finally
        {
            window.Close();
            autoSave.Dispose();
        }
    });

    private static void AssertSameRgb(Color expected, Color actual, string context)
    {
        Assert.True(expected.R == actual.R && expected.G == actual.G && expected.B == actual.B,
            $"{context}: Expected RGB({expected.R},{expected.G},{expected.B}) but got RGB({actual.R},{actual.G},{actual.B}).");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Notum.csproj")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Notum.csproj repository root.");
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }
            foreach (var desc in FindVisualChildren<T>(child))
            {
                yield return desc;
            }
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
