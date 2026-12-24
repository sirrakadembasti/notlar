using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using Microsoft.Data.Sqlite;
using Notum.App;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views;
using Xunit;

namespace Notum.Tests;

public class Faz1SecurityAndBackupTests : IDisposable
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
    private readonly MainViewModel _vm;

    public Faz1SecurityAndBackupTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumFaz1Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "faz1.db"));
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
        _exportService = new ExportService(
            _noteRepo,
            _notebookRepo,
            _tagRepo,
            _reminderRepo,
            _settingsRepo,
            _themeRepo,
            _attachmentRepo,
            _templateRepo,
            _factory);
        _backupService = new BackupService(_factory, _exportService, _settingsRepo);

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
            _backupService);
    }

    [Fact] // SEC-01
    public async Task AttachmentPaths_BlockTraversalExternalAndSiblingPrefix_AndProtectExternalFilesOnRemove()
    {
        var outsideFile = Path.Combine(_tempDir, "outside_secret.txt");
        await File.WriteAllTextAsync(outsideFile, "DO_NOT_DELETE");

        var siblingDir = _factory.AttachmentsRoot + "_evil";
        Directory.CreateDirectory(siblingDir);
        var siblingFile = Path.Combine(siblingDir, "evil.txt");
        await File.WriteAllTextAsync(siblingFile, "SIBLING_DATA");

        // ResolveAttachmentPath blocks relative traversal, rooted outside paths, and sibling prefix collisions
        Assert.False(_factory.TryResolveSafeAttachmentPath(@"..\outside_secret.txt", out _));
        Assert.Equal(string.Empty, _factory.ResolveAttachmentPath(@"..\outside_secret.txt"));
        Assert.False(_factory.TryResolveSafeAttachmentPath(outsideFile, out _));
        Assert.False(_factory.TryResolveSafeAttachmentPath(siblingFile, out _));
        Assert.False(_factory.TryResolveSafeAttachmentPath(@"..\attachments_evil\evil.txt", out _));

        // OpenAttachment throws UnauthorizedAccessException for unsafe paths
        var note = await _noteRepo.CreateAsync("Güvenlik Testi", "İçerik");
        var unsafeAtt = await _attachmentRepo.AddAsync(note.Id, "outside_secret.txt", outsideFile, 13);
        Assert.Throws<UnauthorizedAccessException>(() => _attachmentService.OpenAttachment(unsafeAtt));

        // RemoveAttachmentAsync removes DB row while leaving external file untouched
        await _attachmentService.RemoveAttachmentAsync(unsafeAtt);
        Assert.Empty(await _attachmentRepo.GetByNoteIdAsync(note.Id));
        Assert.True(File.Exists(outsideFile));

        var siblingAtt = await _attachmentRepo.AddAsync(note.Id, "evil.txt", @"..\attachments_evil\evil.txt", 12);
        Assert.Throws<UnauthorizedAccessException>(() => _attachmentService.OpenAttachment(siblingAtt));
        await _attachmentService.RemoveAttachmentAsync(siblingAtt);
        Assert.True(File.Exists(siblingFile));
    }

    [Theory] // SEC-03
    [InlineData("dropper.exe")]
    [InlineData("shortcut.lnk")]
    [InlineData("script.ps1")]
    [InlineData("macro.docm")]
    [InlineData("link.url")]
    [InlineData("tweaks.reg")]
    public async Task OpenAttachment_IsFailClosed_ForDangerousExtensions_WhenConfirmHookIsNull(string fileName)
    {
        var note = await _noteRepo.CreateAsync("Tehlikeli Ek Testi", "İçerik");
        var src = Path.Combine(_tempDir, fileName);
        await File.WriteAllTextAsync(src, "dummy");
        var att = await _attachmentService.AttachFileAsync(note.Id, src);

        _attachmentService.ConfirmOpenDangerousFile = null;
        Assert.Throws<UnauthorizedAccessException>(() => _attachmentService.OpenAttachment(att));

        bool prompted = false;
        _attachmentService.ConfirmOpenDangerousFile = (_, _) => { prompted = true; return false; };
        _attachmentService.OpenAttachment(att);
        Assert.True(prompted);
    }

    [Fact] // SEC-02
    public async Task ZipRestore_BlocksZipSlipAndZipBomb()
    {
        // 1. Zip Slip entry with ../ traversal
        var zipSlipPath = Path.Combine(_tempDir, "zip_slip.zip");
        using (var archive = ZipFile.Open(zipSlipPath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../escape.txt");
            using var writer = new StreamWriter(entry.Open());
            await writer.WriteAsync("escaped");
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => _backupService.RestoreFromZipBackupAsync(zipSlipPath));
        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "escape.txt")));

        // 2. Zip Bomb: >1 MB highly compressible entry exceeding compression ratio
        var zipBombPath = Path.Combine(_tempDir, "zip_bomb.zip");
        using (var archive = ZipFile.Open(zipBombPath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("backup.json", CompressionLevel.SmallestSize);
            using var stream = entry.Open();
            var chunk = new byte[64 * 1024];
            for (int i = 0; i < 32; i++) // 2 MB of zeros -> huge compression ratio
            {
                await stream.WriteAsync(chunk);
            }
        }

        var staging = Path.Combine(_tempDir, "bomb_stage");
        Directory.CreateDirectory(staging);
        Assert.Throws<InvalidDataException>(() => BackupService.ExtractZipSafely(zipBombPath, staging));
    }

    [Fact] // SEC-04
    public async Task DashboardLock_SealsActiveVaultSession_BlocksOperations_AndRedactsNotifications()
    {
        var note = await _noteRepo.CreateAsync("Çok Gizli Kasa", "GIZLI_METIN_4455");
        var rem = await _reminderRepo.CreateAsync(note.Id, "Gizli Alarm Başlığı", DateTime.Now.AddMinutes(5));
        await _vm.InitializeAsync();
        await _vm.OpenNoteByIdAsync(note.Id);

        await _vm.Workspace.Editor.LockWithPasswordAsync("KasaSifre123!");
        Assert.True(await _vm.Workspace.Editor.UnlockWithPasswordAsync("KasaSifre123!"));
        Assert.Equal("GIZLI_METIN_4455", _vm.Workspace.Editor.Content);

        // Enable dashboard lock & lock now -> active vault note must be sealed immediately
        var settingsVm = new SettingsViewModel(
            _settingsRepo, _themeRepo, _notebookRepo, _tagRepo, _factory.DatabasePath,
            () => _vm.LoadSettingsAsync(), _backupService, _exportService, null, null, () => _vm.LockDashboard());
        await settingsVm.InitializeAsync();
        Assert.True(await settingsVm.EnableDashboardLockAsync("DashPass123", "DashPass123"));

        _vm.LockDashboard();
        Assert.True(_vm.IsDashboardLocked);
        Assert.True(_vm.Workspace.Editor.IsLockedAndSealed);
        Assert.Equal(string.Empty, _vm.Workspace.Editor.Content);

        // Locked operations must be blocked
        int countBefore = (await _noteRepo.QueryNotesAsync(NavigationFilter.AllNotes)).Count;
        await _vm.CreateNewNoteAsync();
        await _vm.CreateQuickNoteAsync("Yasak Hızlı Not");
        await _vm.OpenNoteByIdAsync(note.Id);
        var originalRemindAt = (await _reminderRepo.GetByNoteIdAsync(note.Id)).Single().RemindAt;
        await _vm.SnoozeReminderAsync(rem);
        await _vm.BulkDeleteNotesAsync([note.Id]);

        Assert.Equal(countBefore, (await _noteRepo.QueryNotesAsync(NavigationFilter.AllNotes)).Count);
        Assert.False((await _noteRepo.GetByIdAsync(note.Id))!.IsDeleted);
        Assert.Equal(originalRemindAt, (await _reminderRepo.GetByNoteIdAsync(note.Id)).Single().RemindAt);

        // Notification toast text must redact note & reminder titles while locked
        var dueList = new List<Reminder>
        {
            new() { Id = 1, NoteId = note.Id, NoteTitle = "GIZLI NOT BASLIGI", Title = "GIZLI ALARM" }
        };
        var lockedBody = global::Notum.App.App.FormatReminderToastBody(dueList, isDashboardLocked: true);
        Assert.DoesNotContain("GIZLI NOT BASLIGI", lockedBody);
        Assert.DoesNotContain("GIZLI ALARM", lockedBody);

        var unlockedBody = global::Notum.App.App.FormatReminderToastBody(dueList, isDashboardLocked: false);
        Assert.Contains("GIZLI NOT BASLIGI", unlockedBody);
        Assert.Contains("GIZLI ALARM", unlockedBody);
    }

    [Fact] // SEC-06
    public async Task SealedLockedNote_BlocksMetadataAttachmentsAndReminders_AndRequiresPasswordToRemoveLock()
    {
        var note = await _noteRepo.CreateAsync("Mühürlü Not", "Gizli içerik");
        var src = Path.Combine(_tempDir, "gizli_ek.txt");
        await File.WriteAllTextAsync(src, "ek verisi");
        await _vm.InitializeAsync();
        await _vm.OpenNoteByIdAsync(note.Id);

        await _vm.Workspace.Editor.AttachFileFromPathAsync(src);
        var att = _vm.Workspace.Editor.Attachments.Single();
        await _reminderRepo.CreateAsync(note.Id, "Mühürlü Alarm", DateTime.Now.AddHours(1));
        await _vm.Workspace.Editor.RefreshRemindersAsync();
        var rem = _vm.Workspace.Editor.Reminders.Single();
        await _tagRepo.AddTagToNoteAsync(note.Id, "baslangic");
        await _vm.Workspace.Editor.LoadNoteAsync(await _noteRepo.GetByIdAsync(note.Id));

        await _vm.Workspace.Editor.LockWithPasswordAsync("Secret1234", "ipucu");
        var editor = _vm.Workspace.Editor;
        Assert.True(editor.IsLockedAndSealed);
        Assert.True(editor.IsTitleReadOnly);
        Assert.False(editor.ShowNoteAttachments);
        Assert.False(editor.ShowNoteReminders);

        bool reminderRequested = false;
        editor.AddReminderRequested += (_, _) => reminderRequested = true;
        await editor.TogglePinCommand.ExecuteAsync(null);
        await editor.ToggleFavoriteCommand.ExecuteAsync(null);
        editor.NewTagText = "yetkisiz";
        await editor.AddTagCommand.ExecuteAsync(null);
        await editor.RemoveTagCommand.ExecuteAsync(editor.Tags.First());
        await editor.AttachFileFromPathAsync(src);
        editor.OpenAttachmentCommand.Execute(att);
        await editor.RemoveAttachmentCommand.ExecuteAsync(att);
        editor.RequestAddReminderCommand.Execute(null);
        await editor.ToggleReminderCompleteCommand.ExecuteAsync(rem);
        await editor.DeleteReminderCommand.ExecuteAsync(rem);

        Assert.False(editor.IsPinned);
        Assert.False(editor.IsFavorite);
        Assert.Single(editor.Tags);
        Assert.Single(editor.Attachments);
        Assert.Single(editor.Reminders);
        Assert.False(reminderRequested);

        // Unlock in session -> ToggleLockCommand must STILL prompt confirmation & password (never silently use _sessionPassword)
        Assert.True(await editor.UnlockWithPasswordAsync("Secret1234"));
        Assert.True(editor.ShowNoteAttachments);
        Assert.True(editor.ShowNoteReminders);

        bool confirmCalled = false;
        bool passwordCalled = false;
        editor.ConfirmAction = (_, _) => { confirmCalled = true; return true; };
        editor.RequestPasswordWithHintInput = (_, _, _) => { passwordCalled = true; return ("Yanlis", null); };
        await editor.ToggleLockCommand.ExecuteAsync(null);
        Assert.True(confirmCalled);
        Assert.True(passwordCalled);
        Assert.True(editor.IsNoteLocked);

        // Providing correct password removes lock
        editor.RequestPasswordWithHintInput = (_, _, _) => ("Secret1234", null);
        await editor.ToggleLockCommand.ExecuteAsync(null);
        Assert.False(editor.IsNoteLocked);
    }

    [Fact] // BUG-02
    public async Task JsonRoundtrip_PreservesLockedNoteMetadata_AndDecryptsAfterImport()
    {
        var note = await _noteRepo.CreateAsync("Şifreli JSON Notu", "YEDEK_GIZLI_9876");
        var (payload, salt, hash) = NoteEncryptionService.Encrypt("YEDEK_GIZLI_9876", "BackupPass#1");
        await _noteRepo.LockNoteAsync(note.Id, payload, salt, hash, "Evcil hayvan");

        var jsonPath = Path.Combine(_tempDir, "locked_roundtrip.json");
        await _exportService.ExportJsonAsync(jsonPath);

        var targetFactory = new SqliteConnectionFactory(Path.Combine(_tempDir, "locked_target.db"));
        new DatabaseInitializer(targetFactory).Initialize(seedIfEmpty: false);
        var targetNoteRepo = new NoteRepository(targetFactory);
        var targetExport = new ExportService(
            targetNoteRepo,
            new NotebookRepository(targetFactory),
            new TagRepository(targetFactory),
            new ReminderRepository(targetFactory),
            new SettingsRepository(targetFactory),
            new ThemeRepository(targetFactory),
            new AttachmentRepository(targetFactory),
            new TemplateRepository(targetFactory),
            targetFactory);

        int imported = await targetExport.ImportJsonBackupAsync(jsonPath);
        Assert.True(imported >= 1);

        var importedNotes = await targetNoteRepo.GetAllForExportAsync();
        var restored = Assert.Single(importedNotes, n => n.Title == "Şifreli JSON Notu");
        Assert.True(restored.IsLocked);
        Assert.Equal("Evcil hayvan", restored.LockHint);
        Assert.Equal(salt, restored.LockSalt);
        Assert.Equal(hash, restored.LockHash);
        Assert.DoesNotContain("YEDEK_GIZLI_9876", restored.Content);
        Assert.Empty(await targetNoteRepo.SearchAsync("YEDEK_GIZLI_9876"));
        Assert.True(NoteEncryptionService.TryDecrypt(restored.Content, restored.LockSalt, restored.LockHash, "BackupPass#1", out var decrypted));
        Assert.Equal("YEDEK_GIZLI_9876", decrypted);
    }

    [Fact] // BUG-01
    public async Task ZipBackupRestore_RemapsAttachmentsToNewNoteIds_AndRestoresCustomTemplates()
    {
        var note = await _noteRepo.CreateAsync("Ekli Yedek Notu", "İçerik");
        var attFile = Path.Combine(_tempDir, "sozlesme.txt");
        await File.WriteAllTextAsync(attFile, "ORNEK_EK_ICERIK_12345", Encoding.UTF8);
        await _attachmentService.AttachFileAsync(note.Id, attFile);
        await _templateRepo.CreateAsync("Özel Faz1 Şablonu", "Güvenlik", "# Faz 1\n- [ ] Kontrol");

        var zipPath = Path.Combine(_tempDir, "full_faz1.zip");
        await _backupService.CreateFullZipBackupAsync(zipPath);

        // Create target DB that already has notes so restored Note.Id is guaranteed to shift!
        var freshDir = Path.Combine(_tempDir, "shifted_target");
        Directory.CreateDirectory(freshDir);
        var targetFactory = new SqliteConnectionFactory(Path.Combine(freshDir, "shifted.db"));
        new DatabaseInitializer(targetFactory).Initialize(seedIfEmpty: true);

        var targetNoteRepo = new NoteRepository(targetFactory);
        await targetNoteRepo.CreateAsync("Önceden Varolan 1", "A");
        await targetNoteRepo.CreateAsync("Önceden Varolan 2", "B");

        var targetAttRepo = new AttachmentRepository(targetFactory);
        var targetTemplateRepo = new TemplateRepository(targetFactory);
        var targetExport = new ExportService(
            targetNoteRepo,
            new NotebookRepository(targetFactory),
            new TagRepository(targetFactory),
            new ReminderRepository(targetFactory),
            new SettingsRepository(targetFactory),
            new ThemeRepository(targetFactory),
            targetAttRepo,
            targetTemplateRepo,
            targetFactory);
        var targetBackup = new BackupService(targetFactory, targetExport, new SettingsRepository(targetFactory));

        int restoredCount = await targetBackup.RestoreFromZipBackupAsync(zipPath);
        Assert.True(restoredCount >= 1);

        var restoredNote = (await targetNoteRepo.GetAllForExportAsync()).Single(n => n.Title == "Ekli Yedek Notu");
        Assert.NotEqual(note.Id, restoredNote.Id);

        var restoredAtts = await targetAttRepo.GetByNoteIdAsync(restoredNote.Id);
        var restoredAtt = Assert.Single(restoredAtts);
        Assert.Equal("sozlesme.txt", restoredAtt.FileName);
        Assert.False(Path.IsPathRooted(restoredAtt.StoredPath));
        Assert.True(targetFactory.TryResolveSafeAttachmentPath(restoredAtt.StoredPath, out var resolvedPath));
        Assert.True(File.Exists(resolvedPath));
        Assert.Equal("ORNEK_EK_ICERIK_12345", await File.ReadAllTextAsync(resolvedPath, Encoding.UTF8));

        var templates = await targetTemplateRepo.GetAllAsync();
        Assert.Contains(templates, t => t.Name == "Özel Faz1 Şablonu" && !t.IsBuiltIn);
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
public class Faz1WpfUiTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;

    public Faz1WpfUiTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumFaz1Ui_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "faz1_ui.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);
    }

    [Fact] // SEC-06 STA WPF binding verification
    public Task NoteEditorView_SealedLockedNote_HidesSensitiveStrips_WithZeroBindingErrors() => WpfTestHost.RunAsync(async () =>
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
        var expService = new ExportService(noteRepo, nbRepo, tagRepo, remRepo, setRepo, themeRepo, attRepo, templateRepo, _factory);
        var backupService = new BackupService(_factory, expService, setRepo);
        var vm = new MainViewModel(
            noteRepo, nbRepo, tagRepo, remRepo, attRepo, setRepo, themeRepo,
            autoSave, attService, expService, new WpfDispatcherService(), templateRepo, backupService);

        try
        {
            await vm.InitializeAsync();
            await vm.CreateNewNoteAsync();
            var src = Path.Combine(_tempDir, "ui_secret.txt");
            await File.WriteAllTextAsync(src, "secret");
            await vm.Workspace.Editor.AttachFileFromPathAsync(src);
            await vm.Workspace.Editor.LockWithPasswordAsync("Pass1234!");

            var editorView = new NoteEditorView { DataContext = vm.Workspace.Editor };
            editorView.Measure(new Size(840, 680));
            editorView.Arrange(new Rect(0, 0, 840, 680));
            editorView.UpdateLayout();

            Assert.True(vm.Workspace.Editor.IsTitleReadOnly);
            Assert.False(vm.Workspace.Editor.ShowNoteAttachments);
            Assert.False(vm.Workspace.Editor.ShowNoteReminders);
            Assert.False(vm.Workspace.Editor.CanPrint);
            Assert.Null(vm.Workspace.Editor.CreatePrintableNote());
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
