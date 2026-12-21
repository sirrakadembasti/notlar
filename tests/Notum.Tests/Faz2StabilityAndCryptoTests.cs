using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views.Dialogs;
using Xunit;

namespace Notum.Tests;

public class Faz2StabilityAndCryptoTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly NoteRepository _noteRepo;
    private readonly NotebookRepository _notebookRepo;
    private readonly TagRepository _tagRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly SettingsRepository _settingsRepo;
    private readonly ThemeRepository _themeRepo;
    private readonly AttachmentRepository _attachmentRepo;
    private readonly TemplateRepository _templateRepo;

    public Faz2StabilityAndCryptoTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumFaz2Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "faz2.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _noteRepo = new NoteRepository(_factory);
        _notebookRepo = new NotebookRepository(_factory);
        _tagRepo = new TagRepository(_factory);
        _reminderRepo = new ReminderRepository(_factory);
        _settingsRepo = new SettingsRepository(_factory);
        _themeRepo = new ThemeRepository(_factory);
        _attachmentRepo = new AttachmentRepository(_factory);
        _templateRepo = new TemplateRepository(_factory);
    }

    [Fact] // SEC-05
    public void NoteEncryptionV2_UsesHkdfAndAad_RejectsUnknownPrefix_AndDecryptsLegacyV1()
    {
        var (payload, salt, hash) = NoteEncryptionService.Encrypt("Gizli V2 İçerik", "StrongPass!9", associatedData: "note:42");
        Assert.StartsWith("ENCv2:", payload);
        Assert.StartsWith("V2:", hash);
        Assert.True(NoteEncryptionService.VerifyPassword(salt, hash, "StrongPass!9"));
        Assert.False(NoteEncryptionService.VerifyPassword(salt, hash, "WrongPass!9"));

        // Correct password & AAD succeeds
        Assert.True(NoteEncryptionService.TryDecrypt(payload, salt, hash, "StrongPass!9", out var decrypted, associatedData: "note:42"));
        Assert.Equal("Gizli V2 İçerik", decrypted);

        // Wrong AAD fails authentication
        Assert.False(NoteEncryptionService.TryDecrypt(payload, salt, hash, "StrongPass!9", out _, associatedData: "note:99"));

        // Wrong password fails
        Assert.False(NoteEncryptionService.TryDecrypt(payload, salt, hash, "WrongPass!9", out _, associatedData: "note:42"));

        // Unknown / unencrypted prefix must NEVER silently return plaintext
        Assert.False(NoteEncryptionService.TryDecrypt("plain text injected", salt, hash, "StrongPass!9", out var leaked));
        Assert.Equal(string.Empty, leaked);

        // Backward compatibility with legacy ENCv1: payloads and V1 SHA256 hashes
        var (v1Payload, v1Salt, v1Hash) = NoteEncryptionService.EncryptLegacyV1ForTest("Eski V1 Veri", "LegacyPass1");
        Assert.StartsWith("ENCv1:", v1Payload);
        Assert.DoesNotContain("V2:", v1Hash);
        Assert.True(NoteEncryptionService.VerifyPassword(v1Salt, v1Hash, "LegacyPass1"));
        Assert.True(NoteEncryptionService.TryDecrypt(v1Payload, v1Salt, v1Hash, "LegacyPass1", out var v1Dec));
        Assert.Equal("Eski V1 Veri", v1Dec);
    }

    [Fact] // SEC-07
    public async Task PasswordPolicyAndThrottle_EnforceExponentialCooldown_AndMinNewPasswordLength()
    {
        // Strength evaluation
        Assert.Equal(0, PasswordSecurityPolicy.EvaluateStrength("").Score);
        Assert.True(PasswordSecurityPolicy.EvaluateStrength("Strong!Pass2026").Score >= 3);

        // Throttle progression with deterministic clock
        var now = DateTimeOffset.UtcNow;
        var throttle = new PasswordAttemptThrottle(() => now);
        Assert.Equal(0, throttle.RegisterFailure());
        Assert.Equal(0, throttle.RegisterFailure());
        Assert.Equal(0, throttle.RegisterFailure());
        Assert.False(throttle.IsLockedOut(out _));

        Assert.Equal(2, throttle.RegisterFailure()); // 4th failure -> 2s
        Assert.True(throttle.IsLockedOut(out var rem1));
        Assert.Equal(2, rem1);

        now = now.AddSeconds(3);
        Assert.False(throttle.IsLockedOut(out _));
        Assert.Equal(5, throttle.RegisterFailure()); // 5th failure -> 5s
        now = now.AddSeconds(6);
        Assert.Equal(15, throttle.RegisterFailure()); // 6th failure -> 15s
        now = now.AddSeconds(16);
        Assert.Equal(60, throttle.RegisterFailure()); // 7th failure -> 60s
        throttle.Reset();
        Assert.Equal(0, throttle.FailedAttempts);
        Assert.False(throttle.IsLockedOut(out _));

        // MainViewModel dashboard unlock enforces throttle & SettingsViewModel enforces min 8 chars
        var autoSave = new AutoSaveService(10_000);
        var exp = new ExportService(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _settingsRepo, _themeRepo, _attachmentRepo, _templateRepo, _factory);
        using var vm = new MainViewModel(
            _noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _attachmentRepo, _settingsRepo, _themeRepo,
            autoSave, new AttachmentService(_factory, _attachmentRepo), exp, new ImmediateDispatcherService());
        await vm.InitializeAsync();

        var settingsVm = new SettingsViewModel(
            _settingsRepo, _themeRepo, _notebookRepo, _tagRepo, _factory.DatabasePath,
            () => vm.LoadSettingsAsync());
        await settingsVm.InitializeAsync();

        Assert.False(await settingsVm.EnableDashboardLockAsync("1234567", "1234567")); // 7 chars rejected
        Assert.True(await settingsVm.EnableDashboardLockAsync("ValidPass8", "ValidPass8"));
        vm.LockDashboard();

        var vmClock = DateTimeOffset.UtcNow;
        vm.DashboardUnlockThrottle = new PasswordAttemptThrottle(() => vmClock);
        Assert.False(vm.TryUnlockDashboard("wrong1"));
        Assert.False(vm.TryUnlockDashboard("wrong2"));
        Assert.False(vm.TryUnlockDashboard("wrong3"));
        Assert.False(vm.TryUnlockDashboard("wrong4")); // Triggers 2s lockout

        // Even the CORRECT password must be rejected during lockout
        Assert.False(vm.TryUnlockDashboard("ValidPass8"));
        Assert.Contains("bekleyin", vm.DashboardUnlockError, StringComparison.OrdinalIgnoreCase);

        vmClock = vmClock.AddSeconds(3);
        Assert.True(vm.TryUnlockDashboard("ValidPass8"));
        autoSave.Dispose();
    }

    [Fact] // DEF-03
    public async Task AutoSaveService_ConcurrentScheduleFlushAndDispose_DoNotThrow()
    {
        for (int round = 0; round < 10; round++)
        {
            var service = new AutoSaveService(delayMs: 50);
            int counter = 0;
            var tasks = new List<Task>();
            for (int i = 0; i < 8; i++)
            {
                service.ScheduleSave(async () =>
                {
                    await Task.Delay(10);
                    Interlocked.Increment(ref counter);
                });
                if (i % 2 == 0)
                {
                    tasks.Add(Task.Run(() => service.FlushAsync()));
                }
            }
            tasks.Add(Task.Run(() => service.Dispose()));
            await Task.WhenAll(tasks);
        }
    }

    [Fact] // DEF-04
    public async Task AtomicBulkAndSettingsRepositories_PersistCleanlyInSingleTransaction()
    {
        await _settingsRepo.SetManyAsync(new Dictionary<string, string>
        {
            ["BulkKeyA"] = "1",
            ["BulkKeyB"] = "2",
            ["BulkKeyC"] = "3"
        });
        Assert.Equal("1", await _settingsRepo.GetAsync("BulkKeyA"));
        Assert.Equal("2", await _settingsRepo.GetAsync("BulkKeyB"));
        Assert.Equal("3", await _settingsRepo.GetAsync("BulkKeyC"));

        var nb = await _notebookRepo.CreateAsync("Atomik Klasör", "#10B981");
        var n1 = await _noteRepo.CreateAsync("Atomik 1", "A");
        var n2 = await _noteRepo.CreateAsync("Atomik 2", "B");

        await _noteRepo.BulkMoveToNotebookAsync([n1.Id, n2.Id], nb.Id);
        await _tagRepo.BulkAddTagToNotesAsync([n1.Id, n2.Id], "atomik-tag");
        Assert.Equal(nb.Id, (await _noteRepo.GetByIdAsync(n1.Id))!.NotebookId);
        Assert.Contains((await _noteRepo.GetByIdAsync(n2.Id))!.Tags, t => t.Name == "atomik-tag");

        await _noteRepo.BulkSetArchivedAsync([n1.Id], true);
        Assert.True((await _noteRepo.GetByIdAsync(n1.Id))!.IsArchived);

        await _noteRepo.BulkSoftDeleteAsync([n2.Id]);
        Assert.True((await _noteRepo.GetByIdAsync(n2.Id))!.IsDeleted);

        var r1 = await _reminderRepo.CreateAsync(n1.Id, "R1", DateTime.Now.AddMinutes(-5));
        var r2 = await _reminderRepo.CreateAsync(n1.Id, "R2", DateTime.Now.AddMinutes(-1));
        await _reminderRepo.MarkNotifiedManyAsync([r1.Id, r2.Id]);
        var allRems = await _reminderRepo.GetByNoteIdAsync(n1.Id);
        Assert.All(allRems, r => Assert.NotNull(r.NotifiedAt));
    }

    [Fact] // DEF-05
    public async Task AppLogger_RotatesLogsWithLimit_AndImportServicesEnforceSizeLimitsAndIsolation()
    {
        // 1. Log rotation capped at MaxArchives = 3
        var logDir = Path.Combine(_tempDir, "logs");
        for (int i = 0; i < 8; i++)
        {
            AppLogger.WriteEntryToDir(logDir, "app.log", $"S{i}", new string('X', 200), maxBytes: 150, maxArchives: 3);
        }
        Assert.True(File.Exists(Path.Combine(logDir, "app.log")));
        Assert.True(File.Exists(Path.Combine(logDir, "app.log.1")));
        Assert.True(File.Exists(Path.Combine(logDir, "app.log.2")));
        Assert.True(File.Exists(Path.Combine(logDir, "app.log.3")));
        Assert.False(File.Exists(Path.Combine(logDir, "app.log.4")));

        // 2. MarkdownImportService skips oversized >10MB file while importing valid file
        var goodMd = Path.Combine(_tempDir, "valid.md");
        var hugeMd = Path.Combine(_tempDir, "huge.md");
        await File.WriteAllTextAsync(goodMd, "# Geçerli Not\nİçerik");
        using (var fs = new FileStream(hugeMd, FileMode.Create, FileAccess.Write))
        {
            fs.SetLength(MarkdownImportService.MaxMarkdownFileBytes + 1024);
        }

        var mdImport = new MarkdownImportService(_noteRepo, _notebookRepo, _tagRepo);
        var result = await mdImport.ImportMarkdownFilesAsync([hugeMd, goodMd]);
        Assert.Equal(1, result.ImportedCount);
        Assert.Equal(1, result.FailedCount);
        Assert.Single(result.FailedFiles);

        // 3. ExportService.ImportJsonBackupAsync rejects oversized >50MB JSON file
        var hugeJson = Path.Combine(_tempDir, "huge.json");
        using (var fs = new FileStream(hugeJson, FileMode.Create, FileAccess.Write))
        {
            fs.SetLength(ExportService.MaxImportJsonBytes + 1024);
        }

        var exp = new ExportService(_noteRepo, _notebookRepo, _tagRepo, _reminderRepo, _settingsRepo, _themeRepo);
        await Assert.ThrowsAsync<InvalidDataException>(() => exp.ImportJsonBackupAsync(hugeJson));
    }

    [Fact] // BUG-05
    public async Task WpfDispatcherService_DoesNotRunCallbackOnBackgroundThread_AfterDispatcherShutdown()
    {
        Dispatcher? deadDispatcher = null;
        var ready = new ManualResetEventSlim(false);
        var staThread = new Thread(() =>
        {
            deadDispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        });
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(5)));

        deadDispatcher!.InvokeShutdown();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(5)));

        var service = new WpfDispatcherService(deadDispatcher);
        bool executed = false;
        service.Post(() => executed = true);
        await service.InvokeAsync(() => executed = true);
        await service.InvokeAsync(() => { executed = true; return Task.CompletedTask; });
        Assert.False(executed);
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

[Collection("WpfUi")]
public class Faz2WpfUiTests
{
    [Fact] // BUG-04 + SEC-07 PasswordDialog strength indicator STA test
    public Task DialogDragHelper_TreatsPasswordBoxAsInteractive_AndPasswordDialogRendersStrengthIndicator() => WpfTestHost.RunAsync(() =>
    {
        using var bindingGate = new WpfUiVerificationTests.BindingErrorCapture();
        var pwdBox = new PasswordBox();
        Assert.True(DialogDragHelper.IsInteractiveOrigin(pwdBox));

        var dlg = new PasswordDialog("Yeni Parola Belirle", requireConfirmation: true);
        dlg.Measure(new Size(420, 460));
        dlg.Arrange(new Rect(0, 0, 420, 460));
        dlg.UpdateLayout();

        var strengthPanel = Assert.IsType<StackPanel>(dlg.FindName("StrengthPanel"));
        Assert.Equal(Visibility.Visible, strengthPanel.Visibility);
        Assert.Empty(bindingGate.Errors);
        return Task.CompletedTask;
    });
}
