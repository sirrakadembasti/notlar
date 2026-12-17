namespace Notum.App.Models;

public class CalendarDayItem
{
    public DateTime Date { get; set; }
    public int DayNumber { get; set; }
    public bool IsCurrentMonth { get; set; }
    public bool IsToday { get; set; }
    public bool IsSelected { get; set; }
    public int NoteCount { get; set; }
    public int ReminderCount { get; set; }

    public bool HasNotes => NoteCount > 0;
    public bool HasReminders => ReminderCount > 0;
    public bool HasActivity => NoteCount > 0 || ReminderCount > 0;
    public string DayBadgeText => NoteCount == 1 ? "1 not" : $"{NoteCount} not";
    public string ReminderBadgeText => ReminderCount == 1 ? "1 alarm" : $"{ReminderCount} alarm";
}
