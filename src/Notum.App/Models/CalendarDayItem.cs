using CommunityToolkit.Mvvm.ComponentModel;

namespace Notum.App.Models;

public partial class CalendarDayItem : ObservableObject
{
    public DateTime Date { get; set; }
    public int DayNumber { get; set; }
    public bool IsCurrentMonth { get; set; }
    public bool IsToday { get; set; }

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotes))]
    [NotifyPropertyChangedFor(nameof(HasActivity))]
    [NotifyPropertyChangedFor(nameof(DayBadgeText))]
    private int _noteCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReminders))]
    [NotifyPropertyChangedFor(nameof(HasActivity))]
    [NotifyPropertyChangedFor(nameof(ReminderBadgeText))]
    private int _reminderCount;

    public bool HasNotes => NoteCount > 0;
    public bool HasReminders => ReminderCount > 0;
    public bool HasActivity => NoteCount > 0 || ReminderCount > 0;
    public string DayBadgeText => NoteCount == 1 ? "1 not" : $"{NoteCount} not";
    public string ReminderBadgeText => ReminderCount == 1 ? "1 alarm" : $"{ReminderCount} alarm";
}
