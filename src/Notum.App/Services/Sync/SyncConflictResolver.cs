namespace Notum.App.Services.Sync;

public static class SyncConflictResolver
{
    public static SyncConflictResolution<SyncNoteSnapshot> ResolveNoteConflict(
        SyncNoteSnapshot local,
        SyncNoteSnapshot remote,
        SyncConflictStrategy strategy = SyncConflictStrategy.CreateConflictCopy)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(remote);

        bool identical = string.Equals(local.Title, remote.Title, StringComparison.Ordinal)
                         && string.Equals(local.Content, remote.Content, StringComparison.Ordinal)
                         && local.IsLocked == remote.IsLocked;
        if (identical)
        {
            var latest = remote.LastModifiedUtc >= local.LastModifiedUtc ? remote : local;
            return new SyncConflictResolution<SyncNoteSnapshot>(latest, null, HadConflict: false);
        }

        if (strategy == SyncConflictStrategy.LastWriteWins)
        {
            SyncNoteSnapshot winner;
            if (local.LastModifiedUtc > remote.LastModifiedUtc)
            {
                winner = local;
            }
            else if (remote.LastModifiedUtc > local.LastModifiedUtc)
            {
                winner = remote;
            }
            else
            {
                winner = local.RowVersion > remote.RowVersion ? local : remote;
            }
            return new SyncConflictResolution<SyncNoteSnapshot>(winner, null, HadConflict: true);
        }

        // CreateConflictCopy: keep remote as primary, preserve local edits as a new UUIDv7 conflict copy.
        var conflictCopy = local with
        {
            SyncId = Guid.CreateVersion7().ToString("D"),
            Title = local.Title.EndsWith(" (Çakışma Kopyası)", StringComparison.Ordinal)
                ? local.Title
                : $"{local.Title} (Çakışma Kopyası)",
            RowVersion = 1,
            LastModifiedUtc = DateTime.UtcNow
        };

        return new SyncConflictResolution<SyncNoteSnapshot>(remote, conflictCopy, HadConflict: true);
    }
}
