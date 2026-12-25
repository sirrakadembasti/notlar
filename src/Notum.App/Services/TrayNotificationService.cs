using System.Media;
using System.Runtime.InteropServices;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace Notum.App.Services;

public sealed class TrayNotificationService : ITrayNotificationService
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private WinForms.NotifyIcon? _notifyIcon;
    private WinForms.ContextMenuStrip? _contextMenu;
    private Drawing.Icon? _trayIcon;
    private long _lastReminderNoteId;
    private bool _disposed;

    public event EventHandler? OpenRequested;
    public event EventHandler? NewNoteRequested;
    public event EventHandler? ExitRequested;
    public event EventHandler<long>? ReminderClicked;

    public void Initialize()
    {
        if (_notifyIcon is not null || _disposed) return;

        _contextMenu = new WinForms.ContextMenuStrip();
        _contextMenu.Items.Add(L.T("Notum'u Aç"), null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        _contextMenu.Items.Add(L.T("Yeni Not"), null, (_, _) => NewNoteRequested?.Invoke(this, EventArgs.Empty));
        _contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        _contextMenu.Items.Add(L.T("Çıkış"), null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _trayIcon = CreateAppTrayIcon();
        _notifyIcon = new WinForms.NotifyIcon
        {
            Text = L.T("Notum — Yaz. Düzenle. Hatırla."),
            Icon = _trayIcon,
            ContextMenuStrip = _contextMenu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
        _notifyIcon.BalloonTipClicked += (_, _) =>
        {
            if (_lastReminderNoteId > 0)
            {
                ReminderClicked?.Invoke(this, _lastReminderNoteId);
            }
            else
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public void ShowReminderToast(string title, string body, long noteId)
    {
        _lastReminderNoteId = noteId;
        try { SystemSounds.Exclamation.Play(); } catch { }

        if (_notifyIcon is null) return;
        _notifyIcon.ShowBalloonTip(
            5000,
            string.IsNullOrWhiteSpace(title) ? L.T("Notum Hatırlatıcısı") : title,
            string.IsNullOrWhiteSpace(body) ? L.T("Zamanı gelen bir hatırlatıcınız var.") : body,
            WinForms.ToolTipIcon.Info);
    }

    private static Drawing.Icon CreateAppTrayIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Notum;component/Assets/notum.ico", UriKind.Absolute);
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo is not null)
            {
                using var stream = streamInfo.Stream;
                return new Drawing.Icon(stream);
            }
        }
        catch
        {
            // Fall back to runtime-rendered icon if WPF resource stream is unavailable.
        }

        using var bmp = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(54, 98, 232));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);
            using var pen = new Drawing.Pen(Drawing.Color.White, 2.5f);
            g.DrawLine(pen, 10, 22, 10, 10);
            g.DrawLine(pen, 10, 10, 22, 22);
            g.DrawLine(pen, 22, 22, 22, 10);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip = null;
            _notifyIcon.Icon = null;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
        _contextMenu?.Dispose();
        _contextMenu = null;
        _trayIcon?.Dispose();
        _trayIcon = null;
    }
}
