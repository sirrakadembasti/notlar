using Notum.App.Data;
using Notum.App.Models;

namespace Notum.App.Services;

public interface IBulkNoteOperationsService
{
    Task MoveNotesAsync(IReadOnlyList<long> noteIds, long? notebookId);
    Task AddTagToNotesAsync(IReadOnlyList<long> noteIds, string rawTag);
    Task ArchiveNotesAsync(IReadOnlyList<long> noteIds);
    Task<int> ExportNotesToMarkdownAsync(IReadOnlyList<long> noteIds, string filePath);
    Task SoftDeleteNotesAsync(IReadOnlyList<long> noteIds);
}

public sealed class BulkNoteOperationsService : IBulkNoteOperationsService
{
    private readonly INoteRepository _noteRepo;
    private readonly ITagRepository _tagRepo;
    private readonly IExportService _exportService;

    public BulkNoteOperationsService(
        INoteRepository noteRepo,
        ITagRepository tagRepo,
        IExportService exportService)
    {
        _noteRepo = noteRepo;
        _tagRepo = tagRepo;
        _exportService = exportService;
    }

    public Task MoveNotesAsync(IReadOnlyList<long> noteIds, long? notebookId)
    {
        if (noteIds.Count == 0) return Task.CompletedTask;
        return _noteRepo.BulkMoveToNotebookAsync(noteIds, notebookId);
    }

    public Task AddTagToNotesAsync(IReadOnlyList<long> noteIds, string rawTag)
    {
        if (noteIds.Count == 0 || string.IsNullOrWhiteSpace(rawTag)) return Task.CompletedTask;
        return _tagRepo.BulkAddTagToNotesAsync(noteIds, rawTag);
    }

    public Task ArchiveNotesAsync(IReadOnlyList<long> noteIds)
    {
        if (noteIds.Count == 0) return Task.CompletedTask;
        return _noteRepo.BulkSetArchivedAsync(noteIds, true);
    }

    public async Task<int> ExportNotesToMarkdownAsync(IReadOnlyList<long> noteIds, string filePath)
    {
        if (noteIds.Count == 0 || string.IsNullOrWhiteSpace(filePath)) return 0;
        var notes = new List<Note>(noteIds.Count);
        foreach (var id in noteIds)
        {
            var n = await _noteRepo.GetByIdAsync(id);
            if (n is not null) notes.Add(n);
        }
        if (notes.Count == 0) return 0;
        await _exportService.ExportMarkdownNotesAsync(filePath, notes);
        return notes.Count;
    }

    public Task SoftDeleteNotesAsync(IReadOnlyList<long> noteIds)
    {
        if (noteIds.Count == 0) return Task.CompletedTask;
        return _noteRepo.BulkSoftDeleteAsync(noteIds);
    }
}
