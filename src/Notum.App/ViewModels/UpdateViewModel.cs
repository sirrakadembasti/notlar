using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Notum.App.Data;
using Notum.App.Services;

namespace Notum.App.ViewModels;

/// <summary>Ayarlar > Hakkında sekmesi ve üst çubuktaki "yeni sürüm" düğmesi. İkisi aynı nesneyi kullanır.</summary>
public partial class UpdateViewModel : ObservableObject
{
    public const string AutoCheckKey = "UpdateCheckEnabled";
    private const string LastCheckKey = "UpdateLastCheckUtc";
    private const string KnownVersionKey = "UpdateKnownVersion";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);

    private readonly IUpdateService? _service;
    private readonly ISettingsRepository? _settings;
    private readonly Func<Task>? _prepare;
    private readonly string _currentVersion;
    private AvailableUpdate? _update;
    private CancellationTokenSource? _work;
    private bool _loading;

    [ObservableProperty] private bool _isAutoCheckEnabled = true;
    [ObservableProperty] private string _statusText = L.T("Yeni sürüm olup olmadığı henüz denetlenmedi.");
    [ObservableProperty] private bool _isError;
    [ObservableProperty] private string _releaseNotes = string.Empty;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isDownloading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate), nameof(UpdateLabel))]
    private string? _availableVersion;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(InstallCommand))]
    private bool _isBusy;

    /// <summary>Kurulum hazır; Notum kapanmalı. Kurulum bitince yeni sürümü kendisi açar.</summary>
    public event EventHandler? ShutdownRequested;

    public Action<string> OpenLink { get; set; } = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    public bool HasUpdate => AvailableVersion is not null;
    public string UpdateLabel => L.F($"Yeni sürüm: {AvailableVersion}");

    /// <param name="prepare">Kurulumdan önce çalışır: açık notu kaydeder, veritabanını yedekler. Hata verirse güncelleme durur.</param>
    public UpdateViewModel(IUpdateService? service = null, ISettingsRepository? settings = null, Func<Task>? prepare = null, string? currentVersion = null)
    {
        _service = service;
        _settings = settings;
        _prepare = prepare;
        _currentVersion = currentVersion ?? AppInfo.Version;
    }

    public async Task LoadAsync()
    {
        if (_settings is null) return;
        _loading = true;
        try
        {
            IsAutoCheckEnabled = await _settings.GetAsync(AutoCheckKey) != "false";
            var known = await _settings.GetAsync(KnownVersionKey);
            if (!HasUpdate && IsAutoCheckEnabled && UpdateService.IsNewer(known, _currentVersion)) ShowUpdate(known);
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnIsAutoCheckEnabledChanged(bool value)
    {
        if (_loading || _settings is null) return;
        _ = AppLogger.RunSafeAsync(() => _settings.SetAsync(AutoCheckKey, value ? "true" : "false"), "UpdateViewModel.SaveAutoCheck");
    }

    /// <summary>Günde en fazla bir kez sorar. İnternetin olmaması arka planda hata sayılmaz.</summary>
    public async Task CheckIfDueAsync()
    {
        if (_service is null || _settings is null || !IsAutoCheckEnabled || IsBusy) return;
        var last = await _settings.GetAsync(LastCheckKey);
        if (DateTime.TryParse(last, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
            && time <= DateTime.UtcNow && DateTime.UtcNow - time < CheckInterval) return;
        await CheckCoreAsync(quiet: true);
    }

    private bool CanStart() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task CheckAsync() => CheckCoreAsync(quiet: false);

    private async Task CheckCoreAsync(bool quiet)
    {
        if (_service is null || IsBusy) return;
        IsBusy = true;
        if (!quiet) Report(L.T("Denetleniyor..."));
        try
        {
            _update = await _service.CheckAsync();
            if (_settings is not null)
            {
                await _settings.SetAsync(LastCheckKey, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                await _settings.SetAsync(KnownVersionKey, _update?.Version ?? string.Empty);
            }
            if (_update is null)
            {
                AvailableVersion = null;
                ReleaseNotes = string.Empty;
                Report(L.F($"Notum güncel. Son denetim: {DateTime.Now:d MMMM HH.mm}"));
            }
            else
            {
                ShowUpdate(_update.Version);
                ReleaseNotes = _update.Notes.Replace("**", string.Empty).Replace("`", string.Empty);
            }
        }
        catch (UpdateException ex)
        {
            AppLogger.LogError(quiet ? "UpdateViewModel.QuietCheck" : "UpdateViewModel.Check", ex);
            if (!quiet) Report(ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowUpdate(string version)
    {
        AvailableVersion = version;
        Report(L.F($"Notum {version} yayımlandı. Sizdeki sürüm: {_currentVersion}."));
    }

    private void Report(string text, bool isError = false)
    {
        IsError = isError;
        StatusText = text;
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task InstallAsync()
    {
        if (_service is null || IsBusy) return;
        if (_update is null) await CheckCoreAsync(quiet: false); // The version was remembered from an earlier start.
        if (_update is null) return;
        if (_update.Setup is not { } setup || !_service.CanInstall)
        {
            Report(L.T("Bu kopya kendini güncelleyemiyor. Açılan sayfadan kurulum dosyasını indirip çalıştırın."));
            OpenReleasePage();
            return;
        }

        IsBusy = true;
        _work = new CancellationTokenSource();
        try
        {
            Progress = 0;
            IsDownloading = true;
            Report(L.T("İndiriliyor..."));
            var path = await _service.DownloadAsync(setup, new Progress<double>(p => Progress = p), _work.Token);
            IsDownloading = false;
            Report(L.T("Notlarınız yedekleniyor..."));
            if (_prepare is not null) await _prepare();
            Report(L.T("Kurulum başlatılıyor. Windows onay isterse Evet'i seçin; Notum kapanıp güncellenmiş olarak açılacak."));
            await _service.StartInstallerAsync(path, setup, _work.Token);
            ShutdownRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            Report(L.T("Güncelleme iptal edildi."));
        }
        catch (UpdateException ex)
        {
            AppLogger.LogError("UpdateViewModel.Install", ex);
            Report(ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("UpdateViewModel.Install", ex);
            Report(L.F($"Güncelleme yapılamadı: {AppLogger.FormatUserFriendlyError(ex)}"), isError: true);
        }
        finally
        {
            IsDownloading = false;
            IsBusy = false;
            _work.Dispose();
            _work = null;
        }
    }

    [RelayCommand]
    private void CancelDownload() => _work?.Cancel();

    [RelayCommand]
    private void OpenReleasePage() => Open(UpdateService.ReleasesPage);

    [RelayCommand]
    private void OpenRepository() => Open(AppInfo.RepositoryUrl);

    private void Open(string url)
    {
        try
        {
            OpenLink(url);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("UpdateViewModel.OpenLink", ex);
            Report(L.F($"Tarayıcı açılamadı. Adres: {url}"), isError: true);
        }
    }
}
