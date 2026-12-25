namespace Notum.App.Services;

public readonly record struct PasswordStrengthInfo(int Score, string Label, string ColorHex);

public static class PasswordSecurityPolicy
{
    public const int MinNewPasswordLength = 8;

    public static PasswordStrengthInfo EvaluateStrength(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return new PasswordStrengthInfo(0, L.T("Çok Zayıf"), "#F87171");
        }

        int points = 0;
        if (password.Length >= MinNewPasswordLength) points++;
        if (password.Length >= 12) points++;
        if (password.Any(char.IsUpper) && password.Any(char.IsLower)) points++;
        if (password.Any(char.IsDigit)) points++;
        if (password.Any(c => !char.IsLetterOrDigit(c))) points++;

        int score = Math.Clamp(points, 0, 4);
        return score switch
        {
            4 => new PasswordStrengthInfo(4, L.T("Çok Güçlü"), "#34D399"),
            3 => new PasswordStrengthInfo(3, L.T("Güçlü"), "#60A5FA"),
            2 => new PasswordStrengthInfo(2, L.T("Orta"), "#FBBF24"),
            1 => new PasswordStrengthInfo(1, L.T("Zayıf"), "#FB923C"),
            _ => new PasswordStrengthInfo(0, L.T("Çok Zayıf"), "#F87171")
        };
    }
}

public sealed class PasswordAttemptThrottle
{
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly object _gate = new();
    private DateTimeOffset? _lockedUntilUtc;

    public int FailedAttempts { get; private set; }

    public PasswordAttemptThrottle(Func<DateTimeOffset>? utcNowProvider = null)
    {
        _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
    }

    public bool IsLockedOut(out int remainingSeconds)
    {
        lock (_gate)
        {
            if (_lockedUntilUtc is null)
            {
                remainingSeconds = 0;
                return false;
            }

            var diff = _lockedUntilUtc.Value - _utcNow();
            if (diff <= TimeSpan.Zero)
            {
                _lockedUntilUtc = null;
                remainingSeconds = 0;
                return false;
            }

            remainingSeconds = Math.Max(1, (int)Math.Ceiling(diff.TotalSeconds));
            return true;
        }
    }

    public int RegisterFailure()
    {
        lock (_gate)
        {
            FailedAttempts++;
            int cooldownSeconds = FailedAttempts switch
            {
                <= 3 => 0,
                4 => 2,
                5 => 5,
                6 => 15,
                _ => 60
            };

            if (cooldownSeconds > 0)
            {
                _lockedUntilUtc = _utcNow().AddSeconds(cooldownSeconds);
            }

            return cooldownSeconds;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            FailedAttempts = 0;
            _lockedUntilUtc = null;
        }
    }
}
