using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Services;
using Notum.App.Services.Sync;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

public sealed class ResidueAndRestoreRegressionTests : IDisposable
{
    private const string Marker = "gizlimarkerqzx";

    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly TagRepository _tagRepo;
    private readonly NoteRepository _noteRepo;
    private readonly NotebookRepository _notebookRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly AttachmentRepository _attachmentRepo;
    private readonly SettingsRepository _settingsRepo;
    private readonly ThemeRepository _themeRepo;
    private readonly ExportService _exportService;
    private readonly BackupService _backupService;

    public ResidueAndRestoreRegressionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumResidue_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "notum.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: false);

        _tagRepo = new TagRepository(_factory);
        _noteRepo = new NoteRepository(_factory, _tagRepo);
        _notebookRepo = new NotebookRepository(_factory);
        _reminderRepo = new ReminderRepository(_factory);
        _attachmentRepo = new AttachmentRepository(_factory);
        _settingsRepo = new SettingsRepository(_factory);
        _themeRepo = new ThemeRepository(_factory);
        _exportService = new ExportService(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _settingsRepo, _themeRepo, _attachmentRepo, new TemplateRepository(_factory), _factory);
        _backupService = new BackupService(_factory, _exportService, _settingsRepo);
    }

    public void Dispose()
    {
        _backupService.Dispose();
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private static string SecretBody() => string.Join(' ', Enumerable.Range(0, 400).Select(i => $"{Marker}{i} metin"));

    private static byte[] ReadShared(string path)
    {
        if (!File.Exists(path)) return [];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static bool Contains(byte[] data, string text) => data.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0;

    private bool MarkerIsOnDisk() =>
        Contains(ReadShared(_factory.DatabasePath), Marker) || Contains(ReadShared(_factory.DatabasePath + "-wal"), Marker);

    private void Execute(string sql)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task LockingNote_RemovesPlaintextFromDatabaseWalAndBackup()
    {
        for (int i = 0; i < 5; i++) await _noteRepo.CreateAsync($"Dolgu {i}", "Sıradan içerik");
        var note = await _noteRepo.CreateAsync("Plan", SecretBody());
        await _noteRepo.UpdateContentAsync(note.Id, "Plan", SecretBody() + " ek", null);
        Assert.True(MarkerIsOnDisk());

        var (payload, salt, hash) = NoteEncryptionService.Encrypt(SecretBody(), "GucluParola123!");
        await _noteRepo.LockNoteAsync(note.Id, payload, salt, hash);

        Assert.False(MarkerIsOnDisk());

        var zipPath = Path.Combine(_tempDir, "backup.zip");
        await _backupService.CreateFullZipBackupAsync(zipPath);
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            Assert.False(Contains(memory.ToArray(), Marker), entry.FullName);
        }
    }

    [Fact]
    public async Task Startup_PurgesResidueOfNotesLockedByOlderVersions_Once()
    {
        var note = await _noteRepo.CreateAsync("Plan", SecretBody());
        // Lock the way older versions did: overwrite the row without cleaning up.
        Execute($"UPDATE Notes SET Content = 'ENCv2:x', Excerpt = '', IsLocked = 1 WHERE Id = {note.Id};");
        Assert.True(MarkerIsOnDisk());

        var initializer = new DatabaseInitializer(_factory);
        initializer.PurgeLockedNoteResidueOnce();

        Assert.False(MarkerIsOnDisk());
        Assert.Equal("1", await _settingsRepo.GetAsync(DatabaseInitializer.LockedResiduePurgedKey));
        Assert.True(initializer.RunQuickCheck().IsHealthy);
    }

    [Fact]
    public async Task BackupDatabaseSnapshot_ContainsNoLockOrDpapiSecrets()
    {
        await _settingsRepo.SetAsync("DashboardLockSalt", "PROBESALT");
        await _settingsRepo.SetAsync("DashboardLockHash", "PROBEHASH");
        await _settingsRepo.SetAsync("SecretaryName", "KORUNACAK");
        await new DpapiSecretStore(_settingsRepo).SetSecretAsync("Token", "deger");

        var zipPath = Path.Combine(_tempDir, "backup.zip");
        await _backupService.CreateFullZipBackupAsync(zipPath);

        var snapshotPath = Path.Combine(_tempDir, "snapshot.db");
        using (var archive = ZipFile.OpenRead(zipPath))
        {
            archive.GetEntry("notum.db")!.ExtractToFile(snapshotPath);
        }

        var raw = await File.ReadAllBytesAsync(snapshotPath);
        Assert.False(Contains(raw, "PROBESALT"));
        Assert.False(Contains(raw, "PROBEHASH"));
        Assert.False(Contains(raw, "Secret_Token"));
        Assert.True(Contains(raw, "KORUNACAK"));
        Assert.Equal("PROBEHASH", await _settingsRepo.GetAsync("DashboardLockHash")); // live database is untouched
    }

    [Fact] // Exceeds the former 250 MB restore limit and, being all zeros, the compression ratio limit.
    public async Task LargeAndHighlyCompressibleBackup_CanBeRestored()
    {
        const int fileCount = 3;
        const long fileSize = 90L * 1024 * 1024;
        var note = await _noteRepo.CreateAsync("Ekli", "İçerik");
        var noteDir = Path.Combine(_factory.AttachmentsRoot, note.Id.ToString());
        Directory.CreateDirectory(noteDir);
        for (int i = 0; i < fileCount; i++)
        {
            using (var fs = File.Create(Path.Combine(noteDir, $"{i}.bin"))) fs.SetLength(fileSize);
            await _attachmentRepo.AddAsync(note.Id, $"{i}.bin", Path.Combine(note.Id.ToString(), $"{i}.bin"), fileSize);
        }

        var zipPath = Path.Combine(_tempDir, "large.zip");
        await _backupService.CreateFullZipBackupAsync(zipPath);

        await _noteRepo.PermanentDeleteAsync(note.Id);
        Assert.Equal(1, await _backupService.RestoreFromZipBackupAsync(zipPath));

        var restored = Assert.Single(await _noteRepo.GetAllForExportAsync());
        var attachments = await _attachmentRepo.GetByNoteIdAsync(restored.Id);
        Assert.Equal(fileCount, attachments.Count);
        Assert.All(attachments, a => Assert.Equal(fileSize, new FileInfo(_factory.ResolveAttachmentPath(a.StoredPath)).Length));
    }

    [Fact]
    public async Task ScheduledBackup_OnDamagedDatabase_FailsAndKeepsExistingBackups()
    {
        await _noteRepo.CreateAsync("Büyük", new string('a', 400_000));
        var backupDir = Path.Combine(_tempDir, "Yedekler");
        Directory.CreateDirectory(backupDir);
        for (int i = 0; i < 10; i++) File.WriteAllText(Path.Combine(backupDir, $"Notum_AutoBackup_{i}.zip"), "sağlam");
        await _settingsRepo.SetAsync("AutoBackupFolder", backupDir);
        Execute("PRAGMA wal_checkpoint(TRUNCATE);");
        SqliteConnection.ClearAllPools();

        using (var fs = new FileStream(_factory.DatabasePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        {
            fs.Seek(-40 * 4096, SeekOrigin.End);
            fs.Write(Enumerable.Repeat((byte)0xFF, 20 * 4096).ToArray());
        }
        Assert.False(new DatabaseInitializer(_factory).RunQuickCheck().IsHealthy);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _backupService.RunScheduledBackupIfDueAsync(force: true));
        Assert.Equal(10, Directory.GetFiles(backupDir).Length);
    }

    [Fact]
    public async Task Vacuum_ReportsActualShrinkage()
    {
        var note = await _noteRepo.CreateAsync("Büyük", new string('a', 2_000_000));
        await _noteRepo.PermanentDeleteAsync(note.Id);

        var (before, after) = await new DatabaseMaintenanceService(_factory).VacuumAsync();

        Assert.True(after < before / 2, $"{before} -> {after}");
        Assert.Equal(new FileInfo(_factory.DatabasePath).Length, after);
    }

    [Fact]
    public async Task IdleTimeout_SealsVault_WhenDashboardLockIsDisabled()
    {
        await _settingsRepo.SetAsync(DashboardLockCoordinator.IdleMinutesKey, "5");
        using var autoSave = new AutoSaveService(10_000);
        using var vm = new MainViewModel(
            _noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _attachmentRepo, _settingsRepo, _themeRepo,
            autoSave, new AttachmentService(_factory, _attachmentRepo), _exportService, new InlineDispatcher());
        await vm.InitializeAsync();

        var note = await _noteRepo.CreateAsync("Kasa", "Gizli");
        var (payload, salt, hash) = NoteEncryptionService.Encrypt("Gizli", "NotParola123!");
        await _noteRepo.LockNoteAsync(note.Id, payload, salt, hash);
        await vm.OpenNoteByIdAsync(note.Id);
        var editor = vm.Workspace.Editor;
        Assert.True(await editor.UnlockWithPasswordAsync("NotParola123!"));
        editor.Content = "Gizli ve düzenlenmiş";

        Assert.False(vm.HandleIdleTime(TimeSpan.FromMinutes(4)));
        Assert.True(editor.IsNoteUnlockedInSession);

        Assert.True(vm.HandleIdleTime(TimeSpan.FromMinutes(5)));
        Assert.False(editor.IsNoteUnlockedInSession);
        Assert.Equal(string.Empty, editor.Content);
        Assert.False(vm.IsDashboardLocked);
        Assert.False(vm.HandleIdleTime(TimeSpan.FromMinutes(6))); // nothing left to seal

        await autoSave.FlushAsync();
        Assert.True(await editor.UnlockWithPasswordAsync("NotParola123!"));
        Assert.Equal("Gizli ve düzenlenmiş", editor.Content); // pending edit was saved before sealing
    }

    private sealed class InlineDispatcher : IDispatcherService
    {
        public bool CheckAccess() => true;
        public void Post(Action action) => action();
        public Task InvokeAsync(Action action) { action(); return Task.CompletedTask; }
        public Task InvokeAsync(Func<Task> asyncAction) => asyncAction();
    }
}
