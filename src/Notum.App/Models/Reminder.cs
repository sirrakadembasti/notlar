using System.Globalization;

namespace Notum.App.Models;

public class Reminder
{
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
        "Daily" => L.T("Günlük"),
        "Weekly" => L.T("Haftalık"),
        "Monthly" => L.T("Aylık"),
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
                return local.ToString("HH:mm", L.Culture);
            }
            if (local.Date == today.AddDays(1))
            {
                return L.F($"Yarın {local:HH:mm}");
            }
            return local.ToString("dd MMM HH:mm", L.Culture);
        }
    }
}
