using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Notum.App.Controls;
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
        ColorSample.Background = NoteParagraphs.ColorBrush(TextColors[0].Hex);
        HighlightSample.Background = NoteParagraphs.ColorBrush(HighlightColors[0].Hex);
        DataContextChanged += OnDataContextChanged;
        EditorTextBox.TextChanged += EditorTextBox_OnTextChanged;
        EditorTextBox.ResolveImagePath = url => _vm?.ResolveImagePath(url);
        EditorTextBox.LimitReached += (_, _) => _vm?.ShowWarningMessage?.Invoke(
            $"Bir not en fazla {CollectionLimits.MaxNoteContentLength} karakter olabilir (renk ve boyut gibi biçimler de yer kaplar). Bu işlem sığmadığı için yapılmadı.");
        EditorTextBox.LinkActivated += (_, target) => OpenLink(target);
        SizeChanged += (_, e) =>
        {
            IsCompactToolbar = e.NewSize.Width < CompactToolbarWidth;
            IsWideToolbar = e.NewSize.Width >= WideToolbarWidth;
            TagsScrollViewer.MaxWidth = Math.Max(120, e.NewSize.Width * 0.5);
            UpdateDetailsMaxHeight();
        };
        TextAreaGrid.SizeChanged += (_, _) => UpdateDetailsMaxHeight();
        FindBar.SizeChanged += (_, _) => UpdateDetailsMaxHeight();
        FindBar.IsVisibleChanged += (_, _) => UpdateDetailsMaxHeight();
        NoteDetailsScrollViewer.SizeChanged += (_, _) => UpdateDetailsMaxHeight();
        NoteDetailsContent.SizeChanged += (_, _) => UpdateDetailsMaxHeight();
    }

    private const double CompactToolbarWidth = 580;
    private const double WideToolbarWidth = 720;

    public static readonly DependencyProperty IsCompactToolbarProperty =
        DependencyProperty.Register(nameof(IsCompactToolbar), typeof(bool), typeof(NoteEditorView), new PropertyMetadata(false));

    /// <summary>Dar editörde seyrek kullanılan düğmeler ⋯ menüsüne iner, böylece araç çubuğu tek satırda kalır.</summary>
    public bool IsCompactToolbar
    {
        get => (bool)GetValue(IsCompactToolbarProperty);
        private set => SetValue(IsCompactToolbarProperty, value);
    }

    public static readonly DependencyProperty IsWideToolbarProperty =
        DependencyProperty.Register(nameof(IsWideToolbar), typeof(bool), typeof(NoteEditorView), new PropertyMetadata(false));

    /// <summary>Geniş editörde girinti, hizalama, alıntı ve kod düğmeleri de görünür.</summary>
    public bool IsWideToolbar
    {
        get => (bool)GetValue(IsWideToolbarProperty);
        private set => SetValue(IsWideToolbarProperty, value);
    }

    private const double MinTextHeight = 110;
    private const double MinDetailsHeight = 48;

    /// <summary>Alt şeridi (ekler, hatırlatıcılar, bağlantılar) metin alanına yer kalacak kadar sınırlar.</summary>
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
        if (_vm is null) return;
        if (_vm.IsWikiLinkPopupOpen) RefreshWikiLinkAutocomplete();
        _vm.SelectionStatsText = DescribeSelection(EditorTextBox.Selection.IsEmpty ? string.Empty : EditorTextBox.Selection.Text);
        if (EditorTextBox.CaretFormat.Style.Color is { } color) ColorSample.Background = NoteParagraphs.ColorBrush(color);
    }

    internal static string DescribeSelection(string text)
    {
        int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));
        int characters = text.Count(c => c is not ('\r' or '\n'));
        return characters == 0 ? string.Empty : $"Seçili: {words} kelime, {characters} karakter";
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

        var (text, caret, isCode) = EditorTextBox.CaretLine();
        if (isCode)
        {
            _vm.CloseWikiLinkAutocomplete();
            return;
        }
        PlaceAtCaret(WikiLinkPopup);
        _ = AppLogger.RunSafeAsync(
            () => _vm.UpdateWikiLinkAutocompleteAsync(text, caret),
            "NoteEditorView.WikiLinkAutocomplete");
    }

    private void PlaceAtCaret(Popup popup)
    {
        var rect = EditorTextBox.CaretRect;
        if (rect.IsEmpty) return;
        popup.HorizontalOffset = Math.Max(0, rect.Left);
        popup.VerticalOffset = rect.Bottom + 4;
    }

    private void CommitWikiLinkSuggestion(string? explicitTitle = null)
    {
        if (_vm is null || !_vm.CanEditActiveContent) return;
        var (text, caret, _) = EditorTextBox.CaretLine();
        if (!_vm.TryBuildWikiLinkCompletion(text, caret, explicitTitle, out int start, out int length, out string insertion)) return;
        EditorTextBox.Focus();
        EditorTextBox.ReplaceInCaretLine(start, length, insertion);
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
            _vm.PrintRequested -= OnPrintRequested;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }

        _vm = DataContext as NoteEditorViewModel;
        if (_vm is not null)
        {
            _vm.ToolbarInsertRequested += OnToolbarInsertRequested;
            _vm.RawSnippetInsertRequested += OnRawSnippetInsertRequested;
            _vm.FindNextRequested += OnFindNextRequested;
            _vm.ReplaceRequested += OnReplaceRequested;
            _vm.PrintRequested += OnPrintRequested;
            _vm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NoteEditorViewModel.FindQuery) or nameof(NoteEditorViewModel.IsFindReplaceOpen))
        {
            UpdateFindMatchCount();
        }
        else if (e.PropertyName is nameof(NoteEditorViewModel.CurrentNote) && _vm?.CurrentNote?.Id != _historyNoteId)
        {
            _historyNoteId = _vm?.CurrentNote?.Id;
            EditorTextBox.ClearHistory(); // Two notes with the same text would otherwise share one undo history.
        }
    }

    private long? _historyNoteId;

    private void OnRawSnippetInsertRequested(object? sender, string raw)
    {
        if (_vm is null || !_vm.CanEditActiveContent) return;
        EditorTextBox.Focus();
        EditorTextBox.InsertMarkdown(raw);
    }

    private void OnToolbarInsertRequested(object? sender, string token)
    {
        if (_vm is null || !_vm.CanEditActiveContent || !IsVisible) return;
        EditorTextBox.Focus();
        EditorTextBox.Execute(token);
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
            case "paste-plain": EditorTextBox.PastePlainText(); break;
            case "insert-link": OpenLinkPopup(); break;
            case "underline": _vm.InsertSnippetCommand.Execute("Underline"); break;
            case "strike": _vm.InsertSnippetCommand.Execute("Strike"); break;
            case "clear-format": _vm.InsertSnippetCommand.Execute("ClearFormat"); break;
            case "numbered-list": _vm.InsertSnippetCommand.Execute("Numbered"); break;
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
                    // Word and Excel put a picture of the text beside it; the text is what is wanted.
                    if (!Clipboard.ContainsImage() || Clipboard.ContainsText()) return false;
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
        _vm.FindMatchStatus = string.IsNullOrEmpty(query) ? string.Empty : $"{FindTurkishMatches(EditorTextBox.PlainText, query).Count} eşleşme";
    }

    internal static List<int> FindTurkishMatches(string text, string query)
    {
        var result = new List<int>();
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query)) return result;
        for (int start = 0; start <= text.Length;)
        {
            int found = TurkishCompareInfo.IndexOf(text, query, start, CompareOptions.IgnoreCase);
            if (found < 0) break;
            result.Add(found);
            start = found + query.Length;
        }
        return result;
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
        var text = EditorTextBox.PlainText;
        if (text.Length == 0) return;

        var (start, length) = EditorTextBox.PlainSelection;
        int found = FindTurkishIndex(text, _vm.FindQuery, forward ? start + length : Math.Max(0, start - 1), forward);
        if (found >= 0)
        {
            EditorTextBox.Focus();
            EditorTextBox.SelectPlain(found, _vm.FindQuery.Length);
        }
        UpdateFindMatchCount();
    }

    private void OnReplaceRequested(object? sender, bool replaceAll)
    {
        if (_vm is null || !_vm.CanEditActiveContent || string.IsNullOrEmpty(_vm.FindQuery)) return;
        var query = _vm.FindQuery;
        var text = EditorTextBox.PlainText;
        var replacement = _vm.ReplaceText ?? string.Empty;

        if (replaceAll)
        {
            EditorTextBox.ReplacePlain(FindTurkishMatches(text, query), query.Length, replacement);
        }
        else
        {
            var (start, length) = EditorTextBox.PlainSelection;
            if (length > 0 && TurkishCompareInfo.Compare(text.Substring(start, length), query, CompareOptions.IgnoreCase) == 0)
            {
                EditorTextBox.ReplacePlain([start], length, replacement);
            }
            OnFindNextRequested(sender, true);
        }
        UpdateFindMatchCount();
    }

    // --- Toolbar menus

    private static readonly (string Name, string Hex)[] TextColors =
    [
        ("Kırmızı", "#dc2626"), ("Turuncu", "#ea580c"), ("Altın", "#ca8a04"), ("Yeşil", "#16a34a"),
        ("Mavi", "#2563eb"), ("Mor", "#9333ea"), ("Pembe", "#db2777"), ("Gri", "#64748b")
    ];

    private static readonly (string Name, string Hex)[] HighlightColors =
    [
        ("Sarı", "#fde047"), ("Yeşil", "#86efac"), ("Mavi", "#93c5fd"), ("Pembe", "#f9a8d4"), ("Turuncu", "#fdba74"), ("Mor", "#d8b4fe")
    ];

    private static readonly int[] TextSizes = [10, 12, 14, 16, 18, 20, 24, 28, 36];

    private sealed record MenuEntry(string Text, Action Run, string Gesture = "", bool IsChecked = false, bool IsEnabled = true, UIElement? Sample = null);

    private void StyleButton_OnClick(object sender, RoutedEventArgs e)
    {
        var format = EditorTextBox.CaretFormat;
        bool heading = format.Kind == LineKind.Heading;
        OpenMenu(StyleButton,
        [
            new("Normal metin", () => Run("Normal"), IsChecked: format.Kind == LineKind.Text),
            Heading(1, 17), Heading(2, 15), Heading(3, 13.5)
        ]);

        MenuEntry Heading(int level, double size) => new($"Başlık {level}", () => { if (!heading || format.Level != level) Run("H" + level); },
            _vm?.Shortcuts.GetLabel("heading-" + level) ?? string.Empty, heading && format.Level == level,
            Sample: new TextBlock { Text = $"Başlık {level}", FontSize = size, FontWeight = FontWeights.SemiBold });
    }

    private void SizeButton_OnClick(object sender, RoutedEventArgs e)
    {
        int current = EditorTextBox.CaretFormat.Style.Size;
        OpenMenu(SizeButton,
        [
            new("Varsayılan", () => Run("Size:"), IsChecked: current == 0),
            .. TextSizes.Select(size => new MenuEntry($"{size}", () => Run($"Size:{size}"), IsChecked: current == size))
        ]);
    }

    private void ColorButton_OnClick(object sender, RoutedEventArgs e) =>
        OpenColorMenu(ColorButton, "Color", "Varsayılan renk", TextColors, EditorTextBox.CaretFormat.Style.Color, ColorSample);

    private void HighlightButton_OnClick(object sender, RoutedEventArgs e) =>
        OpenColorMenu(HighlightButton, "Highlight", "Vurgu yok", HighlightColors, EditorTextBox.CaretFormat.Style.Highlight, HighlightSample);

    private void OpenColorMenu(Button target, string command, string none, (string Name, string Hex)[] colors, string? current, Border sample) =>
        OpenMenu(target,
        [
            new(none, () => Run(command + ":"), IsChecked: current is null),
            .. colors.Select(c => new MenuEntry(c.Name, () =>
            {
                Run($"{command}:{c.Hex}");
                sample.Background = NoteParagraphs.ColorBrush(c.Hex);
            }, IsChecked: current == c.Hex, Sample: ColorSampleRow(c.Name, c.Hex)))
        ]);

    private static StackPanel ColorSampleRow(string name, string hex) => new()
    {
        Orientation = Orientation.Horizontal,
        Children =
        {
            new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = NoteParagraphs.ColorBrush(hex), Margin = new Thickness(0, 0, 8, 0) },
            new TextBlock { Text = name }
        }
    };

    private void AlignButton_OnClick(object sender, RoutedEventArgs e) => OpenAlignMenu(AlignButton);

    private void OpenAlignMenu(Button target)
    {
        var align = EditorTextBox.CaretFormat.Align;
        OpenMenu(target,
        [
            Entry("Sola hizala", LineAlign.Left, "Ctrl + L"), Entry("Ortala", LineAlign.Center, "Ctrl + E"),
            Entry("Sağa hizala", LineAlign.Right, "Ctrl + R"), Entry("İki yana yasla", LineAlign.Justify, "Ctrl + J")
        ]);
        MenuEntry Entry(string text, LineAlign value, string gesture) => new(text, () => Run("Align:" + value), gesture, align == value);
    }

    private void PrintButton_OnClick(object sender, RoutedEventArgs e) => OpenMenu(PrintNoteButton,
    [
        new("Yazıcıdan yazdır…", () => _vm?.PrintCommand.Execute(false), _vm?.Shortcuts.GetLabel("note-print") ?? string.Empty),
        new("PDF olarak kaydet…", () => _vm?.PrintCommand.Execute(true))
    ]);

    private void MoreButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_vm is not { } vm) return;
        var format = EditorTextBox.CaretFormat;
        var entries = new List<MenuEntry?>();
        if (vm.ShowFormattingToolbar)
        {
            if (IsCompactToolbar)
            {
                entries.Add(new("Üstü çizili", () => Run("Strike"), Gesture("strike"), format.Strike));
                entries.Add(new("Bağlantı…", OpenLinkPopup, Gesture("insert-link")));
            }
            if (!IsWideToolbar)
            {
                entries.Add(new("Alıntı", () => Run("Quote"), Gesture("quote"), format.IsQuote));
                entries.Add(new("Kod", () => Run("Code"), Gesture("code"), format.IsCode));
                entries.Add(new("Hizalama…", () => OpenAlignMenu(MoreButton)));
                entries.Add(new("Girintiyi artır", () => Run("Indent"), "Tab"));
                entries.Add(new("Girintiyi azalt", () => Run("Outdent"), "Shift + Tab"));
            }
            entries.Add(new("Ayırıcı çizgi", () => Run("Rule")));
            entries.Add(new("Biçimi temizle", () => Run("ClearFormat"), Gesture("clear-format")));
            entries.Add(null);
            entries.Add(new("Bul…", () => OpenFind(false), Gesture("find")));
            entries.Add(new("Bul ve değiştir…", () => OpenFind(true), Gesture("replace")));
            entries.Add(new("Yazım denetimi", () => vm.ToggleSpellCheckCommand.Execute(null), IsChecked: vm.IsSpellCheckEnabled));
            entries.Add(null);
            entries.Add(new("Şablon olarak kaydet…", () => vm.RequestSaveAsTemplateCommand.Execute(null)));
        }
        entries.Add(new("Notu çoğalt", () => vm.DuplicateNoteCommand.Execute(null), Gesture("note-duplicate"), IsEnabled: vm.IsEditable));
        entries.Add(new(vm.IsNoteLocked ? "Kilidi kaldır…" : "Notu kilitle…", () => vm.ToggleLockCommand.Execute(null), Gesture("note-lock"), IsEnabled: vm.IsEditable));
        entries.Add(new(vm.IsArchived ? "Arşivden çıkar" : "Arşivle", () => vm.ToggleArchiveCommand.Execute(null), Gesture("note-archive"), IsEnabled: vm.CanEditActiveContent));
        OpenMenu(MoreButton, entries);

        string Gesture(string id) => vm.Shortcuts.GetLabel(id);
        void OpenFind(bool replace)
        {
            vm.OpenFind(replace);
            FocusFindBox();
        }
    }

    private void Run(string token) => _vm?.InsertSnippetCommand.Execute(token);

    private void OpenMenu(Button target, IEnumerable<MenuEntry?> entries)
    {
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("GlassContextMenuStyle"),
            PlacementTarget = target,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 3
        };
        foreach (var entry in entries)
        {
            if (entry is null)
            {
                menu.Items.Add(new Separator());
                continue;
            }
            var row = new DockPanel { MinWidth = 120 };
            var check = new TextBlock { Text = entry.IsChecked ? "✓" : string.Empty, Width = 16, VerticalAlignment = VerticalAlignment.Center };
            var gesture = new TextBlock { Text = entry.Gesture, FontSize = 11, Opacity = 0.6, Margin = new Thickness(22, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(gesture, Dock.Right);
            row.Children.Add(check);
            row.Children.Add(gesture);
            row.Children.Add(entry.Sample ?? new TextBlock { Text = entry.Text, VerticalAlignment = VerticalAlignment.Center });
            var item = new MenuItem { Header = row, IsEnabled = entry.IsEnabled, Opacity = entry.IsEnabled ? 1 : 0.45, Padding = new Thickness(6, 4, 8, 4) };
            System.Windows.Automation.AutomationProperties.SetName(item, entry.Text);
            item.Click += (_, _) => entry.Run();
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    // --- Links

    private void LinkButton_OnClick(object sender, RoutedEventArgs e) => OpenLinkPopup();

    private void OpenLinkPopup()
    {
        if (_vm is null || !_vm.CanEditActiveContent) return;
        var (text, url) = EditorTextBox.CurrentLink();
        LinkTextBox.Text = text;
        LinkUrlBox.Text = url;
        LinkErrorText.Visibility = Visibility.Collapsed;
        RemoveLinkButton.Visibility = url.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlaceAtCaret(LinkPopup);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            LinkPopup.IsOpen = true;
            var box = text.Length > 0 ? LinkUrlBox : LinkTextBox;
            box.Focus();
            box.SelectAll();
        });
    }

    private void LinkBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ApplyLink_OnClick(sender, e);
        else if (e.Key == Key.Escape) CloseLinkPopup();
        else return;
        e.Handled = true;
    }

    private void ApplyLink_OnClick(object sender, RoutedEventArgs e)
    {
        if (NormalizeLink(LinkUrlBox.Text) is not { } url)
        {
            LinkErrorText.Visibility = Visibility.Visible;
            LinkUrlBox.Focus();
            return;
        }
        var text = LinkTextBox.Text.Trim();
        CloseLinkPopup();
        EditorTextBox.SetLink(url, text);
    }

    private void RemoveLink_OnClick(object sender, RoutedEventArgs e)
    {
        CloseLinkPopup();
        EditorTextBox.SetLink(string.Empty, string.Empty);
    }

    private void CloseLinkPopup()
    {
        LinkPopup.IsOpen = false;
        EditorTextBox.Focus();
    }

    /// <summary>Yazılan adresi açılabilir hâle getirir; yalnızca web ve e-posta adreslerini kabul eder.</summary>
    internal static string? NormalizeLink(string input)
    {
        var text = input.Trim().Replace(" ", "%20");
        if (text.Length == 0) return null;
        if (!text.Contains("://") && !text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            if (text.Contains(':') && !System.Text.RegularExpressions.Regex.IsMatch(text, @"^[^/:]+:\d+(/|$)")) return null;
            text = text.Contains('@') && !text.Contains('/') ? "mailto:" + text : "https://" + text;
        }
        return IsOpenable(text) ? text : null;
    }

    private static bool IsOpenable(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeMailto || ((uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.Host.Contains('.') | uri.IsLoopback));

    private void OpenLink(string target)
    {
        if (target.StartsWith("[[", StringComparison.Ordinal))
        {
            _vm?.NavigateWikiLinkCommand.Execute(target[2..^2].Trim());
            return;
        }
        // A note can come from an imported file, so nothing but web and mail addresses may be started.
        if (!IsOpenable(target))
        {
            _vm?.ShowWarningMessage?.Invoke("Bu bağlantı açılamıyor. Yalnızca web ve e-posta adresleri açılır.");
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            AppLogger.LogError("NoteEditorView.OpenLink", ex);
            _vm?.ShowWarningMessage?.Invoke($"Bağlantı açılamadı: {ex.Message}");
        }
    }

    // --- Printing

    private async void OnPrintRequested(object? sender, bool asPdf)
    {
        if (_vm?.CreatePrintableNote() is not { } note || !IsVisible) return;
        try
        {
            if (!asPdf)
            {
                NotePrinter.Print(note, _vm.EditorFontFamily);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "PDF Olarak Kaydet",
                Filter = "PDF dosyası (*.pdf)|*.pdf",
                DefaultExt = ".pdf",
                FileName = SafeFileName(note.Title)
            };
            if (dialog.ShowDialog() != true) return;
            await NotePrinter.SavePdfAsync(dialog.FileName, [note], _vm.EditorFontFamily, note.Title);
            if (MessageBox.Show("PDF kaydedildi. Şimdi açılsın mı?", "Notum", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            AppLogger.LogError("NoteEditorView.Print", ex);
            _vm?.ShowWarningMessage?.Invoke(asPdf ? $"PDF kaydedilemedi: {ex.Message}" : $"Not yazdırılamadı: {ex.Message}");
        }
    }

    internal static string SafeFileName(string title)
    {
        var name = string.Concat(title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)).Trim(' ', '.');
        return name.Length == 0 ? "Not" : name.Length > 80 ? name[..80].TrimEnd() : name;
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
