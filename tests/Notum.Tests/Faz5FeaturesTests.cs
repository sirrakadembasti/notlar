using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views;
using Notum.App.Views.Dialogs;
using Xunit;

namespace Notum.Tests;

public class Faz5FeaturesTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly NoteRepository _noteRepo;
    private readonly NotebookRepository _notebookRepo;
    private readonly TagRepository _tagRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly AttachmentRepository _attachmentRepo;
    private readonly SettingsRepository _settingsRepo;
    private readonly ThemeRepository _themeRepo;
    private readonly TemplateRepository _templateRepo;
    private readonly AutoSaveService _autoSave;
    private readonly AttachmentService _attachmentService;
    private readonly ExportService _exportService;
    private readonly BackupService _backupService;
    private readonly MarkdownImportService _markdownImportService;
    private readonly MainViewModel _vm;

    public Faz5FeaturesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumFaz5Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "faz5.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _noteRepo = new NoteRepository(_factory);
        _notebookRepo = new NotebookRepository(_factory);
        _tagRepo = new TagRepository(_factory);
        _reminderRepo = new ReminderRepository(_factory);
        _attachmentRepo = new AttachmentRepository(_factory);
        _settingsRepo = new SettingsRepository(_factory);
        _themeRepo = new ThemeRepository(_factory);
        _templateRepo = new TemplateRepository(_factory);

        _autoSave = new AutoSaveService(10_000);
        _attachmentService = new AttachmentService(_factory, _attachmentRepo);
        _exportService = new ExportService(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _settingsRepo, _themeRepo);
        _backupService = new BackupService(_factory, _exportService, _settingsRepo);
        _markdownImportService = new MarkdownImportService(_noteRepo, _notebookRepo, _tagRepo);

        _vm = new MainViewModel(
            _noteRepo,
            _notebookRepo,
            _tagRepo,
            _reminderRepo,
            _attachmentRepo,
            _settingsRepo,
            _themeRepo,
            _autoSave,
            _attachmentService,
            _exportService,
            new ImmediateDispatcherService(),
            _templateRepo,
            _backupService,
            _markdownImportService);
    }

    [Fact] // F1 PDF + F9 locked note redaction
    public async Task ExportService_RendersRichMarkdownPdf_AndRedactsLockedNotes()
    {
        var lockedNote = await _noteRepo.CreateAsync("Gizli Not", "Çok gizli parola: ABC-999");
        var (payload, salt, hash) = NoteEncryptionService.Encrypt("Çok gizli parola: ABC-999", "sifre123");
        await _noteRepo.LockNoteAsync(lockedNote.Id, payload, salt, hash);
        var fetchedLocked = (await _noteRepo.GetByIdAsync(lockedNote.Id))!;

        var mdPath = Path.Combine(_tempDir, "locked_export.md");
        await _exportService.ExportMarkdownAsync(mdPath, fetchedLocked);
        var mdText = await File.ReadAllTextAsync(mdPath);
        Assert.DoesNotContain("ABC-999", mdText);
        Assert.Contains("Şifreli not", mdText);

        var pdfPath = Path.Combine(_tempDir, "rich.pdf");
        var richNote = await _noteRepo.CreateAsync(
            "Zengin Markdown",
            "# Başlık\n\n- [x] Tamam\n\n> Alıntı\n\n| A | B |\n| - | - |\n| 1 | 2 |\n\n```csharp\nvar x = 1;\n```");
        await _exportService.ExportPdfAsync(pdfPath, richNote);
        Assert.True(File.Exists(pdfPath));
        Assert.True(new FileInfo(pdfPath).Length > 1000);
    }

    [Fact] // F2 Recurrence + Snooze
    public async Task ReminderRepository_SnoozeAndRecurringCompletion_WorkCleanly()
    {
        var note = await _noteRepo.CreateAsync("Tekrarlı Görev Notu", "İçerik");
        var startTime = DateTime.Now.AddMinutes(30);
        var rem = await _reminderRepo.CreateAsync(note.Id, "Günlük Kontrol", startTime, "Daily");
        Assert.Equal("Daily", rem.Recurrence);
        Assert.True(rem.HasRecurrence);

        await _reminderRepo.MarkNotifiedAsync(rem.Id);
        await _reminderRepo.SnoozeAsync(rem.Id, TimeSpan.FromMinutes(15));

        var snoozed = (await _reminderRepo.GetByNoteIdAsync(note.Id)).Single();
        Assert.Null(snoozed.NotifiedAt);
        Assert.False(snoozed.IsCompleted);
        Assert.True(snoozed.RemindAt > DateTime.Now.AddMinutes(10));

        // Completing a Daily recurring reminder marks current completed and spawns next day occurrence
        await _reminderRepo.ToggleCompleteAsync(rem.Id);
        var allForNote = await _reminderRepo.GetByNoteIdAsync(note.Id);
        Assert.Equal(2, allForNote.Count);
        Assert.Single(allForNote, r => r.IsCompleted);
        Assert.Single(allForNote, r => !r.IsCompleted && r.Recurrence == "Daily");
    }

    [Fact] // F3 Command Palette operators & > Quick Commands
    public async Task CommandPalette_SupportsSearchOperators_AndQuickCommands()
    {
        var n1 = await _noteRepo.CreateAsync("Operatör Hedef Notu", "Normal içerik", isPinned: true);
        await _tagRepo.AddTagToNoteAsync(n1.Id, "sprint-op");

        var palette = new CommandPaletteViewModel(_noteRepo, new ImmediateDispatcherService());
        await palette.RunSearchAsync("tag:sprint-op is:pinned");
        Assert.False(palette.IsCommandMode);
        Assert.Single(palette.Results);
        Assert.Equal(n1.Id, palette.Results[0].Id);

        await palette.RunSearchAsync("> takvim");
        Assert.True(palette.IsCommandMode);
        Assert.Contains(palette.QuickCommands, c => c.Id == "open-calendar");
        palette.Dispose();
    }

    [Fact] // F4 AttachBytes + MoveToNotebook
    public async Task AttachmentBytes_And_MoveToNotebook_WorkCleanly()
    {
        var nb = await _notebookRepo.CreateAsync("Taşınacak Klasör", "#10B981");
        var note = await _noteRepo.CreateAsync("Sürükle Bırak Notu", "İçerik");

        byte[] fakePng = [137, 80, 78, 71, 13, 10, 26, 10, 0, 1, 2, 3];
        var att = await _attachmentService.AttachBytesAsync(note.Id, "clipboard.png", fakePng);
        Assert.True(File.Exists(_attachmentService.ResolveAttachmentPath(att.StoredPath)));

        await _noteRepo.MoveToNotebookAsync(note.Id, nb.Id);
        var moved = await _noteRepo.GetByIdAsync(note.Id);
        Assert.Equal(nb.Id, moved?.NotebookId);
    }

    [Fact] // F5 Templates CRUD, Built-in protection & Note Duplication
    public async Task Templates_And_DuplicateNote_WorkEndToEnd()
    {
        var allTemplates = await _templateRepo.GetAllAsync();
        Assert.Equal(4, allTemplates.Count);
        Assert.All(allTemplates, t => Assert.True(t.IsBuiltIn));

        // Built-in templates cannot be updated or deleted
        Assert.False(await _templateRepo.DeleteAsync(allTemplates[0].Id));

        var custom = await _templateRepo.CreateAsync("Sprint Retrospektifi", "Çevik", "# Retro {{DATE}}\n- Neler iyi gitti?");
        Assert.False(custom.IsBuiltIn);

        await _vm.InitializeAsync();
        var created = await _vm.CreateNoteFromTemplateAsync(custom);
        Assert.Contains(DateTime.Now.ToString("dd.MM.yyyy"), created.Content);

        var copy = await _noteRepo.DuplicateAsync(created.Id);
        Assert.NotEqual(created.Id, copy.Id);
        Assert.EndsWith("(Kopya)", copy.Title);
        Assert.Equal(created.Content, copy.Content);

        Assert.True(await _templateRepo.DeleteAsync(custom.Id));
    }

    [Fact] // F7 WikiLinks & Backlinks
    public async Task WikiLinks_IgnoreCodeFences_FindBacklinks_AndOpenOrCreateTarget()
    {
        var links = WikiLinkService.ExtractWikiLinks(
            "Ana fikir [[Hedef Mimari]] içinde.\n```\n[[KodIcindeYoksay]]\n```\nAyrıca [[İkinci Not|takma ad]].");
        Assert.Equal(2, links.Count);
        Assert.Contains("Hedef Mimari", links);
        Assert.Contains("İkinci Not", links);
        Assert.DoesNotContain("KodIcindeYoksay", links);

        var target = await _noteRepo.CreateAsync("Hedef Mimari", "Detaylar");
        await _noteRepo.CreateAsync("Kaynak Not", "Buradan [[Hedef Mimari]] notuna bağlantı veriliyor.");

        var backlinks = await WikiLinkService.FindBacklinksAsync(_noteRepo, target);
        Assert.Single(backlinks, b => b.Title == "Kaynak Not");

        await _vm.InitializeAsync();
        await _vm.OpenOrCreateWikiLinkAsync("Otomatik Oluşan Wiki Notu");
        Assert.Equal("Otomatik Oluşan Wiki Notu", _vm.Workspace.Editor.Title);
    }

    [Fact] // F8 Bulk Actions (Move, Tag, Export, Archive, Delete)
    public async Task BulkActions_MoveTagExportArchiveDelete_WorkAcrossSelectedNotes()
    {
        var nb = await _notebookRepo.CreateAsync("Toplu Klasör", "#8B5CF6");
        var n1 = await _noteRepo.CreateAsync("Toplu 1", "Birinci içerik");
        var n2 = await _noteRepo.CreateAsync("Toplu 2", "İkinci içerik");
        await _vm.InitializeAsync();

        await _vm.BulkMoveNotesAsync([n1.Id, n2.Id], nb.Id);
        await _vm.BulkTagNotesAsync([n1.Id, n2.Id], "toplu-etiket");

        var refreshed1 = (await _noteRepo.GetByIdAsync(n1.Id))!;
        var refreshed2 = (await _noteRepo.GetByIdAsync(n2.Id))!;
        Assert.Equal(nb.Id, refreshed1.NotebookId);
        Assert.Contains(refreshed2.Tags, t => t.Name == "toplu-etiket");

        var bulkMdPath = Path.Combine(_tempDir, "bulk_export.md");
        await _vm.BulkExportNotesAsync([n1.Id, n2.Id], bulkMdPath);
        var exportedMd = await File.ReadAllTextAsync(bulkMdPath);
        Assert.Contains("Toplu 1", exportedMd);
        Assert.Contains("Toplu 2", exportedMd);

        await _vm.BulkArchiveNotesAsync([n1.Id]);
        Assert.True((await _noteRepo.GetByIdAsync(n1.Id))!.IsArchived);

        _vm.ConfirmAction = (_, _) => true;
        await _vm.BulkDeleteNotesAsync([n2.Id]);
        Assert.True((await _noteRepo.GetByIdAsync(n2.Id))!.IsDeleted);
    }

    [Fact] // F9 Encryption + Locked Note Vault Lifecycle + FTS Exclusion
    public async Task PrivacyVault_EncryptsContent_ExcludesFromFts_AndPersistsReencryption()
    {
        var note = await _noteRepo.CreateAsync("Kasa Başlığı", "Çok gizli veri TOKEN_SECRET_7788");
        await _vm.InitializeAsync();
        await _vm.OpenNoteByIdAsync(note.Id);

        await _vm.Workspace.Editor.LockWithPasswordAsync("Parola123!");
        Assert.True(_vm.Workspace.Editor.IsNoteLocked);
        Assert.True(_vm.Workspace.Editor.IsLockedAndSealed);
        Assert.Equal(string.Empty, _vm.Workspace.Editor.Content);

        // Plaintext secret must NOT appear in DB or FTS search results
        var dbRow = (await _noteRepo.GetByIdAsync(note.Id))!;
        Assert.True(dbRow.IsLocked);
        Assert.DoesNotContain("TOKEN_SECRET_7788", dbRow.Content);
        Assert.Empty(await _noteRepo.SearchAsync("TOKEN_SECRET_7788"));

        // Wrong password fails cleanly
        Assert.False(await _vm.Workspace.Editor.UnlockWithPasswordAsync("YanlisParola"));

        // Correct password unlocks in session and re-encrypts edits on save
        Assert.True(await _vm.Workspace.Editor.UnlockWithPasswordAsync("Parola123!"));
        Assert.Equal("Çok gizli veri TOKEN_SECRET_7788", _vm.Workspace.Editor.Content);

        _vm.Workspace.Editor.Content = "Güncellenen gizli metin UPDATED_9900";
        await _vm.Workspace.Editor.SaveNowAsync();

        var afterSave = (await _noteRepo.GetByIdAsync(note.Id))!;
        Assert.True(afterSave.IsLocked);
        Assert.DoesNotContain("UPDATED_9900", afterSave.Content);
        Assert.True(NoteEncryptionService.TryDecrypt(afterSave.Content, afterSave.LockSalt, afterSave.LockHash, "Parola123!", out var dec));
        Assert.Equal("Güncellenen gizli metin UPDATED_9900", dec);

        // Permanent unlock restores plaintext & FTS indexing
        Assert.True(await _vm.Workspace.Editor.RemoveLockWithPasswordAsync("Parola123!"));
        Assert.False((await _noteRepo.GetByIdAsync(note.Id))!.IsLocked);
        Assert.Single(await _noteRepo.SearchAsync("UPDATED_9900"));
    }

    [Fact] // F10 Full ZIP Backup, Restore & Scheduled Cloud Backup
    public async Task BackupService_CreatesZipWithAttachments_RestoresToFreshDb_AndRunsSchedule()
    {
        var note = await _noteRepo.CreateAsync("Yedeklenecek Not", "ZIP içeriği");
        var srcFile = Path.Combine(_tempDir, "ek_belge.txt");
        await File.WriteAllTextAsync(srcFile, "Ek dosya içeriği 123");
        await _attachmentService.AttachFileAsync(note.Id, srcFile);

        var zipPath = Path.Combine(_tempDir, "full_backup.zip");
        await _backupService.CreateFullZipBackupAsync(zipPath);
        Assert.True(File.Exists(zipPath));

        using (var zip = ZipFile.OpenRead(zipPath))
        {
            Assert.NotNull(zip.GetEntry("notum.db"));
            Assert.NotNull(zip.GetEntry("backup.json"));
            Assert.NotNull(zip.GetEntry("manifest.json"));
            Assert.Contains(zip.Entries, e => e.FullName.StartsWith("Attachments/", StringComparison.OrdinalIgnoreCase));
        }

        // Restore into a completely fresh database
        var freshDir = Path.Combine(_tempDir, "fresh");
        Directory.CreateDirectory(freshDir);
        var freshFactory = new SqliteConnectionFactory(Path.Combine(freshDir, "restored.db"));
        new DatabaseInitializer(freshFactory).Initialize(seedIfEmpty: false);
        var freshBackup = new BackupService(
            freshFactory,
            new ExportService(
                new NoteRepository(freshFactory),
                new NotebookRepository(freshFactory),
                new TagRepository(freshFactory),
                new ReminderRepository(freshFactory),
                new SettingsRepository(freshFactory),
                new ThemeRepository(freshFactory)),
            new SettingsRepository(freshFactory));

        int restored = await freshBackup.RestoreFromZipBackupAsync(zipPath);
        Assert.True(restored >= 1);
        Assert.True(Directory.GetFiles(freshFactory.AttachmentsRoot, "*", SearchOption.AllDirectories).Length >= 1);

        // Scheduled backup settings flow
        var schedFolder = Path.Combine(_tempDir, "CloudSync");
        await _settingsRepo.SetAsync("AutoBackupEnabled", "true");
        await _settingsRepo.SetAsync("AutoBackupIntervalHours", "24");
        await _settingsRepo.SetAsync("AutoBackupFolder", schedFolder);
        var createdAuto = await _backupService.RunScheduledBackupIfDueAsync();
        Assert.NotNull(createdAuto);
        Assert.True(File.Exists(createdAuto!));
        Assert.Null(await _backupService.RunScheduledBackupIfDueAsync()); // Not due again yet
    }

    [Fact] // F11 Markdown Bulk Import
    public async Task MarkdownImportService_ImportsYamlFrontmatter_SubfoldersAndInlineTags()
    {
        var mdRoot = Path.Combine(_tempDir, "ObsidianVault");
        var subDir = Path.Combine(mdRoot, "MimariKlasör");
        Directory.CreateDirectory(subDir);

        var md1 = Path.Combine(mdRoot, "yaml_not.md");
        await File.WriteAllTextAsync(md1, """
            ---
            title: "Dışa Aktarılmış Mimari"
            notebook: "Özel Mimari"
            tags: [mimari, sqlite]
            pinned: true
            ---

            # Başlık
            Bu metin içinde #obsidian etiketi var.
            """);

        var md2 = Path.Combine(subDir, "KlasorNotu.md");
        await File.WriteAllTextAsync(md2, "Alt klasörden gelen içerik #altetiket");

        var res = await _markdownImportService.ImportMarkdownFilesAsync([md1, md2], mdRoot);
        Assert.Equal(2, res.ImportedCount);
        Assert.Equal(0, res.SkippedDuplicateCount);

        var notes = await _noteRepo.GetAllForExportAsync();
        var imported1 = notes.First(n => n.Title == "Dışa Aktarılmış Mimari");
        Assert.Equal("Özel Mimari", imported1.NotebookName);
        Assert.True(imported1.IsPinned);
        Assert.Contains(imported1.Tags, t => t.Name == "obsidian");

        var imported2 = notes.First(n => n.Title == "KlasorNotu");
        Assert.Equal("MimariKlasör", imported2.NotebookName);

        // Re-importing the exact same files skips duplicates cleanly
        var secondRun = await _markdownImportService.ImportMarkdownFilesAsync([md1, md2], mdRoot);
        Assert.Equal(0, secondRun.ImportedCount);
        Assert.Equal(2, secondRun.SkippedDuplicateCount);
    }

    [Fact] // F12 Ctrl+1..6 Navigation Shortcuts
    public async Task NavigateByShortcut_SwitchesAllSixSidebarSectionsCleanly()
    {
        await _vm.InitializeAsync();

        _vm.NavigateByShortcut("2");
        Assert.Equal(NavigationFilter.Pinned, _vm.Sidebar.ActiveFilter);

        _vm.NavigateByShortcut("3");
        Assert.Equal(NavigationFilter.Favorites, _vm.Sidebar.ActiveFilter);

        _vm.NavigateByShortcut("4");
        Assert.Equal(NavigationFilter.WithReminders, _vm.Sidebar.ActiveFilter);

        _vm.NavigateByShortcut("5");
        Assert.True(_vm.IsCalendarViewOpen);
        Assert.Equal(NavigationFilter.Calendar, _vm.Sidebar.ActiveFilter);

        _vm.NavigateByShortcut("6");
        Assert.False(_vm.IsCalendarViewOpen);
        Assert.Equal(NavigationFilter.ArchiveTrash, _vm.Sidebar.ActiveFilter);

        _vm.NavigateByShortcut("1");
        Assert.Equal(NavigationFilter.AllNotes, _vm.Sidebar.ActiveFilter);
    }

    public void Dispose()
    {
        _backupService.Dispose();
        _autoSave.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}

