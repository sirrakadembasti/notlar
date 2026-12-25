using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public class AttachmentService : IAttachmentService, IDisposable
{
    public const double DefaultMaxAttachmentSizeMb = 3.0;

    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".bat", ".cmd", ".ps1", ".ps2", ".psm1", ".psd1", ".vbs", ".vbe",
        ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".com", ".scr", ".pif", ".hta",
        ".lnk", ".url", ".reg", ".inf", ".dll", ".cpl", ".msc", ".jar",
        ".docm", ".xlsm", ".pptm", ".iso", ".img", ".vhd", ".vhdx",
        ".chm", ".application", ".appref-ms", ".gadget", ".scf"
    };

    public static bool IsDangerousFileName(string? fileNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(fileNameOrPath))
        {
            return false;
        }

        var trimmed = fileNameOrPath.TrimEnd(' ', '.');
        var ext = Path.GetExtension(trimmed);
        return !string.IsNullOrEmpty(ext) && DangerousExtensions.Contains(ext);
    }

    private readonly SqliteConnectionFactory _factory;
    private readonly IAttachmentRepository _repository;
    private readonly string _openedRoot;
    private readonly Timer _retryTimer;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>Dosyayı varsayılan programıyla açar; testler gerçek program başlatmasın diye değiştirilebilir.</summary>
    internal Action<string> Launch { get; set; } = path => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    public long MaxFileSizeBytes { get; private set; } = (long)(DefaultMaxAttachmentSizeMb * 1024 * 1024);
    public double MaxFileSizeMb => Math.Round(MaxFileSizeBytes / (1024.0 * 1024.0), 2);
    public Func<string, string, bool>? ConfirmOpenDangerousFile { get; set; }

    public AttachmentService(SqliteConnectionFactory factory, IAttachmentRepository repository)
    {
        _factory = factory;
        _repository = repository;
        _openedRoot = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(factory.DatabasePath))!, "acilan-ekler");
        _retryTimer = new Timer(_ => _ = AppLogger.RunSafeAsync(RetryCleanUpAsync, "AttachmentService.Retry"));
    }

    public void UpdateMaxFileSizeMb(double maxSizeMb)
    {
        double clamped = Math.Clamp(maxSizeMb, 0.5, CollectionLimits.MaxAttachmentMegabytesPerNote);
        MaxFileSizeBytes = (long)(clamped * 1024 * 1024);
    }

    public async Task<Attachment> AttachFileAsync(long noteId, string sourceFilePath, AttachmentVault? vault = null)
    {
        if (!File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException(L.T("Eklenecek dosya bulunamadı."), sourceFilePath);
        }

        var fileName = Path.GetFileName(sourceFilePath);
        var info = new FileInfo(sourceFilePath);
        if (info.Length > MaxFileSizeBytes)
        {
            double fileMb = info.Length / (1024.0 * 1024.0);
            throw new InvalidOperationException(
                L.F($"\"{fileName}\" dosyası ({fileMb:0.##} MB), izin verilen maksimum dosya boyutu limitini ({MaxFileSizeMb:0.##} MB) aşıyor. Bu limiti Ayarlar > Genel & Editör bölümünden değiştirebilirsiniz."));
        }

        await using var source = new FileStream(sourceFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, useAsync: true);
        return await StoreAsync(noteId, fileName, source, vault);
    }

    public async Task<Attachment> AttachBytesAsync(long noteId, string fileName, byte[] data, AttachmentVault? vault = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var safeFileName = string.IsNullOrWhiteSpace(fileName) ? $"pasted_{DateTime.Now:yyyyMMdd_HHmmss}.png" : Path.GetFileName(fileName);
        if (data.LongLength > MaxFileSizeBytes)
        {
            double fileMb = data.LongLength / (1024.0 * 1024.0);
            throw new InvalidOperationException(
                L.F($"\"{safeFileName}\" dosyası ({fileMb:0.##} MB), izin verilen maksimum dosya boyutu limitini ({MaxFileSizeMb:0.##} MB) aşıyor. Bu limiti Ayarlar > Genel & Editör bölümünden değiştirebilirsiniz."));
        }

        using var source = new MemoryStream(data, writable: false);
        return await StoreAsync(noteId, safeFileName, source, vault);
    }

    private async Task<Attachment> StoreAsync(long noteId, string fileName, Stream source, AttachmentVault? vault)
    {
        await _factory.AttachmentGate.WaitAsync();
        try
        {
            // The database decides, not the caller: the note may have been locked while the file was being picked.
            bool encrypt = await IsNoteLockedAsync(noteId);
            if (encrypt && vault is null) throw new InvalidOperationException(L.T("Kilitli nota dosya eklemek için önce notun kilidini açın."));

            await EnsureRoomForAsync(noteId, source.Length);
            var noteDir = GetNoteDirectory(noteId);
            var (destPath, destStream) = OpenUniqueDestinationStream(noteDir, encrypt ? NewEncryptedName() : fileName);
            try
            {
                long size = source.Length;
                await using (destStream)
                {
                    if (encrypt)
                    {
                        await Task.Run(() => vault!.Encrypt(source, destStream));
                    }
                    else
                    {
                        await source.CopyToAsync(destStream);
                    }
                }
                var displayName = UniqueName(fileName, await _repository.GetByNoteIdAsync(noteId));
                return await _repository.AddAsync(noteId, displayName, _factory.ToRelativeAttachmentPath(destPath), size, enforceLimit: true, isEncrypted: encrypt);
            }
            catch
            {
                TryDelete(destPath);
                throw;
            }
        }
        finally
        {
            _factory.AttachmentGate.Release();
        }
    }

    private async Task<bool> IsNoteLockedAsync(long noteId)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM Notes WHERE Id = $id AND IsLocked = 1);";
        cmd.Parameters.AddWithValue("$id", noteId);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture) == 1;
    }

    private string GetNoteDirectory(long noteId)
    {
        var noteDir = Path.Combine(_factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(noteDir);
        return noteDir;
    }

    /// <summary>Diskteki ad da içeriği ele vermesin.</summary>
    internal static string NewEncryptedName() => Guid.NewGuid().ToString("N") + AttachmentVault.EncryptedExtension;

    /// <summary>Spares the copy when the limit is already reached; the insert itself makes the binding check.</summary>
    private async Task EnsureRoomForAsync(long noteId, long newBytes)
    {
        var existing = await _repository.GetByNoteIdAsync(noteId);
        if (existing.Count >= CollectionLimits.MaxAttachmentsPerNote
            || existing.Sum(a => a.FileSizeBytes) + newBytes > CollectionLimits.MaxAttachmentBytesPerNote)
        {
            throw LimitReachedException.ForAttachments();
        }
    }

    public string ResolveAttachmentPath(string storedPath) => _factory.ResolveAttachmentPath(storedPath);

    private static (string DestPath, FileStream Stream) OpenUniqueDestinationStream(string noteDir, string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int attempt = 0; attempt < 32; attempt++)
        {
            var candidateName = attempt == 0
                ? fileName
                : $"{stem}_{Guid.NewGuid().ToString("N")[..8]}{ext}";
            var candidatePath = Path.Combine(noteDir, candidateName);
            try
            {
                var stream = new FileStream(
                    candidatePath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 81920,
                    useAsync: true);
                return (candidatePath, stream);
            }
            catch (IOException) when (attempt < 31)
            {
                // Another writer created this file name concurrently; retry with a unique suffix.
            }
        }

        var fallbackPath = Path.Combine(noteDir, $"{stem}_{Guid.NewGuid():N}{ext}");
        var fallbackStream = new FileStream(
            fallbackPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true);
        return (fallbackPath, fallbackStream);
    }

    /// <summary>Metindeki görseller eki adıyla bulur; aynı adlı ikinci dosya bu yüzden numara alır.</summary>
    private static string UniqueName(string fileName, IReadOnlyCollection<Attachment> existing)
    {
        var name = fileName;
        for (int i = 2; existing.Any(a => string.Equals(a.FileName, name, StringComparison.OrdinalIgnoreCase)); i++)
        {
            name = $"{Path.GetFileNameWithoutExtension(fileName)} ({i}){Path.GetExtension(fileName)}";
        }
        return name;
    }

    private static bool TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path)) return true;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // --- Encryption of locked notes' files

    public async Task<AttachmentVault> OpenVaultAsync(long noteId, string password)
    {
        var vault = new AttachmentVault(password);
        try
        {
            var attachments = await _repository.GetByNoteIdAsync(noteId);
            await Task.Run(() =>
            {
                foreach (var attachment in attachments.Where(a => a.IsEncrypted))
                {
                    try
                    {
                        if (TryGetExistingFile(attachment, out var path) && !vault.TryAddKeyOf(path))
                        {
                            AppLogger.LogError("AttachmentService.OpenVault", new CryptographicException(L.F($"Ek {attachment.Id} bu parolayla açılamadı.")));
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // The note itself must still open; this one file reports its problem when it is used.
                        AppLogger.LogError("AttachmentService.OpenVault", ex);
                    }
                }
            });
            return vault;
        }
        catch
        {
            vault.Dispose();
            throw;
        }
    }

    public Task<IReadOnlyList<AttachmentFileChange>> EncryptAttachmentsAsync(long noteId, AttachmentVault vault, Func<IReadOnlyList<AttachmentFileChange>, Task>? commit = null) =>
        RewriteAsync(noteId, vault, encrypt: true, commit ?? (changes => CommitChangesAsync(noteId, changes)));

    public Task<IReadOnlyList<AttachmentFileChange>> DecryptAttachmentsAsync(long noteId, AttachmentVault vault, Func<IReadOnlyList<AttachmentFileChange>, Task> commit) =>
        RewriteAsync(noteId, vault, encrypt: false, commit);

    /// <summary>
    /// Bütün yeni dosyaları yazar ve geri okuyup doğrular; ancak ondan sonra <paramref name="commit"/> kayıtları tek işlemde değiştirir.
    /// Eski dosyalar en son silinir, bu yüzden nerede kesilirse kesilsin ya eski ya yeni dosyaların tamamı geçerlidir.
    /// </summary>
    private async Task<IReadOnlyList<AttachmentFileChange>> RewriteAsync(
        long noteId, AttachmentVault vault, bool encrypt, Func<IReadOnlyList<AttachmentFileChange>, Task> commit)
    {
        await _factory.AttachmentGate.WaitAsync();
        try
        {
            var changes = new List<AttachmentFileChange>();
            try
            {
                foreach (var attachment in await _repository.GetByNoteIdAsync(noteId))
                {
                    // A file that is already gone has nothing to protect or to lose.
                    if (attachment.IsEncrypted == encrypt || !TryGetExistingFile(attachment, out var oldPath)) continue;
                    try
                    {
                        changes.Add(await RewriteFileAsync(noteId, attachment, oldPath, vault, encrypt));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
                    {
                        throw new AttachmentProtectionException(attachment.FileName, encrypt, ex);
                    }
                }
                await commit(changes);
            }
            finally
            {
                // Removes the old files after the commit, or the new ones when it did not happen.
                await CleanUpFilesAsync();
            }
            return changes;
        }
        finally
        {
            _factory.AttachmentGate.Release();
        }
    }

    private async Task<AttachmentFileChange> RewriteFileAsync(long noteId, Attachment attachment, string oldPath, AttachmentVault vault, bool encrypt)
    {
        // An older version can have restored an already encrypted file without knowing it; encrypting it twice would make it useless.
        if (encrypt && await Task.Run(() => vault.TryAddKeyOf(oldPath)))
        {
            return new AttachmentFileChange(attachment.Id, attachment.StoredPath, attachment.StoredPath, IsEncrypted: true);
        }

        var noteDir = GetNoteDirectory(noteId);
        var newPath = encrypt ? Path.Combine(noteDir, NewEncryptedName()) : UnusedPath(noteDir, Path.GetFileName(attachment.FileName));
        var newStoredPath = _factory.ToRelativeAttachmentPath(newPath);
        await AttachmentFileJournal.AddAsync(_factory, newStoredPath);

        await Task.Run(() =>
        {
            // Fails while another program is still writing to the file, so that no change is lost.
            using var source = new FileStream(oldPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using (var destination = new FileStream(newPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (encrypt) vault.Encrypt(source, destination);
                else vault.Decrypt(source, destination);
                destination.Flush(flushToDisk: true);
            }
            source.Position = 0;
            using var written = new FileStream(newPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var (plain, encrypted) = encrypt ? (source, written) : (written, source);
            if (!SHA256.HashData(plain).AsSpan().SequenceEqual(HashDecrypted(encrypted, vault)))
            {
                throw new IOException(L.T("Yazılan dosya doğrulanamadı."));
            }
        });
        return new AttachmentFileChange(attachment.Id, attachment.StoredPath, newStoredPath, encrypt);
    }

    private static byte[] HashDecrypted(Stream encrypted, AttachmentVault vault)
    {
        using var sha = SHA256.Create();
        using (var sink = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write)) vault.Decrypt(encrypted, sink);
        return sha.Hash!;
    }

    private static string UnusedPath(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        return File.Exists(path)
            ? Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(fileName)}_{Guid.NewGuid().ToString("N")[..8]}{Path.GetExtension(fileName)}")
            : path;
    }

    private async Task CommitChangesAsync(long noteId, IReadOnlyList<AttachmentFileChange> changes)
    {
        // Files of an unlocked note must stay readable, so a lock removed in the meantime wins.
        if (changes.Count == 0 || !await IsNoteLockedAsync(noteId)) return;
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await AttachmentFileJournal.ApplyAsync(conn, tx, changes);
        await tx.CommitAsync();
    }

    private bool TryGetExistingFile(Attachment attachment, out string path) =>
        _factory.TryResolveSafeAttachmentPath(attachment.StoredPath, out path) && File.Exists(path);

    public Stream? OpenContent(Attachment attachment, AttachmentVault? vault)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (!TryGetExistingFile(attachment, out var path)) return null;
        if (!attachment.IsEncrypted) return NoteImages.OpenFile(path);
        return vault?.OpenDecrypted(path);
    }

    public async Task<int> CountNotesAwaitingEncryptionAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(DISTINCT n.Id) FROM Notes n INNER JOIN Attachments a ON a.NoteId = n.Id WHERE n.IsLocked = 1 AND n.IsDeleted = 0 AND a.IsEncrypted = 0;";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    // --- Leftovers

    public Task CleanUpLeftoversAsync()
    {
        CloseOpenedCopies();
        return CleanUpFilesWhenFreeAsync();
    }

    private Task RetryCleanUpAsync()
    {
        lock (_openedCopies) RemoveOpenedCopies();
        return CleanUpFilesWhenFreeAsync();
    }

    private async Task CleanUpFilesWhenFreeAsync()
    {
        await _factory.AttachmentGate.WaitAsync();
        try
        {
            await CleanUpFilesAsync();
        }
        finally
        {
            _factory.AttachmentGate.Release();
        }
    }

    private async Task CleanUpFilesAsync()
    {
        try
        {
            if ((await AttachmentFileJournal.CleanAsync(_factory)).Count > 0) RetryLater();
        }
        catch (SqliteException ex)
        {
            // The files are listed in the database, so the next start tries again.
            AppLogger.LogError("AttachmentService.CleanUpFiles", ex);
        }
    }

    public void CloseOpenedCopies()
    {
        lock (_openedCopies)
        {
            _openedCopies.Clear();
            RemoveOpenedCopies();
        }
    }

    /// <summary>Kilidi hâlâ açık notun kopyaları dışında kalanları siler.</summary>
    private void RemoveOpenedCopies()
    {
        if (!Directory.Exists(_openedRoot)) return;
        bool allGone = true;
        foreach (var directory in Directory.GetDirectories(_openedRoot))
        {
            if (_openedCopies.Contains(directory)) continue;
            try
            {
                foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories)) allGone &= TryDelete(file);
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                allGone = false; // Still open in another program.
            }
        }
        if (!allGone) RetryLater();
    }

    private readonly HashSet<string> _openedCopies = new(StringComparer.OrdinalIgnoreCase);

    private void RetryLater()
    {
        try
        {
            _retryTimer.Change(RetryDelay, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Notum is closing; the next start cleans up.
        }
    }

    private string CreateOpenedCopy(Attachment attachment, string encryptedPath, AttachmentVault vault)
    {
        var directory = Path.Combine(_openedRoot, Guid.NewGuid().ToString("N"));
        var copy = Path.Combine(directory, Path.GetFileName(attachment.FileName));
        lock (_openedCopies) _openedCopies.Add(directory);
        try
        {
            Directory.CreateDirectory(directory);
            using (var source = new FileStream(encryptedPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var destination = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                vault.Decrypt(source, destination);
            }
            // Changes would not reach the attachment, so the other program must not pretend to save them.
            File.SetAttributes(copy, FileAttributes.ReadOnly | FileAttributes.NotContentIndexed);
            return copy;
        }
        catch
        {
            lock (_openedCopies)
            {
                _openedCopies.Remove(directory);
                RemoveOpenedCopies();
            }
            throw;
        }
    }

    public void Dispose()
    {
        _retryTimer.Dispose();
        CloseOpenedCopies();
        GC.SuppressFinalize(this);
    }

    public void OpenAttachment(Attachment attachment, AttachmentVault? vault = null)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (string.IsNullOrWhiteSpace(attachment.StoredPath))
        {
            throw new FileNotFoundException(L.F($"Ek dosyası diskte bulunamadı: {attachment.FileName}"), string.Empty);
        }

        if (!_factory.TryResolveSafeAttachmentPath(attachment.StoredPath, out var resolvedPath))
        {
            throw new UnauthorizedAccessException(L.F($"Güvenlik nedeniyle ek dosyası yolu reddedildi: {attachment.FileName}"));
        }

        if (!File.Exists(resolvedPath))
        {
            throw new FileNotFoundException(L.F($"Ek dosyası diskte bulunamadı: {attachment.FileName}"), resolvedPath);
        }

        if (attachment.IsEncrypted && vault is null)
        {
            throw new UnauthorizedAccessException(L.T("Bu ek şifreli; önce notun kilidini açın."));
        }

        if (IsDangerousFileName(resolvedPath) || IsDangerousFileName(attachment.FileName))
        {
            var ext = attachment.IsEncrypted ? string.Empty : Path.GetExtension(resolvedPath.TrimEnd(' ', '.'));
            if (string.IsNullOrEmpty(ext))
            {
                ext = Path.GetExtension(attachment.FileName.TrimEnd(' ', '.'));
            }

            if (ConfirmOpenDangerousFile is null)
            {
                throw new UnauthorizedAccessException(
                    L.F($"\"{attachment.FileName}\" ({ext}) çalıştırılabilir veya tehlikeli bir dosya türüdür ve kullanıcı onayı olmadan açılamaz."));
            }

            if (!ConfirmOpenDangerousFile(
                    L.T("Çalıştırılabilir Dosya Uyarısı"),
                    L.F($"\"{attachment.FileName}\" ({ext}) çalıştırılabilir veya betik türünde bir dosyadır. Açmak istediğinize emin misiniz?")))
            {
                return;
            }
        }

        try
        {
            Launch(attachment.IsEncrypted ? CreateOpenedCopy(attachment, resolvedPath, vault!) : resolvedPath);
        }
        catch (CryptographicException ex)
        {
            throw new IOException(L.T("Ek dosyası bozuk ya da başka bir parolayla şifrelenmiş."), ex);
        }
    }

    public async Task RemoveAttachmentAsync(Attachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        await _factory.AttachmentGate.WaitAsync();
        try
        {
            // Encrypting the note's files may have replaced the path since the list was shown.
            var current = (await _repository.GetByNoteIdAsync(attachment.NoteId)).FirstOrDefault(a => a.Id == attachment.Id) ?? attachment;
            await _repository.DeleteAsync(attachment.Id);
            if (_factory.TryResolveSafeAttachmentPath(current.StoredPath, out var resolvedPath)) TryDelete(resolvedPath);
        }
        finally
        {
            _factory.AttachmentGate.Release();
        }
    }
}

/// <summary>Bir ek dosyası şifrelenemedi ya da çözülemedi; hiçbir şey değişmedi. İletisi kullanıcıya gösterilir.</summary>
public sealed class AttachmentProtectionException(string fileName, bool encrypting, Exception inner) : Exception(
    encrypting
        ? L.F($"\"{fileName}\" eki şifrelenemedi. {Reason(inner)}")
        : L.F($"\"{fileName}\" ekinin şifresi çözülemedi. {Reason(inner)}"), inner)
{
    private static string Reason(Exception inner) => inner is CryptographicException
        ? L.T("Dosya bozuk ya da başka bir parolayla şifrelenmiş; eki nottan kaldırıp yeniden deneyebilirsiniz.")
        : L.T("Dosya başka bir programda açık olabilir veya diskte yer kalmamış olabilir.");
}
