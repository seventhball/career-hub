using System.Text.RegularExpressions;

namespace JobPilot.Api.Connectors;

public record RawBoardListing(string Id, string Url, string Company, string Title, string Location, string PostedText, string? Description = null, string? PosterName = null);

/// Source of raw listings for a job board. NO scraper is implemented here on purpose: LinkedIn/Naukri
/// prohibit automated access (see docs/review/spec-review.md #1). Implementations must be a licensed API/feed
/// or user-session capture via the browser extension.
public interface IBoardListingSource
{
    string Source { get; }
    Task<IReadOnlyList<RawBoardListing>> SearchAsync(IReadOnlyList<string> keywords, TimeSpan maxAge, CancellationToken ct);
}

public static class RelativeTime
{
    static readonly Regex Rx = new(@"(?<n>\d+)\s*\+?\s*(?<u>second|sec|minute|min|hour|hr|day|week|wk|month|mo)s?\b", RegexOptions.IgnoreCase);

    /// Normalizes "2 hours ago", "30+ days ago", "Posted yesterday", "just now" to a UTC timestamp.
    public static DateTimeOffset? Parse(string? text, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().ToLowerInvariant();
        if (Regex.IsMatch(t, @"just now|moments? ago|few (seconds|moments)")) return now;
        if (t.Contains("yesterday")) return now.AddDays(-1);
        if (Regex.IsMatch(t, @"\btoday\b")) return now;
        var m = Rx.Match(t);
        if (!m.Success) return null;
        var n = int.Parse(m.Groups["n"].Value);
        return m.Groups["u"].Value switch
        {
            "second" or "sec" => now.AddSeconds(-n),
            "minute" or "min" => now.AddMinutes(-n),
            "hour" or "hr" => now.AddHours(-n),
            "day" => now.AddDays(-n),
            "week" or "wk" => now.AddDays(-7 * n),
            _ => now.AddMonths(-n),
        };
    }
}

/// Wraps a board listing source with normalization and a circuit breaker (trips after 5 consecutive failures).
public sealed class BoardAdapterConnector
{
    readonly IBoardListingSource _src; readonly CircuitBreaker _breaker; readonly Func<DateTimeOffset> _now;
    public BoardAdapterConnector(IBoardListingSource src, CircuitBreaker? breaker = null, Func<DateTimeOffset>? now = null)
    { _src = src; _breaker = breaker ?? new CircuitBreaker(5); _now = now ?? (() => DateTimeOffset.UtcNow); }

    public string Source => _src.Source;
    public CircuitState Circuit => _breaker.State;

    public async Task<FetchResult> FetchAsync(IReadOnlyList<string> keywords, TimeSpan maxAge, CancellationToken ct = default)
    {
        if (!_breaker.AllowRequest()) throw new CircuitOpenException(Source);
        IReadOnlyList<RawBoardListing> raw;
        try { raw = await _src.SearchAsync(keywords, maxAge, ct); _breaker.RecordSuccess(); }
        catch (Exception) when (!ct.IsCancellationRequested) { _breaker.RecordFailure(); throw; }

        var now = _now(); var jobs = new List<NormalizedJob>(); var fails = new List<JobFailure>();
        foreach (var r in raw)
        {
            var posted = RelativeTime.Parse(r.PostedText, now);
            if (posted is null || string.IsNullOrWhiteSpace(r.Title) || string.IsNullOrWhiteSpace(r.Url))
            { fails.Add(new(Source, r.Id, $"unparseable listing (posted='{r.PostedText}')")); continue; }
            if (now - posted > maxAge) continue;
            jobs.Add(new(Source, r.Id, r.Company, r.Title, r.Location, r.Description ?? "", posted.Value, r.Url, false, r.PosterName));
        }
        return new(jobs, fails);
    }
}
