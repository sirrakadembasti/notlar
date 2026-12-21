using Notum.App.Models;

namespace Notum.App.Services;

public interface IFileDialogService
{
    string? PickSaveFile(string filter, string defaultFileName);
    string[]? PickOpenFiles(string filter, bool multiselect);
    string? PickFolder(string title);
}

public interface IDialogService
{
    void ShowWarning(string message);
    bool Confirm(string title, string message);
    Task<(bool Confirmed, string Name, string ColorHex)> ShowNotebookDialogAsync(Notebook? existing, IReadOnlyList<string> existingNames);
    Task<(bool Confirmed, string Title, DateTime RemindAt, string Recurrence)> ShowReminderDialogAsync(Note note);
    Task<NoteTemplate?> ShowTemplatePickerDialogAsync();
    (string Password, string Hint)? ShowPasswordDialog(string title, bool requireConfirmation, string? hint = null);
    Task ShowSettingsDialogAsync(int initialTabIndex = 0);
}
