using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Services.Sync;

namespace Notum.App.Services;

public class BackupService : IBackupService
{
    private const int MaxRetainedAutoBackups = 10;
    internal const string EncryptionEnabledKey = "BackupEncryptionEnabled";
    internal const string EncryptionSecretKey = "BackupPassword";

    private readonly SqliteConnectionFactory _factory;
    private readonly IExportService _exportService;
    private readonly ISettingsRepository _settingsRepo;
    private readonly ISecretStore _secretStore;
    private DispatcherTimer? _timer;
    private bool _disposed;

    public BackupService(
        SqliteConnectionFactory factory,
        IExportService exportService,
        ISettingsRepository settingsRepo,
        ISecretStore? secretStore = null)
    {
        _factory = factory;
        _exportService = exportService;
        _settingsRepo = settingsRepo;
        _secretStore = secretStore ?? new DpapiSecretStore(settingsRepo);
    }

    public async Task<bool> IsEncryptionEnabledAsync() =>
        string.Equals(await _settingsRepo.GetAsync(EncryptionEnabledKey, "false"), "true", StringComparison.OrdinalIgnoreCase);

    public async Task EnableEncryptionAsync(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < PasswordSecurityPolicy.MinNewPasswordLength)
        {
            throw new ArgumentException($"Yedek parolası en az {PasswordSecurityPolicy.MinNewPasswordLength} karakter olmalıdır.", nameof(password));
        }

