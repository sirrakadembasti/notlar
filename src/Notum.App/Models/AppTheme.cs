namespace Notum.App.Models;

public class AppTheme
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    public string BgPrimaryHex { get; set; } = "#0B101D";
    public string BgPanelHex { get; set; } = "#0E1525";
    public string BgSurfaceHex { get; set; } = "#131A2A";
    public string AccentPrimaryHex { get; set; } = "#4F7BFF";
    public string AccentSecondaryHex { get; set; } = "#9353FF";
    public string TextPrimaryHex { get; set; } = "#F8FAFC";
    public string TextSecondaryHex { get; set; } = "#94A3B8";
    public bool IsLightTheme { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public string KindLabel => IsBuiltIn ? L.T("Yerleşik") : L.T("Özel");

    public override string ToString() => Name;
}
