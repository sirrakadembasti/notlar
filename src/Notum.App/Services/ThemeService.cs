using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Notum.App.Models;

namespace Notum.App.Services;

public sealed partial class ThemeState : ObservableObject
{
    public static ThemeState Instance { get; } = new();

    [ObservableProperty]
    private Color _surfaceColor = Color.FromRgb(0x13, 0x1A, 0x2A);

    [ObservableProperty]
    private bool _isLightTheme;

    private ThemeState() { }
}

public static class ThemeService
{
    public static void ApplyTheme(AppTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        if (Application.Current?.Resources is not { } res)
        {
            return;
        }

        var bgPrimary = ParseColorSafe(theme.BgPrimaryHex, Color.FromRgb(0x0B, 0x10, 0x1D));
        var bgPanel = ParseColorSafe(theme.BgPanelHex, Color.FromRgb(0x0E, 0x15, 0x25));
        var bgSurface = ParseColorSafe(theme.BgSurfaceHex, Color.FromRgb(0x13, 0x1A, 0x2A));
        var accent1 = ParseColorSafe(theme.AccentPrimaryHex, Color.FromRgb(0x36, 0x62, 0xE8));
        var accent2 = ParseColorSafe(theme.AccentSecondaryHex, Color.FromRgb(0x7C, 0x3A, 0xED));
        var text1 = ParseColorSafe(theme.TextPrimaryHex, Color.FromRgb(0xF8, 0xFA, 0xFC));
        var text2 = ParseColorSafe(theme.TextSecondaryHex, Color.FromRgb(0xA8, 0xB7, 0xCC));

        // Automatically classify light vs dark surfaces by relative luminance
        bool isLight = IsLightColor(bgPrimary);
        ThemeState.Instance.IsLightTheme = isLight;
        ThemeState.Instance.SurfaceColor = bgSurface;

        var bgDeep = Darken(bgPrimary, isLight ? 0.05 : 0.25);
        var bgElevated = isLight ? Lighten(bgSurface, 0.25) : Lighten(bgSurface, 0.08);
        var bgHover = isLight ? Darken(bgSurface, 0.06) : Lighten(bgSurface, 0.14);

        byte panelAlpha = isLight ? (byte)0xF0 : (byte)0xE0;
        byte centerAlpha = isLight ? (byte)0xD4 : (byte)0xB2;
        byte surfaceAlpha = isLight ? (byte)0xF5 : (byte)0xE2;

        SetSolidBrush(res, "BgDeepBrush", bgDeep);
        SetSolidBrush(res, "BgPrimaryBrush", bgPrimary);
        SetSolidBrush(res, "BgTitleBarBrush", WithAlpha(bgPanel, isLight ? (byte)0xF5 : (byte)0xDB));
        SetSolidBrush(res, "BgPanelBrush", WithAlpha(bgPanel, panelAlpha));
        SetSolidBrush(res, "BgCenterGlassBrush", WithAlpha(bgPrimary, centerAlpha));
        SetSolidBrush(res, "BgSurfaceBrush", WithAlpha(bgSurface, surfaceAlpha));
        SetSolidBrush(res, "BgSurfaceElevatedBrush", WithAlpha(bgElevated, isLight ? (byte)0xFA : (byte)0xEE));
        SetSolidBrush(res, "BgSurfaceHoverBrush", WithAlpha(bgHover, isLight ? (byte)0xFA : (byte)0xF2));
        SetSolidBrush(res, "BgInputBrush", WithAlpha(bgSurface, isLight ? (byte)0xFC : (byte)0xCE));
        SetSolidBrush(res, "BgPopupBrush", WithAlpha(bgElevated, 0xF7));
        SetSolidBrush(res, "BgDialogBrush", WithAlpha(bgPanel, 0xF7));
        SetSolidBrush(res, "BackdropOverlayBrush", isLight ? Color.FromArgb(0x78, 0x0F, 0x17, 0x2A) : Color.FromArgb(0x9E, 0x05, 0x08, 0x11));

        // Subtle overlays, borders, dividers & scrollbars adapt to light vs dark surfaces
        Color ink = isLight ? Color.FromRgb(0x0F, 0x17, 0x2A) : Color.FromRgb(0xFF, 0xFF, 0xFF);
        SetSolidBrush(res, "GlassFillBrush", WithAlpha(ink, isLight ? (byte)0x0D : (byte)0x14));
        SetSolidBrush(res, "GlassHoverBrush", WithAlpha(ink, isLight ? (byte)0x19 : (byte)0x22));
        SetSolidBrush(res, "GlassPressedBrush", WithAlpha(ink, isLight ? (byte)0x24 : (byte)0x2D));
        SetSolidBrush(res, "ScrollThumbBrush", WithAlpha(ink, isLight ? (byte)0x38 : (byte)0x30));

        SetSolidBrush(res, "BorderSubtleBrush", WithAlpha(ink, isLight ? (byte)0x1A : (byte)0x1A));
        SetSolidBrush(res, "BorderCardBrush", WithAlpha(ink, isLight ? (byte)0x28 : (byte)0x24));
        SetSolidBrush(res, "BorderHoverBrush", WithAlpha(ink, isLight ? (byte)0x48 : (byte)0x3E));
        SetSolidBrush(res, "DividerBrush", WithAlpha(ink, isLight ? (byte)0x1E : (byte)0x16));

        SetSolidBrush(res, "TextPrimaryBrush", text1);
        SetSolidBrush(res, "TextSecondaryBrush", text2);
        SetSolidBrush(res, "TextMutedBrush", isLight ? Blend(text2, bgSurface, 0.22) : Blend(text2, bgSurface, 0.28));
        SetSolidBrush(res, "TextSubtleBrush", isLight ? Blend(text2, bgSurface, 0.38) : Blend(text2, bgSurface, 0.44));

        // High-contrast foreground for primary gradient buttons & brand badges
        var accentFg = PickBestContrastForeground(accent1);
        SetSolidBrush(res, "AccentForegroundBrush", accentFg);

        // Theme primary / secondary accents & readable foreground variants
        var accent1Readable = isLight ? Darken(accent1, 0.14) : Lighten(accent1, 0.22);
        var accent2Readable = isLight ? Darken(accent2, 0.14) : Lighten(accent2, 0.24);

        SetSolidBrush(res, "AccentBlueBrush", accent1);
        SetSolidBrush(res, "AccentBlueLightBrush", accent1Readable);
        SetSolidBrush(res, "AccentBlueBgBrush", WithAlpha(accent1, isLight ? (byte)0x22 : (byte)0x28));
        SetSolidBrush(res, "AccentBlueBorderBrush", WithAlpha(accent1Readable, isLight ? (byte)0x6E : (byte)0x78));

        SetSolidBrush(res, "AccentPurpleBrush", accent2);
        SetSolidBrush(res, "AccentPurpleLightBrush", accent2Readable);
        SetSolidBrush(res, "AccentPurpleBgBrush", WithAlpha(accent2, isLight ? (byte)0x20 : (byte)0x28));

        // Semantic Green / Orange / Red adapted for light vs dark contrast
        SetSolidBrush(res, "AccentGreenBrush", isLight ? Color.FromRgb(0x05, 0x96, 0x69) : Color.FromRgb(0x10, 0xB9, 0x81));
        SetSolidBrush(res, "AccentGreenLightBrush", isLight ? Color.FromRgb(0x04, 0x78, 0x57) : Color.FromRgb(0x34, 0xD3, 0x99));
        SetSolidBrush(res, "AccentGreenBgBrush", Color.FromArgb(isLight ? (byte)0x22 : (byte)0x26, 0x10, 0xB9, 0x81));

        SetSolidBrush(res, "AccentOrangeBrush", isLight ? Color.FromRgb(0xD9, 0x77, 0x06) : Color.FromRgb(0xF5, 0x9E, 0x0B));
        SetSolidBrush(res, "AccentOrangeLightBrush", isLight ? Color.FromRgb(0xB4, 0x53, 0x09) : Color.FromRgb(0xFB, 0x92, 0x3C));
        SetSolidBrush(res, "AccentOrangeBgBrush", Color.FromArgb(isLight ? (byte)0x22 : (byte)0x24, 0xF5, 0x9E, 0x0B));
        SetSolidBrush(res, "AccentOrangeBorderBrush", Color.FromArgb(isLight ? (byte)0x5C : (byte)0x4D, 0xF5, 0x9E, 0x0B));

        SetSolidBrush(res, "AccentRedBrush", isLight ? Color.FromRgb(0xDC, 0x26, 0x26) : Color.FromRgb(0xEF, 0x44, 0x44));
        SetSolidBrush(res, "AccentRedLightBrush", isLight ? Color.FromRgb(0xB9, 0x1C, 0x1C) : Color.FromRgb(0xF8, 0x71, 0x71));
        SetSolidBrush(res, "AccentRedBgBrush", Color.FromArgb(isLight ? (byte)0x20 : (byte)0x26, 0xEF, 0x44, 0x44));
        SetSolidBrush(res, "AccentRedBorderBrush", Color.FromArgb(isLight ? (byte)0x58 : (byte)0x55, 0xF8, 0x71, 0x71));

        // Nav & card selection derived strictly from active theme's accents
        SetSolidBrush(res, "NavActiveBgBrush", WithAlpha(accent1, isLight ? (byte)0x24 : (byte)0x2E));
        SetSolidBrush(res, "NavActiveBorderBrush", WithAlpha(accent1Readable, isLight ? (byte)0x66 : (byte)0x55));
        SetSolidBrush(res, "NavBadgeBgBrush", WithAlpha(ink, isLight ? (byte)0x16 : (byte)0x22));
        SetSolidBrush(res, "NavBadgeActiveBgBrush", WithAlpha(accent1, isLight ? (byte)0x2E : (byte)0x38));
        SetSolidBrush(res, "SelectedCardBorderBrush", WithAlpha(accent1Readable, isLight ? (byte)0x8C : (byte)0xA0));

        SetBrushResource(res, "PrimaryGradientBrush", BuildGradient(
            new Point(0, 0), new Point(1, 0.5),
            new GradientStop(accent1, 0),
            new GradientStop(Blend(accent1, accent2, 0.55), 0.55),
            new GradientStop(accent2, 1)));

        SetBrushResource(res, "PrimaryGradientHoverBrush", BuildGradient(
            new Point(0, 0), new Point(1, 0.5),
            new GradientStop(isLight ? Darken(accent1, 0.08) : Lighten(accent1, 0.14), 0),
            new GradientStop(isLight ? Darken(Blend(accent1, accent2, 0.55), 0.08) : Lighten(Blend(accent1, accent2, 0.55), 0.14), 0.55),
            new GradientStop(isLight ? Darken(accent2, 0.08) : Lighten(accent2, 0.14), 1)));

        SetBrushResource(res, "SelectedCardBgBrush", BuildGradient(
            new Point(0, 0), new Point(1, 1),
            new GradientStop(WithAlpha(accent1, isLight ? (byte)0x26 : (byte)0x38), 0),
            new GradientStop(WithAlpha(accent2, isLight ? (byte)0x16 : (byte)0x24), 1)));

        // Ambient Aurora glows adapted strictly from active theme accents & background
        byte glowStrong = isLight ? (byte)0x24 : (byte)0x42;
        byte glowSoft = isLight ? (byte)0x12 : (byte)0x20;
        var bgTransparent = WithAlpha(bgPrimary, 0x00);

        SetBrushResource(res, "AuroraGlow1Brush", BuildRadialGlow(
            new GradientStop(WithAlpha(accent1, glowStrong), 0),
            new GradientStop(WithAlpha(accent1, glowSoft), 0.45),
            new GradientStop(bgTransparent, 1)));

        SetBrushResource(res, "AuroraGlow2Brush", BuildRadialGlow(
            new GradientStop(WithAlpha(accent2, glowStrong), 0),
            new GradientStop(WithAlpha(accent2, glowSoft), 0.5),
            new GradientStop(bgTransparent, 1)));

        SetBrushResource(res, "AuroraGlow3Brush", BuildRadialGlow(
            new GradientStop(WithAlpha(Blend(accent1, accent2, 0.35), (byte)(glowStrong * 0.72)), 0),
            new GradientStop(WithAlpha(accent1, (byte)(glowSoft * 0.75)), 0.45),
            new GradientStop(bgTransparent, 1)));

        SetBrushResource(res, "AuroraGlow4Brush", BuildRadialGlow(
            new GradientStop(WithAlpha(accent2, (byte)(glowStrong * 0.75)), 0),
            new GradientStop(bgTransparent, 1)));
    }

