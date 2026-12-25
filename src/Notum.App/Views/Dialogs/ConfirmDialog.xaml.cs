using System.Windows;
using System.Windows.Input;

namespace Notum.App.Views.Dialogs;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string? confirmButtonText = null)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmButtonText ?? L.T("Sil");
    }

    private void Confirm_OnClick(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_OnClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Dialog_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        DialogDragHelper.TryDragMove(this, e);
}
