using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;

namespace Notum.App.Views.Dialogs;

public partial class TemplatePickerDialog : Window
{
    private readonly ITemplateRepository _templateRepo;

    public NoteTemplate? SelectedTemplate { get; private set; }

    public TemplatePickerDialog(ITemplateRepository templateRepo)
    {
        InitializeComponent();
        _templateRepo = templateRepo;
        Loaded += async (_, _) =>
        {
            try
            {
                await LoadTemplatesAsync();
            }
            catch (Exception ex)
            {
                AppLogger.LogError("TemplatePickerDialog.Loaded", ex);
                MessageBox.Show(this, L.F($"Şablonlar yüklenirken bir hata oluştu: {AppLogger.FormatUserFriendlyError(ex)}"), "Notum", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
    }

    public async Task LoadTemplatesAsync()
    {
        var list = await _templateRepo.GetAllAsync();
        TemplatesList.ItemsSource = list;
        if (list.Count > 0)
        {
            TemplatesList.SelectedIndex = 0;
        }
    }

    private void TemplatesList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TemplatesList.SelectedItem is NoteTemplate t)
        {
            PreviewBox.Text = t.Content;
            DeleteTemplateBtn.IsEnabled = !t.IsBuiltIn;
            CreateBtn.IsEnabled = true;
        }
        else
        {
            PreviewBox.Text = string.Empty;
            DeleteTemplateBtn.IsEnabled = false;
            CreateBtn.IsEnabled = false;
        }
    }

    private async void DeleteTemplate_OnClick(object sender, RoutedEventArgs e)
    {
        if (TemplatesList.SelectedItem is not NoteTemplate t || t.IsBuiltIn) return;
        var confirm = new ConfirmDialog(
            L.T("Şablonu Sil"),
            L.F($"\"{t.Name}\" özel şablonunu kalıcı olarak silmek istediğinize emin misiniz?"))
        { Owner = this };
        if (confirm.ShowDialog() != true) return;

        try
        {
            await _templateRepo.DeleteAsync(t.Id);
            await LoadTemplatesAsync();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("TemplatePickerDialog.DeleteTemplate", ex);
            MessageBox.Show(this, L.F($"Şablon silinirken bir hata oluştu: {AppLogger.FormatUserFriendlyError(ex)}"), "Notum", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UseTemplate_OnClick(object sender, RoutedEventArgs e)
    {
        if (TemplatesList.SelectedItem is NoteTemplate t)
        {
            SelectedTemplate = t;
            DialogResult = true;
        }
    }

    private void Cancel_OnClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Dialog_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        DialogDragHelper.TryDragMove(this, e);
}