    public static bool IsLightColor(Color color) => CalculateRelativeLuminance(color) > 0.45;

    public static Color EnsureReadableForeground(Color rawColor, Color surfaceBackground, double minimumContrast = 4.5)
    {
        var opaqueRaw = Color.FromRgb(rawColor.R, rawColor.G, rawColor.B);
        var opaqueSurface = Color.FromRgb(surfaceBackground.R, surfaceBackground.G, surfaceBackground.B);
        if (CalculateContrastRatio(opaqueRaw, opaqueSurface) >= minimumContrast)
        {
            return opaqueRaw;
        }

        var target = IsLightColor(opaqueSurface)
            ? Color.FromRgb(0x0F, 0x17, 0x2A)
            : Color.FromRgb(0xF8, 0xFA, 0xFC);

        double low = 0.0;
        double high = 1.0;
        var best = target;
        for (int i = 0; i < 12; i++)
        {
            double mid = (low + high) * 0.5;
            var candidate = Blend(opaqueRaw, target, mid);
            if (CalculateContrastRatio(candidate, opaqueSurface) >= minimumContrast)
            {
                best = candidate;
                high = mid;
            }
            else
            {
                low = mid;
            }
        }
        return best;
    }

    public static Color PickBestContrastForeground(Color background)
    {
        var white = Color.FromRgb(0xFF, 0xFF, 0xFF);
        var slate = Color.FromRgb(0x0F, 0x17, 0x2A);
        return CalculateContrastRatio(white, background) >= CalculateContrastRatio(slate, background)
            ? white
            : slate;
    }

