using Microsoft.Data.Sqlite;
using Notum.App.Data;

namespace Notum.App.Services.Sync;

public sealed class SyncOutboxRepository : ISyncOutboxRepository
{
    private readonly SqliteConnectionFactory _factory;

    public SyncOutboxRepository(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task<long> EnqueueUpsertAsync(SyncEntityType entityType, string entitySyncId, string payloadJson, long rowVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entitySyncId);
        await using var conn = await _factory.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO SyncOutbox (EntityType, EntitySyncId, Operation, PayloadJson, RowVersion, CreatedAtUtc, AttemptCount)
            VALUES ($type, $syncId, $op, $payload, $ver, $now, 0);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$type", entityType.ToString());
        cmd.Parameters.AddWithValue("$syncId", entitySyncId);
        cmd.Parameters.AddWithValue("$op", SyncOperation.Upsert.ToString());
        cmd.Parameters.AddWithValue("$payload", payloadJson ?? "{}");
        cmd.Parameters.AddWithValue("$ver", Math.Max(1, rowVersion));
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public async Task<long> RecordTombstoneAsync(SyncEntityType entityType, string entitySyncId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entitySyncId);
        var nowUtc = SqliteTime.ToUtcIso(DateTime.UtcNow);
        await using var conn = await _factory.CreateConnectionAsync();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();

        long id;
        await using (var tombCmd = conn.CreateCommand())
        {
            tombCmd.Transaction = tx;
            tombCmd.CommandText = """
                INSERT INTO SyncTombstones (EntityType, EntitySyncId, DeletedAtUtc, IsSynced)
                VALUES ($type, $syncId, $now, 0);
                SELECT last_insert_rowid();
                """;
            tombCmd.Parameters.AddWithValue("$type", entityType.ToString());
            tombCmd.Parameters.AddWithValue("$syncId", entitySyncId);
            tombCmd.Parameters.AddWithValue("$now", nowUtc);
            id = Convert.ToInt64(await tombCmd.ExecuteScalarAsync());
        }

        await using (var outboxCmd = conn.CreateCommand())
        {
            outboxCmd.Transaction = tx;
            outboxCmd.CommandText = """
                INSERT INTO SyncOutbox (EntityType, EntitySyncId, Operation, PayloadJson, RowVersion, CreatedAtUtc, AttemptCount)
                VALUES ($type, $syncId, 'Delete', '{}', 1, $now, 0);
                """;
            outboxCmd.Parameters.AddWithValue("$type", entityType.ToString());
            outboxCmd.Parameters.AddWithValue("$syncId", entitySyncId);
            outboxCmd.Parameters.AddWithValue("$now", nowUtc);
            await outboxCmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return id;
    }

    public async Task<List<SyncOutboxItem>> GetPendingOutboxAsync(int limit = 50)
    {
        var list = new List<SyncOutboxItem>();
        await using var conn = await _factory.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, EntityType, EntitySyncId, Operation, PayloadJson, RowVersion, CreatedAtUtc, AttemptCount, LastError, ProcessedAtUtc
            FROM SyncOutbox
            WHERE ProcessedAtUtc IS NULL
            ORDER BY Id ASC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            Enum.TryParse<SyncEntityType>(reader.GetString(1), ignoreCase: true, out var entityType);
            Enum.TryParse<SyncOperation>(reader.GetString(3), ignoreCase: true, out var operation);
            list.Add(new SyncOutboxItem(
                reader.GetInt64(0),
                entityType,
                reader.GetString(2),
                operation,
                reader.GetString(4),
                reader.GetInt64(5),
                SqliteTime.ParseToLocal(reader.GetString(6)).ToUniversalTime(),
                reader.GetInt32(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : SqliteTime.ParseToLocal(reader.GetString(9)).ToUniversalTime()));
        }
        return list;
    }

    public async Task MarkOutboxProcessedAsync(long id)
    {
        await using var conn = await _factory.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE SyncOutbox SET ProcessedAtUtc = $now, LastError = NULL WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task MarkOutboxFailedAsync(long id, string error)
    {
        await using var conn = await _factory.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE SyncOutbox SET AttemptCount = AttemptCount + 1, LastError = $err WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$err", string.IsNullOrWhiteSpace(error) ? "Bilinmeyen hata" : error.Trim());
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<SyncTombstone>> GetPendingTombstonesAsync(int limit = 100)
    {
        var list = new List<SyncTombstone>();
        await using var conn = await _factory.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, EntityType, EntitySyncId, DeletedAtUtc, IsSynced
            FROM SyncTombstones
            WHERE IsSynced = 0
            ORDER BY DeletedAtUtc ASC, Id ASC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            Enum.TryParse<SyncEntityType>(reader.GetString(1), ignoreCase: true, out var entityType);
            list.Add(new SyncTombstone(
                reader.GetInt64(0),
                entityType,
                reader.GetString(2),
                SqliteTime.ParseToLocal(reader.GetString(3)).ToUniversalTime(),
                reader.GetInt32(4) == 1));
        }
        return list;
    }

    public async Task MarkTombstonesSyncedAsync(IReadOnlyList<long> ids)
    {
        if (ids.Count == 0) return;
        await using var conn = await _factory.CreateConnectionAsync();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE SyncTombstones SET IsSynced = 1 WHERE Id = $id;";
        var p = cmd.Parameters.Add("$id", SqliteType.Integer);
        foreach (var id in ids)
        {
            p.Value = id;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }
}
