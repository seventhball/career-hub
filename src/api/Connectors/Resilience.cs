using System.Net;

namespace JobPilot.Api.Connectors;

public sealed class RetryOptions
{
    public int MaxRetries { get; init; } = 3;
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(1);
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = (d, ct) => Task.Delay(d, ct);
}

/// GET with exponential backoff on HTTP 429 / 5xx / transport errors (honours Retry-After).
/// MaxRetries=3 means 1 attempt + 3 retries; after that a ConnectorException is thrown (caller routes to DLQ).
public static class HttpRetry
{
    public static async Task<string> GetStringAsync(HttpClient http, string url, RetryOptions o, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            TimeSpan? retryAfter = null;
            try
            {
                using var resp = await http.GetAsync(url, ct);
                if (resp.IsSuccessStatusCode) return await resp.Content.ReadAsStringAsync(ct);
                var code = (int)resp.StatusCode;
                if (code != 429 && code < 500) throw new ConnectorException($"HTTP {code} from {url}", code);
                if (attempt >= o.MaxRetries) throw new ConnectorException($"HTTP {code} from {url} after {attempt} retries", code);
                retryAfter = resp.Headers.RetryAfter?.Delta;
            }
            catch (HttpRequestException ex)
            {
                if (attempt >= o.MaxRetries) throw new ConnectorException($"Transport error after {attempt} retries: {ex.Message}", null, ex);
            }
            await o.Delay(retryAfter ?? TimeSpan.FromTicks(o.BaseDelay.Ticks * (1L << attempt)), ct);
        }
    }
}

/// Minimum-interval rate limiter (one instance per source).
public sealed class RateLimiter
{
    readonly TimeSpan _min; readonly Func<DateTimeOffset> _now; readonly Func<TimeSpan, CancellationToken, Task> _delay;
    readonly SemaphoreSlim _gate = new(1, 1); DateTimeOffset _next = DateTimeOffset.MinValue;
    public RateLimiter(TimeSpan minInterval, Func<DateTimeOffset>? now = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    { _min = minInterval; _now = now ?? (() => DateTimeOffset.UtcNow); _delay = delay ?? ((d, ct) => Task.Delay(d, ct)); }

    public async Task WaitAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var wait = _next - _now();
            if (wait > TimeSpan.Zero) await _delay(wait, ct);
            _next = _now() + _min;
        }
        finally { _gate.Release(); }
    }
}

public enum CircuitState { Closed, Open, HalfOpen }

/// Trips after N consecutive failures; after the open duration allows one probe (half-open).
public sealed class CircuitBreaker
{
    readonly int _threshold; readonly TimeSpan _openFor; readonly Func<DateTimeOffset> _now;
    int _failures; DateTimeOffset _openedAt; CircuitState _state = CircuitState.Closed;
    readonly object _lock = new();
    public CircuitBreaker(int threshold = 5, TimeSpan? openFor = null, Func<DateTimeOffset>? now = null)
    { _threshold = threshold; _openFor = openFor ?? TimeSpan.FromMinutes(5); _now = now ?? (() => DateTimeOffset.UtcNow); }

    public CircuitState State { get { lock (_lock) { Refresh(); return _state; } } }
    void Refresh() { if (_state == CircuitState.Open && _now() - _openedAt >= _openFor) _state = CircuitState.HalfOpen; }

    public bool AllowRequest() { lock (_lock) { Refresh(); return _state != CircuitState.Open; } }
    public void RecordSuccess() { lock (_lock) { _failures = 0; _state = CircuitState.Closed; } }
    public void RecordFailure()
    {
        lock (_lock)
        {
            Refresh();
            _failures++;
            if (_state == CircuitState.HalfOpen || _failures >= _threshold) { _state = CircuitState.Open; _openedAt = _now(); }
        }
    }
}

public sealed class CircuitOpenException : Exception { public CircuitOpenException(string src) : base($"Circuit open for {src}") { } }