        await _secretStore.SetSecretAsync(EncryptionSecretKey, password);
        await _settingsRepo.SetAsync(EncryptionEnabledKey, "true");
    }

    public async Task DisableEncryptionAsync()
    {
        await _settingsRepo.SetAsync(EncryptionEnabledKey, "false");
        await _secretStore.RemoveSecretAsync(EncryptionSecretKey);
    }

    /// <summary>
    /// Şifreleme etkinse kayıtlı parolayı döndürür; parola okunamıyorsa düz yedeğe sessizce düşmek yerine hata verir (fail-closed).
    /// </summary>
    private async Task<string?> ResolveEncryptionPasswordAsync()
    {
        if (!await IsEncryptionEnabledAsync()) return null;
        var password = await _secretStore.GetSecretAsync(EncryptionSecretKey);
        if (string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException(
                "Yedek şifreleme etkin ancak kayıtlı yedek parolası okunamadı. Ayarlar > Yedekle / Dışa Aktar bölümünden parolayı yeniden belirleyin.");
        }
        return password;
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
        var encryptionPassword = await ResolveEncryptionPasswordAsync();

        var dir = Path.GetDirectoryName(targetZipPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var staging = Path.Combine(Path.GetTempPath(), $"NotumZipStage_{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);

        try
        {
            var stagingZipPath = Path.Combine(staging, "package.zip");

            // 1. Hot-backup SQLite database safely via SQLite Backup API
            var dbSnapshotPath = Path.Combine(staging, "notum.db");
            await using (var sourceConn = _factory.CreateConnection())
            await using (var destConn = new SqliteConnection($"Data Source={dbSnapshotPath};Pooling=False;"))
            {
                await destConn.OpenAsync();
                sourceConn.BackupDatabase(destConn);
            }

            // 2. Full portable JSON export (includes attachments & custom templates metadata)
            var jsonPath = Path.Combine(staging, "backup.json");
            if (_exportService is ExportService concreteExport)
            {
                await concreteExport.ExportJsonForBackupAsync(
                    jsonPath,
                    new AttachmentRepository(_factory),
                    new TemplateRepository(_factory));
            }
            else
            {
                await _exportService.ExportJsonAsync(jsonPath);
            }

            // 3. Manifest metadata
            var manifest = JsonSerializer.Serialize(new
            {
                CreatedUtc = DateTime.UtcNow.ToString("O"),
                AppVersion = "2.0",
                SchemaVersion = DatabaseInitializer.CurrentSchemaVersion
            });
            await File.WriteAllTextAsync(Path.Combine(staging, "manifest.json"), manifest);

            // 4. Package database snapshot, JSON, manifest, and all Attachments into a staging ZIP
            using (var archive = ZipFile.Open(stagingZipPath, ZipArchiveMode.Create))
            {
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

            // 5. Finalize: encrypt into .notumbak envelope or move plain ZIP into place
            if (encryptionPassword is not null)
            {
                await BackupEncryptionService.EncryptFileAsync(stagingZipPath, targetZipPath, encryptionPassword);
            }
            else
            {
                File.Move(stagingZipPath, targetZipPath, overwrite: true);
            }
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    internal static void ExtractZipSafely(
        string zipPath,
        string destinationDir,
        long maxTotalUncompressedBytes = 250L * 1024 * 1024,
        int maxEntryCount = 10_000,
        double maxCompressionRatio = 100.0)
    {
        var destRoot = Path.GetFullPath(destinationDir);
        var destRootWithSep = Path.TrimEndingDirectorySeparator(destRoot) + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > maxEntryCount)
        {
            throw new InvalidDataException($"ZIP arşivi izin verilen maksimum dosya sayısını ({maxEntryCount}) aşıyor.");
        }

        long totalBytes = 0;
        var buffer = new byte[81920];

        foreach (var entry in archive.Entries)
        {
            var rawName = entry.FullName;
            if (string.IsNullOrEmpty(rawName) || rawName.Contains('\0'))
            {
                throw new InvalidDataException("ZIP arşivinde geçersiz dosya adı tespit edildi.");
            }

            if (string.IsNullOrEmpty(entry.Name)
                && (rawName.EndsWith('/') || rawName.EndsWith('\\')))
            {
                continue;
            }

            var normalized = rawName.Replace('\\', '/');
            if (normalized.StartsWith('/') || Path.IsPathRooted(rawName))
            {
                throw new InvalidDataException($"ZIP arşivinde mutlak yol engellendi: {rawName}");
            }

            var segments = normalized.Split('/');
            if (segments.Any(s => s == ".."))
            {
                throw new InvalidDataException($"ZIP arşivinde dizin kaçışı (Zip Slip) engellendi: {rawName}");
            }

            var targetPath = Path.GetFullPath(Path.Combine(destRoot, rawName.Replace('/', Path.DirectorySeparatorChar)));
            if (!targetPath.StartsWith(destRootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"ZIP arşivinde güvensiz hedef yol (Zip Slip) engellendi: {rawName}");
            }

            var targetDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            long entryActualBytes = 0;
            using (var srcStream = entry.Open())
            using (var dstStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                int read;
                while ((read = srcStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    entryActualBytes += read;
                    totalBytes += read;
                    if (totalBytes > maxTotalUncompressedBytes)
                    {
                        throw new InvalidDataException("ZIP arşivi izin verilen maksimum açılmış boyut limitini aşıyor (Zip Bomb koruması).");
                    }

                    if (entryActualBytes > 1024 * 1024
                        && entry.CompressedLength > 0
                        && (double)entryActualBytes / entry.CompressedLength > maxCompressionRatio)
                    {
                        throw new InvalidDataException($"ZIP arşivinde aşırı sıkıştırma oranı tespit edildi (Zip Bomb koruması): {rawName}");
                    }

                    dstStream.Write(buffer, 0, read);
                }
            }
        }
    }

    public async Task<int> RestoreFromZipBackupAsync(string zipPath, string? password = null)
    {
        if (!File.Exists(zipPath))
        {
            throw new FileNotFoundException("Yedek arşivi bulunamadı.", zipPath);
        }

        var staging = Path.Combine(Path.GetTempPath(), $"NotumZipRestore_{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        string? decryptedZipPath = null;

        try
        {
            var archivePath = zipPath;
            if (BackupEncryptionService.IsEncryptedBackup(zipPath))
            {
                var effectivePassword = !string.IsNullOrEmpty(password)
                    ? password
                    : await _secretStore.GetSecretAsync(EncryptionSecretKey);
                if (string.IsNullOrEmpty(effectivePassword))
                {
                    throw new BackupPasswordRequiredException(wasPasswordRejected: false);
                }

                decryptedZipPath = Path.Combine(Path.GetTempPath(), $"NotumZipDecrypt_{Guid.NewGuid():N}.zip");
                try
                {
                    await BackupEncryptionService.DecryptFileAsync(zipPath, decryptedZipPath, effectivePassword);
                }
                catch (CryptographicException)
                {
                    throw new BackupPasswordRequiredException(wasPasswordRejected: !string.IsNullOrEmpty(password));
                }
                archivePath = decryptedZipPath;
            }

            ExtractZipSafely(archivePath, staging);

            var jsonPath = Path.Combine(staging, "backup.json");
            if (!File.Exists(jsonPath))
            {
                throw new InvalidOperationException("ZIP yedeği içinde backup.json bulunamadı.");
            }

            var attSource = Path.Combine(staging, "Attachments");
            if (_exportService is ExportService concreteExport)
            {
                int imported = await concreteExport.ImportJsonBackupAsync(
                    jsonPath,
                    attSource,
                    _factory,
                    new AttachmentRepository(_factory),
                    new TemplateRepository(_factory));

                // Legacy fallback: if backup.json has no Attachment metadata, safely copy raw Attachments/ with strict separator check.
                var jsonText = await File.ReadAllTextAsync(jsonPath);
                var dto = JsonSerializer.Deserialize<NotumBackupDto>(jsonText);
                if ((dto?.Attachments is null || dto.Attachments.Count == 0) && Directory.Exists(attSource))
                {
                    CopyLegacyAttachmentsSafely(attSource, _factory.AttachmentsRoot);
                }

                return imported;
            }

            if (Directory.Exists(attSource))
            {
                CopyLegacyAttachmentsSafely(attSource, _factory.AttachmentsRoot);
            }
            return await _exportService.ImportJsonBackupAsync(jsonPath);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
            try { if (decryptedZipPath is not null && File.Exists(decryptedZipPath)) File.Delete(decryptedZipPath); } catch { }
        }
    }

    private static void CopyLegacyAttachmentsSafely(string attSource, string attachmentsRoot)
    {
        Directory.CreateDirectory(attachmentsRoot);
        var attRootFull = Path.GetFullPath(attachmentsRoot);
        var attRootWithSep = Path.TrimEndingDirectorySeparator(attRootFull) + Path.DirectorySeparatorChar;
        foreach (var file in Directory.GetFiles(attSource, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(attSource, file);
            var dest = Path.GetFullPath(Path.Combine(attRootFull, rel));
            if (!dest.StartsWith(attRootWithSep, StringComparison.OrdinalIgnoreCase)) continue;
            var destDir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrWhiteSpace(destDir)) Directory.CreateDirectory(destDir);
            File.Copy(file, dest, overwrite: true);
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

        var extension = await IsEncryptionEnabledAsync() ? BackupEncryptionService.EncryptedExtension : ".zip";
        var filePath = Path.Combine(folder, $"Notum_AutoBackup_{DateTime.Now:yyyyMMdd_HHmmss}{extension}");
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
                .Concat(Directory.GetFiles(folder, $"Notum_AutoBackup_*{BackupEncryptionService.EncryptedExtension}"))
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
