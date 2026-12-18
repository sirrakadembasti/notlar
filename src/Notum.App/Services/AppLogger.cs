using System.Globalization;
using System.IO;

namespace Notum.App.Services;

public static class AppLogger
{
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

    private static void WriteEntry(string fileName, string source, string details)
    {
        try
        {
            lock (LogLock)
            {
                var dir = LogDir;
                Directory.CreateDirectory(dir);
                var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                var entry = $"[{timestamp}] [{source}]{Environment.NewLine}{details}{Environment.NewLine}{new string('-', 60)}{Environment.NewLine}";
                File.AppendAllText(Path.Combine(dir, fileName), entry);
            }
        }
        catch
        {
            // Never throw from logger.
        }
    }
}
