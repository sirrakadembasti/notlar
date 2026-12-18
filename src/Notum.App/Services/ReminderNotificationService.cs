using System.Windows.Threading;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public class ReminderNotificationService : IReminderNotificationService
{
    private readonly IReminderRepository _reminderRepo;
    private readonly DispatcherTimer _timer;

    public IReadOnlyList<Reminder> DueReminders { get; private set; } = [];
    public event EventHandler? DueRemindersUpdated;
    public event EventHandler<IReadOnlyList<Reminder>>? NewDueRemindersArrived;

    public ReminderNotificationService(IReminderRepository reminderRepo)
    {
        _reminderRepo = reminderRepo;
        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _timer.Tick += (_, _) => _ = AppLogger.RunSafeAsync(RefreshAsync, "ReminderNotificationService.Tick");
    }

    public void Start() => _timer.Start();

    public async Task RefreshAsync()
    {
        var newlyDue = await _reminderRepo.GetDueUnnotifiedAsync();
        if (newlyDue.Count > 0)
        {
            foreach (var reminder in newlyDue)
            {
                await _reminderRepo.MarkNotifiedAsync(reminder.Id);
            }
            DueReminders = newlyDue;
            NewDueRemindersArrived?.Invoke(this, newlyDue);
        }
        else
        {
            DueReminders = [];
        }

        DueRemindersUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _timer.Stop();
        GC.SuppressFinalize(this);
    }
}
