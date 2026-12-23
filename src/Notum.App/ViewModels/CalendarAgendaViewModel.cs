using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.ViewModels;

public partial class CalendarAgendaViewModel : ObservableObject
{
    private static readonly CultureInfo TrCulture = new("tr-TR");
    private readonly INoteRepository _noteRepo;
    private readonly IReminderRepository _reminderRepo;
    private readonly object _refreshGate = new();
    private int _monthRefreshVersion;
    private int _dayRefreshVersion;
    private Task? _latestMonthRefreshTask;
    private Task? _latestDayRefreshTask;

    [ObservableProperty] private DateTime _displayMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private string _monthTitle = string.Empty;
    [ObservableProperty] private DateTime _selectedDate = DateTime.Today;
    [ObservableProperty] private string _selectedDateTitle = string.Empty;
    [ObservableProperty] private string _activeAgendaFilter = "All"; // "All" | "Notes" | "Reminders"
    [ObservableProperty] private Note? _selectedDayNote;

    public ObservableCollection<CalendarDayItem> Days { get; } = [];
    public ObservableCollection<Note> SelectedDayNotes { get; } = [];
    public ObservableCollection<Reminder> SelectedDayReminders { get; } = [];

    public bool ShowNotesSection => ActiveAgendaFilter is "All" or "Notes";
    public bool ShowRemindersSection => ActiveAgendaFilter is "All" or "Reminders";
    public bool HasSelectedDayNotes => SelectedDayNotes.Count > 0;
    public bool HasSelectedDayReminders => SelectedDayReminders.Count > 0;
    public bool ShowEmptyAgenda =>
        (!ShowNotesSection || !HasSelectedDayNotes) && (!ShowRemindersSection || !HasSelectedDayReminders);

    public event EventHandler<Note>? OpenNoteRequested;
    public event EventHandler<Note>? TogglePinRequested;
    public event EventHandler<Note>? DuplicateNoteRequested;
    public event EventHandler<Note>? DeleteNoteRequested;
    public event EventHandler<DateTime>? CreateNoteForDateRequested;
    public event EventHandler<Reminder>? ToggleReminderRequested;
    public event EventHandler<long>? OpenNoteByIdRequested;

    public CalendarAgendaViewModel(INoteRepository noteRepo, IReminderRepository reminderRepo)
    {
        _noteRepo = noteRepo;
        _reminderRepo = reminderRepo;
        UpdateFormattedHeaders();
    }

    partial void OnActiveAgendaFilterChanged(string value)
    {
        OnPropertyChanged(nameof(ShowNotesSection));
        OnPropertyChanged(nameof(ShowRemindersSection));
        OnPropertyChanged(nameof(ShowEmptyAgenda));
    }

    private void UpdateFormattedHeaders()
    {
        MonthTitle = TrCulture.TextInfo.ToTitleCase(DisplayMonth.ToString("MMMM yyyy", TrCulture));
        SelectedDateTitle = TrCulture.TextInfo.ToTitleCase(SelectedDate.ToString("d MMMM yyyy, dddd", TrCulture));
    }

    public Task RefreshMonthAsync()
    {
        Task task;
        lock (_refreshGate)
        {
            int myVersion = ++_monthRefreshVersion;
            task = RefreshMonthCoreAsync(myVersion);
            _latestMonthRefreshTask = task;
        }
        return task;
    }

    private async Task RefreshMonthCoreAsync(int myVersion)
    {
        UpdateFormattedHeaders();
        var firstOfMonth = DisplayMonth;
        int offsetFromMonday = ((int)firstOfMonth.DayOfWeek + 6) % 7;
        var gridStart = firstOfMonth.AddDays(-offsetFromMonday);
        var gridEnd = gridStart.AddDays(41);

        var counts = await _noteRepo.GetCalendarDateRangeCountsAsync(gridStart, gridEnd);
        Task? newer;
        lock (_refreshGate)
        {
            if (myVersion != _monthRefreshVersion)
            {
                newer = _latestMonthRefreshTask;
            }
            else
            {
                newer = null;
            }
        }
        if (newer is not null)
        {
            await newer;
            return;
        }

        BuildDaysGrid(gridStart, counts);
        await RefreshSelectedDayAsync();
    }

    public async Task SelectDateAndRefreshAsync(DateTime date, bool forceRefreshMonth = false)
    {
        var target = date.Date;
        bool monthChanged = target.Year != DisplayMonth.Year || target.Month != DisplayMonth.Month;
        SelectedDate = target;
        if (monthChanged || forceRefreshMonth || Days.Count == 0)
        {
            DisplayMonth = new DateTime(target.Year, target.Month, 1);
            await RefreshMonthAsync();
        }
        else
        {
            UpdateFormattedHeaders();
            foreach (var d in Days)
            {
                d.IsSelected = d.Date == SelectedDate;
            }
            await RefreshSelectedDayAsync();
        }
    }

