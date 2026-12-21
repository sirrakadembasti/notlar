using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Notum.App.Data;

public class SqliteConnectionFactory
{
    private static readonly CompareInfo TurkishCompareInfo = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
    public string DatabasePath { get; }
    public string AttachmentsRoot { get; }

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
    }

    public void ConfigureWalMode()
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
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

    public SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();

        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();

        connection.CreateCollation("TR_NOCASE", static (x, y) =>
            TurkishCompareInfo.Compare(x ?? string.Empty, y ?? string.Empty, CompareOptions.IgnoreCase));
        connection.CreateFunction<string?, string?, int>("TR_CONTAINS", static (haystack, needle) =>
            !string.IsNullOrEmpty(needle)
            && !string.IsNullOrEmpty(haystack)
            && TurkishCompareInfo.IndexOf(haystack, needle, CompareOptions.IgnoreCase) >= 0
                ? 1
                : 0);

        return connection;
    }
}