    public static double CalculateContrastRatio(string hex1, string hex2) =>
        CalculateContrastRatio(
            ParseColorSafe(hex1, Colors.Black),
            ParseColorSafe(hex2, Colors.White));

    public static double CalculateContrastRatio(Color c1, Color c2)
    {
        double l1 = CalculateRelativeLuminance(c1);
        double l2 = CalculateRelativeLuminance(c2);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    public static double CalculateRelativeLuminance(Color c)
    {
        static double Linearize(byte channel)
        {
            double srgb = channel / 255.0;
            return srgb <= 0.03928
                ? srgb / 12.92
                : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linearize(c.R)) + (0.7152 * Linearize(c.G)) + (0.0722 * Linearize(c.B));
    }

    private static LinearGradientBrush BuildGradient(Point start, Point end, params GradientStop[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var stop in stops)
            brush.GradientStops.Add(stop);
        brush.Freeze();
        return brush;
    }

    private static RadialGradientBrush BuildRadialGlow(params GradientStop[] stops)
    {
        var brush = new RadialGradientBrush();
        foreach (var stop in stops)
            brush.GradientStops.Add(stop);
        brush.Freeze();
        return brush;
    }

    public static bool TryNormalizeHexColor(string? input, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var trimmed = input.Trim();
        if (!trimmed.StartsWith('#'))
        {
            trimmed = $"#{trimmed}";
        }
        if (trimmed.Length != 7 && trimmed.Length != 9) return false;
        for (int i = 1; i < trimmed.Length; i++)
        {
            if (!Uri.IsHexDigit(trimmed[i])) return false;
        }
        normalized = trimmed.ToUpperInvariant();
        return true;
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
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        res[key] = brush;
    }

    private static void SetBrushResource(ResourceDictionary res, string key, Brush newBrush)
    {
        if (newBrush.CanFreeze && !newBrush.IsFrozen)
        {
            newBrush.Freeze();
        }
        res[key] = newBrush;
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
