using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Notum.App;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.Services.Sync;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

public sealed class StabilityAndCoreFeaturesTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;
    private readonly SqliteConnectionFactory _factory;
    private readonly TagRepository _tagRepo;
    private readonly NoteRepository _noteRepo;
    private readonly NotebookRepository _notebookRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly AttachmentRepository _attachmentRepo;
    private readonly SettingsRepository _settingsRepo;
    private readonly ThemeRepository _themeRepo;
    private readonly TemplateRepository _templateRepo;
    private readonly ExportService _exportService;
    private readonly BackupService _backupService;

    public StabilityAndCoreFeaturesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumStab_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "notum.db");
        _factory = new SqliteConnectionFactory(_dbPath);
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: false);

        _tagRepo = new TagRepository(_factory);
        _noteRepo = new NoteRepository(_factory, _tagRepo);
        _notebookRepo = new NotebookRepository(_factory);
        _reminderRepo = new ReminderRepository(_factory);
        _attachmentRepo = new AttachmentRepository(_factory);
        _settingsRepo = new SettingsRepository(_factory);
        _themeRepo = new ThemeRepository(_factory);
        _templateRepo = new TemplateRepository(_factory);
        _exportService = new ExportService(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _settingsRepo, _themeRepo, _attachmentRepo, _templateRepo, _factory);
        _backupService = new BackupService(_factory, _exportService, _settingsRepo);
    }

    public void Dispose()
    {
        _backupService.Dispose();
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact] // #13: BackupEncryptionService chunked AES-GCM round-trip, tamper & wrong-password rejection
    public async Task BackupEncryptionService_RoundTrip_And_TamperProtection()
    {
        var srcPath = Path.Combine(_tempDir, "payload.bin");
        var encPath = Path.Combine(_tempDir, "payload.notumbak");
        var decPath = Path.Combine(_tempDir, "payload.dec");

        var rawBytes = RandomNumberGenerator.GetBytes(3500);
        await File.WriteAllBytesAsync(srcPath, rawBytes);

        await BackupEncryptionService.EncryptFileAsync(srcPath, encPath, "GucluYedekParola123!", chunkSize: 1024);
        Assert.True(BackupEncryptionService.IsEncryptedBackup(encPath));
        Assert.False(BackupEncryptionService.IsEncryptedBackup(srcPath));

        // Wrong password fails and leaves no partial file
        await Assert.ThrowsAnyAsync<CryptographicException>(() =>
            BackupEncryptionService.DecryptFileAsync(encPath, decPath, "YanlisParola123!"));
        Assert.False(File.Exists(decPath));

        // Correct password restores byte-for-byte
        await BackupEncryptionService.DecryptFileAsync(encPath, decPath, "GucluYedekParola123!");
        Assert.Equal(rawBytes, await File.ReadAllBytesAsync(decPath));

        // Tampering with ciphertext fails authentication
        var tamperedPath = Path.Combine(_tempDir, "tampered.notumbak");
        var encBytes = await File.ReadAllBytesAsync(encPath);
        encBytes[^1] ^= 0xFF;
        await File.WriteAllBytesAsync(tamperedPath, encBytes);
        await Assert.ThrowsAnyAsync<CryptographicException>(() =>
            BackupEncryptionService.DecryptFileAsync(tamperedPath, decPath, "GucluYedekParola123!"));
        Assert.False(File.Exists(decPath));
    }

    [Fact] // #13: Encrypted full backup, DPAPI scheduled backup, and cross-machine password restore
    public async Task BackupService_EncryptedBackup_RoundTrip_And_FailClosed()
    {
        await _noteRepo.CreateAsync("Gizli Not", "Şifreli yedek içeriği");
        await _backupService.EnableEncryptionAsync("YedekParola987!");
        Assert.True(await _backupService.IsEncryptionEnabledAsync());

        // Scheduled backup writes .notumbak encrypted envelope
        var schedFolder = Path.Combine(_tempDir, "CloudBackups");
        await _settingsRepo.SetAsync("AutoBackupEnabled", "true");
        await _settingsRepo.SetAsync("AutoBackupFolder", schedFolder);
        var backupPath = await _backupService.RunScheduledBackupIfDueAsync(force: true);

        Assert.NotNull(backupPath);
        Assert.EndsWith(BackupEncryptionService.EncryptedExtension, backupPath!, StringComparison.OrdinalIgnoreCase);
        Assert.True(BackupEncryptionService.IsEncryptedBackup(backupPath!));

        // Restore into a brand-new database without DPAPI secret -> requires password
        var targetDir = Path.Combine(_tempDir, "TargetDb");
        Directory.CreateDirectory(targetDir);
        var targetFactory = new SqliteConnectionFactory(Path.Combine(targetDir, "target.db"));
        new DatabaseInitializer(targetFactory).Initialize(seedIfEmpty: false);
        var tTag = new TagRepository(targetFactory);
        var tNote = new NoteRepository(targetFactory, tTag);
        var tNb = new NotebookRepository(targetFactory);
        var tRem = new ReminderRepository(targetFactory);
        var tAtt = new AttachmentRepository(targetFactory);
        var tSet = new SettingsRepository(targetFactory);
        var tTheme = new ThemeRepository(targetFactory);
        var tTpl = new TemplateRepository(targetFactory);
        var tExport = new ExportService(tNote, tNb, tTag, tRem, tSet, tTheme, tAtt, tTpl, targetFactory);
        using var targetBackup = new BackupService(targetFactory, tExport, tSet);

        var missingPwdEx = await Assert.ThrowsAsync<BackupPasswordRequiredException>(() =>
            targetBackup.RestoreFromZipBackupAsync(backupPath!));
        Assert.False(missingPwdEx.WasPasswordRejected);

        var wrongPwdEx = await Assert.ThrowsAsync<BackupPasswordRequiredException>(() =>
            targetBackup.RestoreFromZipBackupAsync(backupPath!, "HataliParola999!"));
        Assert.True(wrongPwdEx.WasPasswordRejected);

        int restored = await targetBackup.RestoreFromZipBackupAsync(backupPath!, "YedekParola987!");
        Assert.Equal(1, restored);
        var notes = await tNote.QueryNotesAsync(NavigationFilter.AllNotes);
        Assert.Single(notes);
        Assert.Equal("Gizli Not", notes[0].Title);

        // Fail-closed: if encryption is enabled but DPAPI secret is cleared, refuse plain fallback
        await new DpapiSecretStore(_settingsRepo).RemoveSecretAsync(BackupService.EncryptionSecretKey);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _backupService.CreateFullZipBackupAsync(Path.Combine(_tempDir, "should_fail.notumbak")));
    }

    [Fact] // #11: Session lock & idle auto-lock policies + vault sealing on Win+L
    public async Task DashboardLockCoordinator_And_MainViewModel_SessionAndIdleLock()
    {
        var (salt, hash) = NoteEncryptionService.CreatePasswordHash("KasaParola2026!");
        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["DashboardLockEnabled"] = "true",
            ["DashboardLockSalt"] = salt,
            ["DashboardLockHash"] = hash,
            ["DashboardLockOnStartup"] = "false",
            [DashboardLockCoordinator.OnSessionLockKey] = "true",
            [DashboardLockCoordinator.IdleMinutesKey] = "5"
        });

        var coordinator = new DashboardLockCoordinator(_settingsRepo);
        await coordinator.ReloadSettingsAsync(applyStartupLock: false);

        Assert.True(coordinator.LockOnSessionLock);
        Assert.Equal(5, coordinator.IdleLockMinutes);
        Assert.False(coordinator.ShouldLockForIdle(TimeSpan.FromMinutes(4)));
        Assert.True(coordinator.ShouldLockForIdle(TimeSpan.FromMinutes(5)));

        Assert.True(coordinator.ApplySessionLockPolicy());
        Assert.True(coordinator.IsLocked);
        Assert.False(coordinator.ShouldLockForIdle(TimeSpan.FromMinutes(10))); // already locked

        // MainViewModel: OnWindowsSessionLocked seals unlocked vault note AND locks dashboard
        using var autoSave = new AutoSaveService(10_000);
        var attSvc = new AttachmentService(_factory, _attachmentRepo);
        var syncDispatcher = new ImmediateDispatcherService();
        using var vm = new MainViewModel(
            _noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _attachmentRepo,
            _settingsRepo, _themeRepo, autoSave, attSvc, _exportService, syncDispatcher);
        await vm.InitializeAsync();

        var lockedNote = await _noteRepo.CreateAsync("Kasa Notu", "Çok gizli");
        var (payload, nSalt, nHash) = NoteEncryptionService.Encrypt("Çok gizli", "NotParola123!");
        await _noteRepo.LockNoteAsync(lockedNote.Id, payload, nSalt, nHash);
        await vm.OpenNoteByIdAsync(lockedNote.Id);
        vm.Workspace.Editor.RequestPasswordInput = (_, _) => "NotParola123!";
        await vm.Workspace.Editor.UnlockSessionCommand.ExecuteAsync(null);
        Assert.True(vm.Workspace.Editor.IsNoteUnlockedInSession);

        vm.OnWindowsSessionLocked();
        Assert.False(vm.Workspace.Editor.IsNoteUnlockedInSession);
        Assert.True(vm.IsDashboardLocked);

        // IdleLockMonitor deduplicates ticks until user activity resets idle time
        TimeSpan fakeIdle = TimeSpan.FromMinutes(6);
        using var monitor = new IdleLockMonitor(() => fakeIdle, subscribeToSystemEvents: false);
        int tickCount = 0;
        monitor.IdleTick += (_, _) =>
        {
            tickCount++;
            monitor.MarkIdleLockHandled();
        };
        monitor.CheckIdle();
        monitor.CheckIdle();
        Assert.Equal(1, tickCount);

        fakeIdle = TimeSpan.FromSeconds(5);
        monitor.CheckIdle(); // resets handled flag and fires tick
        Assert.Equal(2, tickCount);
    }

    [Fact] // #2: WikiLink autocomplete parsing, security filtering (no locked/deleted), and VM completion
    public async Task WikiLinkAutocomplete_ExtractsContext_ExcludesLockedAndDeleted_AndCompletes()
    {
        Assert.True(WikiLinkService.TryExtractAutocompleteContext("Bakınız [[İstanbul", 18, out int start, out string query));
        Assert.Equal(8, start);
        Assert.Equal("İstanbul", query);

        Assert.False(WikiLinkService.TryExtractAutocompleteContext("Tamam [[Not]] devam", 19, out _, out _));
        Assert.False(WikiLinkService.TryExtractAutocompleteContext("```\n[[Kodİçi", 12, out _, out _));

        // Avoids double closing brackets when ]] already follows caret
        var (repStart, repLen, insertion) = WikiLinkService.BuildAutocompleteReplacement("A [[İst]] B", 2, 7, "İstanbul Notu");
        Assert.Equal(2, repStart);
        Assert.Equal(7, repLen);
        Assert.Equal("[[İstanbul Notu]]", insertion);

        // DB suggestions: Turkish match, excludes locked, deleted, and self
        var current = await _noteRepo.CreateAsync("İstanbul Günlüğü", "İçerik");
        var normal = await _noteRepo.CreateAsync("İstanbul Rehberi", "İçerik");
        var locked = await _noteRepo.CreateAsync("İstanbul Gizli", "Gizli");
        var (p, s, h) = NoteEncryptionService.Encrypt("Gizli", "KilitParola1!");
        await _noteRepo.LockNoteAsync(locked.Id, p, s, h);
        var deleted = await _noteRepo.CreateAsync("İstanbul Silinen", "Silinen");
        await _noteRepo.SoftDeleteAsync(deleted.Id);

        var suggestions = await _noteRepo.SuggestTitlesForWikiLinkAsync("istanbul", excludeNoteId: current.Id);
        Assert.Single(suggestions);
        Assert.Equal(normal.Title, suggestions[0]);

        // ViewModel integration
        using var autoSave = new AutoSaveService(10_000);
        var attSvc = new AttachmentService(_factory, _attachmentRepo);
        var editor = new NoteEditorViewModel(_noteRepo, _tagRepo, _attachmentRepo, _reminderRepo, attSvc, autoSave, new ImmediateDispatcherService());
        await editor.LoadNoteAsync(current);

        await editor.UpdateWikiLinkAutocompleteAsync("Git [[ist", 9);
        Assert.True(editor.IsWikiLinkPopupOpen);
        Assert.Single(editor.WikiLinkSuggestions);
        Assert.True(editor.TryBuildWikiLinkCompletion("Git [[ist", 9, null, out int rStart, out int rLen, out string ins));
        Assert.Equal(4, rStart);
        Assert.Equal(5, rLen);
        Assert.Equal("[[İstanbul Rehberi]]", ins);
        Assert.False(editor.IsWikiLinkPopupOpen);
    }

    [Fact] // Stability: Pre-migration backup with retention (max 2) + Startup PRAGMA quick_check
    public void DatabaseInitializer_CreatesPreMigrationBackup_And_QuickCheckPasses()
    {
        var migDir = Path.Combine(_tempDir, "MigTest");
        Directory.CreateDirectory(migDir);
        var migDbPath = Path.Combine(migDir, "notum.db");

        // Create and initialize to v7, then simulate an older v6 DB plus 2 pre-existing backups
        var factory = new SqliteConnectionFactory(migDbPath);
        var initializer = new DatabaseInitializer(factory);
        initializer.Initialize(seedIfEmpty: false);

        File.WriteAllText(Path.Combine(migDir, "notum.pre-v4-20260101000000.db"), "old1");
        File.SetLastWriteTimeUtc(Path.Combine(migDir, "notum.pre-v4-20260101000000.db"), DateTime.UtcNow.AddDays(-10));
        File.WriteAllText(Path.Combine(migDir, "notum.pre-v5-20260102000000.db"), "old2");
        File.SetLastWriteTimeUtc(Path.Combine(migDir, "notum.pre-v5-20260102000000.db"), DateTime.UtcNow.AddDays(-5));

        using (var conn = factory.CreateConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version = 6;";
            cmd.ExecuteNonQuery();
        }

        // Re-running Initialize upgrades v6 -> v7, creates a pre-v6 backup, and prunes to keep last 2
        initializer.Initialize(seedIfEmpty: false);

        var backups = Directory.GetFiles(migDir, "notum.pre-v*.db");
        Assert.Equal(2, backups.Length);
        Assert.Contains(backups, b => Path.GetFileName(b).StartsWith("notum.pre-v6-", StringComparison.OrdinalIgnoreCase));

        // Startup PRAGMA quick_check via initializer and AppCompositionRoot
        var health = initializer.RunQuickCheck();
        Assert.True(health.IsHealthy);
        Assert.Equal("ok", health.Details);

        using var root = AppCompositionRoot.Create(migDbPath, new ImmediateDispatcherService(), seedIfEmpty: false);
        Assert.True(root.StartupHealth.IsHealthy);
    }

    private sealed class ImmediateDispatcherService : IDispatcherService
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task InvokeAsync(Func<Task> asyncAction) => asyncAction();
    }
}
