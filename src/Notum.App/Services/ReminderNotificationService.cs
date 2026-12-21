using System.Windows.Threading;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public class ReminderNotificationService : IReminderNotificationService
{
    private readonly IReminderRepository _reminderRepo;
    private readonly DispatcherTimer _timer;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private bool _disposed;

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

    public void Start()
    {
        if (!_disposed) _timer.Start();
    }

    public async Task RefreshAsync()
    {
        if (_disposed) return;

        bool acquired;
        try
        {
            acquired = await _refreshLock.WaitAsync(0);
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        if (!acquired) return;

        try
        {
            if (_disposed) return;
            var newlyDue = await _reminderRepo.GetDueUnnotifiedAsync();
            if (_disposed) return;
            if (newlyDue.Count > 0)
            {
                await _reminderRepo.MarkNotifiedManyAsync(newlyDue.Select(r => r.Id).ToList());
                if (_disposed) return;
                DueReminders = newlyDue;
                NewDueRemindersArrived?.Invoke(this, newlyDue);
            }
            else
            {
                DueReminders = [];
            }

            DueRemindersUpdated?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            if (!_disposed)
            {
                try { _refreshLock.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _refreshLock.Dispose();
        GC.SuppressFinalize(this);
    }
}
