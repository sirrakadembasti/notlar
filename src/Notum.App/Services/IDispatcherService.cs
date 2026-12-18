using System.Windows;

namespace Notum.App.Services;

public interface IDispatcherService
{
    bool CheckAccess();
    void Post(Action action);
    Task InvokeAsync(Action action);
    Task InvokeAsync(Func<Task> asyncAction);
}

public sealed class WpfDispatcherService : IDispatcherService
{
    public bool CheckAccess()
    {
        var disp = Application.Current?.Dispatcher;
        return disp is null || disp.CheckAccess();
    }

    public void Post(Action action)
    {
        if (Application.Current?.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } disp && !disp.CheckAccess())
        {
            disp.BeginInvoke(action);
        }
        else
        {
            action();
        }
    }

    public async Task InvokeAsync(Action action)
    {
        if (Application.Current?.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } disp && !disp.CheckAccess())
        {
            await disp.InvokeAsync(action);
        }
        else
        {
            action();
        }
    }

    public async Task InvokeAsync(Func<Task> asyncAction)
    {
        if (Application.Current?.Dispatcher is { HasShutdownStarted: false, HasShutdownFinished: false } disp && !disp.CheckAccess())
        {
            await await disp.InvokeAsync(asyncAction);
        }
        else
        {
            await asyncAction();
        }
    }
}

public sealed class ImmediateDispatcherService : IDispatcherService
{
    public bool CheckAccess() => true;
    public void Post(Action action) => action();
    public Task InvokeAsync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    public Task InvokeAsync(Func<Task> asyncAction) => asyncAction();
}
