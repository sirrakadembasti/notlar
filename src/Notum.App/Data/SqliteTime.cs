using System.Globalization;

namespace Notum.App.Data;

public static class SqliteTime
{
    public static string ToUtcIso(DateTime dt)
    {
        var normalized = dt.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(dt, DateTimeKind.Local)
            : dt;
        return normalized.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }

    public static DateTime ParseToLocal(string raw)
    {
        var parsed = DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        return parsed.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Local)
            : parsed.ToLocalTime();
    }

    public static (string StartUtc, string EndUtc) GetLocalDayUtcRange(DateTime localDate)
    {
        var start = localDate.Date;
        var end = start.AddDays(1);
        return (ToUtcIso(start), ToUtcIso(end));
    }

    public static (string StartUtc, string EndUtc) GetLocalMonthUtcRange(int year, int month)
    {
        var start = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Local);
        var end = start.AddMonths(1);
        return (ToUtcIso(start), ToUtcIso(end));
    }
}
