using System.IO;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public interface IAutoSaveService : IDisposable
{
    AutoSaveState State { get; }
    DateTime? LastSavedAt { get; }
    int DelaySeconds { get; }
    int RemainingSeconds { get; }
    bool HasPending { get; }

    event EventHandler<AutoSaveState>? StateChanged;
    event EventHandler<int>? CountdownChanged;

    void UpdateDelay(int delayMs);
    void ScheduleSave(Func<Task> saveAction);
    Task FlushAsync();
    Task RunImmediateSaveAsync(Func<Task> saveAction);
    void CancelPending();
}

public interface IAttachmentService
{
    long MaxFileSizeBytes { get; }
    double MaxFileSizeMb { get; }
    Func<string, string, bool>? ConfirmOpenDangerousFile { get; set; }

    void UpdateMaxFileSizeMb(double maxSizeMb);
    /// <summary>Kilitli notta <paramref name="vault"/> zorunludur ve dosya diske yalnızca şifreli yazılır.</summary>
    Task<Attachment> AttachFileAsync(long noteId, string sourceFilePath, AttachmentVault? vault = null);
    Task<Attachment> AttachBytesAsync(long noteId, string fileName, byte[] data, AttachmentVault? vault = null);
    string ResolveAttachmentPath(string storedPath);

    /// <summary>Notun doğrulanmış parolasıyla ek anahtarlarını hazırlar; kullanan, not kilitlenince kapatır.</summary>
    Task<AttachmentVault> OpenVaultAsync(long noteId, string password);

    /// <summary>
    /// Notun düz eklerini şifreler. <paramref name="commit"/> not kaydını ve verilen dosya değişikliklerini aynı işlemde yazmalıdır;
    /// verilmezse yalnızca ek kayıtları değişir. Bir dosya bile işlenemezse hiçbir şey değişmez (<see cref="AttachmentProtectionException"/>).
    /// </summary>
    Task<IReadOnlyList<AttachmentFileChange>> EncryptAttachmentsAsync(long noteId, AttachmentVault vault, Func<IReadOnlyList<AttachmentFileChange>, Task>? commit = null);
    Task<IReadOnlyList<AttachmentFileChange>> DecryptAttachmentsAsync(long noteId, AttachmentVault vault, Func<IReadOnlyList<AttachmentFileChange>, Task> commit);

    /// <summary>Ekin içeriği; şifreliyse yalnızca bellekte çözülür. Dosya yoksa ya da kilit kapalıysa <c>null</c>.</summary>
    Stream? OpenContent(Attachment attachment, AttachmentVault? vault);

    /// <summary>Eki varsayılan programla açar; şifreliyse salt okunur, geçici bir kopyasını.</summary>
    void OpenAttachment(Attachment attachment, AttachmentVault? vault = null);

    /// <summary>Dış programlar için çözülmüş kopyaları siler; açık olanlar kapanınca silinir.</summary>
    void CloseOpenedCopies();

    /// <summary>Önceki çalışmadan ya da yarıda kalan bir dönüştürmeden kalan dosyaları siler.</summary>
    Task CleanUpLeftoversAsync();

    /// <summary>Önceki sürümlerde kilitlendiği için ekleri hâlâ şifresiz duran notların sayısı.</summary>
    Task<int> CountNotesAwaitingEncryptionAsync();
    Task RemoveAttachmentAsync(Attachment attachment);
}

public interface IExportService
{
    Task ExportMarkdownAsync(string filePath, Note? singleNote = null);
    Task ExportMarkdownNotesAsync(string filePath, IEnumerable<Note> notes);
    Task ExportJsonAsync(string filePath, Note? singleNote = null);
    Task<int> ImportJsonBackupAsync(string filePath);
    Task ExportPdfAsync(string filePath, Note? singleNote = null);
}

public interface IReminderNotificationService : IDisposable
{
    IReadOnlyList<Reminder> DueReminders { get; }
    event EventHandler? DueRemindersUpdated;
    event EventHandler<IReadOnlyList<Reminder>>? NewDueRemindersArrived;

    void Start();
    Task RefreshAsync();
}

public class MarkdownImportResult
{
    public int ImportedCount { get; set; }
    public int SkippedDuplicateCount { get; set; }
    public int FailedCount { get; set; }
    public List<string> ImportedTitles { get; } = [];
    public List<string> FailedFiles { get; } = [];
    /// <summary>Files left out (and counted as failed) because their text exceeds the note length limit.</summary>
    public int TooLongCount { get; set; }
    /// <summary>Folders and tags not created because their limit is reached; their notes are still imported.</summary>
    public HashSet<string> SkippedNotebooks { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> SkippedTags { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public interface IBackupService : IDisposable
{
    void Start();

    /// <summary>
    /// Tam yedek oluşturur. Yedek şifreleme etkinse çıktı <c>.notumbak</c> zarfı olarak AES-256-GCM ile şifrelenir.
    /// </summary>
    Task CreateFullZipBackupAsync(string targetZipPath);

    /// <summary>
    /// ZIP veya şifreli <c>.notumbak</c> yedeğini geri yükler. Şifreli yedekte önce <paramref name="password"/>,
    /// yoksa kayıtlı yedek parolası denenir; ikisi de yoksa/uyuşmazsa <see cref="BackupPasswordRequiredException"/> fırlatılır.
    /// </summary>
    Task<int> RestoreFromZipBackupAsync(string zipPath, string? password = null);

    Task<string?> RunScheduledBackupIfDueAsync(bool force = false);

    Task<bool> IsEncryptionEnabledAsync();
    Task EnableEncryptionAsync(string password);
    Task DisableEncryptionAsync();
}

public sealed class BackupPasswordRequiredException : Exception
{
    public bool WasPasswordRejected { get; }

    public BackupPasswordRequiredException(bool wasPasswordRejected)
        : base(wasPasswordRejected
            ? L.T("Yedek parolası hatalı veya yedek dosyası bozuk.")
            : L.T("Bu yedek şifreli; geri yüklemek için yedek parolası gerekiyor."))
    {
        WasPasswordRejected = wasPasswordRejected;
    }
}

public interface IMarkdownImportService
{
    Task<MarkdownImportResult> ImportMarkdownFilesAsync(IEnumerable<string> filePaths, string? rootFolderForNotebooks = null);
}

public interface ITrayNotificationService : IDisposable
{
    event EventHandler? OpenRequested;
    event EventHandler? NewNoteRequested;
    event EventHandler? ExitRequested;
    event EventHandler<long>? ReminderClicked;

    void Initialize();
    void ShowReminderToast(string title, string body, long noteId);
}
