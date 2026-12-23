using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Services;
using Notum.App.ViewModels;

namespace Notum.App.Views;

public partial class NoteEditorView : UserControl
{
    private static readonly CompareInfo TurkishCompareInfo = CultureInfo.GetCultureInfo("tr-TR").CompareInfo;
    private NoteEditorViewModel? _vm;

    public NoteEditorView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        EditorTextBox.TextChanged += EditorTextBox_OnTextChanged;
        DataObject.AddPastingHandler(EditorTextBox, EditorTextBox_OnPasting);
        SizeChanged += (_, e) =>
        {
            IsCompactToolbar = e.NewSize.Width < CompactToolbarWidth;
            UpdateDetailsMaxHeight();
        };
        TextAreaGrid.SizeChanged += (_, _) => UpdateDetailsMaxHeight();
        FindBar.SizeChanged += (_, _) => UpdateDetailsMaxHeight();
        FindBar.IsVisibleChanged += (_, _) => UpdateDetailsMaxHeight();
        NoteDetailsScrollViewer.SizeChanged += (_, _) => UpdateDetailsMaxHeight();
        NoteDetailsContent.SizeChanged += (_, _) => UpdateDetailsMaxHeight();
    }

    private const double CompactToolbarWidth = 580;

    public static readonly DependencyProperty IsCompactToolbarProperty =
        DependencyProperty.Register(nameof(IsCompactToolbar), typeof(bool), typeof(NoteEditorView), new PropertyMetadata(false));

    /// <summary>Dar editörde araç çubuğu düğmeleri yalnızca simgeyle gösterilir, böylece tek satırda kalır.</summary>
    public bool IsCompactToolbar
    {
        get => (bool)GetValue(IsCompactToolbarProperty);
        private set => SetValue(IsCompactToolbarProperty, value);
    }

    private const double MinTextHeight = 110;
    private const double MinDetailsHeight = 48;

    /// <summary>Alt şeridi (kontrol listesi, ekler, hatırlatıcılar, bağlantılar) metin alanına yer kalacak kadar sınırlar.</summary>
    private void UpdateDetailsMaxHeight()
    {
        // The text area and the strip share this height, so the result does not depend on the strip's current size.
        double shared = TextAreaGrid.ActualHeight + NoteDetailsScrollViewer.ActualHeight;
        double findBar = FindBar.IsVisible ? FindBar.ActualHeight + FindBar.Margin.Bottom : 0;
        double limit = Math.Min(ActualHeight * 0.26, shared - findBar - MinTextHeight);
        limit = limit < MinDetailsHeight ? 0 : SnapToWholeRows(limit);
        if (Math.Abs(NoteDetailsScrollViewer.MaxHeight - limit) > 0.5) NoteDetailsScrollViewer.MaxHeight = limit;
    }

    /// <summary>Şerit taşıyorsa sınırı yukarı çeker; böylece alt kenarda yarım satır veya ince bir çizgi görünmez.</summary>
    private double SnapToWholeRows(double limit)
    {
        if (NoteDetailsContent.ActualHeight <= limit) return limit;

        double cut = limit;
        foreach (var (top, bottom) in RowSpans(NoteDetailsContent).OrderByDescending(span => span.Top))
        {
            if (top < cut && cut < bottom) cut = top;
        }
        return cut >= MinDetailsHeight / 2 ? cut : limit;
    }

    private IEnumerable<(double Top, double Bottom)> RowSpans(DependencyObject parent)
    {
        const double chipHeight = 36; // Of a taller container only its top edge counts as a row; its rows are visited on their own.
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement { IsVisible: true } child) continue;
            if (child is CheckBox or Border { Background: not null }) // Borders without a background are invisible template parts.
            {
                double top = child.TranslatePoint(default, NoteDetailsContent).Y;
                yield return (top, top + Math.Min(child.ActualHeight, chipHeight));
            }
            if (child is CheckBox) continue;
            foreach (var span in RowSpans(child)) yield return span;
        }
    }

    private void FindButton_OnClick(object sender, RoutedEventArgs e) => FocusFindBox();

    private void EditorTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_vm?.IsFindReplaceOpen == true)
        {
            UpdateFindMatchCount();
        }
        RefreshWikiLinkAutocomplete();
    }

    private void EditorTextBox_OnSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_vm?.IsWikiLinkPopupOpen == true)
        {
            RefreshWikiLinkAutocomplete();
        }
    }

    private void EditorTextBox_OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (WikiLinkPopup.IsKeyboardFocusWithin) return;
        _vm?.CloseWikiLinkAutocomplete();
    }

    private void RefreshWikiLinkAutocomplete()
    {
        if (_vm is null || !_vm.CanEditActiveContent || !EditorTextBox.IsFocused)
        {
            _vm?.CloseWikiLinkAutocomplete();
            return;
        }

        int caret = EditorTextBox.CaretIndex;
        PositionWikiLinkPopup(caret);
        _ = AppLogger.RunSafeAsync(
            () => _vm.UpdateWikiLinkAutocompleteAsync(EditorTextBox.Text, caret),
            "NoteEditorView.WikiLinkAutocomplete");
    }

    private void PositionWikiLinkPopup(int caretIndex)
    {
        try
        {
            var rect = EditorTextBox.GetRectFromCharacterIndex(Math.Clamp(caretIndex, 0, EditorTextBox.Text?.Length ?? 0));
            if (!rect.IsEmpty)
            {
                WikiLinkPopup.HorizontalOffset = Math.Max(0, rect.Left);
                WikiLinkPopup.VerticalOffset = rect.Bottom + 4;
            }
        }
        catch
        {
            // Ignore layout race before measure
        }
    }

    private void CommitWikiLinkSuggestion(string? explicitTitle = null)
    {
        if (_vm is null || !_vm.CanEditActiveContent) return;
        if (!_vm.TryBuildWikiLinkCompletion(
                EditorTextBox.Text,
                EditorTextBox.CaretIndex,
                explicitTitle,
                out int replaceStart,
                out int replaceLength,
                out string insertion))
        {
            return;
        }

        if (!HasRoomFor(insertion.Length - replaceLength)) return;
        EditorTextBox.Focus();
        EditorTextBox.BeginChange();
        try
        {
            EditorTextBox.Select(replaceStart, replaceLength);
            EditorTextBox.SelectedText = insertion;
        }
        finally
        {
            EditorTextBox.EndChange();
        }

        EditorTextBox.CaretIndex = Math.Min(EditorTextBox.Text?.Length ?? 0, replaceStart + insertion.Length);
        EditorTextBox.SelectionLength = 0;
    }

    private void WikiLinkSuggestionsList_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(WikiLinkSuggestionsList, e.OriginalSource as DependencyObject) is ListBoxItem item
            && item.DataContext is string chosenTitle)
        {
            CommitWikiLinkSuggestion(chosenTitle);
            e.Handled = true;
        }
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
            _vm.RawSnippetInsertRequested -= OnRawSnippetInsertRequested;
            _vm.FindNextRequested -= OnFindNextRequested;
            _vm.ReplaceRequested -= OnReplaceRequested;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }

        _vm = DataContext as NoteEditorViewModel;
        if (_vm is not null)
        {
            _vm.ToolbarInsertRequested += OnToolbarInsertRequested;
            _vm.RawSnippetInsertRequested += OnRawSnippetInsertRequested;
            _vm.FindNextRequested += OnFindNextRequested;
            _vm.ReplaceRequested += OnReplaceRequested;
            _vm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NoteEditorViewModel.FindQuery))
        {
            UpdateFindMatchCount();
        }
    }

    private void OnRawSnippetInsertRequested(object? sender, string raw)
    {
        if (_vm is null || !_vm.CanEditActiveContent) return;
        InsertRawIntoEditor(raw);
    }

    /// <summary>
    /// MaxLength stops only typing. Text that would not fit is refused as a whole, with a message, because
    /// cutting it silently would lose the end of it. A note that is already too long can still be shortened.
    /// </summary>
    private bool HasRoomFor(int addedLength)
    {
        if (addedLength <= 0 || EditorTextBox.Text.Length + addedLength <= CollectionLimits.MaxNoteContentLength) return true;
        _vm?.ShowWarningMessage?.Invoke(
            $"Bir not en fazla {CollectionLimits.MaxNoteContentLength} karakter olabilir. Eklemek istediğiniz metin sığmadığı için eklenmedi.");
        return false;
    }

    private void EditorTextBox_OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText, autoConvert: true) is string text
            && !HasRoomFor(text.Length - EditorTextBox.SelectionLength))
        {
            e.CancelCommand();
        }
    }

    private void InsertRawIntoEditor(string insertion)
    {
        if (!HasRoomFor(insertion.Length - EditorTextBox.SelectionLength)) return;
        var current = EditorTextBox.Text ?? string.Empty;
        var selStart = Math.Clamp(EditorTextBox.SelectionStart, 0, current.Length);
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

    private void OnToolbarInsertRequested(object? sender, string token)
    {
        if (_vm is null || !_vm.CanEditActiveContent || !IsVisible) return;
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

        InsertRawIntoEditor(insertion);
    }

    private void EditorTextBox_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm is null || !_vm.HasNote) return;

        if (_vm.IsWikiLinkPopupOpen)
        {
            switch (e.Key)
            {
                case Key.Down:
                    _vm.MoveWikiLinkSelection(1);
                    WikiLinkSuggestionsList.ScrollIntoView(WikiLinkSuggestionsList.SelectedItem);
                    e.Handled = true;
                    return;
                case Key.Up:
                    _vm.MoveWikiLinkSelection(-1);
                    WikiLinkSuggestionsList.ScrollIntoView(WikiLinkSuggestionsList.SelectedItem);
                    e.Handled = true;
                    return;
                case Key.Enter:
                case Key.Tab:
                    CommitWikiLinkSuggestion();
                    e.Handled = true;
                    return;
                case Key.Escape:
                    _vm.CloseWikiLinkAutocomplete();
                    e.Handled = true;
                    return;
            }
        }

        var gesture = ShortcutGesture.FromKeyEvent(e);
        if (gesture is { Key: Key.V, Modifiers: ModifierKeys.Control })
        {
            e.Handled = _vm.CanEditActiveContent && TryHandleClipboardImagePasteSync();
        }
        else if (gesture is { Key: Key.Escape, Modifiers: ModifierKeys.None } && _vm.IsFindReplaceOpen)
        {
            _vm.CloseFindReplaceCommand.Execute(null);
            e.Handled = true;
        }
        else if (_vm.Shortcuts.Find(gesture, ShortcutScope.Editor) is { } shortcutId)
        {
            ExecuteEditorShortcut(shortcutId);
            e.Handled = true;
        }
    }

    private void ExecuteEditorShortcut(string shortcutId)
    {
        if (_vm is null) return;
        switch (shortcutId)
        {
            case "find":
            case "replace":
                _vm.OpenFind(shortcutId == "replace");
                FocusFindBox();
                break;
            case "bold": _vm.InsertSnippetCommand.Execute("Bold"); break;
            case "italic": _vm.InsertSnippetCommand.Execute("Italic"); break;
            case "heading-1": _vm.InsertSnippetCommand.Execute("H1"); break;
            case "heading-2": _vm.InsertSnippetCommand.Execute("H2"); break;
            case "list": _vm.InsertSnippetCommand.Execute("List"); break;
            case "checklist": _vm.InsertSnippetCommand.Execute("Checklist"); break;
            case "code": _vm.InsertSnippetCommand.Execute("Code"); break;
            case "quote": _vm.InsertSnippetCommand.Execute("Quote"); break;
        }
    }

    private void FocusFindBox()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            FindQueryBox.Focus();
            FindQueryBox.SelectAll();
        });
    }

    private bool TryHandleClipboardImagePasteSync()
    {
        if (_vm is null || !_vm.CanEditActiveContent) return false;
        const int maxDimension = 8192;
        const long maxPixels = 32_000_000L;

        try
        {
            BitmapSource? image = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (!Clipboard.ContainsImage()) return false;
                    image = Clipboard.GetImage();
                    break;
                }
                catch (COMException) when (attempt < 2)
                {
                    Thread.Sleep(30);
                }
            }

            if (image is null) return false;
            if (image.PixelWidth > maxDimension
                || image.PixelHeight > maxDimension
                || (long)image.PixelWidth * image.PixelHeight > maxPixels)
            {
                MessageBox.Show(
                    $"Panodaki görsel çok büyük ({image.PixelWidth}x{image.PixelHeight}). Maksimum desteklenen boyut {maxDimension}px kenar / 32 megapikseldir.",
                    "Notum",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return true;
            }

            using var ms = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(ms);

            var pngBytes = ms.ToArray();
            var fileName = $"ekran_goruntusu_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            _ = AppLogger.RunSafeAsync(
                () => _vm.AttachBytesAndInsertImageAsync(fileName, pngBytes),
                "NoteEditorView.PasteClipboardImage",
                msg => MessageBox.Show($"Görsel yapıştırılamadı: {msg}", "Notum", MessageBoxButton.OK, MessageBoxImage.Warning));
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("NoteEditorView.TryHandleClipboardImagePasteSync", ex);
            MessageBox.Show($"Görsel yapıştırılamadı: {ex.Message}", "Notum", MessageBoxButton.OK, MessageBoxImage.Warning);
            return true;
        }
    }

    private void EditorTextBox_OnPreviewDragOver(object sender, DragEventArgs e)
    {
        if (_vm?.CanEditActiveContent == true && e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private async void EditorTextBox_OnPreviewDrop(object sender, DragEventArgs e)
    {
        if (_vm is null || !_vm.CanEditActiveContent || !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;

        foreach (var file in files)
        {
            try
            {
                await _vm.AttachDroppedFileAsync(file);
            }
            catch (LimitReachedException ex)
            {
                MessageBox.Show(ex.Message, "Dosya Eki Sınırı", MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Dosya eklenemedi: {ex.Message}", "Notum", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void FindQueryBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _vm?.FindNextCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _vm?.CloseFindReplaceCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void UpdateFindMatchCount()
    {
        if (_vm is null) return;
        var query = _vm.FindQuery;
        var text = EditorTextBox.Text ?? string.Empty;
        if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(text))
        {
            _vm.FindMatchStatus = string.Empty;
            return;
        }

        int count = CountTurkishMatches(text, query);
        _vm.FindMatchStatus = count == 0 ? "0 eşleşme" : $"{count} eşleşme";
    }

    internal static int CountTurkishMatches(string text, string query)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query)) return 0;
        int count = 0;
        int idx = 0;
        while (idx <= text.Length)
        {
            int found = TurkishCompareInfo.IndexOf(text, query, idx, CompareOptions.IgnoreCase);
            if (found < 0) break;
            count++;
            idx = found + Math.Max(1, query.Length);
        }
        return count;
    }

    internal static string ReplaceAllTurkish(string text, string query, string replacement)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query)) return text;
        var sb = new StringBuilder(text.Length);
        int idx = 0;
        while (idx <= text.Length)
        {
            int found = TurkishCompareInfo.IndexOf(text, query, idx, CompareOptions.IgnoreCase);
            if (found < 0)
            {
                sb.Append(text, idx, text.Length - idx);
                break;
            }
            sb.Append(text, idx, found - idx);
            sb.Append(replacement);
            idx = found + Math.Max(1, query.Length);
        }
        return sb.ToString();
    }

    internal static int FindTurkishIndex(string text, string query, int startIndex, bool forward)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query)) return -1;
        if (forward)
        {
            int clamped = Math.Clamp(startIndex, 0, text.Length);
            int found = TurkishCompareInfo.IndexOf(text, query, clamped, CompareOptions.IgnoreCase);
            return found >= 0 ? found : TurkishCompareInfo.IndexOf(text, query, 0, CompareOptions.IgnoreCase);
        }

        int backStart = Math.Clamp(startIndex, 0, text.Length - 1);
        int backFound = TurkishCompareInfo.LastIndexOf(text, query, backStart, CompareOptions.IgnoreCase);
        return backFound >= 0 ? backFound : TurkishCompareInfo.LastIndexOf(text, query, text.Length - 1, CompareOptions.IgnoreCase);
    }

    private void OnFindNextRequested(object? sender, bool forward)
    {
        if (_vm is null || string.IsNullOrEmpty(_vm.FindQuery)) return;
        var text = EditorTextBox.Text ?? string.Empty;
        var query = _vm.FindQuery;
        if (string.IsNullOrEmpty(text)) return;

        int foundIdx;
        if (forward)
        {
            int start = EditorTextBox.SelectionLength > 0
                ? Math.Min(text.Length, EditorTextBox.SelectionStart + EditorTextBox.SelectionLength)
                : Math.Clamp(EditorTextBox.CaretIndex, 0, text.Length);
            foundIdx = FindTurkishIndex(text, query, start, forward: true);
        }
        else
        {
            int start = Math.Max(0, EditorTextBox.SelectionStart - 1);
            foundIdx = FindTurkishIndex(text, query, start, forward: false);
        }

        if (foundIdx >= 0)
        {
            EditorTextBox.Focus();
            EditorTextBox.Select(foundIdx, query.Length);
        }
        UpdateFindMatchCount();
    }

    private void OnReplaceRequested(object? sender, bool replaceAll)
    {
        if (_vm is null || !_vm.CanEditActiveContent || string.IsNullOrEmpty(_vm.FindQuery)) return;
        var query = _vm.FindQuery;
        var replacement = _vm.ReplaceText ?? string.Empty;
        var text = EditorTextBox.Text ?? string.Empty;

        if (replaceAll)
        {
            var updated = ReplaceAllTurkish(text, query, replacement);
            if (!string.Equals(updated, text, StringComparison.Ordinal) && HasRoomFor(updated.Length - text.Length))
            {
                EditorTextBox.BeginChange();
                try
                {
                    EditorTextBox.SelectAll();
                    EditorTextBox.SelectedText = updated;
                }
                finally
                {
                    EditorTextBox.EndChange();
                }
            }
        }
        else
        {
            if (TurkishCompareInfo.Compare(EditorTextBox.SelectedText, query, CompareOptions.IgnoreCase) == 0
                && HasRoomFor(replacement.Length - EditorTextBox.SelectionLength))
            {
                EditorTextBox.BeginChange();
                try
                {
                    EditorTextBox.SelectedText = replacement;
                }
                finally
                {
                    EditorTextBox.EndChange();
                }
            }
            OnFindNextRequested(sender, true);
        }
        UpdateFindMatchCount();
    }

    private async void AttachFileButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_vm is null || !_vm.HasNote || !_vm.CanEditActiveContent) return;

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
            MessageBox.Show(ex.Message, "Dosya Eki Sınırı", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Dosya eklenemedi: {ex.Message}", "Notum", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void NewTagTextBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm?.CanEditActiveContent == true && _vm.AddTagCommand.CanExecute(null) == true)
        {
            _vm.AddTagCommand.Execute(null);
            e.Handled = true;
        }
    }
}
