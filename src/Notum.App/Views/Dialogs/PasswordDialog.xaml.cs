using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Notum.App.Services;

namespace Notum.App.Views.Dialogs;

public partial class PasswordDialog : Window
{
    private readonly bool _requireConfirmation;

    public string EnteredPassword { get; private set; } = string.Empty;
    public string EnteredHint { get; private set; } = string.Empty;

    public PasswordDialog(string title, bool requireConfirmation = false, string? existingHint = null, string? subtitle = null)
    {
        InitializeComponent();
        _requireConfirmation = requireConfirmation;
        HeadingText.Text = string.IsNullOrWhiteSpace(title) ? L.T("Parola Girin") : title;
        SubtitleText.Text = !string.IsNullOrWhiteSpace(subtitle)
            ? subtitle
            : requireConfirmation
            ? L.F($"Not içeriği AES-256 ile yerel olarak şifrelenecektir (en az {PasswordSecurityPolicy.MinNewPasswordLength} karakter). Parolanızı unutmayın.")
            : L.T("Şifreli not içeriğini açmak için parolanızı girin.");
        ConfirmPanel.Visibility = requireConfirmation ? Visibility.Visible : Visibility.Collapsed;
        HintInputPanel.Visibility = requireConfirmation ? Visibility.Visible : Visibility.Collapsed;
        StrengthPanel.Visibility = requireConfirmation ? Visibility.Visible : Visibility.Collapsed;

        if (requireConfirmation)
        {
            HintInput.Text = existingHint ?? string.Empty;
            UpdateStrengthIndicator(string.Empty);
        }
        else if (!string.IsNullOrWhiteSpace(existingHint))
        {
            ExistingHintText.Text = L.F($"Hatırlatma Notu: {existingHint.Trim()}");
            ExistingHintBanner.Visibility = Visibility.Visible;
        }

        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void PasswordInput_OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_requireConfirmation)
        {
            UpdateStrengthIndicator(PasswordInput.Password);
        }
    }

    private void UpdateStrengthIndicator(string password)
    {
        var info = PasswordSecurityPolicy.EvaluateStrength(password);
        StrengthLabel.Text = info.Label;
        var baseColor = ThemeService.ParseColorSafe(info.ColorHex, Colors.Orange);
        var readable = ThemeService.EnsureReadableForeground(baseColor, ThemeState.Instance.SurfaceColor, 4.5);
        var brush = new SolidColorBrush(readable);
        brush.Freeze();
        StrengthLabel.Foreground = brush;
    }

    private void Confirm_OnClick(object sender, RoutedEventArgs e)
    {
        var pwd = PasswordInput.Password;
        if (string.IsNullOrWhiteSpace(pwd))
        {
            ShowError(L.T("Parola boş olamaz."));
            PasswordInput.Focus();
            return;
        }

        if (_requireConfirmation && pwd.Length < PasswordSecurityPolicy.MinNewPasswordLength)
        {
            ShowError(L.F($"Parola en az {PasswordSecurityPolicy.MinNewPasswordLength} karakter olmalıdır."));
            PasswordInput.Focus();
            return;
        }

        if (_requireConfirmation && !string.Equals(pwd, ConfirmInput.Password, StringComparison.Ordinal))
        {
            ShowError(L.T("Parolalar eşleşmiyor."));
            ConfirmInput.Focus();
            return;
        }

        EnteredPassword = pwd;
        EnteredHint = _requireConfirmation ? (HintInput.Text?.Trim() ?? string.Empty) : string.Empty;
        DialogResult = true;
    }

    private void ShowError(string msg)
    {
        ErrorText.Text = msg;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_OnClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Dialog_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        DialogDragHelper.TryDragMove(this, e);
}
