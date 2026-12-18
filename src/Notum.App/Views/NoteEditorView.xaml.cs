using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Notum.App.ViewModels;

namespace Notum.App.Views;

public partial class NoteEditorView : UserControl
{
    private NoteEditorViewModel? _vm;

    public NoteEditorView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void ClearPlaceholderIfPresent()
    {
        if (NoteEditorViewModel.IsDefaultPlaceholderTitle(TitleTextBox.Text))
        {
            _vm?.ClearPlaceholderTitleSilently();
            if (!string.IsNullOrEmpty(TitleTextBox.Text))
            {
                TitleTextBox.Text = string.Empty;
            }
        }
    }

    private void TitleTextBox_OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ClearPlaceholderIfPresent();

    private void TitleTextBox_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => ClearPlaceholderIfPresent();

    private void TitleTextBox_OnPreviewTextInput(object sender, TextCompositionEventArgs e) => ClearPlaceholderIfPresent();

    public void FocusTitle()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            TitleTextBox.Focus();
            Keyboard.Focus(TitleTextBox);
            TitleTextBox.SelectAll();
        });
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.ToolbarInsertRequested -= OnToolbarInsertRequested;
        }

        _vm = DataContext as NoteEditorViewModel;
        if (_vm is not null)
        {
            _vm.ToolbarInsertRequested += OnToolbarInsertRequested;
        }
    }

    private void OnToolbarInsertRequested(object? sender, string token)
    {
        if (_vm is null || !_vm.IsEditable || !IsVisible) return;
        var current = EditorTextBox.Text ?? string.Empty;
        var selStart = Math.Clamp(EditorTextBox.SelectionStart, 0, current.Length);
        var selected = EditorTextBox.SelectedText;
        bool atLineStart = selStart == 0 || current[selStart - 1] == '\n';
        string prefix = atLineStart ? string.Empty : "\n";

        string insertion = token switch
        {
            "H1" => $"{prefix}# {(string.IsNullOrEmpty(selected) ? "Başlık" : selected)}\n",
            "H2" => $"{prefix}## {(string.IsNullOrEmpty(selected) ? "Alt Başlık" : selected)}\n",
            "Bold" => $"**{(string.IsNullOrEmpty(selected) ? "kalın metin" : selected)}**",
            "Italic" => $"*{(string.IsNullOrEmpty(selected) ? "italik metin" : selected)}*",
            "List" => $"{prefix}- {(string.IsNullOrEmpty(selected) ? "Liste öğesi" : selected)}",
            "Checklist" => $"{prefix}- [ ] {(string.IsNullOrEmpty(selected) ? "Yapılacak madde" : selected)}",
            "Code" => $"{prefix}```\n{(string.IsNullOrEmpty(selected) ? "// kod bloğu" : selected)}\n```\n",
            "Quote" => $"{prefix}> {(string.IsNullOrEmpty(selected) ? "Alıntı metni" : selected)}\n",
            _ => selected
        };

        EditorTextBox.Focus();
        EditorTextBox.BeginChange();
        try
        {
            EditorTextBox.SelectedText = insertion;
        }
        finally
        {
            EditorTextBox.EndChange();
        }
        var updatedLength = EditorTextBox.Text?.Length ?? 0;
        EditorTextBox.CaretIndex = Math.Min(updatedLength, selStart + insertion.Length);
        EditorTextBox.SelectionLength = 0;
    }

    private async void AttachFileButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_vm is null || !_vm.HasNote || !_vm.IsEditable) return;

        try
        {
            var dialog = new OpenFileDialog
            {
                Title = "Nota Dosya Ekle",
                Multiselect = true
            };

            if (dialog.ShowDialog() == true)
            {
                foreach (var file in dialog.FileNames)
                {
                    await _vm.AttachFileFromPathAsync(file);
                }
            }
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(ex.Message, "Dosya Boyutu Limiti", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Dosya eklenemedi: {ex.Message}", "Notum", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void NewTagTextBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm?.IsEditable == true && _vm.AddTagCommand.CanExecute(null) == true)
        {
            _vm.AddTagCommand.Execute(null);
            e.Handled = true;
        }
    }
}
