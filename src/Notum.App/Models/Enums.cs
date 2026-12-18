namespace Notum.App.Models;

public enum NavigationFilter
{
    AllNotes,
    Pinned,
    Favorites,
    WithReminders,
    ArchiveTrash,
    Notebook,
    Calendar
}

public enum NoteSortOption
{
    LastModifiedDesc,
    TitleAsc,
    CreatedDesc
}

public enum WorkspaceViewMode
{
    Card,
    SplitEditor
}

public enum ArchiveSubFilter
{
    Archived,
    Trash
}

public enum AutoSaveState
{
    Saved,
    Pending,
    Saving,
    Error
}

public enum EditorPreviewMode
{
    Edit,
    Split,
    Preview
}
