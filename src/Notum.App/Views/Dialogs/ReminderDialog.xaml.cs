using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Views.Dialogs;

public partial class ReminderDialog : Window
{
    private static readonly CultureInfo TrCulture = new("tr-TR");
    private DateTime _displayMonth;
    private DateTime _selectedDate;
    private int _selectedHour;
    private int _selectedMinute;
    private bool _suppressTimeEvent;

    public string ReminderTitle => TitleBox.Text.Trim();
    public DateTime RemindAt { get; private set; }
    public string Recurrence => (RecurrenceCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "None";

    public ReminderDialog(Note note)
    {
        InitializeComponent();
        TitleBox.Text = CollectionLimits.Shorten(note.Title, CollectionLimits.MaxNameLength);

        var initial = DateTime.Now.AddHours(1);
        _selectedDate = initial.Date;
        _displayMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);
        _selectedHour = initial.Hour;
        _selectedMinute = initial.Minute;
        RemindAt = _selectedDate.AddHours(_selectedHour).AddMinutes(_selectedMinute);

        PopulateTimeCombos();
        RenderCalendar();
        UpdateSummary();

        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        };
    }

    private void PopulateTimeCombos()
    {
        _suppressTimeEvent = true;
        HourCombo.ItemsSource = Enumerable.Range(0, 24).Select(h => h.ToString("00")).ToList();
        MinuteCombo.ItemsSource = Enumerable.Range(0, 60).Select(m => m.ToString("00")).ToList();
        HourCombo.SelectedIndex = _selectedHour;
        MinuteCombo.SelectedIndex = _selectedMinute;
        _suppressTimeEvent = false;
    }

    private void RenderCalendar()
    {
        MonthTitleText.Text = TrCulture.TextInfo.ToTitleCase(_displayMonth.ToString("MMMM yyyy", TrCulture));
        CalendarGrid.Children.Clear();

        int offset = ((int)_displayMonth.DayOfWeek + 6) % 7;
        var gridStart = _displayMonth.AddDays(-offset);
        var today = DateTime.Today;

        for (int i = 0; i < 42; i++)
        {
            var day = gridStart.AddDays(i);
            bool inMonth = day.Month == _displayMonth.Month && day.Year == _displayMonth.Year;
            bool isSelected = day.Date == _selectedDate.Date;
            bool isToday = day.Date == today;

            var btn = new Button
            {
                Content = day.Day.ToString(CultureInfo.InvariantCulture),
                Margin = new Thickness(1.5),
                Padding = new Thickness(0, 5, 0, 5),
                FontSize = 11.5,
                Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = inMonth ? 1.0 : 0.35,
                Foreground = (Brush)FindResource("TextPrimaryBrush"),
                Background = isSelected
                    ? (Brush)FindResource("AccentBlueBgBrush")
                    : isToday
                        ? (Brush)FindResource("GlassFillBrush")
                        : Brushes.Transparent,
                BorderThickness = new Thickness(1),
                BorderBrush = isSelected
                    ? (Brush)FindResource("AccentBlueLightBrush")
                    : isToday
                        ? (Brush)FindResource("AccentBlueBorderBrush")
                        : Brushes.Transparent
            };

            var template = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            bd.SetValue(Border.PaddingProperty, new Thickness(0, 5, 0, 5));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            bd.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            template.VisualTree = bd;
            btn.Template = template;

            btn.Click += (_, _) =>
            {
                _selectedDate = day.Date;
                if (day.Month != _displayMonth.Month || day.Year != _displayMonth.Year)
                {
                    _displayMonth = new DateTime(day.Year, day.Month, 1);
                }
                RenderCalendar();
                UpdateSummary();
            };

            CalendarGrid.Children.Add(btn);
        }
    }

    private void ApplyDateTime(DateTime target)
    {
        _selectedDate = target.Date;
        _displayMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);
        _selectedHour = target.Hour;
        _selectedMinute = target.Minute;

        _suppressTimeEvent = true;
        HourCombo.SelectedIndex = _selectedHour;
        MinuteCombo.SelectedIndex = _selectedMinute;
        _suppressTimeEvent = false;

        RenderCalendar();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        RemindAt = _selectedDate.Date.AddHours(_selectedHour).AddMinutes(_selectedMinute);
        var formatted = TrCulture.TextInfo.ToTitleCase(RemindAt.ToString("d MMMM yyyy dddd • HH:mm", TrCulture));
        if (RemindAt <= DateTime.Now)
        {
            SummaryText.Text = $"{formatted} (Geçmiş bir zaman seçildi)";
        }
        else
        {
            SummaryText.Text = $"{formatted}";
            ErrorText.Visibility = Visibility.Collapsed;
        }
    }

    private void PrevMonth_OnClick(object sender, RoutedEventArgs e)
    {
        _displayMonth = _displayMonth.AddMonths(-1);
        RenderCalendar();
    }

    private void NextMonth_OnClick(object sender, RoutedEventArgs e)
    {
        _displayMonth = _displayMonth.AddMonths(1);
        RenderCalendar();
    }

    private void HourUp_OnClick(object sender, RoutedEventArgs e)
    {
        _selectedHour = (_selectedHour + 1) % 24;
        SyncCombosAndSummary();
    }

    private void HourDown_OnClick(object sender, RoutedEventArgs e)
    {
        _selectedHour = (_selectedHour + 23) % 24;
        SyncCombosAndSummary();
    }

    private void MinUp_OnClick(object sender, RoutedEventArgs e)
    {
        _selectedMinute = (_selectedMinute + 5) % 60;
        SyncCombosAndSummary();
    }

    private void MinDown_OnClick(object sender, RoutedEventArgs e)
    {
        _selectedMinute = (_selectedMinute + 55) % 60;
        SyncCombosAndSummary();
    }

    private void SyncCombosAndSummary()
    {
        _suppressTimeEvent = true;
        HourCombo.SelectedIndex = _selectedHour;
        MinuteCombo.SelectedIndex = _selectedMinute;
        _suppressTimeEvent = false;
        UpdateSummary();
    }

    private void TimeCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressTimeEvent) return;
        if (HourCombo.SelectedIndex >= 0) _selectedHour = HourCombo.SelectedIndex;
        if (MinuteCombo.SelectedIndex >= 0) _selectedMinute = MinuteCombo.SelectedIndex;
        UpdateSummary();
    }

    private void QuickTime_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string timeStr && TimeSpan.TryParse(timeStr, out var ts))
        {
            _selectedHour = ts.Hours;
            _selectedMinute = ts.Minutes;
            SyncCombosAndSummary();
        }
    }

    internal static DateTime ResolveTonightTarget(DateTime now)
    {
        var tonight = now.Date.AddHours(20);
        return tonight <= now ? tonight.AddDays(1) : tonight;
    }

    internal bool TryValidateForSave(DateTime now, out string? errorMessage)
    {
        if (string.IsNullOrWhiteSpace(TitleBox.Text))
        {
            errorMessage = "Lütfen hatırlatıcı başlığı girin.";
            return false;
        }

        RemindAt = _selectedDate.Date.AddHours(_selectedHour).AddMinutes(_selectedMinute);
        if (RemindAt <= now)
        {
            errorMessage = "Geçmiş bir tarih veya saat için hatırlatıcı oluşturulamaz. Lütfen ileri bir zaman seçin.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    private void Preset30Min_OnClick(object sender, RoutedEventArgs e) => ApplyDateTime(DateTime.Now.AddMinutes(30));
    private void Preset1Hour_OnClick(object sender, RoutedEventArgs e) => ApplyDateTime(DateTime.Now.AddHours(1));
    private void PresetTonight_OnClick(object sender, RoutedEventArgs e) => ApplyDateTime(ResolveTonightTarget(DateTime.Now));
    private void PresetTomorrow_OnClick(object sender, RoutedEventArgs e) => ApplyDateTime(DateTime.Today.AddDays(1).AddHours(9));
    private void PresetNextMonday_OnClick(object sender, RoutedEventArgs e)
    {
        int daysUntilMon = ((int)DayOfWeek.Monday - (int)DateTime.Today.DayOfWeek + 7) % 7;
        if (daysUntilMon == 0) daysUntilMon = 7;
        ApplyDateTime(DateTime.Today.AddDays(daysUntilMon).AddHours(9));
    }

    private void Save_OnClick(object sender, RoutedEventArgs e)
    {
        if (!TryValidateForSave(DateTime.Now, out var error))
        {
            ErrorText.Text = error!;
            ErrorText.Visibility = Visibility.Visible;
            if (string.IsNullOrWhiteSpace(TitleBox.Text))
            {
                TitleBox.Focus();
            }
            return;
        }

        DialogResult = true;
    }

    private void Cancel_OnClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Dialog_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        DialogDragHelper.TryDragMove(this, e);
}
