using Notum.App.Models;

namespace Notum.App.Data;

public class ThemeRepository : IThemeRepository
{
    private readonly SqliteConnectionFactory _factory;

    public ThemeRepository(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task<List<AppTheme>> GetAllAsync()
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, IsBuiltIn, BgPrimaryHex, BgPanelHex, BgSurfaceHex,
                   AccentPrimaryHex, AccentSecondaryHex, TextPrimaryHex, TextSecondaryHex,
                   IsLightTheme, CreatedAt, UpdatedAt
            FROM AppThemes
            ORDER BY IsBuiltIn DESC, Id ASC;
            """;

        var list = new List<AppTheme>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(ReadTheme(reader));
        }
        return list;
    }

    public async Task<AppTheme?> GetByIdAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, IsBuiltIn, BgPrimaryHex, BgPanelHex, BgSurfaceHex,
                   AccentPrimaryHex, AccentSecondaryHex, TextPrimaryHex, TextSecondaryHex,
                   IsLightTheme, CreatedAt, UpdatedAt
            FROM AppThemes
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);

        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ReadTheme(reader) : null;
    }

    public async Task<AppTheme> CreateAsync(AppTheme theme, bool enforceLimit = true)
    {
        var now = DateTime.Now;
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AppThemes (
                Name, IsBuiltIn, BgPrimaryHex, BgPanelHex, BgSurfaceHex,
                AccentPrimaryHex, AccentSecondaryHex, TextPrimaryHex, TextSecondaryHex,
                IsLightTheme, CreatedAt, UpdatedAt
            )
            SELECT
                $name, 0, $bgPrimary, $bgPanel, $bgSurface,
                $acc1, $acc2, $txt1, $txt2,
                $isLight, $created, $updated
            WHERE $max < 0 OR (SELECT COUNT(*) FROM AppThemes WHERE IsBuiltIn = 0) < $max;
            SELECT CASE changes() WHEN 0 THEN 0 ELSE last_insert_rowid() END;
            """;
        BindThemeParams(cmd, theme);
        cmd.Parameters.AddWithValue("$created", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(now));
        cmd.Parameters.AddWithValue("$max", enforceLimit ? CollectionLimits.MaxCustomThemes : -1);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        if (id == 0) throw LimitReachedException.ForThemes();
        return (await GetByIdAsync(id))!;
    }

    public async Task<bool> UpdateAsync(AppTheme theme)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE AppThemes
            SET Name = $name,
                BgPrimaryHex = $bgPrimary,
                BgPanelHex = $bgPanel,
                BgSurfaceHex = $bgSurface,
                AccentPrimaryHex = $acc1,
                AccentSecondaryHex = $acc2,
                TextPrimaryHex = $txt1,
                TextSecondaryHex = $txt2,
                IsLightTheme = $isLight,
                UpdatedAt = $updated
            WHERE Id = $id AND IsBuiltIn = 0;
            """;
        cmd.Parameters.AddWithValue("$id", theme.Id);
        BindThemeParams(cmd, theme);
        cmd.Parameters.AddWithValue("$updated", SqliteTime.ToUtcIso(DateTime.UtcNow));
        var affected = await cmd.ExecuteNonQueryAsync();
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(long id)
    {
        await using var conn = _factory.CreateConnection();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM AppThemes WHERE Id = $id AND IsBuiltIn = 0;";
        cmd.Parameters.AddWithValue("$id", id);
        var affected = await cmd.ExecuteNonQueryAsync();
        return affected > 0;
    }

    private static void BindThemeParams(Microsoft.Data.Sqlite.SqliteCommand cmd, AppTheme theme)
    {
        cmd.Parameters.AddWithValue("$name", theme.Name.Trim());
        cmd.Parameters.AddWithValue("$bgPrimary", theme.BgPrimaryHex.Trim());
        cmd.Parameters.AddWithValue("$bgPanel", theme.BgPanelHex.Trim());
        cmd.Parameters.AddWithValue("$bgSurface", theme.BgSurfaceHex.Trim());
        cmd.Parameters.AddWithValue("$acc1", theme.AccentPrimaryHex.Trim());
        cmd.Parameters.AddWithValue("$acc2", theme.AccentSecondaryHex.Trim());
        cmd.Parameters.AddWithValue("$txt1", theme.TextPrimaryHex.Trim());
        cmd.Parameters.AddWithValue("$txt2", theme.TextSecondaryHex.Trim());
        cmd.Parameters.AddWithValue("$isLight", theme.IsLightTheme ? 1 : 0);
    }

    private static AppTheme ReadTheme(Microsoft.Data.Sqlite.SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        Name = reader.GetInt32(2) == 1 ? L.T(reader.GetString(1)) : reader.GetString(1), // Yerleşik temalar Türkçe adla kayıtlıdır.
        IsBuiltIn = reader.GetInt32(2) == 1,
        BgPrimaryHex = reader.GetString(3),
        BgPanelHex = reader.GetString(4),
        BgSurfaceHex = reader.GetString(5),
        AccentPrimaryHex = reader.GetString(6),
        AccentSecondaryHex = reader.GetString(7),
        TextPrimaryHex = reader.GetString(8),
        TextSecondaryHex = reader.GetString(9),
        IsLightTheme = reader.GetInt32(10) == 1,
        CreatedAt = SqliteTime.ParseToLocal(reader.GetString(11)),
        UpdatedAt = SqliteTime.ParseToLocal(reader.GetString(12))
    };
}
