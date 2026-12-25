using Microsoft.Data.Sqlite;
using Notum.App.Models;

namespace Notum.App.Data;

public class ReminderRepository : IReminderRepository
{
    private readonly SqliteConnectionFactory _factory;

    private const string ReminderSelectColumns =
        "SELECT r.Id, r.NoteId, n.Title, r.Title, r.RemindAt, r.IsCompleted, r.Recurrence, r.NotifiedAt, r.CreatedAt";

    public ReminderRepository(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task<List<Reminder>> GetUpcomingAsync(int limit = 10)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {ReminderSelectColumns}
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
            WHERE r.IsCompleted = 0
            ORDER BY r.RemindAt ASC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        return await ReadListAsync(cmd);
    }

    public async Task<List<Reminder>> GetAllForExportAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {ReminderSelectColumns}
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0
            ORDER BY r.RemindAt ASC;
            """;
        return await ReadListAsync(cmd);
    }

    public async Task<List<Reminder>> GetByNoteIdAsync(long noteId)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {ReminderSelectColumns}
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId
            WHERE r.NoteId = $noteId
            ORDER BY r.IsCompleted ASC, r.RemindAt ASC;
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);
        return await ReadListAsync(cmd);
    }

    public async Task<List<Reminder>> GetByDateAsync(DateTime date)
    {
        var (startUtc, endUtc) = SqliteTime.GetLocalDayUtcRange(date);
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {ReminderSelectColumns}
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
            WHERE r.RemindAt >= $start AND r.RemindAt < $end
            ORDER BY r.IsCompleted ASC, r.RemindAt ASC;
            """;
        cmd.Parameters.AddWithValue("$start", startUtc);
        cmd.Parameters.AddWithValue("$end", endUtc);
        return await ReadListAsync(cmd);
    }

    public async Task<List<Reminder>> GetDueUnnotifiedAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            {ReminderSelectColumns}
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
            WHERE r.IsCompleted = 0 AND r.NotifiedAt IS NULL AND r.RemindAt <= $now
            ORDER BY r.RemindAt ASC;
            """;
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        return await ReadListAsync(cmd);
    }

    public async Task<int> GetDueActiveCountAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*)
            FROM Reminders r
            INNER JOIN Notes n ON n.Id = r.NoteId AND n.IsDeleted = 0 AND n.IsArchived = 0
            WHERE r.IsCompleted = 0 AND r.RemindAt <= $now;
            """;
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<Reminder> CreateAsync(long noteId, string title, DateTime remindAt, string recurrence = "None")
    {
        var now = DateTime.Now;
        var normRecurrence = NormalizeRecurrence(recurrence);
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Reminders (NoteId, Title, RemindAt, IsCompleted, Recurrence, CreatedAt)
            SELECT $noteId, $title, $remindAt, 0, $recurrence, $created
            WHERE (SELECT COUNT(*) FROM Reminders WHERE NoteId = $noteId AND IsCompleted = 0) < $max;
            SELECT CASE changes() WHEN 0 THEN 0 ELSE last_insert_rowid() END;
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);
        cmd.Parameters.AddWithValue("$title", title.Trim());
        cmd.Parameters.AddWithValue("$remindAt", SqliteTime.ToUtcIso(remindAt));
        cmd.Parameters.AddWithValue("$recurrence", normRecurrence);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$max", CollectionLimits.MaxActiveRemindersPerNote);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        if (id == 0) throw LimitReachedException.ForReminders();
        return new Reminder
        {
            Id = id,
            NoteId = noteId,
            Title = title.Trim(),
            RemindAt = remindAt,
            IsCompleted = false,
            Recurrence = normRecurrence,
            CreatedAt = now
        };
    }

    public async Task<Reminder> ImportReminderAsync(long noteId, Reminder source)
    {
        var createdAt = source.CreatedAt == default ? DateTime.Now : source.CreatedAt;
        var cleanTitle = string.IsNullOrWhiteSpace(source.Title) ? L.T("Hatırlatıcı") : source.Title.Trim();
        var normRecurrence = NormalizeRecurrence(source.Recurrence);

        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Reminders (NoteId, Title, RemindAt, IsCompleted, Recurrence, NotifiedAt, CreatedAt)
            VALUES ($noteId, $title, $remindAt, $completed, $recurrence, $notifiedAt, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$noteId", noteId);
        cmd.Parameters.AddWithValue("$title", cleanTitle);
        cmd.Parameters.AddWithValue("$remindAt", SqliteTime.ToUtcIso(source.RemindAt));
        cmd.Parameters.AddWithValue("$completed", source.IsCompleted ? 1 : 0);
        cmd.Parameters.AddWithValue("$recurrence", normRecurrence);
        cmd.Parameters.AddWithValue("$notifiedAt", source.NotifiedAt.HasValue ? SqliteTime.ToUtcIso(source.NotifiedAt.Value) : DBNull.Value);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(createdAt));

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        return new Reminder
        {
            Id = id,
            NoteId = noteId,
            Title = cleanTitle,
            RemindAt = source.RemindAt,
            IsCompleted = source.IsCompleted,
            Recurrence = normRecurrence,
            NotifiedAt = source.NotifiedAt,
            CreatedAt = createdAt
        };
    }

    public async Task ToggleCompleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();

        long noteId = 0;
        string title = string.Empty;
        DateTime remindAt = DateTime.Now;
        bool wasCompleted = false;
        string recurrence = "None";

        await using (var getCmd = conn.CreateCommand())
        {
            getCmd.Transaction = tx;
            getCmd.CommandText = "SELECT NoteId, Title, RemindAt, IsCompleted, Recurrence FROM Reminders WHERE Id = $id;";
            getCmd.Parameters.AddWithValue("$id", id);
            await using var reader = await getCmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                await tx.RollbackAsync();
                return;
            }
            noteId = reader.GetInt64(0);
            title = reader.GetString(1);
            remindAt = SqliteTime.ParseToLocal(reader.GetString(2));
            wasCompleted = reader.GetInt32(3) == 1;
            recurrence = reader.IsDBNull(4) ? "None" : reader.GetString(4);
        }

        if (wasCompleted)
        {
            await using var countCmd = conn.CreateCommand();
            countCmd.Transaction = tx;
            countCmd.CommandText = "SELECT COUNT(*) FROM Reminders WHERE NoteId = $noteId AND IsCompleted = 0;";
            countCmd.Parameters.AddWithValue("$noteId", noteId);
            if (Convert.ToInt64(await countCmd.ExecuteScalarAsync()) >= CollectionLimits.MaxActiveRemindersPerNote)
            {
                throw LimitReachedException.ForReminders();
            }
        }

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE Reminders SET IsCompleted = $completed WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$completed", wasCompleted ? 0 : 1);
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync();
        }

        if (!wasCompleted && !string.Equals(recurrence, "None", StringComparison.OrdinalIgnoreCase))
        {
            var nextRemindAt = ComputeNextFutureOccurrence(remindAt, recurrence, DateTime.Now);
            var nextUtc = SqliteTime.ToUtcIso(nextRemindAt);

            bool duplicateExists;
            await using (var dupCmd = conn.CreateCommand())
            {
                dupCmd.Transaction = tx;
                dupCmd.CommandText = """
                    SELECT 1 FROM Reminders
                    WHERE NoteId = $noteId AND Title = $title AND RemindAt = $remindAt AND IsCompleted = 0
                    LIMIT 1;
                    """;
                dupCmd.Parameters.AddWithValue("$noteId", noteId);
                dupCmd.Parameters.AddWithValue("$title", title);
                dupCmd.Parameters.AddWithValue("$remindAt", nextUtc);
                duplicateExists = await dupCmd.ExecuteScalarAsync() is not null;
            }

            if (!duplicateExists)
            {
                await using var insertCmd = conn.CreateCommand();
                insertCmd.Transaction = tx;
                insertCmd.CommandText = """
                    INSERT INTO Reminders (NoteId, Title, RemindAt, IsCompleted, Recurrence, CreatedAt)
                    VALUES ($noteId, $title, $remindAt, 0, $recurrence, $created);
                    """;
                insertCmd.Parameters.AddWithValue("$noteId", noteId);
                insertCmd.Parameters.AddWithValue("$title", title);
                insertCmd.Parameters.AddWithValue("$remindAt", nextUtc);
                insertCmd.Parameters.AddWithValue("$recurrence", recurrence);
                insertCmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(DateTime.UtcNow));
                await insertCmd.ExecuteNonQueryAsync();
            }
        }

        await tx.CommitAsync();
    }

    public async Task SnoozeAsync(long id, TimeSpan duration)
    {
        var snoozedUntil = DateTime.Now.Add(duration);
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Reminders
            SET RemindAt = $remindAt,
                IsCompleted = 0,
                NotifiedAt = NULL
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$remindAt", SqliteTime.ToUtcIso(snoozedUntil));
        await cmd.ExecuteNonQueryAsync();
    }

    internal static DateTime ComputeNextFutureOccurrence(DateTime current, string recurrence, DateTime now)
    {
        var next = ComputeNextOccurrence(current, recurrence);
        int guard = 0;
        while (next <= now && guard++ < 5000)
        {
            next = ComputeNextOccurrence(next, recurrence);
        }
        return next;
    }

    private static DateTime ComputeNextOccurrence(DateTime current, string recurrence) => recurrence switch
    {
        "Daily" => current.AddDays(1),
        "Weekly" => current.AddDays(7),
        "Monthly" => current.AddMonths(1),
        "Yearly" => current.AddYears(1),
        _ => current.AddDays(1)
    };

    private static string NormalizeRecurrence(string? raw) => raw?.Trim() switch
    {
        "Daily" => "Daily",
        "Weekly" => "Weekly",
        "Monthly" => "Monthly",
        "Yearly" => "Yearly",
        _ => "None"
    };

    public async Task MarkNotifiedAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Reminders SET NotifiedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task MarkNotifiedManyAsync(IReadOnlyList<long> ids)
    {
        if (ids.Count == 0)
        {
            return;
        }

        await using var conn = _factory.CreateConnection();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE Reminders SET NotifiedAt = $now WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$now", SqliteTime.ToUtcIso(DateTime.UtcNow));
        var idParam = cmd.Parameters.Add("$id", SqliteType.Integer);

        foreach (var id in ids)
        {
            idParam.Value = id;
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public async Task DeleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Reminders WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<List<Reminder>> ReadListAsync(SqliteCommand cmd)
    {
        var list = new List<Reminder>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Reminder
            {
                Id = reader.GetInt64(0),
                NoteId = reader.GetInt64(1),
                NoteTitle = reader.GetString(2),
                Title = reader.GetString(3),
                RemindAt = SqliteTime.ParseToLocal(reader.GetString(4)),
                IsCompleted = reader.GetInt32(5) == 1,
                Recurrence = reader.IsDBNull(6) ? "None" : reader.GetString(6),
                NotifiedAt = reader.IsDBNull(7) ? null : SqliteTime.ParseToLocal(reader.GetString(7)),
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(8))
            });
        }
        return list;
    }
}
