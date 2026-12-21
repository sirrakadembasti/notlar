using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Notum.App.Data;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views.Dialogs;

namespace Notum.App;

public partial class MainWindow : Window
{
    private const string SettingWindowWidth = "WindowWidth";
    private const string SettingWindowHeight = "WindowHeight";
    private const string SettingWindowLeft = "WindowLeft";
    private const string SettingWindowTop = "WindowTop";
    private const string SettingWindowState = "WindowState";
    private const string SettingSplitListWidth = "SplitListWidth";

    private readonly MainViewModel _viewModel;
    private readonly ISettingsRepository _settingsRepo;
    private readonly string _dbPath;
    private bool _closeFlushCompleted;
    private IntPtr _lastMonitorHandle;
    private HwndSource? _hwndSource;
    private EventHandler? _sidebarHeightChangedHandler;

    public Func<bool>? ShouldHideToTrayOnClose { get; set; }

    public MainWindow(MainViewModel viewModel, ISettingsRepository settingsRepo, string dbPath)
    {
        InitializeComponent();
        TryLoadWindowIcon();
        _viewModel = viewModel;
        _settingsRepo = settingsRepo;
        _dbPath = dbPath;
        DataContext = _viewModel;

        WireDialogHooks();
        Loaded += MainWindow_OnLoaded;
        Closing += MainWindow_OnClosing;
        Closed += MainWindow_OnClosed;
        StateChanged += MainWindow_OnStateChanged;
        LocationChanged += MainWindow_OnLocationChanged;
        _sidebarHeightChangedHandler = (_, _) => UpdateWindowSizeConstraints();
        LeftSidebar.RequiredHeightChanged += _sidebarHeightChangedHandler;
        WorkspaceView.SplitListWidthChanged += WorkspaceView_OnSplitListWidthChanged;
        _viewModel.PropertyChanged += ViewModel_OnPropertyChanged;
        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                _hwndSource = source;
                _hwndSource.AddHook(WindowProc);
            }
        };
    }

    private void MainWindow_OnClosed(object? sender, EventArgs e)
    {
        _viewModel.PropertyChanged -= ViewModel_OnPropertyChanged;
        WorkspaceView.SplitListWidthChanged -= WorkspaceView_OnSplitListWidthChanged;
        if (_sidebarHeightChangedHandler is not null)
        {
            LeftSidebar.RequiredHeightChanged -= _sidebarHeightChangedHandler;
            _sidebarHeightChangedHandler = null;
        }
        _hwndSource?.RemoveHook(WindowProc);
        _hwndSource = null;
    }

    private void TryLoadWindowIcon()
    {
        try
        {
            if (Icon is not null) return;
            var uri = new Uri("pack://application:,,,/Notum;component/Assets/notum.ico", UriKind.Absolute);
            var streamInfo = Application.GetResourceStream(uri);
            if (streamInfo is not null)
            {
                using var stream = streamInfo.Stream;
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault() ?? decoder.Frames[0];
                Icon = frame;
                return;
            }

            var diskPath = Path.Combine(AppContext.BaseDirectory, "Assets", "notum.ico");
            if (File.Exists(diskPath))
            {
                Icon = BitmapFrame.Create(new Uri(diskPath, UriKind.Absolute), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            }
        }
        catch
        {
            // Keep running safely if icon resource is unavailable in minimal test hosts.
        }
    }

    private void WireDialogHooks()
    {
        _viewModel.FocusEditorTitleRequested = () => WorkspaceView.FocusEditorTitle();
        _viewModel.ShowWarningMessage = msg => MessageBox.Show(this, msg, "Notum", MessageBoxButton.OK, MessageBoxImage.Warning);
        _viewModel.ConfirmAction = (title, msg) =>
        {
            var dlg = new ConfirmDialog(title, msg) { Owner = this };
            return dlg.ShowDialog() == true;
        };

        _viewModel.ShowNotebookDialog = (existing, existingNames) =>
        {
            var dlg = new NotebookDialog(existing, existingNames) { Owner = this };
            var ok = dlg.ShowDialog() == true;
            return Task.FromResult((ok, dlg.NotebookName, dlg.SelectedColorHex));
        };

        _viewModel.ShowReminderDialog = note =>
        {
            var dlg = new ReminderDialog(note) { Owner = this };
            var ok = dlg.ShowDialog() == true;
            return Task.FromResult((ok, dlg.ReminderTitle, dlg.RemindAt, dlg.Recurrence));
        };

        _viewModel.ShowSettingsDialogWithTab = async tabIndex =>
        {
            var settingsVm = new SettingsViewModel(
                _settingsRepo,
                _viewModel.ThemeRepository,
                _viewModel.NotebookRepository,
                _viewModel.TagRepository,
                _dbPath,
                async () =>
                {
                    await _viewModel.LoadSettingsAsync();
                    await _viewModel.RefreshAllAsync(reloadEditor: false);
                },
                _viewModel.BackupService,
                _viewModel.ExportService,
                _viewModel.MarkdownImportService,
                _viewModel.Workspace.Editor.CurrentNote ?? _viewModel.Workspace.SelectedNote,
                () => _viewModel.LockDashboard())
            {
                SelectedTabIndex = tabIndex
            };
            var dlg = new SettingsDialog(settingsVm) { Owner = this };
            dlg.ShowDialog();
            await _viewModel.LoadSettingsAsync();
            await _viewModel.RefreshAllAsync(reloadEditor: false);
        };

        _viewModel.ShowExportDialog = () => _viewModel.ShowSettingsDialogWithTab(4);
        _viewModel.ShowSettingsDialog = () => _viewModel.ShowSettingsDialogWithTab(0);

        _viewModel.ShowTemplatePickerDialog = () =>
        {
            if (_viewModel.TemplateRepository is null)
            {
                return Task.FromResult<Models.NoteTemplate?>(null);
            }
            var dlg = new TemplatePickerDialog(_viewModel.TemplateRepository) { Owner = this };
            return Task.FromResult(dlg.ShowDialog() == true ? dlg.SelectedTemplate : null);
        };

        _viewModel.Workspace.Editor.RequestPasswordInput = (title, confirm) =>
        {
            var dlg = new PasswordDialog(title, confirm) { Owner = this };
            return dlg.ShowDialog() == true ? dlg.EnteredPassword : null;
        };

        _viewModel.Workspace.Editor.RequestPasswordWithHintInput = (title, confirm, existingHint) =>
        {
            var dlg = new PasswordDialog(title, confirm, existingHint) { Owner = this };
            return dlg.ShowDialog() == true ? (dlg.EnteredPassword, dlg.EnteredHint) : null;
        };

        _viewModel.ShowBulkExportSavePath = () =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Markdown Dosyası (*.md)|*.md",
                FileName = $"Notum_Secili_Notlar_{DateTime.Now:yyyyMMdd}"
            };
            return dlg.ShowDialog(this) == true ? dlg.FileName : null;
        };
    }

    private async void MainWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.InitializeAsync();
            UpdateLayout();
            UpdateWindowSizeConstraints();
            await RestoreWindowStateAsync();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("MainWindow.OnLoaded", ex);
            MessageBox.Show(this, $"Uygulama verileri yüklenirken bir hata oluştu: {ex.Message}", "Notum", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void MainWindow_OnClosing(object? sender, CancelEventArgs e)
    {
        if (ShouldHideToTrayOnClose?.Invoke() == true)
        {
            e.Cancel = true;
            bool isInteractive = Left > -10000 && Top > -10000;
            Hide();
            _ = AppLogger.RunSafeAsync(async () =>
            {
                if (isInteractive)
                {
                    await SaveWindowStateAsync();
                }
                await _viewModel.OnClosingAsync();
            }, "MainWindow.HideToTrayFlush");
            return;
        }

        bool isInteractiveWindow = Left > -10000 && Top > -10000;
        if (_closeFlushCompleted || (!_viewModel.HasPendingAutoSave && !isInteractiveWindow))
        {
            return;
        }

        e.Cancel = true;
        try
        {
            if (isInteractiveWindow)
            {
                await SaveWindowStateAsync();
            }
            await _viewModel.OnClosingAsync();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("MainWindow.OnClosing", ex);
        }
        finally
        {
            _closeFlushCompleted = true;
            _ = Dispatcher.BeginInvoke(Close);
        }
    }

    private void MainWindow_OnLocationChanged(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        IntPtr monitor = MonitorFromWindow(hwnd, 0x00000002);
        if (monitor != IntPtr.Zero && monitor != _lastMonitorHandle)
        {
            _lastMonitorHandle = monitor;
            UpdateWindowSizeConstraints();
        }
    }

    private void WorkspaceView_OnSplitListWidthChanged(object? sender, double width)
    {
        _ = AppLogger.RunSafeAsync(
            () => _settingsRepo.SetAsync(SettingSplitListWidth, width.ToString("F0", CultureInfo.InvariantCulture)),
            "MainWindow.SaveSplitListWidth");
    }

    public async Task RestoreWindowStateAsync()
    {
        var all = await _settingsRepo.GetAllAsync();

        if (double.TryParse(all.GetValueOrDefault(SettingSplitListWidth), NumberStyles.Float, CultureInfo.InvariantCulture, out var savedSplitWidth)
            && savedSplitWidth > 0)
        {
            WorkspaceView.SetSavedSplitListWidth(savedSplitWidth);
        }

        // Preserve off-screen coordinates explicitly used by automated UI test hosts
        if (Left <= -10000 || Top <= -10000)
        {
            return;
        }

        var workRect = GetActiveMonitorWorkAreaRectDips();
        var normalMaxW = CalculateNormalMaxWidth(workRect.Width);

        if (double.TryParse(all.GetValueOrDefault(SettingWindowWidth), NumberStyles.Float, CultureInfo.InvariantCulture, out var savedW)
            && savedW > 0)
        {
            Width = Math.Clamp(savedW, MinWidth, normalMaxW);
        }

        if (double.TryParse(all.GetValueOrDefault(SettingWindowHeight), NumberStyles.Float, CultureInfo.InvariantCulture, out var savedH)
            && savedH > 0)
        {
            Height = Math.Clamp(savedH, MinHeight, Math.Max(MinHeight, workRect.Height));
        }

        if (double.TryParse(all.GetValueOrDefault(SettingWindowLeft), NumberStyles.Float, CultureInfo.InvariantCulture, out var savedLeft)
            && double.TryParse(all.GetValueOrDefault(SettingWindowTop), NumberStyles.Float, CultureInfo.InvariantCulture, out var savedTop))
        {
            double virtualLeft = SystemParameters.VirtualScreenLeft;
            double virtualTop = SystemParameters.VirtualScreenTop;
            double virtualRight = virtualLeft + Math.Max(SystemParameters.VirtualScreenWidth, workRect.Width);
            double virtualBottom = virtualTop + Math.Max(SystemParameters.VirtualScreenHeight, workRect.Height);

            double clampedLeft = Math.Clamp(savedLeft, virtualLeft, Math.Max(virtualLeft, virtualRight - Width));
            double clampedTop = Math.Clamp(savedTop, virtualTop, Math.Max(virtualTop, virtualBottom - Height));
            Left = clampedLeft;
            Top = clampedTop;
            UpdateWindowSizeConstraints();
        }

        if (string.Equals(all.GetValueOrDefault(SettingWindowState), nameof(WindowState.Maximized), StringComparison.OrdinalIgnoreCase))
        {
            MaxWidth = double.PositiveInfinity;
            WindowState = WindowState.Maximized;
        }
    }

    public async Task SaveWindowStateAsync()
    {
        var bounds = WindowState == WindowState.Maximized && !RestoreBounds.IsEmpty
            ? RestoreBounds
            : new Rect(Left, Top, Width, Height);

        if (bounds.Width > 0 && !double.IsNaN(bounds.Width) && !double.IsInfinity(bounds.Width))
        {
            await _settingsRepo.SetAsync(SettingWindowWidth, bounds.Width.ToString("F0", CultureInfo.InvariantCulture));
        }
        if (bounds.Height > 0 && !double.IsNaN(bounds.Height) && !double.IsInfinity(bounds.Height))
        {
            await _settingsRepo.SetAsync(SettingWindowHeight, bounds.Height.ToString("F0", CultureInfo.InvariantCulture));
        }
        if (!double.IsNaN(bounds.Left) && !double.IsInfinity(bounds.Left) && bounds.Left > -10000)
        {
            await _settingsRepo.SetAsync(SettingWindowLeft, bounds.Left.ToString("F0", CultureInfo.InvariantCulture));
        }
        if (!double.IsNaN(bounds.Top) && !double.IsInfinity(bounds.Top) && bounds.Top > -10000)
        {
            await _settingsRepo.SetAsync(SettingWindowTop, bounds.Top.ToString("F0", CultureInfo.InvariantCulture));
        }

        var stateToSave = WindowState == WindowState.Maximized ? nameof(WindowState.Maximized) : nameof(WindowState.Normal);
        await _settingsRepo.SetAsync(SettingWindowState, stateToSave);

        if (WorkspaceView.UserSplitListWidth is { } splitWidth and > 0)
        {
            await _settingsRepo.SetAsync(SettingSplitListWidth, splitWidth.ToString("F0", CultureInfo.InvariantCulture));
        }
    }

    private void MainWindow_OnStateChanged(object? sender, EventArgs e)
    {
        WindowOuterBorder.CornerRadius = WindowState == WindowState.Maximized
            ? new CornerRadius(0)
            : new CornerRadius(16);
        UpdateWindowSizeConstraints();
    }

    public static (double Width, double Height) GetCurrentWorkAreaDips()
    {
        var work = SystemParameters.WorkArea;
        double w = work.Width > 0 ? work.Width : 1280;
        double h = work.Height > 0 ? work.Height : 850;
        return (w, h);
    }

    public Rect GetActiveMonitorWorkAreaRectDips()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            IntPtr monitor = MonitorFromWindow(hwnd, 0x00000002);
            if (monitor != IntPtr.Zero)
            {
                _lastMonitorHandle = monitor;
                var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(monitor, ref monitorInfo))
                {
                    var dpi = VisualTreeHelper.GetDpi(this);
                    double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                    double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                    var rc = monitorInfo.rcWork;
                    double w = Math.Max(1, (rc.Right - rc.Left) / scaleX);
                    double h = Math.Max(1, (rc.Bottom - rc.Top) / scaleY);
                    return new Rect(rc.Left / scaleX, rc.Top / scaleY, w, h);
                }
            }
        }

        var fallback = SystemParameters.WorkArea;
        return fallback.Width > 0 && fallback.Height > 0
            ? fallback
            : new Rect(0, 0, 1280, 850);
    }

    public (double Width, double Height) GetActiveMonitorWorkAreaDips()
    {
        var rect = GetActiveMonitorWorkAreaRectDips();
        return (rect.Width, rect.Height);
    }

    public double CalculateNormalMaxWidth(double workAreaWidth) =>
        Math.Max(MinWidth, Math.Floor(workAreaWidth * 0.90));

    public void UpdateWindowSizeConstraints()
    {
        var (workW, workH) = GetActiveMonitorWorkAreaDips();

        double targetMinWidth = Math.Min(1080.0, Math.Max(960.0, workW - 40));
        if (Math.Abs(MinWidth - targetMinWidth) > 0.5)
        {
            MinWidth = targetMinWidth;
        }

        double normalMaxWidth = CalculateNormalMaxWidth(workW);

        double requiredHeight = Math.Ceiling(52 + 2 + LeftSidebar.CalculateMinimumNoScrollHeight());
        double maxAllowedMinHeight = Math.Min(Math.Max(560, workH - 16), Math.Max(740, Math.Floor(workH * 0.80)));
        double targetMinHeight = Math.Min(Math.Max(650, requiredHeight), maxAllowedMinHeight);

        if (Math.Abs(MinHeight - targetMinHeight) > 0.5)
        {
            MinHeight = targetMinHeight;
        }

        if (WindowState == WindowState.Maximized)
        {
            MaxWidth = double.PositiveInfinity;
        }
        else
        {
            MaxWidth = normalMaxWidth;
            if (Width < targetMinWidth)
            {
                Width = targetMinWidth;
            }
            if (Width > normalMaxWidth)
            {
                Width = normalMaxWidth;
            }
            if (Height < targetMinHeight)
            {
                Height = targetMinHeight;
            }
            if (Height > workH)
            {
                Height = Math.Max(targetMinHeight, workH - 12);
            }
        }
    }

    private void TitleBar_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
        }
        else if (e.LeftButton == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // Ignore transient drag state failures when mouse button was already released.
            }
        }
    }

    private void Minimize_OnClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void ViewModel_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsDashboardLocked) && _viewModel.IsDashboardLocked)
        {
            _ = Dispatcher.BeginInvoke(() =>
            {
                DashboardUnlockPasswordBox.Clear();
                DashboardUnlockPasswordBox.Focus();
            });
        }
    }

    private void UnlockDashboard_OnClick(object sender, RoutedEventArgs e) => AttemptDashboardUnlock();

    private void DashboardUnlockPasswordBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AttemptDashboardUnlock();
            e.Handled = true;
        }
    }

    private void AttemptDashboardUnlock()
    {
        var password = DashboardUnlockPasswordBox.Password;
        if (_viewModel.TryUnlockDashboard(password))
        {
            DashboardUnlockPasswordBox.Clear();
        }
        else
        {
            DashboardUnlockPasswordBox.Focus();
            DashboardUnlockPasswordBox.SelectAll();
        }
    }

    private void Maximize_OnClick(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_OnClick(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized)
        {
            WindowState = WindowState.Normal;
            UpdateWindowSizeConstraints();
        }
        else
        {
            MaxWidth = double.PositiveInfinity;
            WindowState = WindowState.Maximized;
        }
    }

    // Ensure frameless maximize respects Windows taskbar bounds and enforces normal-mode bounds
    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int wmGetMinMaxInfo = 0x0024;
        if (msg == wmGetMinMaxInfo)
        {
            WmGetMinMaxInfo(hwnd, lParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
    {
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        IntPtr monitor = MonitorFromWindow(hwnd, 0x00000002);
        if (monitor != IntPtr.Zero)
        {
            var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref monitorInfo))
            {
                var work = monitorInfo.rcWork;
                var full = monitorInfo.rcMonitor;
                mmi.ptMaxPosition.X = Math.Abs(work.Left - full.Left);
                mmi.ptMaxPosition.Y = Math.Abs(work.Top - full.Top);
                mmi.ptMaxSize.X = Math.Abs(work.Right - work.Left);
                mmi.ptMaxSize.Y = Math.Abs(work.Bottom - work.Top);
            }
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        mmi.ptMinTrackSize.X = Math.Max(1, (int)Math.Ceiling(MinWidth * dpi.DpiScaleX));
        mmi.ptMinTrackSize.Y = Math.Max(1, (int)Math.Ceiling(MinHeight * dpi.DpiScaleY));

        if (WindowState != WindowState.Maximized && !double.IsInfinity(MaxWidth))
        {
            mmi.ptMaxTrackSize.X = Math.Max(mmi.ptMinTrackSize.X, (int)Math.Round(MaxWidth * dpi.DpiScaleX));
        }

        Marshal.StructureToPtr(mmi, lParam, true);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}
