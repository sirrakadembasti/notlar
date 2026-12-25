using Microsoft.Data.Sqlite;
using Notum.App.Models;

namespace Notum.App.Data;

public class TemplateRepository : ITemplateRepository
{
    private readonly SqliteConnectionFactory _factory;

    public TemplateRepository(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task<List<NoteTemplate>> GetAllAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, Category, Content, IsBuiltIn, CreatedAt
            FROM NoteTemplates
            ORDER BY IsBuiltIn DESC, Category COLLATE NOCASE ASC, Name COLLATE NOCASE ASC;
            """;

        var list = new List<NoteTemplate>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            bool isBuiltIn = reader.GetInt32(4) == 1;
            string Text(int column) => isBuiltIn ? L.T(reader.GetString(column)) : reader.GetString(column); // Yerleşik şablonlar Türkçe kayıtlıdır.
            list.Add(new NoteTemplate
            {
                Id = reader.GetInt64(0),
                Name = Text(1),
                Category = Text(2),
                Content = Text(3),
                IsBuiltIn = isBuiltIn,
                CreatedAt = SqliteTime.ParseToLocal(reader.GetString(5))
            });
        }
        return list;
    }

    public async Task<NoteTemplate> CreateAsync(string name, string category, string content, bool enforceLimit = true)
    {
        var cleanName = string.IsNullOrWhiteSpace(name) ? L.T("Özel Şablon") : name.Trim();
        var cleanCat = string.IsNullOrWhiteSpace(category) ? L.T("Özel") : category.Trim();
        var now = DateTime.UtcNow;

        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO NoteTemplates (Name, Category, Content, IsBuiltIn, CreatedAt)
            SELECT $name, $cat, $content, 0, $created
            WHERE $max < 0 OR (SELECT COUNT(*) FROM NoteTemplates WHERE IsBuiltIn = 0) < $max;
            SELECT CASE changes() WHEN 0 THEN 0 ELSE last_insert_rowid() END;
            """;
        cmd.Parameters.AddWithValue("$name", cleanName);
        cmd.Parameters.AddWithValue("$cat", cleanCat);
        cmd.Parameters.AddWithValue("$content", content ?? string.Empty);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$max", enforceLimit ? CollectionLimits.MaxCustomTemplates : -1);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        if (id == 0) throw LimitReachedException.ForTemplates();
        return new NoteTemplate
        {
            Id = id,
            Name = cleanName,
            Category = cleanCat,
            Content = content ?? string.Empty,
            IsBuiltIn = false,
            CreatedAt = now.ToLocalTime()
        };
    }

    public async Task<bool> UpdateAsync(NoteTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE NoteTemplates
            SET Name = $name, Category = $cat, Content = $content
            WHERE Id = $id AND IsBuiltIn = 0;
            """;
        cmd.Parameters.AddWithValue("$id", template.Id);
        cmd.Parameters.AddWithValue("$name", template.Name.Trim());
        cmd.Parameters.AddWithValue("$cat", string.IsNullOrWhiteSpace(template.Category) ? L.T("Özel") : template.Category.Trim());
        cmd.Parameters.AddWithValue("$content", template.Content ?? string.Empty);
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    public async Task<bool> DeleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM NoteTemplates WHERE Id = $id AND IsBuiltIn = 0;";
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync() > 0;
    }
}
