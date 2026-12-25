using Notum.App.Data;

namespace Notum.App.Services;

public interface IDashboardLockCoordinator
{
    bool IsEnabled { get; }
    bool IsLocked { get; }
    bool LockOnStartup { get; }
    bool LockOnTrayRestore { get; }
    bool LockOnSessionLock { get; }
    int IdleLockMinutes { get; }
    string Hint { get; }
    Task ReloadSettingsAsync(bool applyStartupLock = false);
    bool LockNow();
    bool ApplyTrayRestorePolicy();
    bool ApplySessionLockPolicy();
    bool ShouldLockForIdle(TimeSpan idleTime);
    bool IsIdleThresholdReached(TimeSpan idleTime);
    bool TryUnlock(string? password, out string errorMessage);
}

public sealed class DashboardLockCoordinator : IDashboardLockCoordinator
{
    public const string OnSessionLockKey = "DashboardLockOnSessionLock";
    public const string IdleMinutesKey = "DashboardLockIdleMinutes";
    private static readonly int[] AllowedIdleMinutes = [0, 1, 5, 15, 30];

    private readonly ISettingsRepository _settingsRepo;
    private PasswordAttemptThrottle _throttle = new();
    internal PasswordAttemptThrottle Throttle
    {
        get => _throttle;
        set => _throttle = value ?? new PasswordAttemptThrottle();
    }
    private string _salt = string.Empty;
    private string _hash = string.Empty;

    public bool IsEnabled { get; private set; }
    public bool IsLocked { get; private set; }
    public bool LockOnStartup { get; private set; } = true;
    public bool LockOnTrayRestore { get; private set; } = true;
    public bool LockOnSessionLock { get; private set; } = true;
    public int IdleLockMinutes { get; private set; }
    public string Hint { get; private set; } = string.Empty;

    public DashboardLockCoordinator(ISettingsRepository settingsRepo)
    {
        _settingsRepo = settingsRepo;
    }

    public async Task ReloadSettingsAsync(bool applyStartupLock = false)
    {
        var all = await _settingsRepo.GetAllAsync();
        bool enabledFlag = bool.TryParse(all.GetValueOrDefault("DashboardLockEnabled", "false"), out var en) && en;
        _salt = all.GetValueOrDefault("DashboardLockSalt", string.Empty);
        _hash = all.GetValueOrDefault("DashboardLockHash", string.Empty);
        LockOnStartup = !bool.TryParse(all.GetValueOrDefault("DashboardLockOnStartup", "true"), out var onStart) || onStart;
        LockOnTrayRestore = !bool.TryParse(all.GetValueOrDefault("DashboardLockOnTrayRestore", "true"), out var onRestore) || onRestore;
        LockOnSessionLock = !bool.TryParse(all.GetValueOrDefault(OnSessionLockKey, "true"), out var onSession) || onSession;
        IdleLockMinutes = int.TryParse(all.GetValueOrDefault(IdleMinutesKey, "0"), out var idle) && AllowedIdleMinutes.Contains(idle)
            ? idle
            : 0;

        IsEnabled = enabledFlag && !string.IsNullOrWhiteSpace(_salt) && !string.IsNullOrWhiteSpace(_hash);
        Hint = IsEnabled ? all.GetValueOrDefault("DashboardLockHint", string.Empty).Trim() : string.Empty;

        if (!IsEnabled)
        {
            IsLocked = false;
            _throttle.Reset();
        }
        else if (applyStartupLock && LockOnStartup)
        {
            IsLocked = true;
        }
    }

    public bool LockNow()
    {
        if (!IsEnabled) return false;
        IsLocked = true;
        return true;
    }

    public bool ApplyTrayRestorePolicy()
    {
        if (IsEnabled && LockOnTrayRestore)
        {
            IsLocked = true;
            return true;
        }
        return false;
    }

    /// <summary>Windows oturumu kilitlendiğinde (Win + L) dashboard'ı kilitler.</summary>
    public bool ApplySessionLockPolicy()
    {
        if (IsEnabled && LockOnSessionLock && !IsLocked)
        {
            IsLocked = true;
            return true;
        }
        return false;
    }

    /// <summary>Belirlenen süre boyunca klavye/fare etkileşimi yoksa kilitlenmesi gerekip gerekmediğini bildirir.</summary>
    public bool ShouldLockForIdle(TimeSpan idleTime) =>
        IsEnabled && !IsLocked && IsIdleThresholdReached(idleTime);

    /// <summary>Dashboard Kilidi'nden bağımsız olarak, seçilen boşta kalma süresinin dolup dolmadığını bildirir.</summary>
    public bool IsIdleThresholdReached(TimeSpan idleTime) =>
        IdleLockMinutes > 0 && idleTime >= TimeSpan.FromMinutes(IdleLockMinutes);

    public bool TryUnlock(string? password, out string errorMessage)
    {
        errorMessage = string.Empty;
        if (!IsLocked) return true;

        if (_throttle.IsLockedOut(out var waitSeconds))
        {
            errorMessage = L.F($"Çok fazla hatalı deneme. Lütfen {waitSeconds} saniye bekleyin.");
            return false;
        }

        if (NoteEncryptionService.VerifyPassword(_salt, _hash, password))
        {
            _throttle.Reset();
            IsLocked = false;
            return true;
        }

        int cooldown = _throttle.RegisterFailure();
        errorMessage = cooldown > 0
            ? L.F($"Girilen parola hatalı. {cooldown} saniye bekleyin.")
            : L.T("Girilen parola hatalı.");
        return false;
    }
}
