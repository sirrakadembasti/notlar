using System.Globalization;

namespace Notum.App.Models;

public class Note
{
    private static readonly CultureInfo TrCulture = new("tr-TR");

    public long Id { get; set; }
    public long? NotebookId { get; set; }
    public string? NotebookName { get; set; }
    public string? NotebookColorHex { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string Excerpt { get; set; } = string.Empty;
    public string NoteType { get; set; } = "note"; // "note" | "checklist" | "code"
    public bool IsPinned { get; set; }
    public bool IsFavorite { get; set; }
    public bool IsArchived { get; set; }
    public bool IsDeleted { get; set; }
    public bool IsLocked { get; set; }
    public string? LockSalt { get; set; }
    public string? LockHash { get; set; }
    public string? LockHint { get; set; }
    public DateTime? DeletedAt { get; set; }
    public int WordCount { get; set; }
    public int CharCount { get; set; }
    public int ReadingMinutes { get; set; } = 1;
    public int ChecklistTotal { get; set; }
    public int ChecklistCompleted { get; set; }
    public int AttachmentCount { get; set; }
    public List<Tag> Tags { get; set; } = [];
    public List<Attachment> Attachments { get; set; } = [];
    public List<Reminder> Reminders { get; set; } = [];
    public DateTime? NextReminderAt { get; set; }
    public DateTime? LastOpenedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string SyncId { get; set; } = string.Empty;
    public long RowVersion { get; set; } = 1;
    public DateTime LastModifiedUtc { get; set; }

    public bool HasChecklist => ChecklistTotal > 0;
    public bool HasAttachments => AttachmentCount > 0;
    public bool HasReminder => NextReminderAt.HasValue;
    public bool HasNotebook => !string.IsNullOrWhiteSpace(NotebookName);

    public int ChecklistProgressPercent =>
        ChecklistTotal <= 0
            ? 0
            : (int)Math.Round(ChecklistCompleted * 100.0 / ChecklistTotal);

    public string ChecklistProgressLabel => $"{ChecklistProgressPercent}%";

    public string FormattedUpdatedTime
    {
        get
        {
            var local = UpdatedAt.Kind == DateTimeKind.Utc ? UpdatedAt.ToLocalTime() : UpdatedAt;
            var today = DateTime.Today;
            if (local.Date == today)
            {
                return $"Bugün {local:HH:mm}";
            }
            if (local.Date == today.AddDays(-1))
            {
                return $"Dün {local:HH:mm}";
            }
            return local.ToString("dd MMM yyyy", TrCulture);
        }
    }

    public string FormattedCreatedDate
    {
        get
        {
            var local = CreatedAt.Kind == DateTimeKind.Utc ? CreatedAt.ToLocalTime() : CreatedAt;
            return local.ToString("dd MMM yyyy HH:mm", TrCulture);
        }
    }

    public string ReadingTimeLabel => $"{Math.Max(1, ReadingMinutes)} dk";

    public string AttachmentLabel => AttachmentCount == 1 ? "1 dosya" : $"{AttachmentCount} dosya";
}
