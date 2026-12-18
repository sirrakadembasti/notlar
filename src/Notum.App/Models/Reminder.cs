using System.Globalization;

namespace Notum.App.Models;

public class Reminder
{
    private static readonly CultureInfo TrCulture = new("tr-TR");

    public long Id { get; set; }
    public long NoteId { get; set; }
    public string NoteTitle { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateTime RemindAt { get; set; }
    public bool IsCompleted { get; set; }
    public string Recurrence { get; set; } = "None"; // "None" | "Daily" | "Weekly" | "Monthly"
    public DateTime? NotifiedAt { get; set; }
    public DateTime CreatedAt { get; set; }

    public string RecurrenceBadgeText => Recurrence switch
    {
        "Daily" => "Günlük",
        "Weekly" => "Haftalık",
        "Monthly" => "Aylık",
        _ => string.Empty
    };

    public bool HasRecurrence => !string.Equals(Recurrence, "None", StringComparison.OrdinalIgnoreCase)
                                 && !string.IsNullOrWhiteSpace(Recurrence);

    public string TimeBadgeText
    {
        get
        {
            var local = RemindAt.Kind == DateTimeKind.Utc ? RemindAt.ToLocalTime() : RemindAt;
            var today = DateTime.Today;
            if (local.Date == today)
            {
                return local.ToString("HH:mm", TrCulture);
            }
            if (local.Date == today.AddDays(1))
            {
                return $"Yarın {local:HH:mm}";
            }
            return local.ToString("dd MMM HH:mm", TrCulture);
        }
    }
}
