namespace Notum.App.Models;

public class Tag
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#60A5FA";
    public int UsageCount { get; set; }
    public DateTime CreatedAt { get; set; }

    public string DisplayName => Name.StartsWith('#') ? Name : $"#{Name}";
}
