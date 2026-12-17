using System.Windows;
using System.Windows.Media;
using Notum.App.Models;

namespace Notum.App.Services;

public static class ThemeService
{
    public static void ApplyTheme(AppTheme theme)
    {
        if (Application.Current?.Resources is not { } res)
        {
            return;
        }

        var bgPrimary = ParseColorSafe(theme.BgPrimaryHex, Color.FromRgb(0x0B, 0x10, 0x1D));
        var bgPanel = ParseColorSafe(theme.BgPanelHex, Color.FromRgb(0x0E, 0x15, 0x25));
        var bgSurface = ParseColorSafe(theme.BgSurfaceHex, Color.FromRgb(0x13, 0x1A, 0x2A));
        var accent1 = ParseColorSafe(theme.AccentPrimaryHex, Color.FromRgb(0x4F, 0x7B, 0xFF));
        var accent2 = ParseColorSafe(theme.AccentSecondaryHex, Color.FromRgb(0x93, 0x53, 0xFF));
        var text1 = ParseColorSafe(theme.TextPrimaryHex, Color.FromRgb(0xF8, 0xFA, 0xFC));
        var text2 = ParseColorSafe(theme.TextSecondaryHex, Color.FromRgb(0x94, 0xA3, 0xB8));

        var bgDeep = Darken(bgPrimary, theme.IsLightTheme ? 0.04 : 0.25);
        var bgElevated = theme.IsLightTheme ? Lighten(bgSurface, 0.02) : Lighten(bgSurface, 0.05);
        var bgHover = theme.IsLightTheme ? Darken(bgSurface, 0.05) : Lighten(bgSurface, 0.10);

        byte panelAlpha = theme.IsLightTheme ? (byte)0xEB : (byte)0xD8;
        byte centerAlpha = theme.IsLightTheme ? (byte)0xCC : (byte)0xA6;
        byte surfaceAlpha = theme.IsLightTheme ? (byte)0xF2 : (byte)0xD9;

        SetSolidBrush(res, "BgDeepBrush", bgDeep);
        SetSolidBrush(res, "BgPrimaryBrush", bgPrimary);
        SetSolidBrush(res, "BgPanelBrush", WithAlpha(bgPanel, panelAlpha));
        SetSolidBrush(res, "BgCenterGlassBrush", WithAlpha(bgPrimary, centerAlpha));
        SetSolidBrush(res, "BgSurfaceBrush", WithAlpha(bgSurface, surfaceAlpha));
        SetSolidBrush(res, "BgSurfaceElevatedBrush", WithAlpha(bgElevated, 0xEC));
        SetSolidBrush(res, "BgSurfaceHoverBrush", WithAlpha(bgHover, 0xF0));
        SetSolidBrush(res, "BgInputBrush", WithAlpha(bgSurface, theme.IsLightTheme ? (byte)0xEA : (byte)0xBF));

        // Borders & dividers adapt to Light vs Dark themes
        if (theme.IsLightTheme)
        {
            SetSolidBrush(res, "BorderSubtleBrush", Color.FromArgb(0x18, 0x0F, 0x17, 0x2A));
            SetSolidBrush(res, "BorderCardBrush", Color.FromArgb(0x26, 0x0F, 0x17, 0x2A));
            SetSolidBrush(res, "BorderHoverBrush", Color.FromArgb(0x45, 0x0F, 0x17, 0x2A));
            SetSolidBrush(res, "DividerBrush", Color.FromArgb(0x1C, 0x0F, 0x17, 0x2A));
            SetSolidBrush(res, "NavActiveBgBrush", WithAlpha(accent1, 0x26));
            SetSolidBrush(res, "NavBadgeBgBrush", Color.FromArgb(0x16, 0x0F, 0x17, 0x2A));
            SetSolidBrush(res, "TextMutedBrush", Darken(text2, 0.10));
        }
        else
        {
            SetSolidBrush(res, "BorderSubtleBrush", Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
            SetSolidBrush(res, "BorderCardBrush", Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
            SetSolidBrush(res, "BorderHoverBrush", Color.FromArgb(0x3B, 0xFF, 0xFF, 0xFF));
            SetSolidBrush(res, "DividerBrush", Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            SetSolidBrush(res, "NavActiveBgBrush", WithAlpha(accent1, 0x2E));
            SetSolidBrush(res, "NavBadgeBgBrush", Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            SetSolidBrush(res, "TextMutedBrush", Darken(text2, 0.28));
        }

        SetSolidBrush(res, "TextPrimaryBrush", text1);
        SetSolidBrush(res, "TextSecondaryBrush", text2);

        SetSolidBrush(res, "AccentBlueBrush", accent1);
        SetSolidBrush(res, "AccentBlueLightBrush", theme.IsLightTheme ? accent1 : Lighten(accent1, 0.18));
        SetSolidBrush(res, "AccentBlueBgBrush", WithAlpha(accent1, 0x24));

        SetSolidBrush(res, "AccentPurpleBrush", accent2);
        SetSolidBrush(res, "AccentPurpleLightBrush", theme.IsLightTheme ? accent2 : Lighten(accent2, 0.22));
        SetSolidBrush(res, "AccentPurpleBgBrush", WithAlpha(accent2, 0x24));

        SetSolidBrush(res, "SelectedCardBorderBrush", WithAlpha(accent1, 0x99));

        SetBrushResource(res, "PrimaryGradientBrush", BuildGradient(
            new Point(0, 0), new Point(1, 0.5),
            new GradientStop(accent1, 0),
            new GradientStop(Blend(accent1, accent2, 0.55), 0.55),
            new GradientStop(accent2, 1)));

        SetBrushResource(res, "PrimaryGradientHoverBrush", BuildGradient(
            new Point(0, 0), new Point(1, 0.5),
            new GradientStop(Lighten(accent1, 0.14), 0),
            new GradientStop(Lighten(Blend(accent1, accent2, 0.55), 0.14), 0.55),
            new GradientStop(Lighten(accent2, 0.14), 1)));

        SetBrushResource(res, "SelectedCardBgBrush", BuildGradient(
            new Point(0, 0), new Point(1, 1),
            new GradientStop(WithAlpha(accent1, theme.IsLightTheme ? (byte)0x2A : (byte)0x38), 0),
            new GradientStop(WithAlpha(accent2, theme.IsLightTheme ? (byte)0x18 : (byte)0x24), 1)));
    }

    private static LinearGradientBrush BuildGradient(Point start, Point end, params GradientStop[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var stop in stops)
            brush.GradientStops.Add(stop);
        return brush;
    }

    public static Color ParseColorSafe(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            var normalized = hex.Trim().StartsWith('#') ? hex.Trim() : $"#{hex.Trim()}";
            return (Color)ColorConverter.ConvertFromString(normalized);
        }
        catch
        {
            return fallback;
        }
    }

    private static void SetSolidBrush(ResourceDictionary res, string key, Color color)
    {
        if (res[key] is SolidColorBrush existing && !existing.IsFrozen)
        {
            existing.Color = color;
        }
        else
        {
            res[key] = new SolidColorBrush(color);
        }
    }

    private static void SetBrushResource(ResourceDictionary res, string key, Brush newBrush)
    {
        if (res[key] is LinearGradientBrush existing && !existing.IsFrozen && newBrush is LinearGradientBrush src)
        {
            existing.GradientStops = src.GradientStops.Clone();
        }
        else
        {
            res[key] = newBrush;
        }
    }

    private static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Color Lighten(Color c, double factor) => Color.FromArgb(
        c.A,
        (byte)Math.Clamp(c.R + (255 - c.R) * factor, 0, 255),
        (byte)Math.Clamp(c.G + (255 - c.G) * factor, 0, 255),
        (byte)Math.Clamp(c.B + (255 - c.B) * factor, 0, 255));

    private static Color Darken(Color c, double factor) => Color.FromArgb(
        c.A,
        (byte)Math.Clamp(c.R * (1 - factor), 0, 255),
        (byte)Math.Clamp(c.G * (1 - factor), 0, 255),
        (byte)Math.Clamp(c.B * (1 - factor), 0, 255));

    private static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        255,
        (byte)Math.Clamp(a.R + (b.R - a.R) * t, 0, 255),
        (byte)Math.Clamp(a.G + (b.G - a.G) * t, 0, 255),
        (byte)Math.Clamp(a.B + (b.B - a.B) * t, 0, 255));
}
