using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace Notum.App.Services;

/// <summary>GitHub'da yayımlanmış, çalışandan yeni bir sürüm. Doğrulanabilir bir kurulum dosyası yoksa <see cref="Setup"/> boştur.</summary>
public sealed record AvailableUpdate(string Version, string Notes, SetupFile? Setup);

public sealed record SetupFile(string Name, Uri Url, long Size, string Sha256);

/// <summary>Kullanıcıya olduğu gibi gösterilebilen güncelleme hatası.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

public interface IUpdateService
{
    /// <summary>Bu kopya kurulum dosyasıyla kurulduysa kendini güncelleyebilir; derleme klasöründen çalışan kopya güncelleyemez.</summary>
    bool CanInstall { get; }

    /// <summary>Çalışan sürüm güncelse <c>null</c> döner.</summary>
    Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken = default);

    Task<string> DownloadAsync(SetupFile setup, IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Kurulumu başlatır; kurulum gereken izinleri alıp Notum'un kapanmasını beklemeye başlayınca döner. Kullanıcı Windows'un
    /// onayını reddederse hata verir ve Notum açık kalır.
    /// </summary>
    Task StartInstallerAsync(string path, SetupFile setup, CancellationToken cancellationToken = default);
}

/// <summary>
/// Yeni sürümü GitHub Releases sayfasından denetler ve kurar. Notum'un internete çıktığı tek yer burasıdır; not, ayar ya da
/// kullanıcı bilgisi gönderilmez. Kurulum tarafı <c>kurulum/Notum.iss</c> içindedir, adlar aynı olmalıdır.
/// </summary>
public sealed class UpdateService : IUpdateService, IDisposable
{
    public const string ReleasesPage = AppInfo.RepositoryUrl + "/releases/latest";
    private const string LatestReleaseApi = "https://api.github.com/repos/sirrakadembasti/notlar/releases/latest";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{8E0D3E0B-5B0C-4C39-9F0E-6B7B1D2C4A51}_is1";
    private const string ReadyEventName = @"Local\Notum_Guncelleme_Hazir_v1";
    private const long MaxSetupBytes = 300L * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly string _folder;
    private readonly string _currentVersion;
    private readonly string? _installMode;

    public UpdateService(string dataFolder)
        : this(dataFolder, AppInfo.Version, FindInstallMode(AppContext.BaseDirectory),
            new HttpClientHandler { DefaultProxyCredentials = CredentialCache.DefaultCredentials })
    {
    }

    internal UpdateService(string dataFolder, string currentVersion, string? installMode, HttpMessageHandler handler)
    {
        _folder = Path.Combine(dataFolder, "Guncelleme");
        _currentVersion = currentVersion;
        _installMode = installMode;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Notum");
    }

    public bool CanInstall => _installMode is not null;

    /// <summary>Güncelleme, kurulu olduğu türle yapılır: Program Files ya da kullanıcının klasörü.</summary>
    private static string? FindInstallMode(string appFolder)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        if (IsInstalledAt(machine)) return "/ALLUSERS";
        return IsInstalledAt(Registry.CurrentUser) ? "/CURRENTUSER" : null;

