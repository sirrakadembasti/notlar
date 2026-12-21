using System.IO;
using System.Net;
using System.Net.Http;
using Notum.App.Data;
using Notum.App.Services.Sync;
using Xunit;

namespace Notum.Tests;

public class Faz5SyncAndResilienceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SqliteConnectionFactory _factory;
    private readonly NoteRepository _noteRepo;
    private readonly SettingsRepository _settingsRepo;
    private readonly SyncOutboxRepository _outboxRepo;

    public Faz5SyncAndResilienceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"NotumFaz5SyncTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _factory = new SqliteConnectionFactory(Path.Combine(_tempDir, "sync.db"));
        new DatabaseInitializer(_factory).Initialize(seedIfEmpty: true);

        _noteRepo = new NoteRepository(_factory, new TagRepository(_factory));
        _settingsRepo = new SettingsRepository(_factory);
        _outboxRepo = new SyncOutboxRepository(_factory);
    }

    [Fact]
    public async Task SchemaV7_SyncMetadata_RowVersionIncrement_AndTombstoneOutbox_Work()
    {
        var created = await _noteRepo.CreateAsync("Sync Notu", "İlk içerik");
        Assert.True(Guid.TryParse(created.SyncId, out var parsedGuid));
        Assert.Equal(7, parsedGuid.Version);
        Assert.Equal(1, created.RowVersion);
        Assert.True(created.LastModifiedUtc > DateTime.UtcNow.AddMinutes(-1));

        var updated = await _noteRepo.UpdateContentAsync(created.Id, "Sync Notu", "Güncel içerik", null);
        Assert.NotNull(updated);
        Assert.Equal(created.SyncId, updated!.SyncId);
        Assert.Equal(2, updated.RowVersion);

        // Soft delete + PermanentDeleteAsync records tombstone + Delete outbox entry
        await _noteRepo.SoftDeleteAsync(created.Id);
        await _noteRepo.PermanentDeleteAsync(created.Id);

        var tombstones = await _outboxRepo.GetPendingTombstonesAsync();
        Assert.Contains(tombstones, t => t.EntitySyncId == created.SyncId && t.EntityType == SyncEntityType.Note && !t.IsSynced);

        var outbox = await _outboxRepo.GetPendingOutboxAsync();
        Assert.Contains(outbox, o => o.EntitySyncId == created.SyncId && o.Operation == SyncOperation.Delete);

        // EmptyTrashAsync records tombstones for all trashed notes
        var trashed = await _noteRepo.CreateAsync("Çöplük", "Silinecek");
        await _noteRepo.SoftDeleteAsync(trashed.Id);
        await _noteRepo.EmptyTrashAsync();

        var tombstonesAfterEmpty = await _outboxRepo.GetPendingTombstonesAsync();
        Assert.Contains(tombstonesAfterEmpty, t => t.EntitySyncId == trashed.SyncId);
    }

    [Fact]
    public async Task SyncOutboxRepository_EnqueueProcessAndFail_LifecycleWorks()
    {
        var syncId = Guid.CreateVersion7().ToString("D");
        long outboxId = await _outboxRepo.EnqueueUpsertAsync(SyncEntityType.Note, syncId, "{\"title\":\"Test\"}", 3);

        var pending = await _outboxRepo.GetPendingOutboxAsync();
        var item = Assert.Single(pending, p => p.Id == outboxId);
        Assert.Equal(3, item.RowVersion);
        Assert.Equal(0, item.AttemptCount);

        await _outboxRepo.MarkOutboxFailedAsync(outboxId, "Ağ kesildi");
        var failed = Assert.Single(await _outboxRepo.GetPendingOutboxAsync(), p => p.Id == outboxId);
        Assert.Equal(1, failed.AttemptCount);
        Assert.Equal("Ağ kesildi", failed.LastError);

        await _outboxRepo.MarkOutboxProcessedAsync(outboxId);
        Assert.DoesNotContain(await _outboxRepo.GetPendingOutboxAsync(), p => p.Id == outboxId);

        long tombId = await _outboxRepo.RecordTombstoneAsync(SyncEntityType.Notebook, Guid.CreateVersion7().ToString("D"));
        await _outboxRepo.MarkTombstonesSyncedAsync([tombId]);
        Assert.DoesNotContain(await _outboxRepo.GetPendingTombstonesAsync(), t => t.Id == tombId);
    }

    [Fact]
    public void SyncConflictResolver_LastWriteWins_AndCreateConflictCopy_Work()
    {
        var baseTime = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc);
        var local = new SyncNoteSnapshot("01900000-0000-7000-8000-000000000001", "Proje", "Yerel değişiklik", 2, baseTime.AddMinutes(5));
        var remote = new SyncNoteSnapshot("01900000-0000-7000-8000-000000000001", "Proje", "Uzak değişiklik", 3, baseTime.AddMinutes(1));

        var lww = SyncConflictResolver.ResolveNoteConflict(local, remote, SyncConflictStrategy.LastWriteWins);
        Assert.True(lww.HadConflict);
        Assert.Null(lww.ConflictCopy);
        Assert.Equal("Yerel değişiklik", lww.Winner.Content);

        var copyRes = SyncConflictResolver.ResolveNoteConflict(local, remote, SyncConflictStrategy.CreateConflictCopy);
        Assert.True(copyRes.HadConflict);
        Assert.Equal("Uzak değişiklik", copyRes.Winner.Content);
        Assert.NotNull(copyRes.ConflictCopy);
        Assert.Contains("(Çakışma Kopyası)", copyRes.ConflictCopy!.Title);
        Assert.NotEqual(local.SyncId, copyRes.ConflictCopy.SyncId);
        Assert.Equal(7, Guid.Parse(copyRes.ConflictCopy.SyncId).Version);

        // Identical notes -> no conflict
        var identical = SyncConflictResolver.ResolveNoteConflict(local, local, SyncConflictStrategy.CreateConflictCopy);
        Assert.False(identical.HadConflict);
        Assert.Null(identical.ConflictCopy);
    }

    [Fact]
    public async Task ResilientSyncHttpClient_RetriesTransient_SkipsClientErrors_AndTripsCircuitBreaker()
    {
        var now = DateTimeOffset.UtcNow;
        var delays = new List<TimeSpan>();
        int callCount = 0;

        // 1. Two 503 responses followed by 200 OK succeeds with 2 retries
        using (var httpClient = new HttpClient(new StubHandler(_ =>
        {
            callCount++;
            return callCount < 3
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK);
        })))
        using (var resilient = new ResilientSyncHttpClient(
            httpClient,
            new ResilientSyncOptions { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(10), FailureThreshold = 2, BreakDuration = TimeSpan.FromSeconds(10) },
            delayAsync: ts => { delays.Add(ts); return Task.CompletedTask; },
            clock: () => now))
        {
            var resp = await resilient.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://sync.example/ping"));
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Equal(3, callCount);
            Assert.Equal(2, delays.Count);
            Assert.Equal(SyncCircuitState.Closed, resilient.CircuitState);
        }

        // 2. Permanent 401 is NOT retried
        int authCalls = 0;
        using (var httpClient = new HttpClient(new StubHandler(_ =>
        {
            authCalls++;
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        })))
        using (var resilient = new ResilientSyncHttpClient(
            httpClient,
            new ResilientSyncOptions { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(10) },
            delayAsync: _ => Task.CompletedTask,
            clock: () => now))
        {
            var resp = await resilient.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://sync.example/auth"));
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            Assert.Equal(1, authCalls);
        }

        // 3. Repeated 503 trips circuit breaker -> Open -> throws -> HalfOpen after BreakDuration -> Closed on success
        bool failMode = true;
        using (var httpClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(failMode ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK))))
        using (var resilient = new ResilientSyncHttpClient(
            httpClient,
            new ResilientSyncOptions { MaxRetries = 0, FailureThreshold = 2, BreakDuration = TimeSpan.FromSeconds(15) },
            delayAsync: _ => Task.CompletedTask,
            clock: () => now))
        {
            await resilient.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://sync.example/a"));
            Assert.Equal(SyncCircuitState.Closed, resilient.CircuitState);
            await resilient.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://sync.example/b"));
            Assert.Equal(SyncCircuitState.Open, resilient.CircuitState);

            await Assert.ThrowsAsync<SyncCircuitOpenException>(() =>
                resilient.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://sync.example/c")));

            now = now.AddSeconds(20);
            Assert.Equal(SyncCircuitState.HalfOpen, resilient.CircuitState);
            failMode = false;
            var recovered = await resilient.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://sync.example/d"));
            Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
            Assert.Equal(SyncCircuitState.Closed, resilient.CircuitState);
        }
    }

    [Fact]
    public async Task DpapiSecretStore_ProtectsAndUnprotectsSecrets_WithoutPlaintextInSettings()
    {
        var store = new DpapiSecretStore(_settingsRepo);
        const string secretValue = "Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.SUPER_SECRET_TOKEN";

        await store.SetSecretAsync("SyncToken", secretValue);
        var rawStored = await _settingsRepo.GetAsync("Secret_SyncToken");
        Assert.False(string.IsNullOrWhiteSpace(rawStored));
        Assert.DoesNotContain("SUPER_SECRET_TOKEN", rawStored);

        var loaded = await store.GetSecretAsync("SyncToken");
        Assert.Equal(secretValue, loaded);

        await store.RemoveSecretAsync("SyncToken");
        Assert.Null(await store.GetSecretAsync("SyncToken"));
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _factory;
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> factory) => _factory = factory;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_factory(request));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup locks in temp folder.
        }
    }
}
