using System.Diagnostics;
using System.Globalization;
using System.IO;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public class AttachmentService
{
    public const double DefaultMaxAttachmentSizeMb = 3.0;

    private readonly SqliteConnectionFactory _factory;
    private readonly AttachmentRepository _repository;

    public long MaxFileSizeBytes { get; private set; } = (long)(DefaultMaxAttachmentSizeMb * 1024 * 1024);
    public double MaxFileSizeMb => Math.Round(MaxFileSizeBytes / (1024.0 * 1024.0), 2);

    public AttachmentService(SqliteConnectionFactory factory, AttachmentRepository repository)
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
        return await _repository.AddAsync(noteId, fileName, destPath, info.Length);
    }

    public void OpenAttachment(Attachment attachment)
    {
        if (File.Exists(attachment.StoredPath))
        {
            Process.Start(new ProcessStartInfo(attachment.StoredPath) { UseShellExecute = true });
        }
    }

    public async Task RemoveAttachmentAsync(Attachment attachment)
    {
        await _repository.DeleteAsync(attachment.Id);
        if (File.Exists(attachment.StoredPath))
        {
            try
            {
                File.Delete(attachment.StoredPath);
            }
            catch
            {
                // Ignore file lock during cleanup; DB record is removed.
            }
        }
    }
}
