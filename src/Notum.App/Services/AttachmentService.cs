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
        double clamped = Math.Clamp(maxSizeMb, 0.5, 100.0);
        MaxFileSizeBytes = (long)(clamped * 1024 * 1024);
    }

    public async Task<Attachment> AttachFileAsync(long noteId, string sourceFilePath)
    {
        if (!File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("Eklenecek dosya bulunamadı.", sourceFilePath);
        }

        var info = new FileInfo(sourceFilePath);
        var fileName = Path.GetFileName(sourceFilePath);
        if (info.Length > MaxFileSizeBytes)
        {
            double fileMb = info.Length / (1024.0 * 1024.0);
            throw new InvalidOperationException(
                $"\"{fileName}\" dosyası ({fileMb:0.##} MB), izin verilen maksimum dosya boyutu limitini ({MaxFileSizeMb:0.##} MB) aşıyor. Bu limiti Ayarlar > Genel & Editör bölümünden değiştirebilirsiniz.");
        }

        var noteDir = Path.Combine(_factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(noteDir);

        var destPath = BuildUniqueDestPath(noteDir, fileName);
        File.Copy(sourceFilePath, destPath, overwrite: false);
        return await PersistCopiedFileAsync(noteId, fileName, destPath, info.Length);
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

        var noteDir = Path.Combine(_factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(noteDir);

        var destPath = BuildUniqueDestPath(noteDir, safeFileName);
        await File.WriteAllBytesAsync(destPath, data);
        return await PersistCopiedFileAsync(noteId, safeFileName, destPath, data.LongLength);
    }

    public string ResolveAttachmentPath(string storedPath) => _factory.ResolveAttachmentPath(storedPath);

    private static string BuildUniqueDestPath(string noteDir, string fileName)
    {
        var destPath = Path.Combine(noteDir, fileName);
        if (File.Exists(destPath))
        {
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            destPath = Path.Combine(noteDir, $"{stem}_{Guid.NewGuid().ToString("N")[..8]}{ext}");
        }
        return destPath;
    }

    private async Task<Attachment> PersistCopiedFileAsync(long noteId, string fileName, string destPath, long sizeBytes)
    {
        try
        {
            var storedRelative = _factory.ToRelativeAttachmentPath(destPath);
            return await _repository.AddAsync(noteId, fileName, storedRelative, sizeBytes);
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
