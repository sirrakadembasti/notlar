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

    // Shared by backup creation and restore, so that every backup Notum creates can also be restored.
    internal const long MaxArchiveBytes = 5L * 1024 * 1024 * 1024;
    internal const int MaxArchiveEntries = 100_000;
    internal const double MaxCompressionRatio = 100.0;
    internal const long MaxBackupJsonBytes = 512L * 1024 * 1024;
    private const long RatioCheckThresholdBytes = 1024 * 1024;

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
            throw new ArgumentException(L.F($"Yedek parolası en az {PasswordSecurityPolicy.MinNewPasswordLength} karakter olmalıdır."), nameof(password));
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
                L.T("Yedek şifreleme etkin ancak kayıtlı yedek parolası okunamadı. Ayarlar > Yedekle / Dışa Aktar bölümünden parolayı yeniden belirleyin."));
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

        // The records and the files must belong together, so no note may change its files while they are collected.
        await _factory.AttachmentGate.WaitAsync();
        bool collecting = true;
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
                await RemoveSecretsFromSnapshotAsync(destConn);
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
            var files = new List<(string Path, string EntryName)>
            {
                (dbSnapshotPath, "notum.db"),
                (jsonPath, "backup.json"),
                (Path.Combine(staging, "manifest.json"), "manifest.json")
            };
            if (Directory.Exists(_factory.AttachmentsRoot))
            {
                // What could not be deleted yet may be the unencrypted file of a note that is locked by now.
                var leftovers = (await AttachmentFileJournal.CleanAsync(_factory)).Select(_factory.ResolveAttachmentPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var file in Directory.GetFiles(_factory.AttachmentsRoot, "*", SearchOption.AllDirectories))
                {
                    if (leftovers.Contains(file)) continue;
                    var rel = Path.GetRelativePath(_factory.AttachmentsRoot, file).Replace('\\', '/');
                    files.Add((file, $"Attachments/{rel}"));
                }
            }

            if (new FileInfo(jsonPath).Length > MaxBackupJsonBytes
                || files.Count > MaxArchiveEntries
                || files.Sum(f => new FileInfo(f.Path).Length) > MaxArchiveBytes)
            {
                throw new InvalidDataException(L.T("Yedek, geri yüklenebilir boyut veya dosya sayısı sınırını aşıyor; yedek oluşturulmadı."));
            }
            await Task.Run(() => PackArchive(stagingZipPath, files));
            _factory.AttachmentGate.Release();
            collecting = false;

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
            if (collecting) _factory.AttachmentGate.Release();
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Veritabanı kopyasından Dashboard Kilidi ve DPAPI sırlarını siler; silinen içeriğin sayfalarda kalan izlerini de temizler.
    /// </summary>
    private static async Task RemoveSecretsFromSnapshotAsync(SqliteConnection snapshot)
    {
        await using var cmd = snapshot.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = DELETE;
            DELETE FROM AppSettings WHERE Key LIKE 'DashboardLock%' OR Key LIKE 'Secret\_%' ESCAPE '\';
            INSERT INTO NotesFts(NotesFts) VALUES('optimize');
            VACUUM;
            """;
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Dosyaları paketler. Geri yüklemedeki Zip Bomb oran sınırına takılacak kadar iyi sıkışan dosyalar sıkıştırılmadan saklanır.
    /// </summary>
    private static void PackArchive(string zipPath, IReadOnlyList<(string Path, string EntryName)> files)
    {
        Write([]);

        HashSet<string> overCompressed;
        using (var archive = ZipFile.OpenRead(zipPath))
        {
            overCompressed = archive.Entries
                .Where(e => e.Length > RatioCheckThresholdBytes && (double)e.Length / Math.Max(1, e.CompressedLength) > MaxCompressionRatio)
                .Select(e => e.FullName)
                .ToHashSet(StringComparer.Ordinal);
        }
        if (overCompressed.Count > 0)
        {
            Write(overCompressed);
        }

        void Write(HashSet<string> storeUncompressed)
        {
            File.Delete(zipPath);
            using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            foreach (var (path, entryName) in files)
            {
                archive.CreateEntryFromFile(
                    path,
                    entryName,
                    storeUncompressed.Contains(entryName) ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
            }
        }
    }

    private static void EnsureEnoughDiskSpace(string destinationDir, long requiredBytes)
    {
        long available;
        try
        {
            available = new DriveInfo(Path.GetPathRoot(destinationDir)!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return; // Free space is unknown (e.g. UNC path); extraction itself still enforces the size limit.
        }

        if (requiredBytes > available)
        {
            throw new InvalidDataException(L.T("Yedeği açmak için diskte yeterli boş alan yok."));
        }
    }

    internal static void ExtractZipSafely(
        string zipPath,
        string destinationDir,
        long maxTotalUncompressedBytes = MaxArchiveBytes,
        int maxEntryCount = MaxArchiveEntries,
        double maxCompressionRatio = MaxCompressionRatio)
    {
        var destRoot = Path.GetFullPath(destinationDir);
        var destRootWithSep = Path.TrimEndingDirectorySeparator(destRoot) + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > maxEntryCount)
        {
            throw new InvalidDataException(L.F($"ZIP arşivi izin verilen maksimum dosya sayısını ({maxEntryCount}) aşıyor."));
        }

        EnsureEnoughDiskSpace(destRoot, archive.Entries.Sum(e => e.Length));

        long totalBytes = 0;
        var buffer = new byte[81920];

        foreach (var entry in archive.Entries)
        {
            var rawName = entry.FullName;
            if (string.IsNullOrEmpty(rawName) || rawName.Contains('\0'))
            {
                throw new InvalidDataException(L.T("ZIP arşivinde geçersiz dosya adı tespit edildi."));
            }

            if (string.IsNullOrEmpty(entry.Name)
                && (rawName.EndsWith('/') || rawName.EndsWith('\\')))
            {
                continue;
            }

            var normalized = rawName.Replace('\\', '/');
            if (normalized.StartsWith('/') || Path.IsPathRooted(rawName))
            {
                throw new InvalidDataException(L.F($"ZIP arşivinde mutlak yol engellendi: {rawName}"));
            }

            var segments = normalized.Split('/');
            if (segments.Any(s => s == ".."))
            {
                throw new InvalidDataException(L.F($"ZIP arşivinde dizin kaçışı (Zip Slip) engellendi: {rawName}"));
            }

            var targetPath = Path.GetFullPath(Path.Combine(destRoot, rawName.Replace('/', Path.DirectorySeparatorChar)));
            if (!targetPath.StartsWith(destRootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(L.F($"ZIP arşivinde güvensiz hedef yol (Zip Slip) engellendi: {rawName}"));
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
                        throw new InvalidDataException(L.T("ZIP arşivi izin verilen maksimum açılmış boyut limitini aşıyor (Zip Bomb koruması)."));
                    }

                    if (entryActualBytes > RatioCheckThresholdBytes
                        && entry.CompressedLength > 0
                        && (double)entryActualBytes / entry.CompressedLength > maxCompressionRatio)
                    {
                        throw new InvalidDataException(L.F($"ZIP arşivinde aşırı sıkıştırma oranı tespit edildi (Zip Bomb koruması): {rawName}"));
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
            throw new FileNotFoundException(L.T("Yedek arşivi bulunamadı."), zipPath);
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

            await Task.Run(() => ExtractZipSafely(archivePath, staging));

            var jsonPath = Path.Combine(staging, "backup.json");
            if (!File.Exists(jsonPath))
            {
                throw new InvalidOperationException(L.T("ZIP yedeği içinde backup.json bulunamadı."));
            }

            var attSource = Path.Combine(staging, "Attachments");
            if (_exportService is ExportService concreteExport)
            {
                int imported = await concreteExport.ImportJsonBackupAsync(
                    jsonPath,
                    attSource,
                    _factory,
                    new AttachmentRepository(_factory),
                    new TemplateRepository(_factory),
                    MaxBackupJsonBytes);

                // Legacy fallback: if backup.json has no Attachment metadata, safely copy raw Attachments/ with strict separator check.
                NotumBackupDto? dto;
                await using (var jsonStream = File.OpenRead(jsonPath))
                {
                    dto = await JsonSerializer.DeserializeAsync<NotumBackupDto>(jsonStream);
                }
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

        // A damaged database must not rotate the last healthy backups out of the retention window.
        var health = await Task.Run(() => new DatabaseInitializer(_factory).RunQuickCheck());
        if (!health.IsHealthy)
        {
            throw new InvalidOperationException(
                L.T("Veritabanında bozulma tespit edildiği için otomatik yedek alınmadı; mevcut yedekler korunuyor. Son sağlam yedeğinizi geri yükleyin."));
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

        PruneOldBackups(folder, CollectionLimits.MaxAutoBackupTotalBytes);
        return filePath;
    }

    /// <summary>
    /// Keeps the newest backups up to the count and total size limits. The newest few stay whatever their size,
    /// so a large archive cannot leave the user with a single backup.
    /// </summary>
    internal static void PruneOldBackups(string folder, long maxTotalBytes)
    {
        try
        {
            var backups = Directory.GetFiles(folder, "Notum_AutoBackup_*.zip")
                .Concat(Directory.GetFiles(folder, $"Notum_AutoBackup_*{BackupEncryptionService.EncryptedExtension}"))
                .Select(path => new FileInfo(path))
                .OrderByDescending(file => file.CreationTimeUtc)
                .ToList();
            long totalBytes = 0;
            for (int i = 0; i < backups.Count; i++)
            {
                totalBytes += backups[i].Length;
                if (i < CollectionLimits.MinAutoBackups) continue;
                if (i < CollectionLimits.MaxAutoBackups && totalBytes <= maxTotalBytes) continue;
                try { backups[i].Delete(); } catch { }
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
