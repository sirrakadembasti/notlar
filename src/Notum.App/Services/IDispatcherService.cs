using System.Windows;
using System.Windows.Threading;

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
    private readonly Dispatcher? _overrideDispatcher;

    public WpfDispatcherService()
    {
    }

    internal WpfDispatcherService(Dispatcher? dispatcher)
    {
        _overrideDispatcher = dispatcher;
    }

    private Dispatcher? ResolveDispatcher() => _overrideDispatcher ?? Application.Current?.Dispatcher;

    public bool CheckAccess()
    {
        var disp = ResolveDispatcher();
        return disp is null || disp.CheckAccess();
    }

    public void Post(Action action)
    {
        var disp = ResolveDispatcher();
        if (disp is null)
        {
            action();
            return;
        }

        if (disp.HasShutdownStarted || disp.HasShutdownFinished)
        {
            return;
        }

        if (disp.CheckAccess())
        {
            action();
        }
        else
        {
            disp.BeginInvoke(action);
        }
    }

    public async Task InvokeAsync(Action action)
    {
        var disp = ResolveDispatcher();
        if (disp is null)
        {
            action();
            return;
        }

        if (disp.HasShutdownStarted || disp.HasShutdownFinished)
        {
            return;
        }

        if (disp.CheckAccess())
        {
            action();
        }
        else
        {
            await disp.InvokeAsync(action);
        }
    }

    public async Task InvokeAsync(Func<Task> asyncAction)
    {
        var disp = ResolveDispatcher();
        if (disp is null)
        {
            await asyncAction();
            return;
        }

        if (disp.HasShutdownStarted || disp.HasShutdownFinished)
        {
            return;
        }

        if (disp.CheckAccess())
        {
            await asyncAction();
        }
        else
        {
            await await disp.InvokeAsync(asyncAction);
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
