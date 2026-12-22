using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Notum.App.Services;

/// <summary>
/// Windows oturum kilidini (<see cref="SystemEvents.SessionSwitch"/>) ve sistem genelindeki
/// klavye/fare boşta kalma süresini (<c>GetLastInputInfo</c>) izleyerek kilitleme olayları üretir.
/// </summary>
public sealed class IdleLockMonitor : IDisposable
{
    private readonly Func<TimeSpan> _idleTimeProvider;
    private readonly bool _subscribeToSystemEvents;
    private DispatcherTimer? _timer;
    private bool _idleLockRaised;
    private bool _disposed;

    /// <summary>Windows oturumu kilitlendiğinde (Win + L, ekran koruyucu kilidi vb.) tetiklenir.</summary>
    public event EventHandler? SessionLocked;

    /// <summary>Periyodik boşta kalma kontrolünde güncel boşta süresiyle tetiklenir.</summary>
    public event EventHandler<TimeSpan>? IdleTick;

    public IdleLockMonitor(Func<TimeSpan>? idleTimeProvider = null, bool subscribeToSystemEvents = true)
    {
        _idleTimeProvider = idleTimeProvider ?? GetSystemIdleTime;
        _subscribeToSystemEvents = subscribeToSystemEvents;
    }

    public void Start(TimeSpan? pollInterval = null)
    {
        if (_disposed || _timer is not null) return;

        if (_subscribeToSystemEvents)
        {
            SystemEvents.SessionSwitch += OnSessionSwitch;
        }

        _timer = new DispatcherTimer { Interval = pollInterval ?? TimeSpan.FromSeconds(15) };
        _timer.Tick += (_, _) => CheckIdle();
        _timer.Start();
    }

    /// <summary>
    /// Boşta süresini değerlendirir. Kullanıcı tekrar etkileşime geçene kadar aynı boşta dönemi için
    /// <see cref="IdleTick"/> abonelerinin tekrar tekrar kilitleme yapmasını önlemek amacıyla durum tutar.
    /// </summary>
    internal void CheckIdle()
    {
        TimeSpan idle;
        try
        {
            idle = _idleTimeProvider();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("IdleLockMonitor.CheckIdle", ex);
            return;
        }

        if (idle < TimeSpan.FromSeconds(30))
        {
            _idleLockRaised = false;
        }

        if (_idleLockRaised) return;
        IdleTick?.Invoke(this, idle);
    }

    /// <summary>Abonelerin bu boşta dönemi için kilitleme yaptığını bildirir.</summary>
    public void MarkIdleLockHandled() => _idleLockRaised = true;

    internal void RaiseSessionLocked() => SessionLocked?.Invoke(this, EventArgs.Empty);

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
        {
            RaiseSessionLocked();
        }
    }

    private static TimeSpan GetSystemIdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }

        uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(elapsedMs);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_subscribeToSystemEvents)
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
        }
        _timer?.Stop();
        _timer = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
}
