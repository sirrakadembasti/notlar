using Microsoft.Data.Sqlite;
using Notum.App.Models;

namespace Notum.App.Data;

public class NotebookRepository : INotebookRepository
{
    private readonly SqliteConnectionFactory _factory;

    public NotebookRepository(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task<List<Notebook>> GetAllWithCountsAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT nb.Id, nb.Name, nb.ColorHex, nb.SortOrder, nb.CreatedAt, nb.UpdatedAt,
                   COUNT(n.Id) AS NoteCount
            FROM Notebooks nb
            LEFT JOIN Notes n ON n.NotebookId = nb.Id AND n.IsDeleted = 0 AND n.IsArchived = 0
            GROUP BY nb.Id, nb.Name, nb.ColorHex, nb.SortOrder, nb.CreatedAt, nb.UpdatedAt
            ORDER BY nb.SortOrder ASC, nb.Name COLLATE NOCASE ASC;
            """;

        var list = new List<Notebook>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Notebook
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                ColorHex = reader.GetString(2),
                SortOrder = reader.GetInt32(3),
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(4)),
                UpdatedAt = SqliteTime.ParseToLocal(reader.GetString(5)),
                NoteCount = reader.GetInt32(6)
            });
        }
        return list;
    }

    public async Task<Notebook> CreateAsync(string name, string colorHex, bool enforceLimit = true)
    {
        var now = DateTime.Now;
        await using var conn = _factory.CreateConnection();
        await using var sortCmd = conn.CreateCommand();
        sortCmd.CommandText = "SELECT COALESCE(MAX(SortOrder), 0) + 1 FROM Notebooks;";
        var nextSort = Convert.ToInt32(await sortCmd.ExecuteScalarAsync());

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Notebooks (Name, ColorHex, SortOrder, CreatedAt, UpdatedAt)
            SELECT $name, $color, $sort, $created, $updated
            WHERE $max < 0 OR (SELECT COUNT(*) FROM Notebooks) < $max;
            SELECT CASE changes() WHEN 0 THEN 0 ELSE last_insert_rowid() END;
            """;
        cmd.Parameters.AddWithValue("$name", name.Trim());
        cmd.Parameters.AddWithValue("$color", colorHex);
        cmd.Parameters.AddWithValue("$sort", nextSort);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(now));

        cmd.Parameters.AddWithValue("$max", enforceLimit ? CollectionLimits.MaxNotebooks : -1);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        if (id == 0) throw LimitReachedException.ForNotebooks();
        return new Notebook
        {
            Id = id,
            Name = name.Trim(),
            ColorHex = colorHex,
            SortOrder = nextSort,
            NoteCount = 0,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public async Task UpdateAsync(long id, string name, string colorHex)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Notebooks
            SET Name = $name, ColorHex = $color, UpdatedAt = $updated
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$name", name.Trim());
        cmd.Parameters.AddWithValue("$color", colorHex);
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(DateTime.UtcNow));
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Notebooks WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
    }
}
