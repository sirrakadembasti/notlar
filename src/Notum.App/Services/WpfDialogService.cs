using System.Windows;
using Microsoft.Win32;
using Notum.App.Data;
using Notum.App.Models;
using Notum.App.Views.Dialogs;

namespace Notum.App.Services;

public sealed class WpfDialogService : IDialogService, IFileDialogService
{
    private readonly Window _owner;
    private readonly ITemplateRepository? _templateRepo;
    private readonly Func<int, Window> _settingsDialogFactory;

    public WpfDialogService(
        Window owner,
        ITemplateRepository? templateRepo,
        Func<int, Window> settingsDialogFactory)
    {
        _owner = owner;
        _templateRepo = templateRepo;
        _settingsDialogFactory = settingsDialogFactory;
    }

    public void ShowWarning(string message) =>
        MessageBox.Show(_owner, message, "Notum", MessageBoxButton.OK, MessageBoxImage.Warning);

    public bool Confirm(string title, string message)
    {
        var dlg = new ConfirmDialog(title, message) { Owner = _owner };
        return dlg.ShowDialog() == true;
    }

    public Task<(bool Confirmed, string Name, string ColorHex)> ShowNotebookDialogAsync(
        Notebook? existing,
        IReadOnlyList<string> existingNames)
    {
        var dlg = new NotebookDialog(existing, existingNames) { Owner = _owner };
        bool ok = dlg.ShowDialog() == true;
        return Task.FromResult((ok, dlg.NotebookName, dlg.SelectedColorHex));
    }

    public Task<(bool Confirmed, string Title, DateTime RemindAt, string Recurrence)> ShowReminderDialogAsync(Note note)
    {
        var dlg = new ReminderDialog(note) { Owner = _owner };
        bool ok = dlg.ShowDialog() == true;
        return Task.FromResult((ok, dlg.ReminderTitle, dlg.RemindAt, dlg.Recurrence));
    }

    public Task<NoteTemplate?> ShowTemplatePickerDialogAsync()
    {
        if (_templateRepo is null)
        {
            return Task.FromResult<NoteTemplate?>(null);
        }
        var dlg = new TemplatePickerDialog(_templateRepo) { Owner = _owner };
        return Task.FromResult(dlg.ShowDialog() == true ? dlg.SelectedTemplate : null);
    }

    public (string Password, string Hint)? ShowPasswordDialog(string title, bool requireConfirmation, string? hint = null)
    {
        var dlg = new PasswordDialog(title, requireConfirmation, hint) { Owner = _owner };
        return dlg.ShowDialog() == true ? (dlg.EnteredPassword, dlg.EnteredHint) : null;
    }

    public Task ShowSettingsDialogAsync(int initialTabIndex = 0)
    {
        var dlg = _settingsDialogFactory(initialTabIndex);
        dlg.Owner = _owner;
        dlg.ShowDialog();
        return Task.CompletedTask;
    }

    public string? PickSaveFile(string filter, string defaultFileName)
    {
        var dlg = new SaveFileDialog { Filter = filter, FileName = defaultFileName };
        return dlg.ShowDialog(_owner) == true ? dlg.FileName : null;
    }

    public string[]? PickOpenFiles(string filter, bool multiselect)
    {
        var dlg = new OpenFileDialog { Filter = filter, Multiselect = multiselect };
        return dlg.ShowDialog(_owner) == true ? dlg.FileNames : null;
    }

    public string? PickFolder(string title)
    {
        var dlg = new OpenFolderDialog { Title = title };
        return dlg.ShowDialog(_owner) == true ? dlg.FolderName : null;
    }
}
