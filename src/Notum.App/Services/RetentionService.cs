using System.Windows.Threading;
using Notum.App.Data;

namespace Notum.App.Services;

/// <summary>
/// Removes what has outlived its purpose: notes that stayed in the trash for <see cref="CollectionLimits.TrashRetentionDays"/>
/// days (the user can turn this off) and old records of the dormant synchronisation.
/// </summary>
public sealed class RetentionService : IDisposable
{
    public const string TrashAutoDeleteKey = "TrashAutoDeleteEnabled";

    private readonly INoteRepository _noteRepo;
    private readonly ISettingsRepository _settingsRepo;
    private readonly SqliteConnectionFactory _factory;
    private DispatcherTimer? _timer;

    public RetentionService(INoteRepository noteRepo, ISettingsRepository settingsRepo, SqliteConnectionFactory factory)
    {
        _noteRepo = noteRepo;
        _settingsRepo = settingsRepo;
        _factory = factory;
    }

    /// <summary>Raised with the ids of the notes that were deleted for good.</summary>
    public event EventHandler<IReadOnlyList<long>>? TrashPurged;

    public static bool IsTrashAutoDeleteEnabled(IReadOnlyDictionary<string, string> settings) =>
        !string.Equals(settings.GetValueOrDefault(TrashAutoDeleteKey, "true"), "false", StringComparison.OrdinalIgnoreCase);

    public void Start()
    {
        if (_timer is not null) return;
        // The app can stay in the tray for weeks, so a check at startup alone would not be enough.
        _timer = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        _timer.Tick += (_, _) => _ = AppLogger.RunSafeAsync(() => RunAsync(), "RetentionService.Tick");
        _timer.Start();
        _ = AppLogger.RunSafeAsync(() => RunAsync(), "RetentionService.Startup");
    }

    public async Task<IReadOnlyList<long>> RunAsync(DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        await DeleteOldSyncRecordsAsync(now.AddDays(-CollectionLimits.SyncRecordRetentionDays));

        if (!IsTrashAutoDeleteEnabled(await _settingsRepo.GetAllAsync())) return [];
        var purged = await _noteRepo.PurgeExpiredTrashAsync(now.AddDays(-CollectionLimits.TrashRetentionDays));
        if (purged.Count > 0) TrashPurged?.Invoke(this, purged);
        return purged;
    }

    private async Task DeleteOldSyncRecordsAsync(DateTime cutoffUtc)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            DELETE FROM SyncTombstones WHERE DeletedAtUtc < $cutoff;
            DELETE FROM SyncOutbox WHERE CreatedAtUtc < $cutoff;
            """;
        cmd.Parameters.AddWithValue("$cutoff", SqliteTime.ToUtcIso(cutoffUtc));
        await cmd.ExecuteNonQueryAsync();
    }

    public void Dispose()
    {
        _timer?.Stop();
        _timer = null;
    }
}