        bool IsInstalledAt(RegistryKey root)
        {
            using var key = root.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") is string { Length: > 0 } location
                && string.Equals(Path.TrimEndingDirectorySeparator(location), Path.TrimEndingDirectorySeparator(appFolder), StringComparison.OrdinalIgnoreCase);
        }
    }

    public async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var response = await _http.GetAsync(LatestReleaseApi, limit.Token);
            if (response.StatusCode == HttpStatusCode.NotFound) throw new UpdateException(L.T("GitHub'da yayımlanmış bir sürüm bulunamadı."));
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new UpdateException(L.T("GitHub şu an yanıt vermiyor. Lütfen bir saat sonra yeniden deneyin."));
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(limit.Token));
            return Read(json.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new UpdateException(IsNameLookupBlocked(ex) ? BlockedNetworkMessage : L.T("GitHub'a ulaşılamadı. İnternet bağlantınızı denetleyip yeniden deneyin."), ex);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new UpdateException(L.T("GitHub'dan gelen sürüm bilgisi okunamadı."), ex);
        }
    }

    private AvailableUpdate? Read(JsonElement release)
    {
        var version = release.GetProperty("tag_name").GetString()?.TrimStart('v') ?? string.Empty;
        if (!IsNewer(version, _currentVersion)) return null;

        SetupFile? setup = null;
        var expectedName = $"Notum-Kurulum-{version}.exe";
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != expectedName) continue;
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            var size = asset.GetProperty("size").GetInt64();
            if (digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal) || size is <= 0 or > MaxSetupBytes) continue;
            if (Uri.TryCreate(asset.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var url)
                && url is { Scheme: "https", Host: "github.com" })
                setup = new SetupFile(expectedName, url, size, digest["sha256:".Length..]);
        }
        var notes = release.TryGetProperty("body", out var body) ? body.GetString() ?? string.Empty : string.Empty;
        return new AvailableUpdate(version, notes.Trim(), setup);
    }

    /// <summary>Yalnızca <c>1.5.0</c> biçimindeki sürümleri kabul eder; bu metin dosya adında da kullanılır.</summary>
    public static bool IsNewer(string? candidate, string current) =>
        candidate is not null && candidate.All(c => char.IsAsciiDigit(c) || c == '.') && candidate.Count(c => c == '.') == 2
        && Version.TryParse(candidate, out var a) && Version.TryParse(current, out var b) && a > b;

    public async Task<string> DownloadAsync(SetupFile setup, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(_folder, setup.Name);
        try
        {
            DeleteDownloads();
            Directory.CreateDirectory(_folder);
            using var response = await _http.GetAsync(setup.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            var buffer = new byte[128 * 1024];
            long total = 0;
            while (true)
            {
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                stall.CancelAfter(TimeSpan.FromSeconds(60));
                int read = await source.ReadAsync(buffer, stall.Token);
                if (read == 0) break;
                total += read;
                if (total > setup.Size) throw new UpdateException(L.T("İndirilen dosya beklenenden büyük; güncelleme durduruldu."));
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                progress?.Report((double)total / setup.Size);
            }
        }
        catch (Exception ex)
        {
            DeleteDownloads();
            if (ex is UpdateException || cancellationToken.IsCancellationRequested) throw;
            if (ex is UnauthorizedAccessException) throw new UpdateException(BlockedMessage, ex);
            throw new UpdateException(IsNameLookupBlocked(ex) ? BlockedNetworkMessage : L.T("Kurulum dosyası indirilemedi. İnternet bağlantınızı denetleyip yeniden deneyin."), ex);
        }

        using (OpenVerified(path, setup)) { }
        return path;
    }

    private static string BlockedNetworkMessage =>
        L.T("Bu bilgisayar Notum'un internete çıkmasına izin vermiyor; büyük olasılıkla güvenlik yazılımı engelliyor. İndirme sayfasından kendiniz kurabilir veya bilgi işlem biriminizden Notum'a izin isteyebilirsiniz.");

    /// <summary>
    /// İnternet yokken Windows 11001 verir. 10108 (WSASERVICE_NOT_FOUND) ad çözmenin bu program için hiç başlamadığını gösterir;
    /// Kaspersky Endpoint Security kurulu bir bilgisayarda yalnızca imzasız programlarda görüldü. Engel aşılmaz, söylenir.
    /// </summary>
    private static bool IsNameLookupBlocked(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is SocketException { ErrorCode: 10108 }) return true;
        return false;
    }

    private static string BlockedMessage =>
        L.T("Windows ya da güvenlik yazılımınız kurulum dosyasını engelledi. İndirme sayfasından kendiniz kurabilir veya bilgi işlem biriminize danışabilirsiniz.");

    /// <summary>Doğrulanan dosya açık tutulur; böylece denetim ile çalıştırma arasında değiştirilemez.</summary>
    private FileStream OpenVerified(string path, SetupFile setup)
    {
        FileStream file;
        try
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException(BlockedMessage, ex);
        }
        if (string.Equals(Convert.ToHexString(SHA256.HashData(file)), setup.Sha256, StringComparison.OrdinalIgnoreCase)) return file;

        file.Dispose();
        DeleteDownloads();
        throw new UpdateException(L.T("İndirilen dosyanın doğrulama kodu uyuşmuyor; güvenliğiniz için kurulmadı."));
    }

    public async Task StartInstallerAsync(string path, SetupFile setup, CancellationToken cancellationToken = default)
    {
        if (_installMode is null) throw new UpdateException(L.T("Bu kopya kurulum dosyasıyla kurulmadığı için kendini güncelleyemez."));
        using var verified = OpenVerified(path, setup);
        using var ready = CreateReadyEvent();
        Process process;
        try
        {
            process = Process.Start(new ProcessStartInfo(path)
            {
                Arguments = $"/SILENT /NORESTART {_installMode} /LANG={L.Current.Code} /GUNCELLEME=1",
                UseShellExecute = false
            }) ?? throw new UpdateException(BlockedMessage);
        }
        catch (Win32Exception ex)
        {
            throw new UpdateException(BlockedMessage, ex);
        }

        using (process)
        {
            // Kurulum ya "hazırım, Notum kapanabilir" der ya da (onay reddi, engel) kendisi kapanır.
            int signalled = await Task.Run(() =>
            {
                using var exited = new ManualResetEvent(false) { SafeWaitHandle = new(process.Handle, ownsHandle: false) };
                return WaitHandle.WaitAny([ready, exited, cancellationToken.WaitHandle]);
            }, CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
            if (signalled != 0) throw new UpdateException(L.T("Güncelleme başlatılmadı: Windows onayı verilmedi ya da kurulum engellendi."));
        }
    }

    /// <summary>Kurulum, yönetici onayı başka bir hesapla verilse de işareti gönderebilmelidir.</summary>
    private static EventWaitHandle CreateReadyEvent()
    {
        var security = new EventWaitHandleSecurity();
        using var user = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new EventWaitHandleAccessRule(user.User!, EventWaitHandleRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize, AccessControlType.Allow));
        var ready = EventWaitHandleAcl.Create(false, EventResetMode.ManualReset, ReadyEventName, out _, security);
        ready.Reset();
        return ready;
    }

    /// <summary>Önceki güncellemenin dosyasını siler; kurulum bittikten sonra ona ihtiyaç kalmaz.</summary>
    public void DeleteDownloads()
    {
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.LogError("UpdateService.DeleteDownloads", ex);
        }
    }

    public void Dispose() => _http.Dispose();
}
