using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using Notum.App.Services;

namespace Notum.App.Views.Dialogs;

/// <summary>Notum'un önizlemeli yazdırma penceresi. Önizleme, yazıcıya gidecek sayfaların kendisidir.</summary>
public partial class PrintDialogWindow : Window
{
    private readonly PrintableNote _note;
    private readonly string _font;
    private readonly string? _lastPrinter;
    private readonly IPrinterService _printers;
    private readonly bool _ready;
    private PrinterSetup? _setup;
    private DocumentPaginator? _pages;
    private int _allPages, _page, _printerVersion;
    private double? _zoom; // null: the whole page fits in the window
    private bool _busy;

    public PrintDialogWindow(PrintableNote note, string fontFamily, string? lastPrinter, IPrinterService? printers = null)
    {
        _note = note;
        _font = fontFamily;
        _lastPrinter = lastPrinter;
        _printers = printers ?? new PrinterService();
        InitializeComponent();
        _ready = true;
        BuildPreview();
        UpdateButtons();
        Loaded += async (_, _) => await LoadPrintersAsync();
    }

    /// <summary>Son yazdırılan yazıcı; pencere bir dahaki sefere onunla açılır.</summary>
    public string? UsedPrinter { get; private set; }

    /// <summary>PDF kaydetme isteği; dosya seçimini ve açma sorusunu çağıran yapar.</summary>
    public Func<PrintSettings, Size, Task>? SavePdf { get; init; }

    internal PrintSettings Settings => new(
        OrientationCombo.SelectedIndex == 1,
        ColorCombo.SelectedIndex == 1,
        int.TryParse(CopiesBox.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int copies) ? copies : 0,
        PagesCombo.SelectedIndex == 1 ? PagesBox.Text : string.Empty);

    private Size PaperSize => _setup?.Paper ?? NotePrintDocument.A4;

    // --- Printers

    private async Task LoadPrintersAsync()
    {
        PrinterStatus.Text = L.T("Yazıcılar aranıyor…");
        try
        {
            var (names, preferred) = await _printers.ListAsync();
            PrinterCombo.ItemsSource = names;
            if (names.Count == 0)
            {
                PrinterStatus.Text = L.T("Bu bilgisayarda yazıcı bulunamadı. Notu PDF olarak kaydedebilirsiniz.");
                return;
            }
            PrinterCombo.SelectedItem = names.FirstOrDefault(n => n == _lastPrinter) ?? names.FirstOrDefault(n => n == preferred) ?? names[0];
        }
        catch (Exception ex)
        {
            AppLogger.LogError("PrintDialogWindow.LoadPrinters", ex);
            PrinterStatus.Text = L.T("Yazıcı listesi alınamadı. Windows yazdırma hizmeti kapalı olabilir. Notu PDF olarak kaydedebilirsiniz.");
        }
    }

