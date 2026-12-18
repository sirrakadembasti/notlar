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
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Otomatik Yedekleme Klasörü Seçin" };
            return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
        };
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

    private void OpenDbFolder_OnClick(object sender, RoutedEventArgs e)
    {
        var dir = Path.GetDirectoryName(_viewModel.DatabasePath);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        }
    }

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();

    private void Dialog_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        DialogDragHelper.TryDragMove(this, e);
}
