using Notum.App.Models;

namespace Notum.App.Services;

public class AutoSaveService : IAutoSaveService
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private CancellationTokenSource? _debounceCts;
    private Func<Task>? _pendingSaveAction;
    private int _delayMs;
    private int _inFlightSaves;
    private int _activeLockUsers;
    private bool _disposed;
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
                return _pendingSaveAction is not null || _inFlightSaves > 0;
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
        CancellationTokenSource myCts;
        CancellationToken token;
        int delaySnapshot;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            // Cancel previous timer without disposing it early; each background task disposes its own CTS in finally.
            try { _debounceCts?.Cancel(); } catch { }
            myCts = new CancellationTokenSource();
            _debounceCts = myCts;
            _pendingSaveAction = saveAction;
            token = myCts.Token;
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
                    // Debounced by a newer edit, flushed manually, or disposed.
                }
                finally
                {
                    myCts.Dispose();
                }
            }, CancellationToken.None);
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
                    // Debounced by a newer edit, flushed manually, or disposed.
                }
                finally
                {
                    myCts.Dispose();
                }
            }, CancellationToken.None);
        }
    }

    public async Task FlushAsync()
    {
        Func<Task>? actionToRun;
        bool waitForInFlight;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            try { _debounceCts?.Cancel(); } catch { }
            _debounceCts = null;
            actionToRun = _pendingSaveAction;
            _pendingSaveAction = null;
            if (actionToRun is not null)
            {
                _inFlightSaves++;
                _activeLockUsers++;
                waitForInFlight = false;
            }
            else if (_inFlightSaves > 0)
            {
                _activeLockUsers++;
                waitForInFlight = true;
            }
            else
            {
                waitForInFlight = false;
            }
        }

        _remainingSeconds = 0;
        if (actionToRun is not null)
        {
            await RunClaimedSaveAsync(actionToRun);
        }
        else if (waitForInFlight)
        {
            bool lockAcquired = false;
            try
            {
                await _saveLock.WaitAsync();
                lockAcquired = true;
            }
            catch (ObjectDisposedException)
            {
                // Disposed concurrently while waiting.
            }
            finally
            {
                if (lockAcquired)
                {
                    try { _saveLock.Release(); } catch (ObjectDisposedException) { }
                }

                bool disposeLockNow;
                lock (_gate)
                {
                    _activeLockUsers = Math.Max(0, _activeLockUsers - 1);
                    disposeLockNow = _disposed && _activeLockUsers == 0;
                }
                if (disposeLockNow)
                {
                    try { _saveLock.Dispose(); } catch (ObjectDisposedException) { }
                }
            }
        }
    }

    public async Task RunImmediateSaveAsync(Func<Task> saveAction)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            try { _debounceCts?.Cancel(); } catch { }
            _debounceCts = null;
            _pendingSaveAction = null;
            _inFlightSaves++;
            _activeLockUsers++;
        }

        _remainingSeconds = 0;
        await RunClaimedSaveAsync(saveAction);
    }

    public void CancelPending()
    {
        bool stillSaving;
        lock (_gate)
        {
            try { _debounceCts?.Cancel(); } catch { }
            _debounceCts = null;
            _pendingSaveAction = null;
            stillSaving = _inFlightSaves > 0;
        }
        _remainingSeconds = 0;
        if (!stillSaving)
        {
            SetState(AutoSaveState.Saved);
        }
    }

    private async Task ExecutePendingSafeAsync(CancellationToken token)
    {
        Func<Task>? actionToRun;
        lock (_gate)
        {
            if (_disposed || token.IsCancellationRequested || _pendingSaveAction is null)
            {
                return;
            }
            actionToRun = _pendingSaveAction;
            _pendingSaveAction = null;
            _inFlightSaves++;
            _activeLockUsers++;
        }

        try
        {
            await RunClaimedSaveAsync(actionToRun);
        }
        catch
        {
            // State is already transitioned to AutoSaveState.Error inside RunClaimedSaveAsync.
        }
    }

    private async Task RunClaimedSaveAsync(Func<Task> action)
    {
        bool lockAcquired = false;
        try
        {
            await _saveLock.WaitAsync();
            lockAcquired = true;

            SetState(AutoSaveState.Saving);
            await action();
            LastSavedAt = DateTime.Now;

            bool hasNewerPending;
            lock (_gate)
            {
                hasNewerPending = _pendingSaveAction is not null;
            }

            if (hasNewerPending)
            {
                SetState(AutoSaveState.Pending);
            }
            else
            {
                _remainingSeconds = 0;
                SetState(AutoSaveState.Saved);
            }
        }
        catch (ObjectDisposedException)
        {
            // Disposed concurrently before acquiring semaphore.
        }
        catch
        {
            SetState(AutoSaveState.Error);
            throw;
        }
        finally
        {
            if (lockAcquired)
            {
                try { _saveLock.Release(); } catch (ObjectDisposedException) { }
            }

            bool disposeLockNow;
            lock (_gate)
            {
                _inFlightSaves = Math.Max(0, _inFlightSaves - 1);
                _activeLockUsers = Math.Max(0, _activeLockUsers - 1);
                disposeLockNow = _disposed && _activeLockUsers == 0;
            }
            if (disposeLockNow)
            {
                try { _saveLock.Dispose(); } catch (ObjectDisposedException) { }
            }
        }
    }

    private void SetState(AutoSaveState newState)
    {
        State = newState;
        StateChanged?.Invoke(this, newState);
    }

    public void Dispose()
    {
        bool disposeLockNow;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            try { _debounceCts?.Cancel(); } catch { }
            _debounceCts = null;
            _pendingSaveAction = null;
            disposeLockNow = _activeLockUsers == 0;
        }

        if (disposeLockNow)
        {
            try { _saveLock.Dispose(); } catch (ObjectDisposedException) { }
        }
        GC.SuppressFinalize(this);
    }
}
