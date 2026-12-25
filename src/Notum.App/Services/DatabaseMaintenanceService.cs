using System.IO;
using Microsoft.Data.Sqlite;
using Notum.App.Data;

namespace Notum.App.Services;

public interface IDatabaseMaintenanceService
{
    Task<(bool IsHealthy, string Details)> CheckIntegrityAsync();
    Task<int> RebuildFtsAndLinksAsync();
    Task<(long BeforeBytes, long AfterBytes)> VacuumAsync();
}

public sealed class DatabaseMaintenanceService : IDatabaseMaintenanceService
{
    private readonly SqliteConnectionFactory _factory;

    public DatabaseMaintenanceService(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task<(bool IsHealthy, string Details)> CheckIntegrityAsync()
    {
        await using var conn = await _factory.CreateConnectionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";

        var messages = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            if (!reader.IsDBNull(0))
            {
                messages.Add(reader.GetString(0));
            }
        }

        bool isHealthy = messages.Count == 1 && string.Equals(messages[0], "ok", StringComparison.OrdinalIgnoreCase);
        var details = messages.Count > 0 ? string.Join("; ", messages) : L.T("Bilinmeyen sonuç");
        return (isHealthy, details);
    }

    public async Task<int> RebuildFtsAndLinksAsync()
    {
        await using var conn = await _factory.CreateConnectionAsync();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();

        await using (var clearCmd = conn.CreateCommand())
        {
            clearCmd.Transaction = tx;
            clearCmd.CommandText = """
                DELETE FROM NotesFts;
                INSERT INTO NotesFts(rowid, Title, Content)
                SELECT Id, Title, CASE WHEN IsLocked = 0 THEN Content ELSE '' END FROM Notes;
                DELETE FROM NoteLinks;
                """;
            await clearCmd.ExecuteNonQueryAsync();
        }

        var unlocked = new List<(long Id, string Content)>();
        await using (var readCmd = conn.CreateCommand())
        {
            readCmd.Transaction = tx;
            readCmd.CommandText = "SELECT Id, Content FROM Notes WHERE IsLocked = 0;";
            await using var reader = await readCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                unlocked.Add((reader.GetInt64(0), reader.IsDBNull(1) ? string.Empty : reader.GetString(1)));
            }
        }

        await using (var insCmd = conn.CreateCommand())
        {
            insCmd.Transaction = tx;
            insCmd.CommandText = "INSERT OR IGNORE INTO NoteLinks (SourceNoteId, TargetTitle) VALUES ($src, $target);";
            var srcParam = insCmd.Parameters.Add("$src", SqliteType.Integer);
            var targetParam = insCmd.Parameters.Add("$target", SqliteType.Text);

            foreach (var (id, content) in unlocked)
            {
                var links = WikiLinkService.ExtractWikiLinks(content);
                if (links.Count == 0) continue;
                srcParam.Value = id;
                foreach (var target in links)
                {
                    targetParam.Value = target;
                    await insCmd.ExecuteNonQueryAsync();
                }
            }
        }

        int indexedCount;
        await using (var countCmd = conn.CreateCommand())
        {
            countCmd.Transaction = tx;
            countCmd.CommandText = "SELECT COUNT(*) FROM NotesFts;";
            indexedCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync());
        }

        await tx.CommitAsync();
        return indexedCount;
    }

    public async Task<(long BeforeBytes, long AfterBytes)> VacuumAsync()
    {
        SqliteConnection.ClearAllPools();
        await using (var conn = await _factory.CreateConnectionAsync())
        {
            SqliteConnectionFactory.CheckpointAndTruncateWal(conn);
        }
        long beforeBytes = File.Exists(_factory.DatabasePath) ? new FileInfo(_factory.DatabasePath).Length : 0;

        // In WAL mode the main file only shrinks at the checkpoint that PurgeDeletedContent runs after VACUUM.
        await Task.Run(_factory.PurgeDeletedContent);

        long afterBytes = File.Exists(_factory.DatabasePath) ? new FileInfo(_factory.DatabasePath).Length : 0;
        return (beforeBytes, afterBytes);
    }
}
