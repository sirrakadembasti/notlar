using System.IO;
using System.Reflection;

namespace Notum.App.Services;

/// <summary>The version comes from Directory.Build.props, the only place it is written.</summary>
public static class AppInfo
{
    public const string Author = "sirrakadembasti";
    public const string RepositoryUrl = "https://github.com/sirrakadembasti/notlar";

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public static string VersionLabel { get; } = L.F($"Sürüm {Version}");

    /// <summary>The same files as in the repository, embedded so that they cannot be missing.</summary>
    public static string License => Read("LICENSE");
    public static string ThirdPartyLicenses => Read("UCUNCU-TARAF-LISANSLARI.txt");

    private static string Read(string name)
    {
        using var reader = new StreamReader(typeof(AppInfo).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }
}
