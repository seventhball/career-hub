using System.Text.Json;

namespace JobPilot.Api.Connectors;

public abstract class HttpAtsConnector : IJobConnector
{
    protected readonly HttpClient Http; protected readonly RetryOptions Retry; protected readonly RateLimiter Limiter;
    protected HttpAtsConnector(HttpClient http, RetryOptions? retry, RateLimiter? limiter)
    { Http = http; Retry = retry ?? new RetryOptions(); Limiter = limiter ?? new RateLimiter(TimeSpan.FromMilliseconds(500)); }

    public abstract string Source { get; }
    public bool IsDirectAts => true;
    public abstract Task<FetchResult> FetchAsync(BoardRef board, CancellationToken ct = default);

    protected async Task<JsonDocument> GetJson(string url, CancellationToken ct)
    {
        await Limiter.WaitAsync(ct);
        var body = await HttpRetry.GetStringAsync(Http, url, Retry, ct);
        try { return JsonDocument.Parse(body); }
        catch (JsonException ex) { throw new ConnectorException($"Invalid JSON from {url}", null, ex); }
    }

    protected static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    protected static string Id(JsonElement e) =>
        e.TryGetProperty("id", out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString()! : v.ToString()) : "";
}

/// https://boards-api.greenhouse.io/v1/boards/{token}/jobs?content=true
public sealed class GreenhouseConnector : HttpAtsConnector
{
    public GreenhouseConnector(HttpClient http, RetryOptions? r = null, RateLimiter? l = null) : base(http, r, l) { }
    public override string Source => "greenhouse";

    public override async Task<FetchResult> FetchAsync(BoardRef b, CancellationToken ct = default)
    {
        using var doc = await GetJson($"https://boards-api.greenhouse.io/v1/boards/{Uri.EscapeDataString(b.BoardId)}/jobs?content=true", ct);
        var jobs = new List<NormalizedJob>(); var fails = new List<JobFailure>();
        if (!doc.RootElement.TryGetProperty("jobs", out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new ConnectorException("Greenhouse response missing 'jobs' array.");
        foreach (var j in arr.EnumerateArray())
        {
            var id = Id(j);
            try
            {
                var title = Str(j, "title"); var url = Str(j, "absolute_url");
                var posted = Str(j, "first_published") ?? Str(j, "updated_at");
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(url) || !DateTimeOffset.TryParse(posted, out var at))
                { fails.Add(new(Source, id, "missing title, url or posted date")); continue; }
                var loc = j.TryGetProperty("location", out var l) ? Str(l, "name") ?? "" : "";
                jobs.Add(new(Source, id, Str(j, "company_name") ?? b.CompanyName, title, loc, Str(j, "content") ?? "", at.ToUniversalTime(), url, true));
            }
            catch (Exception ex) { fails.Add(new(Source, id, ex.Message)); }
        }
        return new(jobs, fails);
    }
}

/// https://api.lever.co/v0/postings/{company}?mode=json&skip=N&limit=M  (paginated via skip/limit)
public sealed class LeverConnector : HttpAtsConnector
{
    readonly int _pageSize;
    public LeverConnector(HttpClient http, RetryOptions? r = null, RateLimiter? l = null, int pageSize = 100) : base(http, r, l) => _pageSize = pageSize;
    public override string Source => "lever";

    public override async Task<FetchResult> FetchAsync(BoardRef b, CancellationToken ct = default)
    {
        var jobs = new List<NormalizedJob>(); var fails = new List<JobFailure>();
        for (var skip = 0; ; skip += _pageSize)
        {
            using var doc = await GetJson($"https://api.lever.co/v0/postings/{Uri.EscapeDataString(b.BoardId)}?mode=json&skip={skip}&limit={_pageSize}", ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new ConnectorException("Lever response is not an array.");
            var count = 0;
            foreach (var j in doc.RootElement.EnumerateArray())
            {
                count++;
                var id = Id(j);
                try
                {
                    var title = Str(j, "text"); var url = Str(j, "hostedUrl");
                    if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(url) || !j.TryGetProperty("createdAt", out var ca) || ca.ValueKind != JsonValueKind.Number)
                    { fails.Add(new(Source, id, "missing title, url or createdAt")); continue; }
                    var loc = j.TryGetProperty("categories", out var c) ? Str(c, "location") ?? "" : "";
                    jobs.Add(new(Source, id, b.CompanyName, title, loc, Str(j, "descriptionPlain") ?? Str(j, "description") ?? "",
                        DateTimeOffset.FromUnixTimeMilliseconds(ca.GetInt64()), url, true));
                }
                catch (Exception ex) { fails.Add(new(Source, id, ex.Message)); }
            }
            if (count < _pageSize) break;
        }
        return new(jobs, fails);
    }
}

/// https://api.ashbyhq.com/posting-api/job-board/{name}
public sealed class AshbyConnector : HttpAtsConnector
{
    public AshbyConnector(HttpClient http, RetryOptions? r = null, RateLimiter? l = null) : base(http, r, l) { }
    public override string Source => "ashby";

    public override async Task<FetchResult> FetchAsync(BoardRef b, CancellationToken ct = default)
    {
        using var doc = await GetJson($"https://api.ashbyhq.com/posting-api/job-board/{Uri.EscapeDataString(b.BoardId)}", ct);
        if (!doc.RootElement.TryGetProperty("jobs", out var arr) || arr.ValueKind != JsonValueKind.Array)
            throw new ConnectorException("Ashby response missing 'jobs' array.");
        var jobs = new List<NormalizedJob>(); var fails = new List<JobFailure>();
        foreach (var j in arr.EnumerateArray())
        {
            var id = Id(j);
            try
            {
                if (j.TryGetProperty("isListed", out var il) && il.ValueKind == JsonValueKind.False) continue;
                var title = Str(j, "title"); var url = Str(j, "jobUrl");
                if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(url) || !DateTimeOffset.TryParse(Str(j, "publishedAt"), out var at))
                { fails.Add(new(Source, id, "missing title, url or publishedAt")); continue; }
                jobs.Add(new(Source, id, b.CompanyName, title, Str(j, "location") ?? "", Str(j, "descriptionPlain") ?? Str(j, "descriptionHtml") ?? "",
                    at.ToUniversalTime(), url, true));
            }
            catch (Exception ex) { fails.Add(new(Source, id, ex.Message)); }
        }
        return new(jobs, fails);
    }
}
