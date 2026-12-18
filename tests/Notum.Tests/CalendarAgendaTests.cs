using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

public class CalendarAgendaTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly NoteRepository _noteRepo;
    private readonly ReminderRepository _reminderRepo;
    private readonly CalendarAgendaViewModel _calendarVm;

    public CalendarAgendaTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumCalendarTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "calendar_test.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _noteRepo = new NoteRepository(_factory);
        _reminderRepo = new ReminderRepository(_factory);
        _calendarVm = new CalendarAgendaViewModel(_noteRepo, _reminderRepo);
    }

    [Fact]
    public async Task RefreshMonth_Builds42Days_WithTodayCountsAndSelectedDayNotes()
    {
        await _calendarVm.RefreshMonthAsync();

        Assert.Equal(42, _calendarVm.Days.Count);
        var todayCell = _calendarVm.Days.Single(d => d.IsToday);
        Assert.True(todayCell.IsSelected);
        Assert.True(todayCell.NoteCount >= 1);
        Assert.True(todayCell.ReminderCount >= 1);
        Assert.True(_calendarVm.HasSelectedDayNotes);
        Assert.True(_calendarVm.HasSelectedDayReminders);
    }

    [Fact]
    public async Task SelectFutureDateWithReminder_ShowsReminderAndLinkedNoteCard_AndFilterWorks()
    {
        var futureDate = DateTime.Today.AddDays(5);
        var note = await _noteRepo.CreateAsync("Gelecek Toplantı Notu", "Ajanda içeriği");
        await _reminderRepo.CreateAsync(note.Id, "Sunum Hatırlatıcısı", futureDate.AddHours(14));

        await _calendarVm.SelectDateAndRefreshAsync(futureDate);

        Assert.Contains(_calendarVm.SelectedDayNotes, n => n.Id == note.Id);
        Assert.Contains(_calendarVm.SelectedDayReminders, r => r.Title == "Sunum Hatırlatıcısı");

        _calendarVm.SetAgendaFilterCommand.Execute("Reminders");
        Assert.False(_calendarVm.ShowNotesSection);
        Assert.True(_calendarVm.ShowRemindersSection);

        _calendarVm.SetAgendaFilterCommand.Execute("Notes");
        Assert.True(_calendarVm.ShowNotesSection);
        Assert.False(_calendarVm.ShowRemindersSection);
    }

    [Fact]
    public async Task MonthNavigation_ChangesMonthAndGoToTodayReturnsToToday()
    {
        await _calendarVm.RefreshMonthAsync();
        var initialMonth = _calendarVm.DisplayMonth;

        await _calendarVm.NextMonthCommand.ExecuteAsync(null);
        Assert.Equal(initialMonth.AddMonths(1), _calendarVm.DisplayMonth);

        await _calendarVm.PreviousMonthCommand.ExecuteAsync(null);
        Assert.Equal(initialMonth, _calendarVm.DisplayMonth);

        await _calendarVm.SelectDateAndRefreshAsync(DateTime.Today.AddMonths(2));
        await _calendarVm.GoToTodayCommand.ExecuteAsync(null);
        Assert.Equal(DateTime.Today, _calendarVm.SelectedDate);
    }

    [Fact]
    public async Task SelectDateAndRefreshAsync_SameMonth_FiresPropertyChangedWithoutClearingDays()
    {
        await _calendarVm.RefreshMonthAsync();
        Assert.Equal(42, _calendarVm.Days.Count);

        var targetDay = _calendarVm.Days.First(d => d.IsCurrentMonth && !d.IsSelected);
        int collectionResetCount = 0;
        bool isSelectedNotified = false;

        _calendarVm.Days.CollectionChanged += (_, args) =>
        {
            if (args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                collectionResetCount++;
            }
        };
        targetDay.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(CalendarDayItem.IsSelected))
            {
                isSelectedNotified = true;
            }
        };

        await _calendarVm.SelectDateAndRefreshAsync(targetDay.Date);

        Assert.Equal(0, collectionResetCount);
        Assert.True(isSelectedNotified);
        Assert.True(targetDay.IsSelected);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }
}
