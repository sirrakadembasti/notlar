using CommunityToolkit.Mvvm.Input;
using Notum.App.Data;
using Notum.App.Services;

namespace Notum.App.ViewModels;

public partial class SettingsViewModel
{
    private IDatabaseMaintenanceService GetMaintenanceService() =>
        _maintenanceService ?? new DatabaseMaintenanceService(new SqliteConnectionFactory(DatabasePath));

    [RelayCommand]
    public async Task CheckDatabaseIntegrityAsync()
    {
        try
        {
            var (isHealthy, details) = await GetMaintenanceService().CheckIntegrityAsync();
            if (isHealthy)
            {
                SetSuccess(L.T("Veritabanı bütünlük denetimi başarılı (OK)."));
            }
            else
            {
                SetError(L.F($"Veritabanı bütünlük uyarısı: {details}"));
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.CheckDatabaseIntegrity", ex);
            SetError(L.F($"Bütünlük denetimi hatası: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    [RelayCommand]
    public async Task RebuildSearchIndexAsync()
    {
        try
        {
            int count = await GetMaintenanceService().RebuildFtsAndLinksAsync();
            await _onAppDataChanged();
            SetSuccess(L.F($"Arama (FTS5) ve bağlantı indeksi yenilendi ({count} not indekslendi)."));
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.RebuildSearchIndex", ex);
            SetError(L.F($"İndeks yenileme hatası: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    [RelayCommand]
    public async Task VacuumDatabaseAsync()
    {
        try
        {
            var (before, after) = await GetMaintenanceService().VacuumAsync();
            double beforeKb = before / 1024.0;
            double afterKb = after / 1024.0;
            SetSuccess(L.F($"Veritabanı optimize edildi ({beforeKb:0.#} KB → {afterKb:0.#} KB)."));
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsViewModel.VacuumDatabase", ex);
            SetError(L.F($"Optimizasyon hatası: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }
}
