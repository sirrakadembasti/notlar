using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace Notum.App.Services;

public interface IAutoStartService
{
    bool IsEnabled();

    /// <summary>Returns false when Windows refused the change.</summary>
    bool SetEnabled(bool enabled);

    /// <summary>The shortcut the installer leaves next to the application; the user can also copy it by hand.</summary>
    string PreparedShortcutPath { get; }

    /// <summary>
    /// Puts the prepared shortcut on the clipboard and opens the Startup folder, so that the user only has to paste it.
    /// </summary>
    bool PrepareManualAdd();
}

/// <summary>
/// Starts Notum when the user signs in. Neither way needs administrator rights: a shortcut in the user's own Startup folder,
/// and the user's Run registry key only where that folder cannot be written. The installer (kurulum/Notum.iss) uses the same names.
/// </summary>
public sealed class AutoStartService : IAutoStartService
{
    public const string StartupArgument = "--baslangic";
    private const string ValueName = "Notum";
    private const string ShortcutName = "Notum.lnk";
    private const string WindowsKey = @"Software\Microsoft\Windows\CurrentVersion";

    private readonly string _exePath;
    private readonly string _shortcutPath;
    private readonly string _runKey;
    private readonly string _approvedKey;
    private readonly Action<string> _openFolder;

    public AutoStartService()
        : this(Environment.ProcessPath ?? string.Empty, Environment.GetFolderPath(Environment.SpecialFolder.Startup), WindowsKey)
    {
    }

    internal AutoStartService(string exePath, string startupFolder, string registryRoot, Action<string>? openFolder = null)
    {
        _exePath = exePath;
        _shortcutPath = Path.Combine(startupFolder, ShortcutName);
        _runKey = registryRoot + @"\Run";
        _openFolder = openFolder ?? (folder => Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose());
        _approvedKey = registryRoot + @"\Explorer\StartupApproved";
    }

    public bool IsEnabled() =>
        (File.Exists(_shortcutPath) && !IsTurnedOffInWindows("StartupFolder", ShortcutName))
        || (HasRunValue() && !IsTurnedOffInWindows("Run", ValueName));

    public bool SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            TryDo(() => { if (File.Exists(_shortcutPath)) File.Delete(_shortcutPath); });
            TryDo(() => DeleteValue(_runKey, ValueName));
            return !IsEnabled();
        }

        // The user asks for it here, so an earlier "off" in Task Manager no longer applies.
        TryDo(() => DeleteValue(_approvedKey + @"\StartupFolder", ShortcutName));
        TryDo(() => DeleteValue(_approvedKey + @"\Run", ValueName));
        // An existing entry stays: security software may refuse to let the application add it again.
        if (!File.Exists(_shortcutPath) && !HasRunValue())
        {
            TryDo(AddShortcut);
            if (!File.Exists(_shortcutPath)) TryDo(WriteRunValue);
        }
        return IsEnabled();
    }

    public string PreparedShortcutPath => Path.Combine(Path.GetDirectoryName(_exePath) ?? string.Empty, "Baslangic", ShortcutName);

    public bool PrepareManualAdd()
    {
        if (!File.Exists(PreparedShortcutPath)) return false;
        try
        {
            Clipboard.SetFileDropList([PreparedShortcutPath]);
            var folder = Path.GetDirectoryName(_shortcutPath)!;
            Directory.CreateDirectory(folder);
            _openFolder(folder);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ExternalException)
        {
            AppLogger.LogError("AutoStartService.PrepareManualAdd", ex);
            return false;
        }
    }

    private void AddShortcut()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_shortcutPath)!);
        if (File.Exists(PreparedShortcutPath))
        {
            File.Copy(PreparedShortcutPath, _shortcutPath, overwrite: true);
            return;
        }

        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(_exePath);
            link.SetArguments(StartupArgument);
            link.SetWorkingDirectory(Path.GetDirectoryName(_exePath) ?? string.Empty);
            ((IPersistFile)link).Save(_shortcutPath, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    private void WriteRunValue()
    {
        using var key = Registry.CurrentUser.CreateSubKey(_runKey);
        key.SetValue(ValueName, $"\"{_exePath}\" {StartupArgument}");
    }

    private bool HasRunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_runKey);
        return key?.GetValue(ValueName) is string;
    }

    /// <summary>Task Manager and Windows Settings keep the entry and mark it as off with an odd first byte.</summary>
    private bool IsTurnedOffInWindows(string kind, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey($@"{_approvedKey}\{kind}");
        return key?.GetValue(name) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
    }

    private static void DeleteValue(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    private static void TryDo(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or COMException)
        {
            AppLogger.LogError("AutoStartService", ex);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    internal class ShellLink;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    internal interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int size, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
