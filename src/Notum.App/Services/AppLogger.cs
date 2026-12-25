using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Notum.App.Services;

public static class AppLogger
{
    public const long MaxLogFileBytes = 5L * 1024 * 1024;
    public const int MaxRotatedArchives = 3;

    private static readonly object LogLock = new();

    /// <summary>Settable so that the tests do not write into the user's own log.</summary>
    internal static string LogDir { get; set; } = Path.Combine(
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

    public static string FormatUserFriendlyError(Exception ex) => ex switch
    {
        UnauthorizedAccessException => L.T("Erişim izni yetersiz. Lütfen dosya veya klasör izinlerini kontrol edin."),
        FileNotFoundException => L.T("İstenen dosya bulunamadı."),
        DirectoryNotFoundException => L.T("Belirtilen klasör bulunamadı."),
        SqliteException => L.T("Veritabanı işlemi sırasında bir hata oluştu. Lütfen tekrar deneyin."),
        IOException => L.T("Dosya okuma/yazma işlemi tamamlanamadı. Dosya başka bir uygulama tarafından kullanılıyor olabilir."),
        InvalidDataException ide when !string.IsNullOrWhiteSpace(ide.Message) => ide.Message,
        InvalidOperationException ioe when !string.IsNullOrWhiteSpace(ioe.Message) => ioe.Message,
        _ => L.T("Beklenmeyen bir hata oluştu. Ayrıntılar uygulama günlüğüne kaydedildi.")
    };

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
            onUserError?.Invoke(FormatUserFriendlyError(ex));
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
