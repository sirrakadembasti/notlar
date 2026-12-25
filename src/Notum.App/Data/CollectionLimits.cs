namespace Notum.App.Data;

/// <summary>
/// Upper bounds of what the user adds by hand. They stop new entries only: whatever already exists, or comes
/// back from the user's own backup, is never dropped or shortened.
/// </summary>
public static class CollectionLimits
{
    public const int MaxNotebooks = 10;
    public const int MaxTags = 10;
    public const int MaxCustomTemplates = 20;
    public const int MaxCustomThemes = 20;

    /// <summary>Only reminders that are not completed count, so a recurring reminder never blocks itself.</summary>
    public const int MaxActiveRemindersPerNote = 2;

    public const int MaxAttachmentsPerNote = 10;
    public const int MaxAttachmentMegabytesPerNote = 50;
    public const long MaxAttachmentBytesPerNote = MaxAttachmentMegabytesPerNote * 1024L * 1024L;

    public const int MaxNoteContentLength = 20_000;
    public const int MaxNoteTitleLength = 200;
    public const int MaxTagNameLength = 32;
    /// <summary>Folder, template, theme and reminder names.</summary>
    public const int MaxNameLength = 60;

    public const int TrashRetentionDays = 30;
    public const int SyncRecordRetentionDays = 90;

    public const int MaxAutoBackups = 10;
    public const int MinAutoBackups = 3;
    public const long MaxAutoBackupTotalBytes = 1024L * 1024 * 1024;

    /// <summary>Trims the text and cuts it to <paramref name="maxLength"/> without splitting an emoji.</summary>
    public static string Shorten(string text, int maxLength)
    {
        var clean = text.Trim();
        if (clean.Length <= maxLength) return clean;
        int length = char.IsHighSurrogate(clean[maxLength - 1]) ? maxLength - 1 : maxLength;
        return clean[..length].TrimEnd();
    }
}

/// <summary>Thrown when a new entry would exceed its limit. The message is meant for the user.</summary>
public sealed class LimitReachedException(string message) : InvalidOperationException(message)
{
    internal static LimitReachedException ForNotebooks() => new(
        L.F($"En fazla {CollectionLimits.MaxNotebooks} klasör oluşturabilirsiniz. Yeni bir klasör için önce kullanmadığınız bir klasörü silin; içindeki notlar silinmez."));

    internal static LimitReachedException ForTags() => new(
        L.F($"En fazla {CollectionLimits.MaxTags} farklı etiket kullanabilirsiniz. Var olan bir etiketi seçin veya Ayarlar'daki etiket bölümünden kullanmadığınız bir etiketi silin."));

    internal static LimitReachedException ForTemplates() => new(
        L.F($"En fazla {CollectionLimits.MaxCustomTemplates} özel şablon kaydedebilirsiniz. Yeni bir şablon için önce şablon penceresinden kullanmadığınız birini silin."));

    internal static LimitReachedException ForThemes() => new(
        L.F($"En fazla {CollectionLimits.MaxCustomThemes} özel tema oluşturabilirsiniz. Yeni bir tema için önce kullanmadığınız bir temayı silin."));

    internal static LimitReachedException ForReminders() => new(
        L.F($"Bir notta aynı anda en fazla {CollectionLimits.MaxActiveRemindersPerNote} etkin hatırlatıcı olabilir. Önce birini tamamlayın veya silin."));

    internal static LimitReachedException ForAttachments() => new(
        L.F($"Bir nota en fazla {CollectionLimits.MaxAttachmentsPerNote} dosya eklenebilir ve eklerin toplamı {CollectionLimits.MaxAttachmentMegabytesPerNote} MB'ı geçemez. Önce bu nottaki bir eki kaldırın."));
}
