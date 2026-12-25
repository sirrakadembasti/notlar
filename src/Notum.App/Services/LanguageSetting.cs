using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Notum.App.Services;

/// <summary>Seçili dilin saklanması. Pencereler ve listeler kurulmadan önce okunması gerektiği için depoları beklemez.</summary>
public static class LanguageSetting
{
    public const string Key = "Language";

    /// <summary>
    /// Kayıtlı dil; yoksa yeni kurulumda Windows'un dili. Dil seçeneği gelmeden önce Notum kullananlar Türkçe devam eder.
    /// </summary>
    public static string Read(string databasePath, CultureInfo windowsLanguage)
    {
        var windows = windowsLanguage.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
        if (!File.Exists(databasePath)) return windows;
        try
        {
            using var conn = new SqliteConnection($"Data Source={databasePath};Mode=ReadOnly;Pooling=False");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Value FROM AppSettings WHERE Key = $key;";
            cmd.Parameters.AddWithValue("$key", Key);
            return cmd.ExecuteScalar() as string ?? "tr";
        }
        catch (SqliteException ex)
        {
            AppLogger.LogError("LanguageSetting.Read", ex);
            return windows; // Okunamayan veritabanının uyarısı birazdan gösterilecek.
        }
    }

    /// <summary>İlk açılışta seçilen dili kaydeder; kayıtlı bir seçimi değiştirmez.</summary>
    public static void SaveIfMissing(string databasePath, string code)
    {
        using var conn = new SqliteConnection($"Data Source={databasePath};Pooling=False");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout = 5000; INSERT OR IGNORE INTO AppSettings (Key, Value) VALUES ($key, $value);";
        cmd.Parameters.AddWithValue("$key", Key);
        cmd.Parameters.AddWithValue("$value", code);
        cmd.ExecuteNonQuery();
    }
}