    private async void PrinterCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PrinterCombo.SelectedItem is not string name) return;
        int version = ++_printerVersion;
        _setup = null;
        PrinterStatus.Text = L.T("Yazıcıya bağlanılıyor…");
        UpdateButtons();
        try
        {
            var setup = await _printers.GetSetupAsync(name);
            if (version != _printerVersion) return; // Another printer was chosen meanwhile.
            var before = PaperSize;
            _setup = setup;
            PrinterStatus.Text = string.Join(" ", new[] { setup.Warning, setup.SupportsColor ? null : L.T("Bu yazıcı renkli basmıyor.") }.OfType<string>());
            if (before != setup.Paper) BuildPreview();
        }
        catch (Exception ex)
        {
            if (version != _printerVersion) return;
            AppLogger.LogError("PrintDialogWindow.GetSetup", ex);
            PrinterStatus.Text = L.T("Yazıcıya ulaşılamadı. Açık ve bağlı olduğunu denetleyin ya da başka bir yazıcı seçin.");
        }
        UpdateButtons();
    }

    private void Properties_OnClick(object sender, RoutedEventArgs e)
    {
        if (_setup is null) return;
        try
        {
            var current = Settings;
            if (_printers.ShowProperties(new WindowInteropHelper(this).Handle, _setup, current with { Copies = Math.Max(1, current.Copies) }) is not { } result) return;
            _setup = result.Setup;
            OrientationCombo.SelectedIndex = result.Settings.Landscape ? 1 : 0;
            ColorCombo.SelectedIndex = result.Settings.Color ? 1 : 0;
            CopiesBox.Text = result.Settings.Copies.ToString(CultureInfo.InvariantCulture);
            BuildPreview();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("PrintDialogWindow.Properties", ex);
            StatusText.Text = L.T("Yazıcının ayar penceresi açılamadı.");
        }
    }

    // --- Preview

    private void Layout_OnChanged(object sender, SelectionChangedEventArgs e) => BuildPreview();

    private void BuildPreview()
    {
        if (!_ready) return;
        var settings = Settings;
        var all = NotePrinter.CreatePages([_note], _font, settings with { Pages = string.Empty }, PaperSize);
        _allPages = all.PageCount;
        ShowSelectedPages(all);
    }

    private void ShowSelectedPages(DocumentPaginator all)
    {
        if (PrintSettings.ParsePages(Settings.Pages, _allPages) is { } pages)
        {
            _pages = Settings.Pages.Length == 0 ? all : new SelectedPagesPaginator(all, pages);
            PagesHint.Text = L.T("Örneğin: 1-2, 5");
        }
        else
        {
            _pages = all; // The preview stays useful while a range is being typed.
            PagesHint.Text = L.F($"Bu notta 1 ile {_allPages} arasında sayfa var. Örneğin: 1-2, 5");
        }
        _page = Math.Clamp(_page, 0, Math.Max(0, _pages.PageCount - 1));
        PageView.PageNumber = 0;
        PageView.DocumentPaginator = _pages;
        PageView.PageNumber = _page;
        UpdateZoom();
        UpdateButtons();
    }

    private void GoTo(int page)
    {
        if (_pages is null || page < 0 || page >= _pages.PageCount) return;
        _page = page;
        PageView.PageNumber = page;
        PreviewScroll.ScrollToTop();
        UpdateButtons();
    }

    private void UpdateZoom()
    {
        var page = Settings.PageSize(PaperSize);
        double zoom = _zoom ?? FitZoom(page);
        Paper.Width = page.Width * zoom;
        Paper.Height = page.Height * zoom;
        ZoomText.Text = L.F($"%{zoom * 100:0}");
    }

    private double FitZoom(Size page)
    {
        const double margins = 32;
        double width = PreviewScroll.ActualWidth - margins, height = PreviewScroll.ActualHeight - margins;
        return width <= 0 || height <= 0 ? 0.4 : Math.Clamp(Math.Min(width / page.Width, height / page.Height), 0.1, 1.5);
    }

    private void ZoomBy(double factor)
    {
        _zoom = Math.Clamp((_zoom ?? FitZoom(Settings.PageSize(PaperSize))) * factor, 0.2, 3);
        UpdateZoom();
    }

    private void ZoomIn_OnClick(object sender, RoutedEventArgs e) => ZoomBy(1.25);
    private void ZoomOut_OnClick(object sender, RoutedEventArgs e) => ZoomBy(0.8);

    private void Fit_OnClick(object sender, RoutedEventArgs e)
    {
        _zoom = null;
        UpdateZoom();
    }

    private void Previous_OnClick(object sender, RoutedEventArgs e) => GoTo(_page - 1);
    private void Next_OnClick(object sender, RoutedEventArgs e) => GoTo(_page + 1);

    private void PreviewScroll_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_ready && _zoom is null) UpdateZoom();
    }

    private void PreviewScroll_OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            ZoomBy(e.Delta > 0 ? 1.1 : 1 / 1.1);
            e.Handled = true;
        }
        else if (PreviewScroll.ScrollableHeight < 1)
        {
            GoTo(_page + (e.Delta > 0 ? -1 : 1));
            e.Handled = true;
        }
    }

    // --- Pages and copies

    private void PagesCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        PagesBox.Visibility = PagesHint.Visibility = PagesCombo.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        BuildPreview();
        if (PagesCombo.SelectedIndex == 1) PagesBox.Focus();
    }

    private void PagesBox_OnTextChanged(object sender, TextChangedEventArgs e) => BuildPreview();

    private void CopiesBox_OnTextChanged(object sender, TextChangedEventArgs e) => UpdateButtons();
    private void CopiesDown_OnClick(object sender, RoutedEventArgs e) => ChangeCopies(-1);
    private void CopiesUp_OnClick(object sender, RoutedEventArgs e) => ChangeCopies(1);

    private void ChangeCopies(int by) =>
        CopiesBox.Text = Math.Clamp(Settings.Copies + by, 1, PrintSettings.MaxCopies).ToString(CultureInfo.InvariantCulture);

    private void UpdateButtons()
    {
        if (!_ready) return;
        var settings = Settings;
        bool hasPages = PrintSettings.ParsePages(settings.Pages, _allPages) is not null
            && !(PagesCombo.SelectedIndex == 1 && string.IsNullOrWhiteSpace(settings.Pages));
        int count = _pages?.PageCount ?? 0;
        PageText.Text = L.F($"Sayfa {_page + 1} / {count}");
        PreviousButton.IsEnabled = _page > 0;
        NextButton.IsEnabled = _page + 1 < count;
        PdfButton.IsEnabled = !_busy && hasPages;
        PrintButton.IsEnabled = !_busy && hasPages && _setup is not null && settings.Copies is >= 1 and <= PrintSettings.MaxCopies;
        PropertiesButton.IsEnabled = !_busy && _setup is not null;
    }

    // --- Actions

    private async void Print_OnClick(object sender, RoutedEventArgs e)
    {
        if (_setup is not { } setup || !PrintButton.IsEnabled) return;
        bool done = await RunAsync(L.T("Yazıcıya gönderiliyor…"), () => _printers.PrintAsync(setup, _note, _font, Settings), L.T("Not yazdırılamadı"));
        if (!done) return;
        UsedPrinter = setup.Name;
        Close();
    }

    private async void Pdf_OnClick(object sender, RoutedEventArgs e)
    {
        if (SavePdf is not null) await RunAsync(L.T("PDF hazırlanıyor…"), () => SavePdf(Settings, PaperSize), L.T("PDF kaydedilemedi"));
    }

    private async Task<bool> RunAsync(string status, Func<Task> work, string failure)
    {
        _busy = true;
        UpdateButtons();
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        StatusText.Text = status;
        try
        {
            await work();
            StatusText.Text = string.Empty;
            return true;
        }
        catch (PrintingCanceledException)
        {
            StatusText.Text = string.Empty; // For example the file dialog of a PDF printer was closed.
            return false;
        }
        catch (Exception ex)
        {
            AppLogger.LogError("PrintDialogWindow.Run", ex);
            StatusText.SetResourceReference(TextBlock.ForegroundProperty, "AccentRedLightBrush");
            StatusText.Text = $"{failure}: {ex.Message}";
            return false;
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private void Cancel_OnClick(object sender, RoutedEventArgs e) => Close();

    private void Window_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.PageDown) GoTo(_page + 1);
        else if (e.Key == Key.PageUp) GoTo(_page - 1);
        else return;
        e.Handled = true;
    }

    private void Dialog_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DialogDragHelper.TryDragMove(this, e);
}
