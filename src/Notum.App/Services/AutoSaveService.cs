using Notum.App.Models;

namespace Notum.App.Services;

public class AutoSaveService : IDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private CancellationTokenSource? _debounceCts;
    private Func<Task>? _pendingSaveAction;
    private int _delayMs;
    private bool _isSaving;
    private volatile int _remainingSeconds;

    public AutoSaveState State { get; private set; } = AutoSaveState.Saved;
    public DateTime? LastSavedAt { get; private set; }
    public int DelaySeconds => Math.Max(1, (int)Math.Ceiling(_delayMs / 1000.0));
    public int RemainingSeconds => _remainingSeconds;

    public bool HasPending
    {
        get
        {
            lock (_gate)
            {
                return _pendingSaveAction is not null || _isSaving;
            }
        }
    }

    public event EventHandler<AutoSaveState>? StateChanged;
    public event EventHandler<int>? CountdownChanged;

    public AutoSaveService(int delayMs = 10_000)
    {
        _delayMs = Math.Max(50, delayMs);
    }

    public void UpdateDelay(int delayMs)
    {
        _delayMs = Math.Max(50, delayMs);
    }

    public void ScheduleSave(Func<Task> saveAction)
    {
        CancellationToken token;
        int delaySnapshot;
        lock (_gate)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            _pendingSaveAction = saveAction;
            token = _debounceCts.Token;
            delaySnapshot = _delayMs;
        }

        if (delaySnapshot >= 1000)
        {
            int totalSeconds = Math.Max(1, (int)Math.Ceiling(delaySnapshot / 1000.0));
            _remainingSeconds = totalSeconds;
            CountdownChanged?.Invoke(this, totalSeconds);
            SetState(AutoSaveState.Pending);

            _ = Task.Run(async () =>
            {
                try
                {
                    int remainingMs = delaySnapshot;
                    while (remainingMs > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        int stepMs = Math.Min(1000, remainingMs);
                        await Task.Delay(stepMs, token);
                        remainingMs -= stepMs;

                        int sec = Math.Max(0, (int)Math.Ceiling(remainingMs / 1000.0));
                        _remainingSeconds = sec;
                        if (sec > 0)
                        {
                            CountdownChanged?.Invoke(this, sec);
                        }
                    }

                    await ExecutePendingSafeAsync(token);
                }
                catch (OperationCanceledException)
                {
                    // Debounced by a newer edit or flushed manually.
                }
            }, token);
        }
        else
        {
            _remainingSeconds = 1;
            SetState(AutoSaveState.Pending);

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delaySnapshot, token);
                    _remainingSeconds = 0;
                    await ExecutePendingSafeAsync(token);
                }
                catch (OperationCanceledException)
                {
                    // Debounced by a newer edit or flushed manually.
                }
            }, token);
        }
    }

    public async Task FlushAsync()
    {
        Func<Task>? actionToRun;
        bool wasSaving;
        lock (_gate)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
            actionToRun = _pendingSaveAction;
            _pendingSaveAction = null;
            wasSaving = _isSaving;
        }

        _remainingSeconds = 0;
        if (actionToRun is not null)
        {
            await RunSaveDelegateAsync(actionToRun);
        }
        else if (wasSaving)
        {
            // Wait for the in-flight SQLite write to finish before returning.
            await _saveLock.WaitAsync();
            _saveLock.Release();
        }
    }

    public async Task RunImmediateSaveAsync(Func<Task> saveAction)
    {
        lock (_gate)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
            _pendingSaveAction = null;
        }

        _remainingSeconds = 0;
        await RunSaveDelegateAsync(saveAction);
    }

    public void CancelPending()
    {
        lock (_gate)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
            _pendingSaveAction = null;
        }
        _remainingSeconds = 0;
        SetState(AutoSaveState.Saved);
    }

    private async Task ExecutePendingSafeAsync(CancellationToken token)
    {
        Func<Task>? actionToRun;
        lock (_gate)
        {
            if (token.IsCancellationRequested || _pendingSaveAction is null)
            {
                return;
            }
            actionToRun = _pendingSaveAction;
            _pendingSaveAction = null;
        }

        try
        {
            await RunSaveDelegateAsync(actionToRun);
        }
        catch
        {
            // State is already transitioned to AutoSaveState.Error inside RunSaveDelegateAsync.
        }
    }

    private async Task RunSaveDelegateAsync(Func<Task> action)
    {
        await _saveLock.WaitAsync();
        lock (_gate)
        {
            _isSaving = true;
        }
        try
        {
            SetState(AutoSaveState.Saving);
            await action();
            LastSavedAt = DateTime.Now;
            _remainingSeconds = 0;
            SetState(AutoSaveState.Saved);
        }
        catch
        {
            SetState(AutoSaveState.Error);
            throw;
        }
        finally
        {
            lock (_gate)
            {
                _isSaving = false;
            }
            _saveLock.Release();
        }
    }

    private void SetState(AutoSaveState newState)
    {
        State = newState;
        StateChanged?.Invoke(this, newState);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
            _pendingSaveAction = null;
        }
        _saveLock.Dispose();
        GC.SuppressFinalize(this);
    }
}
