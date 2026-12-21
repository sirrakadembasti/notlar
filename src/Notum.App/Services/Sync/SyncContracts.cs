using System.Net.Http;

namespace Notum.App.Services.Sync;

public enum SyncEntityType
{
    Note,
    Notebook,
    Tag,
    Reminder
}

public enum SyncOperation
{
    Upsert,
    Delete
}

public enum SyncConflictStrategy
{
    LastWriteWins,
    CreateConflictCopy
}

public enum SyncCircuitState
{
    Closed,
    Open,
    HalfOpen
}

public sealed record SyncOutboxItem(
    long Id,
    SyncEntityType EntityType,
    string EntitySyncId,
    SyncOperation Operation,
    string PayloadJson,
    long RowVersion,
    DateTime CreatedAtUtc,
    int AttemptCount,
    string? LastError,
    DateTime? ProcessedAtUtc);

public sealed record SyncTombstone(
    long Id,
    SyncEntityType EntityType,
    string EntitySyncId,
    DateTime DeletedAtUtc,
    bool IsSynced);

public sealed record SyncNoteSnapshot(
    string SyncId,
    string Title,
    string Content,
    long RowVersion,
    DateTime LastModifiedUtc,
    bool IsLocked = false);

public sealed record SyncConflictResolution<T>(
    T Winner,
    T? ConflictCopy,
    bool HadConflict);

public sealed class SyncCircuitOpenException : Exception
{
    public TimeSpan RetryAfter { get; }

    public SyncCircuitOpenException(TimeSpan retryAfter)
        : base($"Senkronizasyon devre kesicisi açık. {Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))} saniye sonra tekrar deneyin.")
    {
        RetryAfter = retryAfter;
    }
}

public interface ISyncOutboxRepository
{
    Task<long> EnqueueUpsertAsync(SyncEntityType entityType, string entitySyncId, string payloadJson, long rowVersion);
    Task<long> RecordTombstoneAsync(SyncEntityType entityType, string entitySyncId);
    Task<List<SyncOutboxItem>> GetPendingOutboxAsync(int limit = 50);
    Task MarkOutboxProcessedAsync(long id);
    Task MarkOutboxFailedAsync(long id, string error);
    Task<List<SyncTombstone>> GetPendingTombstonesAsync(int limit = 100);
    Task MarkTombstonesSyncedAsync(IReadOnlyList<long> ids);
}

public interface ISyncClient
{
    SyncCircuitState CircuitState { get; }
    Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> requestFactory, CancellationToken cancellationToken = default);
}

public interface ISecretStore
{
    Task SetSecretAsync(string key, string plaintext);
    Task<string?> GetSecretAsync(string key);
    Task RemoveSecretAsync(string key);
}
