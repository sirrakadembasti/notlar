using Notum.App.Models;
using Notum.App.Services;
using Xunit;

namespace Notum.Tests;

public class AutoSaveServiceTests
{
    [Fact]
    public void DefaultDelay_IsTenSeconds()
    {
        using var service = new AutoSaveService();
        Assert.Equal(10, service.DelaySeconds);
        Assert.Equal(AutoSaveState.Saved, service.State);
    }

    [Fact]
    public async Task ScheduleSave_CoalescesRapidEditsIntoSingleWrite()
    {
        using var service = new AutoSaveService(delayMs: 100);
        int saveCount = 0;
        string lastValue = "";

        service.ScheduleSave(() => { saveCount++; lastValue = "v1"; return Task.CompletedTask; });
        service.ScheduleSave(() => { saveCount++; lastValue = "v2"; return Task.CompletedTask; });
        service.ScheduleSave(() => { saveCount++; lastValue = "v3"; return Task.CompletedTask; });

        Assert.Equal(AutoSaveState.Pending, service.State);

        await Task.Delay(300);

        Assert.Equal(1, saveCount);
        Assert.Equal("v3", lastValue);
        Assert.Equal(AutoSaveState.Saved, service.State);
        Assert.NotNull(service.LastSavedAt);
    }

    [Fact]
    public async Task ScheduleSave_WithSecondScaleDelay_EmitsCountdownAndSavesAfterDelay()
    {
        using var service = new AutoSaveService(delayMs: 1200);
        var ticks = new List<int>();
        service.CountdownChanged += (_, sec) => ticks.Add(sec);

        bool saved = false;
        service.ScheduleSave(() => { saved = true; return Task.CompletedTask; });

        await Task.Delay(300);
        Assert.False(saved);
        Assert.Contains(2, ticks);

        // A busy machine may fire the timer late, so wait for the save instead of a fixed time.
        for (int i = 0; i < 100 && !(saved && service.State == AutoSaveState.Saved); i++) await Task.Delay(100);
        Assert.True(saved);
        Assert.Equal(AutoSaveState.Saved, service.State);
    }

    [Fact]
    public async Task FlushAsync_CommitsPendingSaveImmediately()
    {
        using var service = new AutoSaveService(delayMs: 10_000);
        bool saved = false;

        service.ScheduleSave(() => { saved = true; return Task.CompletedTask; });
        Assert.False(saved);

        await service.FlushAsync();

        Assert.True(saved);
        Assert.Equal(AutoSaveState.Saved, service.State);
    }

    [Fact]
    public async Task RunImmediateSaveAsync_CancelsPendingTimerAndSavesOnce()
    {
        using var service = new AutoSaveService(delayMs: 250);
        int count = 0;

        service.ScheduleSave(() => { count += 10; return Task.CompletedTask; });
        await service.RunImmediateSaveAsync(() => { count += 1; return Task.CompletedTask; });

        await Task.Delay(350);
        Assert.Equal(1, count);
        Assert.Equal(AutoSaveState.Saved, service.State);
        Assert.False(service.HasPending);
    }

    [Fact]
    public async Task ConcurrentFlushAndImmediateSave_SerializeViaSemaphoreSlim()
    {
        using var service = new AutoSaveService(delayMs: 10_000);
        int activeSaves = 0;
        int maxConcurrentSaves = 0;

        service.ScheduleSave(async () =>
        {
            var cur = Interlocked.Increment(ref activeSaves);
            maxConcurrentSaves = Math.Max(maxConcurrentSaves, cur);
            await Task.Delay(80);
            Interlocked.Decrement(ref activeSaves);
        });
        Assert.True(service.HasPending);

        var t1 = service.FlushAsync();
        var t2 = service.RunImmediateSaveAsync(async () =>
        {
            var cur = Interlocked.Increment(ref activeSaves);
            maxConcurrentSaves = Math.Max(maxConcurrentSaves, cur);
            await Task.Delay(50);
            Interlocked.Decrement(ref activeSaves);
        });

        await Task.WhenAll(t1, t2);
        Assert.Equal(1, maxConcurrentSaves);
        Assert.False(service.HasPending);
        Assert.Equal(AutoSaveState.Saved, service.State);
    }

    [Fact]
    public async Task FlushAsync_WhenSaveThrows_TransitionsToErrorState()
    {
        using var service = new AutoSaveService(delayMs: 10_000);
        service.ScheduleSave(() => throw new InvalidOperationException("Disk full"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.FlushAsync());
        Assert.Equal(AutoSaveState.Error, service.State);
    }

    [Fact]
    public async Task FlushAsync_WaitsForInFlightBackgroundSaveToComplete()
    {
        using var service = new AutoSaveService(delayMs: 80);
        var saveEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowSaveFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool writeCompleted = false;

        service.ScheduleSave(async () =>
        {
            saveEntered.TrySetResult();
            await allowSaveFinish.Task;
            writeCompleted = true;
        });

        await saveEntered.Task;
        Assert.True(service.HasPending);

        var flushTask = service.FlushAsync();
        await Task.Delay(50);
        Assert.False(flushTask.IsCompleted);

        allowSaveFinish.TrySetResult();
        await flushTask;

        Assert.True(writeCompleted);
        Assert.False(service.HasPending);
        Assert.Equal(AutoSaveState.Saved, service.State);
    }

    [Fact]
    public async Task ScheduleSave_WhileSaveInFlight_PreservesPendingStateAfterFirstSaveCompletes()
    {
        using var service = new AutoSaveService(delayMs: 80);
        var saveEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFirstFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int secondSaved = 0;

        service.ScheduleSave(async () =>
        {
            saveEntered.TrySetResult();
            await allowFirstFinish.Task;
        });

        await saveEntered.Task;

        // Increase delay for second edit so it stays Pending after the first write completes
        service.UpdateDelay(600);
        service.ScheduleSave(() =>
        {
            Interlocked.Increment(ref secondSaved);
            return Task.CompletedTask;
        });
        Assert.Equal(AutoSaveState.Pending, service.State);

        allowFirstFinish.TrySetResult();
        await Task.Delay(60);

        // First write completing must NOT clobber Pending state of the newer edit
        Assert.True(service.HasPending);
        Assert.Equal(AutoSaveState.Pending, service.State);

        await service.FlushAsync();
        Assert.Equal(1, secondSaved);
        Assert.Equal(AutoSaveState.Saved, service.State);
    }

    [Fact]
    public async Task Dispose_WhileSaveInFlight_CompletesWithoutObjectDisposedException()
    {
        var service = new AutoSaveService(delayMs: 50);
        var saveEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool finished = false;

        service.ScheduleSave(async () =>
        {
            saveEntered.TrySetResult();
            await allowFinish.Task;
            finished = true;
        });

        await saveEntered.Task;
        service.Dispose();
        allowFinish.TrySetResult();
        await Task.Delay(80);

        Assert.True(finished);
    }
}
