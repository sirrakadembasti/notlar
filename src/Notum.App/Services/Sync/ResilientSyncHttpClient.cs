using System.Net;
using System.Net.Http;

namespace Notum.App.Services.Sync;

public sealed class ResilientSyncOptions
{
    public TimeSpan PerAttemptTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public int MaxRetries { get; init; } = 3;
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromMilliseconds(250);
    public int FailureThreshold { get; init; } = 3;
    public TimeSpan BreakDuration { get; init; } = TimeSpan.FromSeconds(30);
}

public sealed class ResilientSyncHttpClient : ISyncClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;
    private readonly ResilientSyncOptions _options;
    private readonly Func<TimeSpan, Task> _delayAsync;
    private readonly Func<DateTimeOffset> _clock;
    private readonly object _circuitLock = new();

    private SyncCircuitState _circuitState = SyncCircuitState.Closed;
    private int _consecutiveFailures;
    private DateTimeOffset _circuitOpenedAt = DateTimeOffset.MinValue;

    public SyncCircuitState CircuitState
    {
        get
        {
            lock (_circuitLock)
            {
                return GetEffectiveStateUnsafe();
            }
        }
    }

    public ResilientSyncHttpClient(
        HttpClient? httpClient = null,
        ResilientSyncOptions? options = null,
        Func<TimeSpan, Task>? delayAsync = null,
        Func<DateTimeOffset>? clock = null)
    {
        _ownsClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _options = options ?? new ResilientSyncOptions();
        _delayAsync = delayAsync ?? Task.Delay;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requestFactory);
        EnsureCircuitAllowsRequest();

        int maxAttempts = Math.Max(1, _options.MaxRetries + 1);
        Exception? lastException = null;

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(_options.PerAttemptTimeout);

            try
            {
                using var request = requestFactory();
                var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attemptCts.Token);

                if (IsTransientStatusCode(response.StatusCode))
                {
                    if (attempt < maxAttempts - 1)
                    {
                        response.Dispose();
                        await _delayAsync(ComputeBackoffWithJitter(attempt));
                        continue;
                    }

                    RecordFailure();
                    return response;
                }

                // 2xx or non-transient 4xx proves the endpoint is reachable; reset circuit.
                RecordSuccess();
                return response;
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                lastException = new TimeoutException("Senkronizasyon isteği zaman aşımına uğradı.", ex);
                if (attempt < maxAttempts - 1)
                {
                    await _delayAsync(ComputeBackoffWithJitter(attempt));
                    continue;
                }
            }
            catch (HttpRequestException ex)
            {
                lastException = ex;
                if (attempt < maxAttempts - 1)
                {
                    await _delayAsync(ComputeBackoffWithJitter(attempt));
                    continue;
                }
            }
        }

        RecordFailure();
        throw lastException ?? new HttpRequestException("Senkronizasyon isteği başarısız oldu.");
    }

    private static bool IsTransientStatusCode(HttpStatusCode code) =>
        code is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    private TimeSpan ComputeBackoffWithJitter(int attempt)
    {
        double baseMs = Math.Max(1, _options.BaseDelay.TotalMilliseconds) * Math.Pow(2, attempt);
        double jitterFactor = 0.75 + (Random.Shared.NextDouble() * 0.50);
        return TimeSpan.FromMilliseconds(Math.Min(30_000, baseMs * jitterFactor));
    }

    private void EnsureCircuitAllowsRequest()
    {
        lock (_circuitLock)
        {
            var state = GetEffectiveStateUnsafe();
            if (state == SyncCircuitState.Open)
            {
                var elapsed = _clock() - _circuitOpenedAt;
                var remaining = _options.BreakDuration - elapsed;
                throw new SyncCircuitOpenException(remaining > TimeSpan.Zero ? remaining : TimeSpan.FromSeconds(1));
            }
        }
    }

    private SyncCircuitState GetEffectiveStateUnsafe()
    {
        if (_circuitState == SyncCircuitState.Open && (_clock() - _circuitOpenedAt) >= _options.BreakDuration)
        {
            _circuitState = SyncCircuitState.HalfOpen;
        }
        return _circuitState;
    }

    private void RecordSuccess()
    {
        lock (_circuitLock)
        {
            _consecutiveFailures = 0;
            _circuitState = SyncCircuitState.Closed;
        }
    }

    private void RecordFailure()
    {
        lock (_circuitLock)
        {
            _consecutiveFailures++;
            if (_circuitState == SyncCircuitState.HalfOpen || _consecutiveFailures >= Math.Max(1, _options.FailureThreshold))
            {
                _circuitState = SyncCircuitState.Open;
                _circuitOpenedAt = _clock();
            }
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }
}
