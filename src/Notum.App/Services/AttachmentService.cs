using System.Diagnostics;
using System.Globalization;
using System.IO;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public class AttachmentService
{
    private readonly SqliteConnectionFactory _factory;
    private readonly AttachmentRepository _repository;

    public AttachmentService(SqliteConnectionFactory factory, AttachmentRepository repository)
    {
        _factory = factory;
        _repository = repository;
    }

    public async Task<Attachment> AttachFileAsync(long noteId, string sourceFilePath)
    {
        if (!File.Exists(sourceFilePath))
        {
            throw new FileNotFoundException("Eklenecek dosya bulunamadı.", sourceFilePath);
        }

        var info = new FileInfo(sourceFilePath);
        var noteDir = Path.Combine(_factory.AttachmentsRoot, noteId.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(noteDir);

        var fileName = Path.GetFileName(sourceFilePath);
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