[Collection("WpfUi")]
public class Faz5WpfUiTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Faz5WpfUiTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumFaz5Ui_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "faz5_ui.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);
    }

    [Fact] // F1 FlowDocument + F3 + F5 + F9 + F10 Dialogs STA Zero Binding Error Verification
    public Task Faz5ViewsAndDialogs_RenderAndSwitchModes_WithZeroBindingErrors() => WpfTestHost.RunAsync(async () =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();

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
            autoSave, attService, expService, new WpfDispatcherService(),
            templateRepo, backupService, mdImport);

        try
        {
            await vm.InitializeAsync();
            await vm.CreateNewNoteAsync();
            vm.Workspace.Editor.Title = "Markdown & Backlink UI Testi";
            vm.Workspace.Editor.Content = "# Başlık\n\n**Kalın** `kod` [[Hedef Not]]\n\n| Col1 | Col2 |\n| - | - |\n| 1 | 2 |";
            await vm.SaveActiveNoteAsync();

            var editorView = new NoteEditorView { DataContext = vm.Workspace.Editor };
            editorView.Measure(new Size(840, 680));
            editorView.Arrange(new Rect(0, 0, 840, 680));
            editorView.UpdateLayout();

            // Verify F1 Split & Preview modes render FlowDocument cleanly
            vm.Workspace.Editor.SetPreviewModeCommand.Execute("Split");
            editorView.UpdateLayout();
            var previewViewer = Assert.IsType<FlowDocumentScrollViewer>(editorView.FindName("MarkdownPreviewViewer"));
            Assert.NotNull(previewViewer.Document);
            Assert.True(previewViewer.Document.Blocks.Count >= 3);

            vm.Workspace.Editor.SetPreviewModeCommand.Execute("Preview");
            editorView.UpdateLayout();

            // Verify Find/Replace bar & Privacy Vault lock overlay bind with 0 errors
            vm.Workspace.Editor.OpenFind(true);
            editorView.UpdateLayout();
            await vm.Workspace.Editor.LockWithPasswordAsync("Pass1234");
            editorView.UpdateLayout();
            Assert.True(vm.Workspace.Editor.IsLockedAndSealed);

            // Verify CommandPaletteOverlay in Search & Quick Command modes
            var paletteView = new CommandPaletteOverlay { DataContext = vm.CommandPalette };
            await vm.CommandPalette.RunSearchAsync("is:pinned");
            paletteView.Measure(new Size(800, 600));
            paletteView.Arrange(new Rect(0, 0, 800, 600));
            paletteView.UpdateLayout();

            await vm.CommandPalette.RunSearchAsync("> ayar");
            paletteView.UpdateLayout();
            Assert.True(vm.CommandPalette.HasActions);

            // Verify TemplatePickerDialog, PasswordDialog, ExportDialog, ReminderDialog, SettingsDialog
            var templateDlg = new TemplatePickerDialog(templateRepo);
            await templateDlg.LoadTemplatesAsync();
            templateDlg.Measure(new Size(680, 470));
            templateDlg.Arrange(new Rect(0, 0, 680, 470));
            templateDlg.UpdateLayout();

            var pwdDlg = new PasswordDialog("Test Kilit", requireConfirmation: true);
            pwdDlg.Measure(new Size(400, 320));
            pwdDlg.Arrange(new Rect(0, 0, 400, 320));
            pwdDlg.UpdateLayout();

            var expDlg = new ExportDialog(expService, vm.Workspace.SelectedNote, () => Task.CompletedTask, backupService, mdImport);
            expDlg.Measure(new Size(460, 460));
            expDlg.Arrange(new Rect(0, 0, 460, 460));
            expDlg.UpdateLayout();

            var remDlg = new ReminderDialog(vm.Workspace.SelectedNote!);
            remDlg.Measure(new Size(490, 560));
            remDlg.Arrange(new Rect(0, 0, 490, 560));
            remDlg.UpdateLayout();

            var settingsVm = new SettingsViewModel(setRepo, themeRepo, nbRepo, tagRepo, _factory.DatabasePath, () => Task.CompletedTask, backupService);
            var settingsDlg = new SettingsDialog(settingsVm);
            await settingsVm.InitializeAsync();
            settingsDlg.Measure(new Size(780, 580));
            settingsDlg.Arrange(new Rect(0, 0, 780, 580));
            settingsDlg.UpdateLayout();

            Assert.Empty(bindingGate.Errors);
        }
        finally
        {
            backupService.Dispose();
            autoSave.Dispose();
        }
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
