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
    Task<Attachment> AttachFileAsync(long noteId, string sourceFilePath);
    void OpenAttachment(Attachment attachment);
    Task RemoveAttachmentAsync(Attachment attachment);
}

public interface IExportService
{
    Task ExportMarkdownAsync(string filePath, Note? singleNote = null);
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
