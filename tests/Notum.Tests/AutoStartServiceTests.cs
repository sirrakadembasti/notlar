using System.IO;
using Microsoft.Win32;
using Notum.App.Data;
using Notum.App.Services;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

/// <summary>Uses its own folder and registry branch; the real start-up settings of the computer are never touched.</summary>
public sealed class AutoStartServiceTests : IDisposable
{
    private const string Exe = @"C:\Program Dosyaları\Notum\Notum.exe";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "notum_autostart_" + Guid.NewGuid().ToString("N"));
    private readonly string _registryRoot = @"Software\NotumTests\" + Guid.NewGuid().ToString("N");

    private string Shortcut => Path.Combine(_dir, "Startup", "Notum.lnk");

    public AutoStartServiceTests() => Directory.CreateDirectory(_dir);

    private AutoStartService Create() => new(Exe, Path.Combine(_dir, "Startup"), _registryRoot);

    private string? RunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_registryRoot + @"\Run");
        return key?.GetValue("Notum") as string;
    }

    [Fact]
    public void Enable_CreatesAShortcutWithTheStartupArgument_AndDisableRemovesIt()
    {
        var service = Create();
        Assert.False(service.IsEnabled());

        Assert.True(service.SetEnabled(true));
        Assert.True(service.IsEnabled());
        Assert.Null(RunValue());
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        dynamic link = shell.CreateShortcut(Shortcut);
        Assert.Equal(Exe, (string)link.TargetPath);
        Assert.Equal(AutoStartService.StartupArgument, (string)link.Arguments);

        Assert.True(service.SetEnabled(false));
        Assert.False(File.Exists(Shortcut));
        Assert.False(service.IsEnabled());
    }

    [Fact]
    public void Enable_UsesTheRunKey_WhenTheStartupFolderIsBlocked()
    {
        File.WriteAllText(Path.Combine(_dir, "Startup"), "a file where the folder should be");
        var service = Create();

        Assert.True(service.SetEnabled(true));
        Assert.Equal($"\"{Exe}\" --baslangic", RunValue());

        Assert.True(service.SetEnabled(false));
        Assert.Null(RunValue());
    }

    [Fact]
    public void AnEntryTurnedOffInTaskManager_CountsAsOff_UntilTheUserTurnsItOnHere()
    {
        var service = Create();
        service.SetEnabled(true);
        using (var key = Registry.CurrentUser.CreateSubKey(_registryRoot + @"\Explorer\StartupApproved\StartupFolder"))
        {
            key.SetValue("Notum.lnk", new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
        }

        Assert.False(service.IsEnabled());
        File.WriteAllText(Shortcut, "added by hand");
        Assert.True(service.SetEnabled(true));
        Assert.Equal("added by hand", File.ReadAllText(Shortcut));
    }

    [Fact]
    public void Enable_CopiesTheShortcutTheInstallerPrepared()
    {
        var prepared = Path.Combine(_dir, "app", "Baslangic", "Notum.lnk");
        Directory.CreateDirectory(Path.GetDirectoryName(prepared)!);
        File.WriteAllText(prepared, "prepared");
        var service = new AutoStartService(Path.Combine(_dir, "app", "Notum.exe"), Path.Combine(_dir, "Startup"), _registryRoot);

        Assert.True(service.SetEnabled(true));
        Assert.Equal("prepared", File.ReadAllText(Shortcut));
    }

    [Fact]
    public async Task Settings_ShowAndSaveTheStartupChoice_AndReportARefusal()
    {
        var factory = new SqliteConnectionFactory(Path.Combine(_dir, "notum.db"));
        new DatabaseInitializer(factory).Initialize();
        var settings = new SettingsRepository(factory);
        SettingsViewModel CreateVm(IAutoStartService service) => new(
            settings, new ThemeRepository(factory), new NotebookRepository(factory), new TagRepository(factory),
            factory.DatabasePath, () => Task.CompletedTask) { AutoStart = service };

        var vm = CreateVm(Create());
        await vm.InitializeAsync();
        Assert.False(vm.StartWithWindows);
        vm.StartWithWindows = true;
        await vm.SaveGeneralSettingsAsync();
        Assert.True(File.Exists(Shortcut));
        Assert.False(vm.IsErrorMessage);

        var refused = CreateVm(new RefusingService());
        await refused.InitializeAsync();
        refused.StartWithWindows = true;
        await refused.SaveGeneralSettingsAsync();
        Assert.False(refused.StartWithWindows);
        Assert.True(refused.IsErrorMessage);
        Assert.Contains("shell:startup", refused.StatusMessage);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_registryRoot, throwOnMissingSubKey: false);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class RefusingService : IAutoStartService
    {
        public bool IsEnabled() => false;
        public bool SetEnabled(bool enabled) => false;
        public string PreparedShortcutPath => typeof(AutoStartService).Assembly.Location;
    }
}
