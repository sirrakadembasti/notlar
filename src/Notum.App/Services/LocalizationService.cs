using System.Windows;

namespace Notum.App.Services;

public static class LocalizationService
{
    public const string TurkishCulture = "tr-TR";
    public const string EnglishCulture = "en-US";

    public static string CurrentCulture { get; private set; } = TurkishCulture;

    public static bool ApplyLanguage(string cultureCode)
    {
        var normalized = string.Equals(cultureCode, EnglishCulture, StringComparison.OrdinalIgnoreCase)
            ? EnglishCulture
            : TurkishCulture;

        var app = Application.Current;
        if (app is null)
        {
            CurrentCulture = normalized;
            return false;
        }

        try
        {
            var newDict = new ResourceDictionary
            {
                Source = new Uri($"/Notum;component/Styles/Strings.{normalized}.xaml", UriKind.Relative)
            };

            var merged = app.Resources.MergedDictionaries;
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                var src = merged[i].Source?.OriginalString;
                if (src is not null && src.Contains("Styles/Strings.", StringComparison.OrdinalIgnoreCase))
                {
                    merged.RemoveAt(i);
                }
            }

            merged.Add(newDict);
            CurrentCulture = normalized;
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("LocalizationService.ApplyLanguage", ex);
            return false;
        }
    }

    public static string GetString(string key, string fallback = "")
    {
        if (Application.Current?.TryFindResource(key) is string val)
        {
            return val;
        }
        return fallback;
    }
}
