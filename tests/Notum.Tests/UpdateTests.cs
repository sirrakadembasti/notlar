using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Notum.App.Data;
using Notum.App.Services;
using Notum.App.ViewModels;
using Xunit;

namespace Notum.Tests;

/// <summary>GitHub'dan sürüm denetimi ve güncelleme. Testler internete çıkmaz.</summary>
public sealed class UpdateTests : IDisposable
{
    private static readonly byte[] SetupBytes = RandomNumberGenerator.GetBytes(300_000);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"NotumUpdate_{Guid.NewGuid():N}");
    private readonly SqliteConnectionFactory _factory;
    private readonly SettingsRepository _settings;

    public UpdateTests()
    {
        Directory.CreateDirectory(_dir);
        _factory = new SqliteConnectionFactory(Path.Combine(_dir, "notum.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: false);
        _settings = new SettingsRepository(_factory);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class FakeGitHub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.ToString());
            return Task.FromResult(answer(request));
        }
    }

    private static string Release(string version, string? digest = null, string? url = null, string? name = null) => JsonSerializer.Serialize(new
    {
        tag_name = "v" + version,
        body = "- **Yeni** özellik",
        assets = new[]
        {
            new
            {
                name = name ?? $"Notum-Kurulum-{version}.exe",
                size = SetupBytes.Length,
                digest = digest ?? "sha256:" + Convert.ToHexString(SHA256.HashData(SetupBytes)).ToLowerInvariant(),
                browser_download_url = url ?? $"https://github.com/sirrakadembasti/notlar/releases/download/v{version}/Notum-Kurulum-{version}.exe"
            }
        }
    });

    private UpdateService Service(string json, string? installMode = "/CURRENTUSER", byte[]? file = null, HttpStatusCode status = HttpStatusCode.OK) =>
        new(_dir, "1.5.0", installMode, new FakeGitHub(request => request.RequestUri!.Host == "api.github.com"
            ? new(status) { Content = new StringContent(json) }
            : new(HttpStatusCode.OK) { Content = new ByteArrayContent(file ?? SetupBytes) }));

    [Theory]
    [InlineData("1.5.1", true)]
    [InlineData("1.10.0", true)]
    [InlineData("2.0.0", true)]
    [InlineData("1.5.0", false)]
    [InlineData("1.4.9", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("1.6", false)]
    [InlineData("1.6.0-beta", false)]
    [InlineData("..\\1.6.0", false)]
    public void OnlyAHigherPlainVersion_IsNewer(string? candidate, bool expected) =>
        Assert.Equal(expected, UpdateService.IsNewer(candidate, "1.5.0"));

    [Fact]
    public async Task Check_FindsTheNewVersion_AndSendsNothingAboutTheUser()
    {
        var gitHub = new FakeGitHub(_ => new(HttpStatusCode.OK) { Content = new StringContent(Release("1.6.0")) });
        using var service = new UpdateService(_dir, "1.5.0", null, gitHub);

        var update = await service.CheckAsync();
        Assert.Equal("1.6.0", update!.Version);
        Assert.Equal("Notum-Kurulum-1.6.0.exe", update.Setup!.Name);
        Assert.False(service.CanInstall);
        var request = Assert.Single(gitHub.Requests);
        Assert.DoesNotContain(Environment.UserName, request, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, request, StringComparison.OrdinalIgnoreCase);

        using var same = Service(Release("1.5.0"));
        Assert.Null(await same.CheckAsync());
    }

    [Theory]
    [InlineData("md5:abc", null, null)]
    [InlineData(null, "https://ornek.com/Notum-Kurulum-1.6.0.exe", null)]
    [InlineData(null, "http://github.com/Notum-Kurulum-1.6.0.exe", null)]
    [InlineData(null, null, "baska.exe")]
    public async Task ReleaseWithoutATrustworthySetup_IsShownButNotOfferedForInstall(string? digest, string? url, string? name)
    {
        using var service = Service(Release("1.6.0", digest, url, name));
        var update = await service.CheckAsync();
        Assert.Equal("1.6.0", update!.Version);
        Assert.Null(update.Setup);
    }

    [Fact]
    public async Task Failures_AreExplained()
    {
        using var none = Service("{}", status: HttpStatusCode.NotFound);
        Assert.Contains("yayımlanmış", (await Assert.ThrowsAsync<UpdateException>(() => none.CheckAsync())).Message);
        using var broken = Service("<html>");
        Assert.Contains("okunamadı", (await Assert.ThrowsAsync<UpdateException>(() => broken.CheckAsync())).Message);
        using var offline = new UpdateService(_dir, "1.5.0", null, new FakeGitHub(_ => throw new HttpRequestException("yok")));
        Assert.Contains("ulaşılamadı", (await Assert.ThrowsAsync<UpdateException>(() => offline.CheckAsync())).Message);
    }

    [Theory]
    [InlineData(10108, "güvenlik yazılımı")]
    [InlineData(11001, "İnternet bağlantınızı denetleyip")]
    public async Task BlockedNetwork_IsNotReportedAsMissingInternet(int socketError, string expected)
    {
        using var service = new UpdateService(_dir, "1.5.0", null,
            new FakeGitHub(_ => throw new HttpRequestException("yok", new SocketException(socketError))));
        var setup = new SetupFile("Notum-Kurulum-1.6.0.exe", new Uri("https://github.com/a"), 1, "00");

        Assert.Contains(expected, (await Assert.ThrowsAsync<UpdateException>(() => service.CheckAsync())).Message);
        Assert.Contains(expected, (await Assert.ThrowsAsync<UpdateException>(() => service.DownloadAsync(setup))).Message);
    }

    [Fact]
    public async Task Download_KeepsOnlyAVerifiedFile()
    {
        using var good = Service(Release("1.6.0"));
        var setup = (await good.CheckAsync())!.Setup!;
        var path = await good.DownloadAsync(setup);
        Assert.Equal(SetupBytes, await File.ReadAllBytesAsync(path));

        // Changed after the download: it must not run.
        await File.WriteAllBytesAsync(path, new byte[SetupBytes.Length]);
        Assert.Contains("doğrulama kodu", (await Assert.ThrowsAsync<UpdateException>(() => good.StartInstallerAsync(path, setup))).Message);
        Assert.False(File.Exists(path));

        using var changed = Service(Release("1.6.0"), file: new byte[SetupBytes.Length]);
        Assert.Contains("doğrulama kodu", (await Assert.ThrowsAsync<UpdateException>(() => changed.DownloadAsync(setup))).Message);
        using var tooLong = Service(Release("1.6.0"), file: new byte[SetupBytes.Length + 1]);
        Assert.Contains("büyük", (await Assert.ThrowsAsync<UpdateException>(() => tooLong.DownloadAsync(setup))).Message);
        Assert.False(File.Exists(path));
    }

    private sealed class FakeService : IUpdateService
    {
        public bool CanInstall { get; set; } = true;
        public AvailableUpdate? Update { get; set; }
        public Exception? StartError { get; set; }
        public int Checks { get; private set; }
        public List<string> Steps { get; } = [];

        public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken = default)
        {
            Checks++;
            return Task.FromResult(Update);
        }

        public Task<string> DownloadAsync(SetupFile setup, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
        {
            Steps.Add("indir");
            return Task.FromResult("kurulum.exe");
        }

        public Task StartInstallerAsync(string path, SetupFile setup, CancellationToken cancellationToken = default)
        {
            Steps.Add("kur");
            return StartError is null ? Task.CompletedTask : Task.FromException(StartError);
        }
    }

    private static AvailableUpdate NewVersion => new("1.6.0", "- **Yeni** özellik",
        new SetupFile("Notum-Kurulum-1.6.0.exe", new Uri("https://github.com/x"), 1, new string('a', 64)));

    private UpdateViewModel ViewModel(FakeService service, Func<Task>? prepare = null) => new(service, _settings, prepare, "1.5.0") { OpenLink = _ => service.Steps.Add("sayfa") };

    [Fact]
    public async Task AutomaticCheck_RunsOnceADay_RemembersTheResult_AndCanBeTurnedOff()
    {
        var service = new FakeService { Update = NewVersion };
        var vm = ViewModel(service);
        await vm.LoadAsync();
        await vm.CheckIfDueAsync();
        await vm.CheckIfDueAsync();
        Assert.Equal(1, service.Checks);
        Assert.True(vm.HasUpdate);
        Assert.Equal("- Yeni özellik", vm.ReleaseNotes);

        // The next start shows the same news without asking again; the updated version does not.
        var restarted = ViewModel(service);
        await restarted.LoadAsync();
        await restarted.CheckIfDueAsync();
        Assert.Equal("1.6.0", restarted.AvailableVersion);
        Assert.Equal(1, service.Checks);
        var updated = new UpdateViewModel(service, _settings, null, "1.6.0");
        await updated.LoadAsync();
        Assert.False(updated.HasUpdate);

        restarted.IsAutoCheckEnabled = false;
        for (int i = 0; i < 100 && await _settings.GetAsync(UpdateViewModel.AutoCheckKey) != "false"; i++) await Task.Delay(20);
        await _settings.SetAsync("UpdateLastCheckUtc", "2020-01-01T00:00:00Z");
        var off = ViewModel(service);
        await off.LoadAsync();
        await off.CheckIfDueAsync();
        Assert.False(off.IsAutoCheckEnabled);
        Assert.False(off.HasUpdate);
        Assert.Equal(1, service.Checks);
        await off.CheckCommand.ExecuteAsync(null); // By hand it still works.
        Assert.True(off.HasUpdate);
    }

    [Fact]
    public async Task Install_BacksUpFirst_AndClosesNotumOnlyWhenTheSetupIsReady()
    {
        var service = new FakeService { Update = NewVersion };
        bool closed = false;
        var vm = ViewModel(service, () => { service.Steps.Add("yedek"); return Task.CompletedTask; });
        vm.ShutdownRequested += (_, _) => closed = true;
        await vm.InstallCommand.ExecuteAsync(null);
        Assert.Equal(["indir", "yedek", "kur"], service.Steps);
        Assert.True(closed);

        closed = false;
        service.StartError = new UpdateException("Windows onayı verilmedi");
        await vm.InstallCommand.ExecuteAsync(null);
        Assert.False(closed);
        Assert.True(vm.IsError);
        Assert.False(vm.IsBusy);

        service.Steps.Clear();
        var noBackup = ViewModel(service, () => throw new IOException("disk dolu"));
        await noBackup.InstallCommand.ExecuteAsync(null);
        Assert.Equal(["indir"], service.Steps);

        service.Steps.Clear();
        service.CanInstall = false;
        await ViewModel(service).InstallCommand.ExecuteAsync(null);
        Assert.Equal(["sayfa"], service.Steps);
    }

    [Fact]
    public async Task BackupBeforeUpdate_KeepsTheLastTwoCopies()
    {
        var note = await new NoteRepository(_factory).CreateAsync("Not", "metin");
        for (int i = 0; i < 3; i++)
        {
            new DatabaseInitializer(_factory).BackupBeforeUpdate();
            await Task.Delay(1100); // The name carries the second.
        }
        var copies = Directory.GetFiles(_dir, "notum.pre-update-*.db");
        Assert.Equal(2, copies.Length);
        Assert.Equal("metin", (await new NoteRepository(new SqliteConnectionFactory(copies[0])).GetByIdAsync(note.Id))!.Content);
    }

    [Fact]
    public void LicenseTexts_ShipWithTheApplication()
    {
        Assert.Contains("MIT License", AppInfo.License);
        Assert.Contains(AppInfo.Author, AppInfo.License);
        foreach (var name in new[] { "Microsoft.Data.Sqlite", "CommunityToolkit.Mvvm", "SQLitePCLRaw", "END OF TERMS AND CONDITIONS", "kamu malı" })
            Assert.Contains(name, AppInfo.ThirdPartyLicenses);
    }
}
