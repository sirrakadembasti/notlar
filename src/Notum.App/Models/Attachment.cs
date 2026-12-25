namespace Notum.App.Models;

public class Attachment
{
    public long Id { get; set; }
    public long NoteId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string StoredPath { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Diskteki dosya notun parolasıyla şifreli; <see cref="FileSizeBytes"/> yine asıl boyuttur.</summary>
    public bool IsEncrypted { get; set; }

    public string FormattedSize => FileSizeBytes switch
    {
        < 1024 => $"{FileSizeBytes} B",
        < 1024 * 1024 => string.Create(L.Culture, $"{FileSizeBytes / 1024.0:F1} KB"),
        _ => string.Create(L.Culture, $"{FileSizeBytes / (1024.0 * 1024.0):F1} MB")
    };
}