    private void BuildDaysGrid(DateTime gridStart, Dictionary<DateTime, (int NoteCount, int ReminderCount)> counts)
    {
        Days.Clear();
        var today = DateTime.Today;

        for (int i = 0; i < 42; i++)
        {
            var date = gridStart.AddDays(i);
            counts.TryGetValue(date.Date, out var c);

            Days.Add(new CalendarDayItem
            {
                Date = date,
                DayNumber = date.Day,
                IsCurrentMonth = date.Month == DisplayMonth.Month && date.Year == DisplayMonth.Year,
                IsToday = date == today,
                IsSelected = date == SelectedDate,
                NoteCount = c.NoteCount,
                ReminderCount = c.ReminderCount
            });
        }
    }

    public Task RefreshSelectedDayAsync()
    {
        Task task;
        lock (_refreshGate)
        {
            int myVersion = ++_dayRefreshVersion;
            task = RefreshSelectedDayCoreAsync(myVersion);
            _latestDayRefreshTask = task;
        }
        return task;
    }

    private async Task RefreshSelectedDayCoreAsync(int myVersion)
    {
        var selected = SelectedDate;
        var notes = await _noteRepo.GetNotesForDateAsync(selected);
        Task? newerAfterNotes = null;
        lock (_refreshGate)
        {
            if (myVersion != _dayRefreshVersion)
            {
                newerAfterNotes = _latestDayRefreshTask;
            }
        }
        if (newerAfterNotes is not null)
        {
            await newerAfterNotes;
            return;
        }

        var reminders = await _reminderRepo.GetByDateAsync(selected);
        Task? newerAfterReminders = null;
        lock (_refreshGate)
        {
            if (myVersion != _dayRefreshVersion)
            {
                newerAfterReminders = _latestDayRefreshTask;
            }
        }
        if (newerAfterReminders is not null)
        {
            await newerAfterReminders;
            return;
        }

        SelectedDayNotes.Clear();
        foreach (var n in notes) SelectedDayNotes.Add(n);

        SelectedDayReminders.Clear();
        foreach (var r in reminders) SelectedDayReminders.Add(r);

        OnPropertyChanged(nameof(HasSelectedDayNotes));
        OnPropertyChanged(nameof(HasSelectedDayReminders));
        OnPropertyChanged(nameof(ShowEmptyAgenda));
    }

    [RelayCommand]
    private async Task PreviousMonthAsync()
    {
        DisplayMonth = DisplayMonth.AddMonths(-1);
        await RefreshMonthAsync();
    }

    [RelayCommand]
    private async Task NextMonthAsync()
    {
        DisplayMonth = DisplayMonth.AddMonths(1);
        await RefreshMonthAsync();
    }

    [RelayCommand]
    private async Task GoToTodayAsync()
    {
        await SelectDateAndRefreshAsync(DateTime.Today);
    }

    [RelayCommand]
    private async Task SelectDayAsync(CalendarDayItem? item)
    {
        if (item is null) return;
        await SelectDateAndRefreshAsync(item.Date);
    }

    [RelayCommand]
    private void SetAgendaFilter(string filter) => ActiveAgendaFilter = filter;

    [RelayCommand]
    private void CreateNoteForSelectedDay() => CreateNoteForDateRequested?.Invoke(this, SelectedDate);

    [RelayCommand]
    private void OpenNote(Note? note)
    {
        if (note is not null)
        {
            SelectedDayNote = note;
            OpenNoteRequested?.Invoke(this, note);
        }
    }

    [RelayCommand]
    private void TogglePin(Note? note)
    {
        if (note is not null) TogglePinRequested?.Invoke(this, note);
    }

    [RelayCommand]
    private void DuplicateNote(Note? note)
    {
        if (note is not null) DuplicateNoteRequested?.Invoke(this, note);
    }

    [RelayCommand]
    private void DeleteNote(Note? note)
    {
        if (note is not null) DeleteNoteRequested?.Invoke(this, note);
    }

    [RelayCommand]
    private void ToggleReminderComplete(Reminder? reminder)
    {
        if (reminder is not null) ToggleReminderRequested?.Invoke(this, reminder);
    }

    [RelayCommand]
    private void OpenReminderNote(long noteId) => OpenNoteByIdRequested?.Invoke(this, noteId);
}
