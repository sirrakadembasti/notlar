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
        ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".jse", ".msi", ".com", ".scr", ".pif", ".hta"
    };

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

        var destPath = Path.Combine(noteDir, fileName);
        if (File.Exists(destPath))
        {
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName);
            destPath = Path.Combine(noteDir, $"{stem}_{Guid.NewGuid().ToString("N")[..8]}{ext}");
        }

        File.Copy(sourceFilePath, destPath, overwrite: false);
        try
        {
            var storedRelative = _factory.ToRelativeAttachmentPath(destPath);
            return await _repository.AddAsync(noteId, fileName, storedRelative, info.Length);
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
        var resolvedPath = _factory.ResolveAttachmentPath(attachment.StoredPath);
        if (string.IsNullOrWhiteSpace(resolvedPath) || !File.Exists(resolvedPath))
        {
            throw new FileNotFoundException($"Ek dosyası diskte bulunamadı: {attachment.FileName}", resolvedPath);
        }

        var ext = Path.GetExtension(resolvedPath);
        if (DangerousExtensions.Contains(ext)
            && ConfirmOpenDangerousFile is not null
            && !ConfirmOpenDangerousFile(
                "Çalıştırılabilir Dosya Uyarısı",
                $"\"{attachment.FileName}\" ({ext}) çalıştırılabilir veya betik türünde bir dosyadır. Açmak istediğinize emin misiniz?"))
        {
            return;
        }

        Process.Start(new ProcessStartInfo(resolvedPath) { UseShellExecute = true });
    }

    public async Task RemoveAttachmentAsync(Attachment attachment)
    {
        await _repository.DeleteAsync(attachment.Id);
        var resolvedPath = _factory.ResolveAttachmentPath(attachment.StoredPath);
        if (!string.IsNullOrWhiteSpace(resolvedPath) && File.Exists(resolvedPath))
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
