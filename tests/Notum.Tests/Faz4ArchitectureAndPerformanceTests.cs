using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views;
using Xunit;

namespace Notum.Tests;

public class Faz4ArchitectureAndPerformanceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly TagRepository _tagRepo;
    private readonly NoteRepository _noteRepo;
    private readonly NotebookRepository _notebookRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly SettingsRepository _settingsRepo;
    private readonly ThemeRepository _themeRepo;
    private readonly AttachmentRepository _attachmentRepo;
    private readonly TemplateRepository _templateRepo;
    private readonly ExportService _exportService;
    private readonly DatabaseMaintenanceService _maintenanceService;

    public Faz4ArchitectureAndPerformanceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumFaz4Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "faz4.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _tagRepo = new TagRepository(_factory);
        _noteRepo = new NoteRepository(_factory, _tagRepo);
        _notebookRepo = new NotebookRepository(_factory);
        _reminderRepo = new ReminderRepository(_factory);
        _settingsRepo = new SettingsRepository(_factory);
        _themeRepo = new ThemeRepository(_factory);
        _attachmentRepo = new AttachmentRepository(_factory);
        _templateRepo = new TemplateRepository(_factory);
        _exportService = new ExportService(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _settingsRepo, _themeRepo, _attachmentRepo, _templateRepo, _factory);
        _maintenanceService = new DatabaseMaintenanceService(_factory);
    }

    [Fact] // ARC-01
    public async Task BulkNoteOperationsService_And_DashboardLockCoordinator_WorkIndependently()
    {
        var nb = await _notebookRepo.CreateAsync("Toplu Klasör", "#10B981");
        var n1 = await _noteRepo.CreateAsync("Toplu 1", "İçerik 1");
        var n2 = await _noteRepo.CreateAsync("Toplu 2", "İçerik 2");

        var bulk = new BulkNoteOperationsService(_noteRepo, _tagRepo, _exportService);
        await bulk.MoveNotesAsync([n1.Id, n2.Id], nb.Id);
        await bulk.AddTagToNotesAsync([n1.Id, n2.Id], "toplu");

        var updated1 = await _noteRepo.GetByIdAsync(n1.Id);
        Assert.Equal(nb.Id, updated1!.NotebookId);
        Assert.Contains(updated1.Tags, t => t.Name == "toplu");

        var mdPath = Path.Combine(_tempDir, "bulk.md");
        int exported = await bulk.ExportNotesToMarkdownAsync([n1.Id, n2.Id], mdPath);
        Assert.Equal(2, exported);
        Assert.True(File.Exists(mdPath));

        await bulk.ArchiveNotesAsync([n1.Id]);
        Assert.True((await _noteRepo.GetByIdAsync(n1.Id))!.IsArchived);

        await bulk.SoftDeleteNotesAsync([n2.Id]);
        Assert.True((await _noteRepo.GetByIdAsync(n2.Id))!.IsDeleted);

        // DashboardLockCoordinator
        var (salt, hash) = NoteEncryptionService.CreatePasswordHash("VaultPass!99");
        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["DashboardLockEnabled"] = "true",
            ["DashboardLockSalt"] = salt,
            ["DashboardLockHash"] = hash,
            ["DashboardLockHint"] = "Test ipucu",
            ["DashboardLockOnStartup"] = "true",
            ["DashboardLockOnTrayRestore"] = "true"
        });

        var coordinator = new DashboardLockCoordinator(_settingsRepo);
        await coordinator.ReloadSettingsAsync(applyStartupLock: true);
        Assert.True(coordinator.IsEnabled);
        Assert.True(coordinator.IsLocked);
        Assert.Equal("Test ipucu", coordinator.Hint);

        Assert.False(coordinator.TryUnlock("yanlis", out var err));
        Assert.NotEmpty(err);
        Assert.True(coordinator.TryUnlock("VaultPass!99", out var okErr));
        Assert.Empty(okErr);
        Assert.False(coordinator.IsLocked);

        Assert.True(coordinator.ApplyTrayRestorePolicy());
        Assert.True(coordinator.IsLocked);
    }

    [Fact] // ARC-02
    public async Task IndexedNoteLinks_AsyncConnection_And_DebouncedEditorAnalysis()
    {
        // 1. Async connection supports Turkish extensions
        await using (var conn = await _factory.CreateConnectionAsync())
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT TR_CONTAINS('İstanbul Üniversitesi', 'istanbul');";
            Assert.Equal(1L, Convert.ToInt64(await cmd.ExecuteScalarAsync()));
        }

        // 2. NoteLinks indexed backlinks & FindByTitleAsync
        var target = await _noteRepo.CreateAsync("Mimari Rehber", "Ana hedef");
        var source = await _noteRepo.CreateAsync("Kaynak Not", "Bkz: [[Mimari Rehber]] ve [[Olmayan]]");

        var foundTarget = await _noteRepo.FindByTitleAsync("mimari rehber");
        Assert.NotNull(foundTarget);
        Assert.Equal(target.Id, foundTarget!.Id);

        var backlinks = await WikiLinkService.FindBacklinksAsync(_noteRepo, target);
        Assert.Contains(backlinks, b => b.Id == source.Id);

        // Lock source -> backlink must disappear
        var (payload, salt, hash) = NoteEncryptionService.Encrypt(source.Content, "Secret!123");
        await _noteRepo.LockNoteAsync(source.Id, payload, salt, hash);
        var backlinksAfterLock = await WikiLinkService.FindBacklinksAsync(_noteRepo, target);
        Assert.DoesNotContain(backlinksAfterLock, b => b.Id == source.Id);

        // Unlock source -> backlink must return
        await _noteRepo.UnlockNotePersistentlyAsync(source.Id, "Bkz: [[Mimari Rehber]]");
        var backlinksAfterUnlock = await WikiLinkService.FindBacklinksAsync(_noteRepo, target);
        Assert.Contains(backlinksAfterUnlock, b => b.Id == source.Id);

        // 3. Debounced content analysis in NoteEditorViewModel
        using var autoSave = new AutoSaveService(10_000);
        var attSvc = new AttachmentService(_factory, _attachmentRepo);
        using var editor = new NoteEditorViewModel(_noteRepo, _tagRepo, _attachmentRepo, _reminderRepo, attSvc, autoSave)
        {
            ContentAnalysisDebounceMs = 80
        };
        await editor.LoadNoteAsync(target);
        editor.Content = "Bir iki üç dört beş [[Yeni Hedef]]";
        // Immediately after assignment, debounced analysis hasn't overwritten yet
        Assert.Equal(2, editor.WordCount);
        editor.FlushContentAnalysisNow();
        Assert.Equal(7, editor.WordCount);
        Assert.Contains("Yeni Hedef", editor.OutgoingWikiLinks);
    }

    [Fact] // ARC-02 & ARC-04 (STA WPF)
    public Task VirtualizedCardGrid_And_AccessibilityNames_And_Localization_Work() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        using var autoSave = new AutoSaveService(10_000);
        var attSvc = new AttachmentService(_factory, _attachmentRepo);
        var vm = new MainViewModel(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _attachmentRepo, _settingsRepo, _themeRepo, autoSave, attSvc, _exportService);

        // Localization resource dictionary switching
        Assert.True(LocalizationService.ApplyLanguage(LocalizationService.EnglishCulture));
        Assert.Equal("Settings", LocalizationService.GetString("Str_Settings"));
        Assert.True(LocalizationService.ApplyLanguage(LocalizationService.TurkishCulture));
        Assert.Equal("Ayarlar", LocalizationService.GetString("Str_Settings"));

        // Populate 200 notes into Workspace and render virtualized CardGridListBox
        vm.Workspace.SetNotes(Enumerable.Range(0, 200)
            .Select(i => new Note { Id = 1000 + i, Title = $"Kart Notu {i}", Excerpt = "Özet" }));
        await vm.Workspace.SwitchViewModeCommand.ExecuteAsync("Card");

        var listView = new NoteListView { DataContext = vm.Workspace };
        var host = new Window
        {
            Width = 1280,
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
            host.Show();
            listView.UpdateLayout();
            Assert.Equal(20, vm.Workspace.PageCount);
            Assert.Equal(5, listView.CardRows.Count); // 10 notes per page / 2 columns = 5 rows

            var cardList = Assert.IsType<ListBox>(listView.FindName("CardGridListBox"));
            Assert.True(VirtualizingPanel.GetIsVirtualizing(cardList));
        }
        finally
        {
            host.Close();
        }

        // Accessibility names on MainWindow title bar buttons
        var mainWin = new Notum.App.MainWindow(vm, _settingsRepo, _factory.DatabasePath, _maintenanceService);
        var bellBtn = Assert.IsType<Button>(mainWin.FindName("BellButton"));
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(bellBtn)));
        var quickLockBtn = Assert.IsType<Button>(mainWin.FindName("QuickLockButton"));
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(quickLockBtn)));
        mainWin.Close();

        Assert.Empty(bindingGate.Errors);
    });

    [Fact] // ARC-05
    public async Task Fts5ExcludesLockedContent_SearchAdvancedUsesFts_AndMaintenanceServiceWorks()
    {
        var nb = await _notebookRepo.CreateAsync("Güvenlik", "#EF4444");
        var plain = await _noteRepo.CreateAsync("Açık Rapor", "kriptografi mimarisi analizi", nb.Id);
        await _tagRepo.SetNoteTagsAsync(plain.Id, ["guvenlik"]);

        var secret = await _noteRepo.CreateAsync("Gizli Kasa", "çokgizlikelime12345");
        var (payload, salt, hash) = NoteEncryptionService.Encrypt("çokgizlikelime12345", "StrongPass!9");
        await _noteRepo.LockNoteAsync(secret.Id, payload, salt, hash);

        // Verify NotesFts does NOT index encrypted payload or locked plaintext
        await using (var conn = await _factory.CreateConnectionAsync())
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Content FROM NotesFts WHERE rowid = $id;";
            cmd.Parameters.AddWithValue("$id", secret.Id);
            var indexedContent = (string?)await cmd.ExecuteScalarAsync();
            Assert.Equal(string.Empty, indexedContent);
        }

        // Advanced search with operator + FTS text finds unlocked note
        var adv = await _noteRepo.SearchAdvancedAsync(freeText: "kriptografi", tagFilter: "guvenlik", folderFilter: "Güvenlik");
        Assert.Single(adv);
        Assert.Equal(plain.Id, adv[0].Id);

        // Locked note duplicate uses injected ITagRepository
        await _tagRepo.SetNoteTagsAsync(secret.Id, ["kasa"]);
        var dup = await _noteRepo.DuplicateAsync(secret.Id);
        Assert.Contains(dup.Tags, t => t.Name == "kasa");

        // DatabaseMaintenanceService checks integrity, rebuilds emptied FTS/NoteLinks, and vacuums
        var (isHealthy, details) = await _maintenanceService.CheckIntegrityAsync();
        Assert.True(isHealthy, details);

        var linkSource = await _noteRepo.CreateAsync("Bağlantı Kaynağı", "Bkz: [[Açık Rapor]]");
        await using (var conn = await _factory.CreateConnectionAsync())
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM NotesFts; DELETE FROM NoteLinks;";
            await cmd.ExecuteNonQueryAsync();
        }
        Assert.Empty(await WikiLinkService.FindBacklinksAsync(_noteRepo, plain));

        int rebuiltCount = await _maintenanceService.RebuildFtsAndLinksAsync();
        Assert.True(rebuiltCount >= 3);
        var restoredBacklinks = await WikiLinkService.FindBacklinksAsync(_noteRepo, plain);
        Assert.Contains(restoredBacklinks, b => b.Id == linkSource.Id);

        var (beforeBytes, afterBytes) = await _maintenanceService.VacuumAsync();
        Assert.True(beforeBytes > 0);
        Assert.True(afterBytes > 0);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup locks in temp folder.
        }
    }
}
