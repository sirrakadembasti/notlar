using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Notum.App.Data;

public class SqliteConnectionFactory
{
    private static readonly CompareInfo TurkishCompareInfo = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
    public string DatabasePath { get; }
    public string AttachmentsRoot { get; }
    public string ConnectionString { get; }

    /// <summary>Ek dosyalarını değiştiren işler ile yedek alma aynı anda çalışmasın diye.</summary>
    public SemaphoreSlim AttachmentGate { get; } = new(1, 1);

    public SqliteConnectionFactory(string? databasePath = null)
    {
        var baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Notum");

        DatabasePath = string.IsNullOrWhiteSpace(databasePath)
            ? Path.Combine(baseDir, "notum.db")
            : databasePath;

        var dbDir = Path.GetDirectoryName(DatabasePath) ?? baseDir;
        Directory.CreateDirectory(dbDir);

        AttachmentsRoot = Path.Combine(dbDir, "attachments");
        Directory.CreateDirectory(AttachmentsRoot);

        ConnectionString = $"Data Source={DatabasePath};Pooling=True";
    }

    public void ConfigureWalMode()
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();

        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
    }

    public bool TryResolveSafeAttachmentPath(string storedPath, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return false;
        }

        try
        {
            var rootFull = Path.GetFullPath(AttachmentsRoot);
            var rootWithSep = Path.TrimEndingDirectorySeparator(rootFull) + Path.DirectorySeparatorChar;
            var candidate = Path.IsPathRooted(storedPath)
                ? Path.GetFullPath(storedPath)
                : Path.GetFullPath(Path.Combine(rootFull, storedPath));

            if (!candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            fullPath = candidate;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public string ResolveAttachmentPath(string storedPath) =>
        TryResolveSafeAttachmentPath(storedPath, out var resolved) ? resolved : string.Empty;

    public string ToRelativeAttachmentPath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return string.Empty;
        }

        try
        {
            var rootFull = Path.GetFullPath(AttachmentsRoot);
            var rootWithSep = Path.TrimEndingDirectorySeparator(rootFull) + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(fullPath);
            if (!candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
            return Path.GetRelativePath(rootFull, candidate);
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Silinmiş veya üzerine yazılmış içeriğin (ör. kilitlenen notun eski düz metni) FTS5 segmentlerinde,
    /// boş sayfalarda ve WAL dosyasında kalan kopyalarını temizler.
    /// Başka bir bağlantı WAL dosyasının kısaltılmasını engellediyse <c>false</c> döner.
    /// </summary>
    internal bool PurgeDeletedContent()
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        // The FTS5 'optimize' merge must precede VACUUM: deleted terms stay readable in old index segments otherwise.
        cmd.CommandText = "INSERT INTO NotesFts(NotesFts) VALUES('optimize'); VACUUM;";
        cmd.ExecuteNonQuery();
        return CheckpointAndTruncateWal(conn);
    }

    internal static bool CheckpointAndTruncateWal(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        using var reader = cmd.ExecuteReader();
        return reader.Read() && reader.GetInt32(0) == 0;
    }

    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        ConfigureConnection(connection);
        return connection;
    }

    public async Task<SqliteConnection> CreateConnectionAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        await pragma.ExecuteNonQueryAsync(cancellationToken);
        RegisterTurkishExtensions(connection);
        return connection;
    }

    private static void ConfigureConnection(SqliteConnection connection)
    {
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        RegisterTurkishExtensions(connection);
    }

    private static void RegisterTurkishExtensions(SqliteConnection connection)
    {
        connection.CreateCollation("TR_NOCASE", static (x, y) =>
            TurkishCompareInfo.Compare(x ?? string.Empty, y ?? string.Empty, CompareOptions.IgnoreCase));
        connection.CreateFunction<string?, string?, int>("TR_CONTAINS", static (haystack, needle) =>
            !string.IsNullOrEmpty(needle)
            && !string.IsNullOrEmpty(haystack)
            && TurkishCompareInfo.IndexOf(haystack, needle, CompareOptions.IgnoreCase) >= 0
                ? 1
                : 0);
        // Colour and size tags live inside the note text; searching for "color" or "18" must not find them.
        connection.CreateFunction<string?, string>("NOTE_TEXT", static content => Services.NoteMarkdown.StripTags(content));
        connection.CreateFunction<string?, string?, int>("TR_HAS_WORDS", static (haystack, query) =>
            (query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .All(word => word.Trim('"', '*', '.', ',', ';', ':', '(', ')') is not { Length: > 0 } w
                             || TurkishCompareInfo.IndexOf(haystack ?? string.Empty, w, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
                ? 1
                : 0);
    }
}
