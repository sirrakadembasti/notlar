using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.Views.Dialogs;

public partial class ExportDialog : Window
{
    private readonly IExportService _exportService;
    private readonly IBackupService? _backupService;
    private readonly IMarkdownImportService? _markdownImportService;
    private readonly Note? _selectedNote;
    private readonly Func<Task> _onImported;

    public ExportDialog(
        IExportService exportService,
        Note? selectedNote,
        Func<Task> onImported,
        IBackupService? backupService = null,
        IMarkdownImportService? markdownImportService = null)
    {
        InitializeComponent();
        _exportService = exportService;
        _selectedNote = selectedNote;
        _onImported = onImported;
        _backupService = backupService;
        _markdownImportService = markdownImportService;

        if (_selectedNote is null)
        {
            ScopeSelectedRadio.IsEnabled = false;
        }
    }

    private Note? GetTargetNote() => ScopeSelectedRadio.IsChecked == true ? _selectedNote : null;

    private static string SanitizeFileName(string? rawName, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return fallback;
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(rawName.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    private void SetSuccess(string msg)
    {
        StatusText.Foreground = (Brush)FindResource("AccentGreenLightBrush");
        StatusText.Text = msg;
    }

    private void SetError(string msg)
    {
        StatusText.Foreground = (Brush)FindResource("AccentRedLightBrush");
        StatusText.Text = msg;
    }

    private async void ExportMarkdown_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Markdown Dosyası (*.md)|*.md",
                FileName = SanitizeFileName(GetTargetNote()?.Title, $"Notum_Yedek_{DateTime.Now:yyyyMMdd}")
            };
            if (dlg.ShowDialog() != true) return;
            await _exportService.ExportMarkdownAsync(dlg.FileName, GetTargetNote());
            SetSuccess($"Markdown başarıyla dışa aktarıldı: {dlg.FileName}");
        }
        catch (Exception ex)
        {
            SetError($"Markdown dışa aktarma hatası: {ex.Message}");
        }
    }

    private async void ExportPdf_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new SaveFileDialog
            {
                Filter = "PDF Belgesi (*.pdf)|*.pdf",
                FileName = SanitizeFileName(GetTargetNote()?.Title, $"Notum_Yedek_{DateTime.Now:yyyyMMdd}")
            };
            if (dlg.ShowDialog() != true) return;
            await _exportService.ExportPdfAsync(dlg.FileName, GetTargetNote());
            SetSuccess($"PDF başarıyla oluşturuldu: {dlg.FileName}");
        }
        catch (Exception ex)
        {
            SetError($"PDF oluşturma hatası: {ex.Message}");
        }
    }

    private async void ExportJson_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new SaveFileDialog
            {
                Filter = "JSON Yedeği (*.json)|*.json",
                FileName = $"Notum_Yedek_{DateTime.Now:yyyyMMdd_HHmm}"
            };
            if (dlg.ShowDialog() != true) return;
            await _exportService.ExportJsonAsync(dlg.FileName, GetTargetNote());
            SetSuccess($"JSON yedeği kaydedildi: {dlg.FileName}");
        }
        catch (Exception ex)
        {
            SetError($"JSON yedekleme hatası: {ex.Message}");
        }
    }

    private async void ImportJson_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new OpenFileDialog
            {
                Filter = "JSON Yedeği (*.json)|*.json"
            };
            if (dlg.ShowDialog() != true) return;
            var count = await _exportService.ImportJsonBackupAsync(dlg.FileName);
            await _onImported();
            SetSuccess($"{count} not yedekten başarıyla içe aktarıldı.");
        }
        catch (Exception ex)
        {
            SetError($"Yedek geri yükleme hatası: {ex.Message}");
        }
    }

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();

    private async void ExportZip_OnClick(object sender, RoutedEventArgs e)
    {
        if (_backupService is null)
        {
            SetError("Tam yedekleme servisi kullanılabilir değil.");
            return;
        }
        try
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Notum Tam Yedek (*.zip)|*.zip",
                FileName = $"Notum_TamYedek_{DateTime.Now:yyyyMMdd_HHmm}"
            };
            if (dlg.ShowDialog() != true) return;
            await _backupService.CreateFullZipBackupAsync(dlg.FileName);
            SetSuccess($"Tam ZIP yedeği oluşturuldu: {dlg.FileName}");
        }
        catch (Exception ex)
        {
            SetError($"ZIP yedekleme hatası: {ex.Message}");
        }
    }

    private async void ImportZip_OnClick(object sender, RoutedEventArgs e)
    {
        if (_backupService is null)
        {
            SetError("Tam yedekleme servisi kullanılabilir değil.");
            return;
        }
        try
        {
            var dlg = new OpenFileDialog { Filter = "Notum Tam Yedek (*.zip)|*.zip" };
            if (dlg.ShowDialog() != true) return;
            var count = await _backupService.RestoreFromZipBackupAsync(dlg.FileName);
            await _onImported();
            SetSuccess($"{count} not ve ekleri ZIP yedeğinden geri yüklendi.");
        }
        catch (Exception ex)
        {
            SetError($"ZIP geri yükleme hatası: {ex.Message}");
        }
    }

    private async void ImportMarkdown_OnClick(object sender, RoutedEventArgs e)
    {
        if (_markdownImportService is null)
        {
            SetError("Markdown içe aktarma servisi kullanılabilir değil.");
            return;
        }
        try
        {
            var dlg = new OpenFileDialog
            {
                Filter = "Markdown Dosyaları (*.md)|*.md",
                Multiselect = true
            };
            if (dlg.ShowDialog() != true) return;
            var res = await _markdownImportService.ImportMarkdownFilesAsync(dlg.FileNames);
            await _onImported();
            SetSuccess($"{res.ImportedCount} Markdown notu içe aktarıldı ({res.SkippedDuplicateCount} mükerrer atlandı).");
        }
        catch (Exception ex)
        {
            SetError($"Markdown içe aktarma hatası: {ex.Message}");
        }
    }

    private async void ImportMarkdownFolder_OnClick(object sender, RoutedEventArgs e)
    {
        if (_markdownImportService is null)
        {
            SetError("Markdown içe aktarma servisi kullanılabilir değil.");
            return;
        }
        try
        {
            var dlg = new OpenFolderDialog { Title = "Markdown Klasörü Seçin" };
            if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FolderName)) return;
            var files = Directory.GetFiles(dlg.FolderName, "*.md", SearchOption.AllDirectories);
            var res = await _markdownImportService.ImportMarkdownFilesAsync(files, dlg.FolderName);
            await _onImported();
            SetSuccess($"{res.ImportedCount} Markdown notu klasörden içe aktarıldı ({res.SkippedDuplicateCount} mükerrer atlandı).");
        }
        catch (Exception ex)
        {
            SetError($"Klasörden içe aktarma hatası: {ex.Message}");
        }
    }

    private void Dialog_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        DialogDragHelper.TryDragMove(this, e);
}
