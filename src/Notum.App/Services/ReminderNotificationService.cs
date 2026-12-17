using System.Windows.Threading;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public class ReminderNotificationService : IDisposable
{
    private readonly ReminderRepository _reminderRepo;
    private readonly DispatcherTimer _timer;

    public IReadOnlyList<Reminder> DueReminders { get; private set; } = [];
    public event EventHandler? DueRemindersUpdated;

    public ReminderNotificationService(ReminderRepository reminderRepo)
    {
        _reminderRepo = reminderRepo;
        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    public void Start() => _timer.Start();

    public async Task RefreshAsync()
    {
        DueReminders = await _reminderRepo.GetDueUnnotifiedAsync();
        DueRemindersUpdated?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _timer.Stop();
        GC.SuppressFinalize(this);
    }
}
