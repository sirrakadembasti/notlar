using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Notum.App.Services;
using Notum.App.ViewModels;

namespace Notum.App.Views.Dialogs;

public partial class SettingsDialog : Window
{
    private readonly SettingsViewModel _viewModel;

    public SettingsDialog(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _viewModel.ConfirmAction = (title, msg) =>
        {
            var dlg = new ConfirmDialog(title, msg) { Owner = this };
            return dlg.ShowDialog() == true;
        };
        _viewModel.BrowseBackupFolderAction = () =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Otomatik Yedekleme Klasörü Seçin") };
            return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
        };
        _viewModel.PickSaveFileAction = (filter, fileName) =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = filter, FileName = fileName };
            return dlg.ShowDialog(this) == true ? dlg.FileName : null;
        };
        _viewModel.PickOpenFileAction = (filter, multiselect) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = filter, Multiselect = multiselect };
            return dlg.ShowDialog(this) == true ? dlg.FileNames : null;
        };
        _viewModel.PickOpenFolderAction = title =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
            return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
        };
        _viewModel.RequestBackupPasswordAction = subtitle =>
        {
            var dlg = new PasswordDialog(L.T("Şifreli Yedeği Aç"), requireConfirmation: false, existingHint: null, subtitle: subtitle) { Owner = this };
            return dlg.ShowDialog() == true ? dlg.EnteredPassword : null;
        };
        _viewModel.CloseDialogRequested += (_, _) => Close();
        Activated += (_, _) => _viewModel.CheckManualStartupAdd();
        DataContext = _viewModel;
        Loaded += async (_, _) =>
        {
            try
            {
                await _viewModel.InitializeAsync();
            }
            catch (Exception ex)
            {
                AppLogger.LogError("SettingsDialog.Loaded", ex);
            }
        };
    }

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!_viewModel.IsRecordingShortcut) return;

        e.Handled = true; // Keeps Esc, Enter and Space from closing the dialog or clicking a button while recording.
        var gesture = ShortcutGesture.FromKeyEvent(e);
        if (gesture is { Key: Key.Escape, Modifiers: ModifierKeys.None })
        {
            _viewModel.CancelShortcutRecording();
            return;
        }

        try
        {
            await _viewModel.ApplyRecordedShortcutAsync(gesture);
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsDialog.ApplyRecordedShortcut", ex);
            _viewModel.ReportError(L.F($"Kısayol kaydedilemedi: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    private void OpenDbFolder_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Path.GetDirectoryName(_viewModel.DatabasePath);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                psi.ArgumentList.Add(dir);
                Process.Start(psi);
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsDialog.OpenDbFolder", ex);
            _viewModel.ReportError(L.F($"Klasör açılamadı: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();

    private void Dialog_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        DialogDragHelper.TryDragMove(this, e);

    private async void EnableBackupEncryption_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await _viewModel.EnableBackupEncryptionAsync(BackupPasswordBox.Password, BackupPasswordConfirmBox.Password))
            {
                BackupPasswordBox.Clear();
                BackupPasswordConfirmBox.Clear();
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsDialog.EnableBackupEncryption", ex);
            _viewModel.ReportError(L.F($"Yedek şifreleme etkinleştirilirken hata oluştu: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    private async void EnableDashboardLock_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await _viewModel.EnableDashboardLockAsync(
                EnableLockPasswordBox.Password,
                EnableLockConfirmBox.Password,
                _viewModel.DashboardLockHint))
            {
                EnableLockPasswordBox.Clear();
                EnableLockConfirmBox.Clear();
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsDialog.EnableDashboardLock", ex);
            _viewModel.ReportError(L.F($"Dashboard kilidi etkinleştirilirken hata oluştu: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    private async void ChangeDashboardLockPassword_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await _viewModel.ChangeDashboardLockPasswordAsync(
                ChangeCurrentPasswordBox.Password,
                ChangeNewPasswordBox.Password,
                ChangeConfirmPasswordBox.Password,
                _viewModel.DashboardLockHint))
            {
                ChangeCurrentPasswordBox.Clear();
                ChangeNewPasswordBox.Clear();
                ChangeConfirmPasswordBox.Clear();
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsDialog.ChangeDashboardLockPassword", ex);
            _viewModel.ReportError(L.F($"Dashboard parolası güncellenirken hata oluştu: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }

    private async void DisableDashboardLock_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await _viewModel.DisableDashboardLockAsync(DisableLockPasswordBox.Password))
            {
                DisableLockPasswordBox.Clear();
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("SettingsDialog.DisableDashboardLock", ex);
            _viewModel.ReportError(L.F($"Dashboard kilidi kaldırılırken hata oluştu: {AppLogger.FormatUserFriendlyError(ex)}"));
        }
    }
}
