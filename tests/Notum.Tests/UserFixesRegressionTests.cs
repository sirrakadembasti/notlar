using System.IO;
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
using Notum.App.Views.Dialogs;
using Xunit;

namespace Notum.Tests;

[Collection("WpfUi")]
public class UserFixesRegressionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public UserFixesRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumUserFixes_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "user_fixes.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);
    }

    private (MainViewModel Vm, AutoSaveService AutoSave, BackupService Backup, SettingsRepository SetRepo, ThemeRepository ThemeRepo, NotebookRepository NbRepo, TagRepository TagRepo, ExportService ExpService, MarkdownImportService MdImport) CreateServices()
    {
        var noteRepo = new NoteRepository(_factory);
        var nbRepo = new NotebookRepository(_factory);
        var tagRepo = new TagRepository(_factory);
        var remRepo = new ReminderRepository(_factory);
        var attRepo = new AttachmentRepository(_factory);
        var setRepo = new SettingsRepository(_factory);
        var themeRepo = new ThemeRepository(_factory);
        var templateRepo = new TemplateRepository(_factory);
        var autoSave = new AutoSaveService(10_000);
        var attService = new AttachmentService(_factory, attRepo);
        var expService = new ExportService(noteRepo, nbRepo, tagRepo, remRepo, setRepo, themeRepo);
        var backupService = new BackupService(_factory, expService, setRepo);
        var mdImport = new MarkdownImportService(noteRepo, nbRepo, tagRepo);
        var vm = new MainViewModel(
            noteRepo, nbRepo, tagRepo, remRepo, attRepo, setRepo, themeRepo,
            autoSave, attService, expService, new SyncTestDispatcher(),
            templateRepo, backupService, mdImport);

        return (vm, autoSave, backupService, setRepo, themeRepo, nbRepo, tagRepo, expService, mdImport);
    }

    [Fact] // Req 1: Editor has no Yaz/Böl/Oku switcher or preview viewer
    public Task NoteEditor_RemovesYazBolOkuModes_AndKeepsSingleEditor() => WpfTestHost.RunAsync(async () =>
    {
        var (vm, autoSave, backup, _, _, _, _, _, _) = CreateServices();
        try
        {
            await vm.InitializeAsync();
            await vm.CreateNewNoteAsync();

            var editorView = new NoteEditorView { DataContext = vm.Workspace.Editor };
            editorView.Measure(new Size(840, 680));
            editorView.Arrange(new Rect(0, 0, 840, 680));
            editorView.UpdateLayout();

            Assert.NotNull(editorView.FindName("EditorTextBox"));
            Assert.Null(editorView.FindName("MarkdownPreviewViewer"));

            var texts = FindVisualChildren<TextBlock>(editorView).Select(t => t.Text).ToList();
            Assert.DoesNotContain("Yaz", texts);
            Assert.DoesNotContain("Böl", texts);
            Assert.DoesNotContain("Oku", texts);
            Assert.Contains("Kaydet", texts);
        }
        finally
        {
            backup.Dispose();
            autoSave.Dispose();
        }
    });

    [Fact] // Req 2a: Select All toggles select -> deselect, and individual NoteCard checkbox clicks stay bound
    public Task BulkSelection_TogglesSelectAllAndDeselectAll_AndPreservesIndividualClicks() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var (vm, autoSave, backup, _, _, _, _, _, _) = CreateServices();
        var listView = new NoteListView { DataContext = vm.Workspace };
        var host = new Window
        {
            Width = 1040,
            Height = 760,
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            Content = listView
        };

        try
        {
            await vm.InitializeAsync();
            await vm.Workspace.SwitchViewModeCommand.ExecuteAsync("Card");
            host.Show();
            listView.UpdateLayout();

            vm.Workspace.ToggleMultiSelectModeCommand.Execute(null);
            Assert.True(vm.Workspace.IsMultiSelectMode);
            Assert.Equal("Tümünü Seç", vm.Workspace.SelectAllBulkButtonText);

            // First click selects all
            vm.Workspace.SelectAllNotesForBulkCommand.Execute(null);
            listView.UpdateLayout();
            Assert.Equal(vm.Workspace.Notes.Count, vm.Workspace.BulkSelectedCount);
            Assert.True(vm.Workspace.AreAllNotesBulkSelected);
            Assert.Equal("Seçimi Kaldır", vm.Workspace.SelectAllBulkButtonText);

            // Second click unchecks all
            vm.Workspace.SelectAllNotesForBulkCommand.Execute(null);
            listView.UpdateLayout();
            Assert.Equal(0, vm.Workspace.BulkSelectedCount);
            Assert.False(vm.Workspace.AreAllNotesBulkSelected);
            Assert.Equal("Tümünü Seç", vm.Workspace.SelectAllBulkButtonText);

            // Individual card checkbox click toggles single item without breaking OneWay CheckBox binding
            var firstCard = FindVisualChildren<NoteCard>(listView).First(c => c.IsVisible);
            var firstNote = Assert.IsType<Note>(firstCard.DataContext);
            firstCard.ToggleBulkSelectCommand!.Execute(firstNote);
            listView.UpdateLayout();
            Assert.True(firstCard.IsBulkSelected);

            // Clicking Select All while partially selected completes full selection, then second click clears all
            vm.Workspace.SelectAllNotesForBulkCommand.Execute(null);
            listView.UpdateLayout();
            Assert.Equal(vm.Workspace.Notes.Count, vm.Workspace.BulkSelectedCount);

            vm.Workspace.SelectAllNotesForBulkCommand.Execute(null);
            listView.UpdateLayout();
            Assert.Equal(0, vm.Workspace.BulkSelectedCount);
            Assert.False(firstCard.IsBulkSelected);
            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            host.Close();
            backup.Dispose();
            autoSave.Dispose();
        }
    });

    [Fact] // Compact single-row dashboard header: removes Notlar + folder dropdown from NoteListView, keeps Sidebar folder filter working
    public Task CompactDashboardHeader_AndSidebarFolderListing_WorkCleanly() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var (vm, autoSave, backup, setRepo, _, _, _, _, _) = CreateServices();
        var window = new Notum.App.MainWindow(vm, setRepo, _factory.DatabasePath)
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
            window.UpdateLayout();

            // NoteListView no longer renders "Notlar" section heading or FolderFilterComboBox (outside NoteEditorView back button)
            var listView = Assert.IsType<NoteListView>(window.FindName("WorkspaceView"));
            Assert.Null(listView.FindName("FolderFilterComboBox"));
            var listPane = Assert.IsType<Grid>(listView.FindName("ListPane"));
            var nonEditorTexts = FindVisualChildren<TextBlock>(listView)
                .Where(t => !IsDescendantOf<NoteEditorView>(t))
                .Select(t => t.Text)
                .ToList();
            Assert.DoesNotContain("Notlar", nonEditorTexts);
            Assert.NotNull(listPane);
            Assert.False(vm.Workspace.ShowContextualBar);

            // StatsHeaderView and quick actions (Şablonlar / Seç / ViewSwitcher) sit on one compact horizontal row
            var statsHeader = FindVisualChildren<StatsHeaderView>(window).Single();
            var templateBtn = FindVisualChildren<Button>(window)
                .First(b => Equals(b.Command, vm.Workspace.RequestTemplatePickerCommand));
            double headerBottom = statsHeader.TranslatePoint(new Point(0, statsHeader.ActualHeight), window).Y;
            double btnCenterY = templateBtn.TranslatePoint(new Point(0, templateBtn.ActualHeight / 2.0), window).Y;
            double headerTop = statsHeader.TranslatePoint(new Point(0, 0), window).Y;
            Assert.InRange(btnCenterY, headerTop - 2.0, headerBottom + 2.0);

            // Selecting a folder in Sidebar lists matching notes cleanly (and clears stale tag filters)
            vm.Workspace.ActiveTagFilter = "olmayan-etiket";
            var isFolder = vm.Sidebar.Notebooks.First(n => n.Name == "İş");
            vm.Sidebar.SelectNotebookCommand.Execute(isFolder);
            await Task.Delay(60);

            Assert.Equal(NavigationFilter.Notebook, vm.Sidebar.ActiveFilter);
            Assert.Equal(isFolder.Id, vm.Sidebar.SelectedNotebook?.Id);
            Assert.Null(vm.Workspace.ActiveTagFilter);
            Assert.NotEmpty(vm.Workspace.Notes);
            Assert.All(vm.Workspace.Notes, n => Assert.Equal("İş", n.NotebookName));
            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            window.Close();
            backup.Dispose();
            autoSave.Dispose();
        }
    });

    [Fact] // Per-note lock supports optional password hint, copies on duplicate, clears on unlock, and PasswordDialog binds with 0 errors
    public Task PerNoteLock_PasswordHint_PersistsDisplaysAndClears() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var (vm, autoSave, backup, _, _, _, _, _, _) = CreateServices();
        var noteRepo = new NoteRepository(_factory);
        try
        {
            await vm.InitializeAsync();
            await vm.CreateNewNoteAsync();
            vm.Workspace.Editor.Title = "Gizli Not İpuçlu";
            vm.Workspace.Editor.Content = "Çok gizli içerik";
            await vm.SaveActiveNoteAsync();
            var noteId = vm.Workspace.Editor.CurrentNote!.Id;

            await vm.Workspace.Editor.LockWithPasswordAsync("KasaPass123", "Kedimin ilk adı");
            Assert.True(vm.Workspace.Editor.IsLockedAndSealed);
            Assert.True(vm.Workspace.Editor.HasNoteLockHint);
            Assert.Equal("Kedimin ilk adı", vm.Workspace.Editor.NoteLockHint);

            var reloaded = await noteRepo.GetByIdAsync(noteId);
            Assert.Equal("Kedimin ilk adı", reloaded?.LockHint);

            // Unlock prompt passes existing hint to PasswordDialog
            string? capturedHint = null;
            vm.Workspace.Editor.RequestPasswordWithHintInput = (_, _, existingHint) =>
            {
                capturedHint = existingHint;
                return ("KasaPass123", null);
            };
            await vm.Workspace.Editor.UnlockSessionCommand.ExecuteAsync(null);
            Assert.Equal("Kedimin ilk adı", capturedHint);
            Assert.True(vm.Workspace.Editor.IsNoteUnlockedInSession);
            Assert.False(vm.Workspace.Editor.HasNoteLockHint);

            // Duplicate preserves LockHint
            var copy = await noteRepo.DuplicateAsync(noteId);
            Assert.Equal("Kedimin ilk adı", copy.LockHint);

            // Permanent unlock clears LockHint
            Assert.True(await vm.Workspace.Editor.RemoveLockWithPasswordAsync("KasaPass123"));
            var afterRemove = await noteRepo.GetByIdAsync(noteId);
            Assert.False(afterRemove!.IsLocked);
            Assert.Null(afterRemove.LockHint);
            Assert.Empty(vm.Workspace.Editor.NoteLockHint);

            // PasswordDialog renders both creation (HintInputPanel visible) & unlock (ExistingHintBanner visible) with 0 errors
            var createDlg = new PasswordDialog("Notu Şifrele", requireConfirmation: true);
            createDlg.Measure(new Size(420, 420));
            createDlg.Arrange(new Rect(0, 0, 420, 420));
            createDlg.UpdateLayout();
            var hintPanel = Assert.IsType<StackPanel>(createDlg.FindName("HintInputPanel"));
            Assert.Equal(Visibility.Visible, hintPanel.Visibility);

            var unlockDlg = new PasswordDialog("Kilidi Aç", requireConfirmation: false, existingHint: "Kedimin ilk adı");
            unlockDlg.Measure(new Size(420, 360));
            unlockDlg.Arrange(new Rect(0, 0, 420, 360));
            unlockDlg.UpdateLayout();
            var hintBanner = Assert.IsType<Border>(unlockDlg.FindName("ExistingHintBanner"));
            var hintBannerText = Assert.IsType<TextBlock>(unlockDlg.FindName("ExistingHintText"));
            Assert.Equal(Visibility.Visible, hintBanner.Visibility);
            Assert.Contains("Kedimin ilk adı", hintBannerText.Text);

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            backup.Dispose();
            autoSave.Dispose();
        }
    });

    [Fact] // Req 3 & Req 4: Sidebar removes Yedekle/Dışa Aktar, MinimizeToTray defaults true, Settings Tab 4 handles all backup/export
    public Task SettingsBackupExportTab_AndMinimizeToTrayDefault_WorkEndToEnd() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var (vm, autoSave, backup, setRepo, themeRepo, nbRepo, tagRepo, expService, mdImport) = CreateServices();
        try
        {
            // BUG-12: v3->v4 migration preserves explicit user preference ("false") and defaults missing key to "true"
            var legacyDir = Path.Combine(_tempDir, "legacy_v3");
            Directory.CreateDirectory(legacyDir);
            var legacyFactory = new SqliteConnectionFactory(Path.Combine(legacyDir, "legacy.db"));
            new DatabaseInitializer(legacyFactory).Initialize(seedIfEmpty: true);
            await new SettingsRepository(legacyFactory).SetAsync("MinimizeToTray", "false");
            using (var conn = legacyFactory.CreateConnection())
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA user_version = 3;";
                cmd.ExecuteNonQuery();
            }
            new DatabaseInitializer(legacyFactory).Initialize(seedIfEmpty: true);
            Assert.Equal("false", await new SettingsRepository(legacyFactory).GetAsync("MinimizeToTray"));

            using (var conn = legacyFactory.CreateConnection())
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM AppSettings WHERE Key = 'MinimizeToTray'; PRAGMA user_version = 3;";
                cmd.ExecuteNonQuery();
            }
            new DatabaseInitializer(legacyFactory).Initialize(seedIfEmpty: true);
            Assert.Equal("true", await new SettingsRepository(legacyFactory).GetAsync("MinimizeToTray"));

            await vm.InitializeAsync();
            Assert.True(vm.MinimizeToTray);

            // Sidebar no longer shows Yedekle / Dışa Aktar button
            var sidebarView = new SidebarView { DataContext = vm.Sidebar };
            sidebarView.Measure(new Size(264, 700));
            sidebarView.Arrange(new Rect(0, 0, 264, 700));
            sidebarView.UpdateLayout();
            var sidebarTexts = FindVisualChildren<TextBlock>(sidebarView).Select(t => t.Text).ToList();
            Assert.DoesNotContain("Yedekle / Dışa Aktar", sidebarTexts);

            // SettingsViewModel manages Export/Import & Scheduled Backup in Tab 4
            var mdOut = Path.Combine(_tempDir, "settings_export.md");
            var pdfOut = Path.Combine(_tempDir, "settings_export.pdf");
            var jsonOut = Path.Combine(_tempDir, "settings_export.json");
            var zipOut = Path.Combine(_tempDir, "settings_export.zip");

            var settingsVm = new SettingsViewModel(
                setRepo, themeRepo, nbRepo, tagRepo, _factory.DatabasePath,
                async () => { await vm.LoadSettingsAsync(); await vm.RefreshAllAsync(false); },
                backup, expService, mdImport, vm.Workspace.Notes.FirstOrDefault(), () => vm.LockDashboard());

            await settingsVm.InitializeAsync();
            Assert.True(settingsVm.MinimizeToTray);

            settingsVm.PickSaveFileAction = (filter, _) =>
            {
                if (filter.Contains("*.md")) return mdOut;
                if (filter.Contains("*.pdf")) return pdfOut;
                if (filter.Contains("*.json")) return jsonOut;
                if (filter.Contains("*.zip")) return zipOut;
                return null;
            };

            await settingsVm.ExportMarkdownCommand.ExecuteAsync(null);
            await settingsVm.ExportPdfCommand.ExecuteAsync(null);
            await settingsVm.ExportJsonCommand.ExecuteAsync(null);
            await settingsVm.ExportZipCommand.ExecuteAsync(null);

            Assert.True(File.Exists(mdOut));
            Assert.True(File.Exists(pdfOut));
            Assert.True(File.Exists(jsonOut));
            Assert.True(File.Exists(zipOut));

            settingsVm.AutoBackupEnabled = true;
            settingsVm.AutoBackupIntervalHours = 12;
            settingsVm.AutoBackupFolder = Path.Combine(_tempDir, "ScheduledCloud");
            await settingsVm.SaveBackupSettingsCommand.ExecuteAsync(null);
            Assert.Equal("true", await setRepo.GetAsync("AutoBackupEnabled"));
            Assert.Equal("12", await setRepo.GetAsync("AutoBackupIntervalHours"));

            var settingsDlg = new SettingsDialog(settingsVm);
            settingsVm.SelectedTabIndex = 4;
            settingsDlg.Measure(new Size(880, 620));
            settingsDlg.Arrange(new Rect(0, 0, 880, 620));
            settingsDlg.UpdateLayout();

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            backup.Dispose();
            autoSave.Dispose();
        }
    });

    [Fact] // Req 5: Dashboard lock lifecycle (enable, lock, wrong/right pass, change pass, startup & tray lock, remove lock)
    public Task DashboardLock_FullLifecycle_ProtectsWorkspaceAndRendersCleanly() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var (vm, autoSave, backup, setRepo, themeRepo, nbRepo, tagRepo, expService, mdImport) = CreateServices();
        var window = new Notum.App.MainWindow(vm, setRepo, _factory.DatabasePath)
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
            Assert.False(vm.IsDashboardLockEnabled);
            Assert.False(vm.IsDashboardLocked);

            var settingsVm = new SettingsViewModel(
                setRepo, themeRepo, nbRepo, tagRepo, _factory.DatabasePath,
                () => vm.LoadSettingsAsync(), backup, expService, mdImport, null, () => vm.LockDashboard());
            await settingsVm.InitializeAsync();

            // Enable Dashboard Lock with optional password hint
            Assert.False(await settingsVm.EnableDashboardLockAsync("123", "123")); // too short
            Assert.False(await settingsVm.EnableDashboardLockAsync("1234", "9999")); // mismatch
            Assert.True(await settingsVm.EnableDashboardLockAsync("GizliDash123", "GizliDash123", "Doğum yılı + plaka"));
            Assert.True(vm.IsDashboardLockEnabled);
            Assert.True(vm.HasDashboardLockHint);
            Assert.Equal("Doğum yılı + plaka", vm.DashboardLockHint);

            // Lock Now hides body & blocks command palette
            settingsVm.LockDashboardNowCommand.Execute(null);
            Assert.True(vm.IsDashboardLocked);
            await vm.ToggleCommandPaletteCommand.ExecuteAsync(null);
            Assert.False(vm.IsCommandPaletteOpen);

            // MainWindow shows DashboardLockOverlay with hint + irreversible data-loss warning cleanly
            window.Show();
            window.UpdateLayout();
            var lockOverlay = Assert.IsType<Grid>(window.FindName("DashboardLockOverlay"));
            Assert.Equal(Visibility.Visible, lockOverlay.Visibility);
            var overlayTexts = FindVisualChildren<TextBlock>(lockOverlay).Select(t => t.Text).ToList();
            Assert.Contains(overlayTexts, t => t.Contains("Doğum yılı + plaka"));
            Assert.Contains(overlayTexts, t => t.Contains("arayüz gizlilik kilididir", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(overlayTexts, t => t.Contains("diskte şifrelemez", StringComparison.OrdinalIgnoreCase));

            // Wrong password rejected; correct password unlocks
            Assert.False(vm.TryUnlockDashboard("Yanlis"));
            Assert.False(string.IsNullOrWhiteSpace(vm.DashboardUnlockError));
            Assert.True(vm.TryUnlockDashboard("GizliDash123"));
            Assert.False(vm.IsDashboardLocked);
            window.UpdateLayout();
            Assert.Equal(Visibility.Collapsed, lockOverlay.Visibility);

            // Tray restore relocks when enabled
            vm.DashboardLockOnTrayRestore = true;
            vm.OnRestoredFromTray();
            Assert.True(vm.IsDashboardLocked);
            Assert.True(vm.TryUnlockDashboard("GizliDash123"));

            // Change password + hint
            Assert.True(await settingsVm.ChangeDashboardLockPasswordAsync("GizliDash123", "YeniDash456", "YeniDash456", "Güncel ipucu"));
            Assert.Equal("Güncel ipucu", vm.DashboardLockHint);
            vm.LockDashboard();
            Assert.False(vm.TryUnlockDashboard("GizliDash123"));
            Assert.True(vm.TryUnlockDashboard("YeniDash456"));

            // Fresh instance with Startup lock starts locked automatically with hint loaded
            var vm2 = CreateServices();
            try
            {
                await vm2.Vm.InitializeAsync();
                Assert.True(vm2.Vm.IsDashboardLockEnabled);
                Assert.True(vm2.Vm.IsDashboardLocked);
                Assert.Equal("Güncel ipucu", vm2.Vm.DashboardLockHint);
            }
            finally
            {
                vm2.Backup.Dispose();
                vm2.AutoSave.Dispose();
            }

            // Verify Settings Tab 5 shows irreversible warning notice & 0 binding errors, then disable lock
            var settingsDlg = new SettingsDialog(settingsVm)
            {
                Left = -20000,
                Top = -20000,
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual
            };
            try
            {
                settingsVm.SelectedTabIndex = 5;
                settingsDlg.Show();
                settingsDlg.UpdateLayout();
                var tabTexts = FindVisualChildren<TextBlock>(settingsDlg).Select(t => t.Text).ToList();
                Assert.Contains(tabTexts, t => t.Contains("diskte şifrelemez", StringComparison.OrdinalIgnoreCase));
                Assert.Contains(tabTexts, t => t.Contains("Gizlilik Kasası", StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                settingsDlg.Close();
            }

            Assert.True(await settingsVm.DisableDashboardLockAsync("YeniDash456"));
            Assert.False(vm.IsDashboardLockEnabled);
            Assert.False(vm.IsDashboardLocked);
            Assert.Equal(string.Empty, vm.DashboardLockHint);

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            window.Close();
            backup.Dispose();
            autoSave.Dispose();
        }
    });

    [Fact] // Req 6: Taskbar icon asset exists, is valid multi-size ICO, and loads onto MainWindow.Icon
    public Task ApplicationIcon_ExistsAndLoadsOntoMainWindow() => WpfTestHost.RunAsync(async () =>
    {
        var repoRoot = FindRepoRoot();
        var icoPath = Path.Combine(repoRoot, "src", "Notum.App", "Assets", "notum.ico");
        Assert.True(File.Exists(icoPath), $"Icon file missing at {icoPath}");

        var bytes = await File.ReadAllBytesAsync(icoPath);
        Assert.True(bytes.Length > 1000);
        // ICO header: Reserved=0, Type=1, Count>=4
        Assert.Equal(0, bytes[0]);
        Assert.Equal(0, bytes[1]);
        Assert.Equal(1, bytes[2]);
        Assert.Equal(0, bytes[3]);
        Assert.True(bytes[4] >= 4);

        var (vm, autoSave, backup, setRepo, _, _, _, _, _) = CreateServices();
        var window = new Notum.App.MainWindow(vm, setRepo, _factory.DatabasePath)
        {
            Left = -20000,
            Top = -20000,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual
        };

        try
        {
            Assert.NotNull(window.Icon);
        }
        finally
        {
            window.Close();
            backup.Dispose();
            autoSave.Dispose();
        }
    });

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Notum.csproj"))
                || Directory.Exists(Path.Combine(dir.FullName, "src", "Notum.App")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private sealed class SyncTestDispatcher : IDispatcherService
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action)
        {
            action();
            return Task.CompletedTask;
        }
        public Task InvokeAsync(Func<Task> asyncAction) => asyncAction();
    }

    private static bool IsDescendantOf<TAncestor>(DependencyObject node) where TAncestor : DependencyObject
    {
        DependencyObject? current = node;
        while (current is not null)
        {
            if (current is TAncestor) return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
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
