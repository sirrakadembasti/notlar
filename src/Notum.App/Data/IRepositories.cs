using Notum.App.Models;

namespace Notum.App.Data;

public interface INoteRepository
{
    Task<List<Note>> QueryNotesAsync(
        NavigationFilter filter,
        long? notebookId = null,
        string? tagFilter = null,
        ArchiveSubFilter archiveSubFilter = ArchiveSubFilter.Archived,
        NoteSortOption sortOption = NoteSortOption.LastModifiedDesc);

    Task<List<Note>> SearchAsync(string query, int limit = 25);
    Task<List<Note>> SearchAdvancedAsync(
        string? freeText = null,
        string? tagFilter = null,
        string? folderFilter = null,
        bool? pinnedOnly = null,
        bool? favoriteOnly = null,
        bool? lockedOnly = null,
        int limit = 25,
        IReadOnlyList<string>? tagFilters = null);
    Task<Note?> GetByIdAsync(long id);
    Task<Note> CreateAsync(string title, string content = "", long? notebookId = null, bool isPinned = false, bool isFavorite = false);
    Task<Note> ImportNoteAsync(Note source, long? mappedNotebookId);
    Task<Note?> UpdateContentAsync(long id, string title, string content, long? notebookId);
    Task MoveToNotebookAsync(long noteId, long? notebookId);
    Task BulkMoveToNotebookAsync(IReadOnlyList<long> noteIds, long? notebookId);
    Task<Note> DuplicateAsync(long noteId);
    Task LockNoteAsync(long id, string encryptedPayload, string salt, string hash, string? lockHint = null, IReadOnlyList<AttachmentFileChange>? attachments = null);
    Task UnlockNotePersistentlyAsync(long id, string plaintext, IReadOnlyList<AttachmentFileChange>? attachments = null);
    Task<Note?> UpdateLockedContentAsync(long id, string title, string encryptedPayload, string salt, string hash, long? notebookId);
    Task TogglePinAsync(long id);
    Task ToggleFavoriteAsync(long id);
    Task SetArchivedAsync(long id, bool isArchived);
    Task BulkSetArchivedAsync(IReadOnlyList<long> noteIds, bool isArchived);
    Task SoftDeleteAsync(long id);
    Task BulkSoftDeleteAsync(IReadOnlyList<long> noteIds);
    Task RestoreAsync(long id);
    Task PermanentDeleteAsync(long id);
    Task EmptyTrashAsync();
    /// <summary>Permanently deletes the notes moved to the trash before the given time and returns their ids.</summary>
    Task<IReadOnlyList<long>> PurgeExpiredTrashAsync(DateTime cutoffUtc);
    Task TouchLastOpenedAsync(long id);
    Task<List<Note>> GetRecentOpenedAsync(int limit = 5);
    Task<DashboardStats> GetSidebarCountsAsync();
    Task<DashboardStats> GetDashboardStatsAsync();
    Task<List<WritingActivity>> GetWeeklyActivityAsync();
    Task<List<Note>> GetAllForExportAsync();
    Task<List<Note>> GetBacklinksAsync(long targetNoteId, string targetTitle);
    Task<Note?> FindByTitleAsync(string title);
    Task<List<string>> SuggestTitlesForWikiLinkAsync(string query, long? excludeNoteId = null, int limit = 8);
    Task<Dictionary<string, (int NoteCount, int ReminderCount)>> GetCalendarMonthCountsAsync(int year, int month);
    Task<Dictionary<DateTime, (int NoteCount, int ReminderCount)>> GetCalendarDateRangeCountsAsync(DateTime startDate, DateTime endDate);
    Task<List<Note>> GetNotesForDateAsync(DateTime date);
}

public interface INotebookRepository
{
    Task<List<Notebook>> GetAllWithCountsAsync();
    /// <exception cref="LimitReachedException">The folder limit is reached and <paramref name="enforceLimit"/> is true.</exception>
    Task<Notebook> CreateAsync(string name, string colorHex, bool enforceLimit = true);
    Task UpdateAsync(long id, string name, string colorHex);
    Task DeleteAsync(long id);
}

public interface ITagRepository
{
    Task<List<Tag>> GetAllWithCountsAsync();
    Task<List<Tag>> GetByNoteIdAsync(long noteId);
    Task<List<Tag>> AddTagToNoteAsync(long noteId, string rawTagName);
    Task BulkAddTagToNotesAsync(IReadOnlyList<long> noteIds, string rawTagName);
    Task<List<Tag>> RemoveTagFromNoteAsync(long noteId, long tagId);
    /// <returns>The tag names left out because the tag limit is reached.</returns>
    Task<IReadOnlyList<string>> SetNoteTagsAsync(long noteId, IEnumerable<string> tagNames, bool enforceLimit = true);
    Task<Tag> CreateAsync(string rawName, string colorHex);
    Task UpdateAsync(long id, string rawName, string colorHex);
    Task DeleteAsync(long id);
}

public interface IReminderRepository
{
    Task<List<Reminder>> GetUpcomingAsync(int limit = 10);
    Task<List<Reminder>> GetAllForExportAsync();
    Task<List<Reminder>> GetByNoteIdAsync(long noteId);
    Task<List<Reminder>> GetByDateAsync(DateTime date);
    Task<List<Reminder>> GetDueUnnotifiedAsync();
    Task<int> GetDueActiveCountAsync();
    Task<Reminder> CreateAsync(long noteId, string title, DateTime remindAt, string recurrence = "None");
    Task<Reminder> ImportReminderAsync(long noteId, Reminder source);
    Task ToggleCompleteAsync(long id);
    Task SnoozeAsync(long id, TimeSpan duration);
    Task MarkNotifiedAsync(long id);
    Task MarkNotifiedManyAsync(IReadOnlyList<long> ids);
    Task DeleteAsync(long id);
}

public interface IAttachmentRepository
{
    Task<List<Attachment>> GetByNoteIdAsync(long noteId);
    Task<List<Attachment>> GetAllForExportAsync();
    Task<Attachment> AddAsync(long noteId, string fileName, string storedPath, long fileSizeBytes, bool enforceLimit = false, bool isEncrypted = false);
    Task DeleteAsync(long id);
}

public interface ISettingsRepository
{
    Task<string> GetAsync(string key, string defaultValue = "");
    Task SetAsync(string key, string value);
    Task SetManyAsync(IReadOnlyDictionary<string, string> values);
    Task<Dictionary<string, string>> GetAllAsync();
}

public interface IThemeRepository
{
    Task<List<AppTheme>> GetAllAsync();
    Task<AppTheme?> GetByIdAsync(long id);
    Task<AppTheme> CreateAsync(AppTheme theme, bool enforceLimit = true);
    Task<bool> UpdateAsync(AppTheme theme);
    Task<bool> DeleteAsync(long id);
}

public interface ITemplateRepository
{
    Task<List<NoteTemplate>> GetAllAsync();
    Task<NoteTemplate> CreateAsync(string name, string category, string content, bool enforceLimit = true);
    Task<bool> UpdateAsync(NoteTemplate template);
    Task<bool> DeleteAsync(long id);
}
