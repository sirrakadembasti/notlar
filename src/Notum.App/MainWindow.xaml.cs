using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Notum.App.Data;
using Notum.App.Services;
using Notum.App.ViewModels;
using Notum.App.Views.Dialogs;

namespace Notum.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly ISettingsRepository _settingsRepo;
    private readonly string _dbPath;
    private bool _closeFlushCompleted;

    public MainWindow(MainViewModel viewModel, ISettingsRepository settingsRepo, string dbPath)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _settingsRepo = settingsRepo;
        _dbPath = dbPath;
        DataContext = _viewModel;

        WireDialogHooks();
        Loaded += MainWindow_OnLoaded;
        Closing += MainWindow_OnClosing;
        StateChanged += MainWindow_OnStateChanged;
        LeftSidebar.RequiredHeightChanged += (_, _) => UpdateWindowSizeConstraints();
        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                source.AddHook(WindowProc);
            }
        };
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
            return Task.FromResult((ok, dlg.ReminderTitle, dlg.RemindAt));
        };

        _viewModel.ShowExportDialog = () =>
        {
            var dlg = new ExportDialog(
                _viewModel.ExportService,
                _viewModel.Workspace.Editor.CurrentNote ?? _viewModel.Workspace.SelectedNote,
                () => _viewModel.RefreshAllAsync())
            { Owner = this };
            dlg.ShowDialog();
            return Task.CompletedTask;
        };

        _viewModel.ShowSettingsDialog = async () =>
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
                });
            var dlg = new SettingsDialog(settingsVm) { Owner = this };
            dlg.ShowDialog();
            await _viewModel.LoadSettingsAsync();
            await _viewModel.RefreshAllAsync(reloadEditor: false);
        };
    }

    private async void MainWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.InitializeAsync();
            UpdateLayout();
            UpdateWindowSizeConstraints();
        }
        catch (Exception ex)
        {
            AppLogger.LogError("MainWindow.OnLoaded", ex);
            MessageBox.Show(this, $"Uygulama verileri yüklenirken bir hata oluştu: {ex.Message}", "Notum", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void MainWindow_OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closeFlushCompleted || !_viewModel.HasPendingAutoSave)
        {
            return;
        }

        e.Cancel = true;
        try
        {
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

    public double CalculateNormalMaxWidth(double workAreaWidth) =>
        Math.Max(MinWidth, Math.Min(1280.0, Math.Floor(workAreaWidth * 0.78)));

    public void UpdateWindowSizeConstraints()
    {
        var (workW, workH) = GetCurrentWorkAreaDips();

        double targetMinWidth = Math.Min(1080.0, Math.Max(960.0, workW - 40));
        if (Math.Abs(MinWidth - targetMinWidth) > 0.5)
        {
            MinWidth = targetMinWidth;
        }

        double normalMaxWidth = CalculateNormalMaxWidth(workW);

        double requiredHeight = Math.Ceiling(52 + 2 + LeftSidebar.CalculateMinimumNoScrollHeight());
        double maxAllowedMinHeight = Math.Max(560, workH - 16);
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
            DragMove();
        }
    }

    private void Minimize_OnClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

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
