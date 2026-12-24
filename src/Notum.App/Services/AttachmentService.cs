using System.Diagnostics;
using System.Globalization;
using System.IO;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public class AttachmentService : IAttachmentService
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

    public long MaxFileSizeBytes { get; private set; } = (long)(DefaultMaxAttachmentSizeMb * 1024 * 1024);
    public double MaxFileSizeMb => Math.Round(MaxFileSizeBytes / (1024.0 * 1024.0), 2);
    public Func<string, string, bool>? ConfirmOpenDangerousFile { get; set; }

    public AttachmentService(SqliteConnectionFactory factory, IAttachmentRepository repository)
    {
        _factory = factory;
        _repository = repository;
    }

    public void UpdateMaxFileSizeMb(double maxSizeMb)
    {
        double clamped = Math.Clamp(maxSizeMb, 0.5, CollectionLimits.MaxAttachmentMegabytesPerNote);
        MaxFileSizeBytes = (long)(clamped * 1024 * 1024);
    }

    public async Task<Attachment> AttachFileAsync(long noteId, string sourceFilePath)
    {
        if (!File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("Eklenecek dosya bulunamadı.", sourceFilePath);
        }

        var fileName = Path.GetFileName(sourceFilePath);
        var info = new FileInfo(sourceFilePath);
        if (info.Length > MaxFileSizeBytes)
        {
            double fileMb = info.Length / (1024.0 * 1024.0);
            throw new InvalidOperationException(
                $"\"{fileName}\" dosyası ({fileMb:0.##} MB), izin verilen maksimum dosya boyutu limitini ({MaxFileSizeMb:0.##} MB) aşıyor. Bu limiti Ayarlar > Genel & Editör bölümünden değiştirebilirsiniz.");
        }

        await EnsureRoomForAsync(noteId, info.Length);
        var noteDir = Path.Combine(_factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(noteDir);

        var (destPath, destStream) = OpenUniqueDestinationStream(noteDir, fileName);
        long totalBytes = 0;
        bool copySucceeded = false;
        try
        {
            await using (destStream)
            await using (var srcStream = new FileStream(
                sourceFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await srcStream.ReadAsync(buffer)) > 0)
                {
                    totalBytes += read;
                    if (totalBytes > MaxFileSizeBytes)
                    {
                        double fileMb = totalBytes / (1024.0 * 1024.0);
                        throw new InvalidOperationException(
                            $"\"{fileName}\" dosyası ({fileMb:0.##} MB), izin verilen maksimum dosya boyutu limitini ({MaxFileSizeMb:0.##} MB) aşıyor. Bu limiti Ayarlar > Genel & Editör bölümünden değiştirebilirsiniz.");
                    }
                    await destStream.WriteAsync(buffer.AsMemory(0, read));
                }
            }
            copySucceeded = true;
            return await PersistCopiedFileAsync(noteId, fileName, destPath, totalBytes);
        }
        finally
        {
            if (!copySucceeded)
            {
                try
                {
                    if (File.Exists(destPath)) File.Delete(destPath);
                }
                catch
                {
                    // Ignore cleanup errors for partial copy.
                }
            }
        }
    }

    public async Task<Attachment> AttachBytesAsync(long noteId, string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var safeFileName = string.IsNullOrWhiteSpace(fileName) ? $"pasted_{DateTime.Now:yyyyMMdd_HHmmss}.png" : Path.GetFileName(fileName);
        if (data.LongLength > MaxFileSizeBytes)
        {
            double fileMb = data.LongLength / (1024.0 * 1024.0);
            throw new InvalidOperationException(
                $"\"{safeFileName}\" dosyası ({fileMb:0.##} MB), izin verilen maksimum dosya boyutu limitini ({MaxFileSizeMb:0.##} MB) aşıyor. Bu limiti Ayarlar > Genel & Editör bölümünden değiştirebilirsiniz.");
        }

        await EnsureRoomForAsync(noteId, data.LongLength);
        var noteDir = Path.Combine(_factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(noteDir);

        var (destPath, destStream) = OpenUniqueDestinationStream(noteDir, safeFileName);
        await using (destStream)
        {
            await destStream.WriteAsync(data);
        }
        return await PersistCopiedFileAsync(noteId, safeFileName, destPath, data.LongLength);
    }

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

    private async Task<Attachment> PersistCopiedFileAsync(long noteId, string fileName, string destPath, long sizeBytes)
    {
        try
        {
            var storedRelative = _factory.ToRelativeAttachmentPath(destPath);
            var displayName = UniqueName(fileName, await _repository.GetByNoteIdAsync(noteId));
            return await _repository.AddAsync(noteId, displayName, storedRelative, sizeBytes, enforceLimit: true);
        }
        catch
        {
            try
            {
                if (File.Exists(destPath)) File.Delete(destPath);
            }
            catch
            {
                // Ignore cleanup errors if DB insert failed.
            }
            throw;
        }
    }

    public void OpenAttachment(Attachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (string.IsNullOrWhiteSpace(attachment.StoredPath))
        {
            throw new FileNotFoundException($"Ek dosyası diskte bulunamadı: {attachment.FileName}", string.Empty);
        }

        if (!_factory.TryResolveSafeAttachmentPath(attachment.StoredPath, out var resolvedPath))
        {
            throw new UnauthorizedAccessException($"Güvenlik nedeniyle ek dosyası yolu reddedildi: {attachment.FileName}");
        }

        if (!File.Exists(resolvedPath))
        {
            throw new FileNotFoundException($"Ek dosyası diskte bulunamadı: {attachment.FileName}", resolvedPath);
        }

        if (IsDangerousFileName(resolvedPath) || IsDangerousFileName(attachment.FileName))
        {
            var ext = Path.GetExtension(resolvedPath.TrimEnd(' ', '.'));
            if (string.IsNullOrEmpty(ext))
            {
                ext = Path.GetExtension(attachment.FileName.TrimEnd(' ', '.'));
            }

            if (ConfirmOpenDangerousFile is null)
            {
                throw new UnauthorizedAccessException(
                    $"\"{attachment.FileName}\" ({ext}) çalıştırılabilir veya tehlikeli bir dosya türüdür ve kullanıcı onayı olmadan açılamaz.");
            }

            if (!ConfirmOpenDangerousFile(
                    "Çalıştırılabilir Dosya Uyarısı",
                    $"\"{attachment.FileName}\" ({ext}) çalıştırılabilir veya betik türünde bir dosyadır. Açmak istediğinize emin misiniz?"))
            {
                return;
            }
        }

        Process.Start(new ProcessStartInfo(resolvedPath) { UseShellExecute = true });
    }

    public async Task RemoveAttachmentAsync(Attachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        await _repository.DeleteAsync(attachment.Id);
        if (_factory.TryResolveSafeAttachmentPath(attachment.StoredPath, out var resolvedPath)
            && File.Exists(resolvedPath))
        {
            try
            {
                File.Delete(resolvedPath);
            }
            catch
            {
                // Ignore file lock during cleanup; DB record is removed.
            }
        }
    }
}
