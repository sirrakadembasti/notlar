using System.Reflection;

namespace Notum.App.Services;

/// <summary>The version comes from Directory.Build.props, the only place it is written.</summary>
public static class AppInfo
{
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public static string VersionLabel { get; } = $"Sürüm {Version}";
}
