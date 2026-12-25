using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Notum.App.Models;

namespace Notum.App.Views.Dialogs;

public partial class NotebookDialog : Window
{
    private static readonly string[] SwatchColors = ["#3B82F6", "#8B5CF6", "#10B981", "#F59E0B", "#EC4899", "#06B6D4"];
    private readonly HashSet<string> _existingNames;
    private readonly string? _originalName;

    public string SelectedColorHex { get; private set; } = "#3B82F6";
    public string NotebookName => NameBox.Text.Trim();

    public NotebookDialog(Notebook? existing = null, IEnumerable<string>? existingNames = null)
    {
        InitializeComponent();
        _existingNames = new HashSet<string>(existingNames ?? [], StringComparer.OrdinalIgnoreCase);
        if (existing is not null)
        {
            _originalName = existing.Name;
            DialogHeading.Text = L.T("Klasörü Düzenle");
            NameBox.Text = existing.Name;
            SelectedColorHex = existing.ColorHex;
        }
        BuildSwatches();
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    private void BuildSwatches()
    {
        ColorSwatchesPanel.Children.Clear();
        foreach (var hex in SwatchColors)
        {
            var btn = new Button
            {
                Width = 28,
                Height = 28,
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = hex,
                Background = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!,
                BorderThickness = new Thickness(hex.Equals(SelectedColorHex, StringComparison.OrdinalIgnoreCase) ? 2.5 : 0),
                BorderBrush = TryFindResource("TextPrimaryBrush") as Brush ?? Brushes.White
            };
            var template = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            template.VisualTree = bd;
            btn.Template = template;
            btn.Click += (_, _) =>
            {
                SelectedColorHex = hex;
                BuildSwatches();
            };
            ColorSwatchesPanel.Children.Add(btn);
        }
    }

    private void Save_OnClick(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError(L.T("Lütfen bir klasör adı girin."));
            NameBox.Focus();
            return;
        }

        if (!string.Equals(name, _originalName, StringComparison.OrdinalIgnoreCase)
            && _existingNames.Contains(name))
        {
            ShowError(L.T("Bu isimde bir klasör zaten mevcut."));
            NameBox.Focus();
            NameBox.SelectAll();
            return;
        }

        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_OnClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Dialog_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        DialogDragHelper.TryDragMove(this, e);
}
