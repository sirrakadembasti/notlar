using System.Globalization;
using System.IO;

namespace Notum.App.Services;

public static class AppLogger
{
    public const long MaxLogFileBytes = 5L * 1024 * 1024;
    public const int MaxRotatedArchives = 3;

    private static readonly object LogLock = new();

    private static string LogDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Notum");

    public static void LogCrash(string source, Exception? exception)
    {
        WriteEntry("crash.log", source, exception?.ToString() ?? "(no exception details)");
    }

    public static void LogError(string context, Exception exception)
    {
        WriteEntry("app.log", context, exception.ToString());
    }

    public static async Task RunSafeAsync(Func<Task> action, string context, Action<string>? onUserError = null)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            // Expected cancellation during debounced navigation or shutdown.
        }
        catch (Exception ex)
        {
            LogError(context, ex);
            onUserError?.Invoke(ex.Message);
        }
    }

    private static void WriteEntry(string fileName, string source, string details) =>
        WriteEntryToDir(LogDir, fileName, source, details, MaxLogFileBytes, MaxRotatedArchives);

    internal static void WriteEntryToDir(
        string dir,
        string fileName,
        string source,
        string details,
        long maxBytes = MaxLogFileBytes,
        int maxArchives = MaxRotatedArchives)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(dir);
                var logPath = Path.Combine(dir, fileName);
                RotateIfNeeded(logPath, maxBytes, maxArchives);

                var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                var entry = $"[{timestamp}] [{source}]{Environment.NewLine}{details}{Environment.NewLine}{new string('-', 60)}{Environment.NewLine}";
                File.AppendAllText(logPath, entry);
            }
        }
        catch
        {
            // Never throw from logger.
        }
    }

    private static void RotateIfNeeded(string logPath, long maxBytes, int maxArchives)
    {
        if (maxBytes <= 0 || maxArchives <= 0 || !File.Exists(logPath))
        {
            return;
        }

        var info = new FileInfo(logPath);
        if (info.Length < maxBytes)
        {
            return;
        }

        var oldest = $"{logPath}.{maxArchives}";
        if (File.Exists(oldest))
        {
            File.Delete(oldest);
        }

        for (int i = maxArchives - 1; i >= 1; i--)
        {
            var src = $"{logPath}.{i}";
            if (File.Exists(src))
            {
                File.Move(src, $"{logPath}.{i + 1}", overwrite: true);
            }
        }

        File.Move(logPath, $"{logPath}.1", overwrite: true);
    }
}
