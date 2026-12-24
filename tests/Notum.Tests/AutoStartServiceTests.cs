using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;
using Notum.App.Data;
using Notum.App.Services;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

/// <summary>Uses its own folder and registry branch; the real start-up settings of the computer are never touched.</summary>
public sealed class AutoStartServiceTests : IDisposable
{
    // Letters of several alphabets: no single Windows code page holds them all, so only a Unicode shortcut passes.
    private const string Exe = @"C:\Program Dosyaları Ωж\Notum\Notum.exe";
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
        var (target, arguments) = ReadShortcut(Shortcut);
        Assert.Equal(Exe, target);
        Assert.Equal(AutoStartService.StartupArgument, arguments);

        Assert.True(service.SetEnabled(false));
        Assert.False(File.Exists(Shortcut));
        Assert.False(service.IsEnabled());
    }

    /// <summary>WScript.Shell would be shorter, but it reads paths in the language of the computer and loses other letters.</summary>
    private static (string Target, string Arguments) ReadShortcut(string path)
    {
        var link = (AutoStartService.IShellLinkW)new AutoStartService.ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            var target = new StringBuilder(260);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            var arguments = new StringBuilder(260);
            link.GetArguments(arguments, arguments.Capacity);
            return (target.ToString(), arguments.ToString());
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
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

    private AutoStartService CreateShared(RegistryKey machine) => new(
        Exe, Path.Combine(_dir, "Startup"), _registryRoot, sharedStartupFolder: Path.Combine(_dir, "Shared"), machine: machine);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEntryForAllUsers_IsTurnedOffForThisUserOnly(bool shortcut)
    {
        using var machine = Registry.CurrentUser.CreateSubKey(_registryRoot + @"\Machine");
        var shared = Path.Combine(_dir, "Shared", "Notum.lnk");
        Directory.CreateDirectory(Path.GetDirectoryName(shared)!);
        if (shortcut) File.WriteAllText(shared, "shared");
        else using (var run = machine.CreateSubKey(_registryRoot + @"\Run")) run.SetValue("Notum", "shared");
        var service = CreateShared(machine);
        Assert.True(service.IsEnabled());
        Assert.False(service.ShouldStayClosedAtSignIn());

        Assert.True(service.SetEnabled(false));
        Assert.False(service.IsEnabled());
        Assert.True(service.ShouldStayClosedAtSignIn());
        if (shortcut) Assert.True(File.Exists(shared));

        Assert.True(service.SetEnabled(true));
        Assert.False(service.ShouldStayClosedAtSignIn());
        Assert.False(File.Exists(Shortcut)); // The shared entry is enough; a second one is not added.
        Assert.Null(RunValue());

        // A shortcut the user pasted by hand counts even after an earlier "off".
        service.SetEnabled(false);
        Directory.CreateDirectory(Path.GetDirectoryName(Shortcut)!);
        File.WriteAllText(Shortcut, "pasted");
        Assert.True(service.IsEnabled());
        Assert.False(service.ShouldStayClosedAtSignIn());
    }

    [Fact]
    public void Enable_AddsAnOwnEntry_WhenWindowsTurnedTheSharedOneOff()
    {
        using var machine = Registry.CurrentUser.CreateSubKey(_registryRoot + @"\Machine");
        Directory.CreateDirectory(Path.Combine(_dir, "Shared"));
        File.WriteAllText(Path.Combine(_dir, "Shared", "Notum.lnk"), "shared");
        using (var key = machine.CreateSubKey(_registryRoot + @"\Explorer\StartupApproved\StartupFolder"))
        {
            key.SetValue("Notum.lnk", new byte[] { 3, 0, 0, 0 });
        }

        var service = CreateShared(machine);
        Assert.False(service.IsEnabled());
        Assert.True(service.SetEnabled(true));
        Assert.True(File.Exists(Shortcut));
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

        var refusing = new RefusingService();
        var refused = CreateVm(refusing);
        await refused.InitializeAsync();
        refused.StartWithWindows = true;
        await refused.SaveGeneralSettingsAsync();
        Assert.False(refused.StartWithWindows);
        Assert.True(refused.IsErrorMessage);
        Assert.True(refused.IsManualStartupAddOffered);

        refused.AddToStartupByHandCommand.Execute(null);
        Assert.False(refused.IsErrorMessage);
        refused.CheckManualStartupAdd();
        Assert.True(refused.IsManualStartupAddOffered); // Nothing pasted yet.

        refusing.Pasted = true;
        refused.CheckManualStartupAdd();
        Assert.False(refused.IsManualStartupAddOffered);
        Assert.True(refused.StartWithWindows);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_registryRoot, throwOnMissingSubKey: false);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class RefusingService : IAutoStartService
    {
        public bool Pasted { get; set; }
        public bool IsEnabled() => Pasted;
        public bool PrepareManualAdd() => true;
        public bool SetEnabled(bool enabled) => false;
        public string PreparedShortcutPath => typeof(AutoStartService).Assembly.Location;
    }
}
