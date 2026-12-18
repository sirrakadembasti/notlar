using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Notum.App.Data;

namespace Notum.App.Services;

public class BackupService : IBackupService
{
    private const int MaxRetainedAutoBackups = 10;

    private readonly SqliteConnectionFactory _factory;
    private readonly IExportService _exportService;
    private readonly ISettingsRepository _settingsRepo;
    private DispatcherTimer? _timer;
    private bool _disposed;

    public BackupService(
        SqliteConnectionFactory factory,
        IExportService exportService,
        ISettingsRepository settingsRepo)
    {
        _factory = factory;
        _exportService = exportService;
        _settingsRepo = settingsRepo;
    }

    public void Start()
    {
        if (_timer is not null) return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _timer.Tick += (_, _) => _ = AppLogger.RunSafeAsync(() => RunScheduledBackupIfDueAsync(), "BackupService.Tick");
        _timer.Start();
        _ = AppLogger.RunSafeAsync(() => RunScheduledBackupIfDueAsync(), "BackupService.Startup");
    }

    public async Task CreateFullZipBackupAsync(string targetZipPath)
    {
        var dir = Path.GetDirectoryName(targetZipPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var staging = Path.Combine(Path.GetTempPath(), $"NotumZipStage_{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);

        try
        {
            // 1. Hot-backup SQLite database safely via SQLite Backup API
            var dbSnapshotPath = Path.Combine(staging, "notum.db");
            await using (var sourceConn = _factory.CreateConnection())
            await using (var destConn = new SqliteConnection($"Data Source={dbSnapshotPath};Pooling=False;"))
            {
                await destConn.OpenAsync();
                sourceConn.BackupDatabase(destConn);
            }

            // 2. Full portable JSON export
            var jsonPath = Path.Combine(staging, "backup.json");
            await _exportService.ExportJsonAsync(jsonPath);

            // 3. Manifest metadata
            var manifest = JsonSerializer.Serialize(new
            {
                CreatedUtc = DateTime.UtcNow.ToString("O"),
                AppVersion = "2.0",
                SchemaVersion = DatabaseInitializer.CurrentSchemaVersion
            });
            await File.WriteAllTextAsync(Path.Combine(staging, "manifest.json"), manifest);

            // 4. Package database snapshot, JSON, manifest, and all Attachments
            if (File.Exists(targetZipPath))
            {
                File.Delete(targetZipPath);
            }

            using var archive = ZipFile.Open(targetZipPath, ZipArchiveMode.Create);
            archive.CreateEntryFromFile(dbSnapshotPath, "notum.db", CompressionLevel.Optimal);
            archive.CreateEntryFromFile(jsonPath, "backup.json", CompressionLevel.Optimal);
            archive.CreateEntryFromFile(Path.Combine(staging, "manifest.json"), "manifest.json", CompressionLevel.Optimal);

            if (Directory.Exists(_factory.AttachmentsRoot))
            {
                foreach (var file in Directory.GetFiles(_factory.AttachmentsRoot, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(_factory.AttachmentsRoot, file).Replace('\\', '/');
                    archive.CreateEntryFromFile(file, $"Attachments/{rel}", CompressionLevel.Optimal);
                }
            }
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    public async Task<int> RestoreFromZipBackupAsync(string zipPath)
    {
        if (!File.Exists(zipPath))
        {
            throw new FileNotFoundException("Yedek arşivi bulunamadı.", zipPath);
        }

        var staging = Path.Combine(Path.GetTempPath(), $"NotumZipRestore_{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);

        try
        {
            ZipFile.ExtractToDirectory(zipPath, staging, overwriteFiles: true);

            var attSource = Path.Combine(staging, "Attachments");
            if (Directory.Exists(attSource))
            {
                Directory.CreateDirectory(_factory.AttachmentsRoot);
                var attRootFull = Path.GetFullPath(_factory.AttachmentsRoot);
                foreach (var file in Directory.GetFiles(attSource, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(attSource, file);
                    var dest = Path.GetFullPath(Path.Combine(attRootFull, rel));
                    if (!dest.StartsWith(attRootFull, StringComparison.OrdinalIgnoreCase)) continue;
                    var destDir = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrWhiteSpace(destDir)) Directory.CreateDirectory(destDir);
                    File.Copy(file, dest, overwrite: true);
                }
            }

            var jsonPath = Path.Combine(staging, "backup.json");
            if (!File.Exists(jsonPath))
            {
                throw new InvalidOperationException("ZIP yedeği içinde backup.json bulunamadı.");
            }

            return await _exportService.ImportJsonBackupAsync(jsonPath);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    public async Task<string?> RunScheduledBackupIfDueAsync(bool force = false)
    {
        var all = await _settingsRepo.GetAllAsync();
        bool enabled = string.Equals(all.GetValueOrDefault("AutoBackupEnabled", "false"), "true", StringComparison.OrdinalIgnoreCase);
        if (!enabled && !force)
        {
            return null;
        }

        int intervalHours = int.TryParse(all.GetValueOrDefault("AutoBackupIntervalHours", "24"), out var h)
            ? Math.Clamp(h, 1, 720)
            : 24;

        var lastRaw = all.GetValueOrDefault("LastAutoBackupUtc", string.Empty);
        if (!force && DateTime.TryParse(lastRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var lastUtc))
        {
            if (DateTime.UtcNow - lastUtc.ToUniversalTime() < TimeSpan.FromHours(intervalHours))
            {
                return null;
            }
        }

        var folder = all.GetValueOrDefault("AutoBackupFolder", string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(folder))
        {
            var dbDir = Path.GetDirectoryName(_factory.DatabasePath)
                        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notum");
            folder = Path.Combine(dbDir, "Backups");
        }
        Directory.CreateDirectory(folder);

        var filePath = Path.Combine(folder, $"Notum_AutoBackup_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
        await CreateFullZipBackupAsync(filePath);
        await _settingsRepo.SetAsync("LastAutoBackupUtc", SqliteTime.ToUtcIso(DateTime.UtcNow));

        PruneOldBackups(folder, MaxRetainedAutoBackups);
        return filePath;
    }

    private static void PruneOldBackups(string folder, int keepCount)
    {
        try
        {
            var oldFiles = Directory.GetFiles(folder, "Notum_AutoBackup_*.zip")
                .OrderByDescending(File.GetCreationTimeUtc)
                .Skip(keepCount)
                .ToList();
            foreach (var f in oldFiles)
            {
                try { File.Delete(f); } catch { }
            }
        }
        catch
        {
            // Ignore pruning errors
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Stop();
        _timer = null;
        GC.SuppressFinalize(this);
    }
}
