using System.Net;
using System.Text;
using JobPilot.Api.Connectors;
using JobPilot.Api.Ingestion;
using Xunit;

namespace JobPilot.Api.Tests;

sealed class FakeHandler : HttpMessageHandler
{
    readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _q = new();
    public List<string> Urls { get; } = new();
    public FakeHandler Then(HttpStatusCode code, string body = "", TimeSpan? retryAfter = null)
    {
        _q.Enqueue(_ => { var r = new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (retryAfter is { } ra) r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(ra); return r; });
        return this;
    }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    { Urls.Add(req.RequestUri!.ToString()); return Task.FromResult(_q.Count > 0 ? _q.Dequeue()(req) : new HttpResponseMessage(HttpStatusCode.InternalServerError)); }
}

public class Epic2Tests
{
    static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    static (RetryOptions opt, List<TimeSpan> delays) Retry()
    { var d = new List<TimeSpan>(); return (new RetryOptions { Delay = (t, _) => { d.Add(t); return Task.CompletedTask; } }, d); }
    static RateLimiter NoLimit() => new(TimeSpan.Zero);
    static BoardRef Acme = new("acme", "Acme Corp");

    // ---------- US-2.1
    [Fact]
    public async Task Greenhouse_normalizes_fields_and_reports_bad_jobs()
    {
        var json = """{"jobs":[{"id":1,"title":"Backend Engineer","absolute_url":"https://boards.greenhouse.io/acme/jobs/1","first_published":"2026-12-21T09:00:00Z","location":{"name":"Pune, India"},"content":"<p>Build APIs</p>"},{"id":2,"title":"","absolute_url":"x","updated_at":"2026-12-21T09:00:00Z"}]}""";
        var c = new GreenhouseConnector(new HttpClient(new FakeHandler().Then(HttpStatusCode.OK, json)), Retry().opt, NoLimit());
        var r = await c.FetchAsync(Acme);
        var j = Assert.Single(r.Jobs);
        Assert.Equal(("greenhouse", "1", "Acme Corp", "Backend Engineer", "Pune, India", true), (j.Source, j.SourceId, j.Company, j.Title, j.Location, j.IsDirectAts));
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero), j.PostedAt);
        Assert.Equal("2", Assert.Single(r.Failures).SourceId);
    }

    [Fact]
    public async Task Lever_paginates_until_a_short_page()
    {
        string P(params int[] ids) => "[" + string.Join(",", ids.Select(i => $$"""{"id":"l{{i}}","text":"Dev {{i}}","hostedUrl":"https://jobs.lever.co/acme/l{{i}}","createdAt":1766300000000,"categories":{"location":"Remote"},"descriptionPlain":"desc"}""")) + "]";
        var h = new FakeHandler().Then(HttpStatusCode.OK, P(1, 2)).Then(HttpStatusCode.OK, P(3, 4)).Then(HttpStatusCode.OK, P(5));
        var r = await new LeverConnector(new HttpClient(h), Retry().opt, NoLimit(), pageSize: 2).FetchAsync(Acme);
        Assert.Equal(5, r.Jobs.Count);
        Assert.Equal(3, h.Urls.Count);
        Assert.Contains("skip=0&limit=2", h.Urls[0]); Assert.Contains("skip=2&limit=2", h.Urls[1]); Assert.Contains("skip=4&limit=2", h.Urls[2]);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1766300000000), r.Jobs[0].PostedAt);
    }

    [Fact]
    public async Task Ashby_skips_unlisted_jobs()
    {
        var json = """{"jobs":[{"id":"a","title":"SRE","jobUrl":"https://jobs.ashbyhq.com/acme/a","publishedAt":"2026-12-20T10:00:00.000+00:00","location":"Bengaluru","descriptionPlain":"x","isListed":true},{"id":"b","title":"Hidden","jobUrl":"u","publishedAt":"2026-12-20T10:00:00Z","isListed":false}]}""";
        var r = await new AshbyConnector(new HttpClient(new FakeHandler().Then(HttpStatusCode.OK, json)), Retry().opt, NoLimit()).FetchAsync(Acme);
        Assert.Equal("a", Assert.Single(r.Jobs).SourceId);
    }

    [Fact]
    public async Task Http_429_backs_off_exponentially_then_succeeds()
    {
        var (opt, delays) = Retry();
        var h = new FakeHandler().Then((HttpStatusCode)429).Then((HttpStatusCode)429).Then(HttpStatusCode.OK, """{"jobs":[]}""");
        await new AshbyConnector(new HttpClient(h), opt, NoLimit()).FetchAsync(Acme);
        Assert.Equal(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) }, delays);
        Assert.Equal(3, h.Urls.Count);
    }

    [Fact]
    public async Task Retry_after_header_is_honoured()
    {
        var (opt, delays) = Retry();
        var h = new FakeHandler().Then((HttpStatusCode)429, "", TimeSpan.FromSeconds(30)).Then(HttpStatusCode.OK, """{"jobs":[]}""");
        await new AshbyConnector(new HttpClient(h), opt, NoLimit()).FetchAsync(Acme);
        Assert.Equal(TimeSpan.FromSeconds(30), Assert.Single(delays));
    }

    [Fact]
    public async Task Client_errors_are_not_retried()
    {
        var h = new FakeHandler().Then(HttpStatusCode.NotFound);
        var ex = await Assert.ThrowsAsync<ConnectorException>(() => new AshbyConnector(new HttpClient(h), Retry().opt, NoLimit()).FetchAsync(Acme));
        Assert.Equal(404, ex.StatusCode); Assert.Single(h.Urls);
    }

    [Fact]
    public async Task After_three_failed_retries_the_board_is_dead_lettered()
    {
        var h = new FakeHandler().Then((HttpStatusCode)429).Then((HttpStatusCode)429).Then((HttpStatusCode)429).Then((HttpStatusCode)429);
        var dlq = new InMemoryDeadLetterQueue();
        var runner = new IngestionRunner(new IJobConnector[] { new GreenhouseConnector(new HttpClient(h), Retry().opt, NoLimit()) }, new InMemoryListingStore(), dlq, new FixedTime(Now));
        var s = await runner.RunAsync("greenhouse", Acme);
        Assert.Equal(4, h.Urls.Count);           // 1 attempt + 3 retries
        Assert.Equal(1, s.DeadLettered);
        var d = Assert.Single(dlq.Items); Assert.Equal("acme", d.Board); Assert.Contains("429", d.Reason);
    }

    [Fact]
    public async Task Runner_ingests_good_jobs_and_dead_letters_bad_ones()
    {
        var json = """{"jobs":[{"id":1,"title":"Dev","absolute_url":"https://g/1","first_published":"2026-12-21T09:00:00Z"},{"id":2,"absolute_url":"https://g/2"}]}""";
        var dlq = new InMemoryDeadLetterQueue(); var store = new InMemoryListingStore();
        var runner = new IngestionRunner(new IJobConnector[] { new GreenhouseConnector(new HttpClient(new FakeHandler().Then(HttpStatusCode.OK, json)), Retry().opt, NoLimit()) }, store, dlq, new FixedTime(Now));
        var s = await runner.RunAsync("greenhouse", Acme);
        Assert.Equal((1, 1), (s.Created, s.DeadLettered)); Assert.Single(store.All()); Assert.Equal("2", Assert.Single(dlq.Items).SourceId);
    }

    [Fact]
    public async Task Rate_limiter_spaces_calls()
    {
        var t = Now; var waits = new List<TimeSpan>();
        var rl = new RateLimiter(TimeSpan.FromSeconds(2), () => t, (d, _) => { waits.Add(d); t += d; return Task.CompletedTask; });
        await rl.WaitAsync(); await rl.WaitAsync(); await rl.WaitAsync();
        Assert.Equal(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2) }, waits);
    }

    // ---------- US-2.2
    [Theory]
    [InlineData("2 hours ago", -120)] [InlineData("30 minutes ago", -30)] [InlineData("1 day ago", -1440)]
    [InlineData("Posted 3 days ago", -4320)] [InlineData("1 week ago", -10080)] [InlineData("just now", 0)] [InlineData("Yesterday", -1440)]
    public void Relative_timestamps_normalize_to_utc(string text, int minutes) =>
        Assert.Equal(Now.AddMinutes(minutes), RelativeTime.Parse(text, Now));

    [Fact] public void Unparseable_relative_time_returns_null() => Assert.Null(RelativeTime.Parse("sometime", Now));

    sealed class FakeSource : IBoardListingSource
    {
        public string Source => "linkedin"; public bool Fail; public List<RawBoardListing> Items = new();
        public Task<IReadOnlyList<RawBoardListing>> SearchAsync(IReadOnlyList<string> k, TimeSpan a, CancellationToken ct)
            => Fail ? throw new HttpRequestException("blocked") : Task.FromResult<IReadOnlyList<RawBoardListing>>(Items);
    }

    [Fact]
    public async Task Board_adapter_normalizes_filters_stale_and_flags_unparseable()
    {
        var src = new FakeSource { Items = { new("1", "https://li/1", "Acme", "Dev", "Pune", "2 hours ago", PosterName: "Priya R"), new("2", "https://li/2", "Acme", "Old", "Pune", "5 days ago"), new("3", "https://li/3", "Acme", "Weird", "Pune", "whenever") } };
        var r = await new BoardAdapterConnector(src, now: () => Now).FetchAsync(new[] { "dev" }, TimeSpan.FromHours(24));
        var j = Assert.Single(r.Jobs);
        Assert.Equal((Now.AddHours(-2), "Priya R", false), (j.PostedAt, j.PosterName, j.IsDirectAts));
        Assert.Equal("3", Assert.Single(r.Failures).SourceId);
    }

    [Fact]
    public async Task Circuit_breaker_trips_after_five_consecutive_failures_then_half_opens_and_recovers()
    {
        var t = Now; var src = new FakeSource { Fail = true };
        var cb = new CircuitBreaker(5, TimeSpan.FromMinutes(5), () => t);
        var ad = new BoardAdapterConnector(src, cb, () => t);
        for (var i = 0; i < 4; i++) { await Assert.ThrowsAsync<HttpRequestException>(() => ad.FetchAsync(new[] { "x" }, TimeSpan.FromHours(1))); Assert.Equal(CircuitState.Closed, cb.State); }
        await Assert.ThrowsAsync<HttpRequestException>(() => ad.FetchAsync(new[] { "x" }, TimeSpan.FromHours(1)));
        Assert.Equal(CircuitState.Open, cb.State);
        await Assert.ThrowsAsync<CircuitOpenException>(() => ad.FetchAsync(new[] { "x" }, TimeSpan.FromHours(1)));   // short-circuited, source not hit
        t += TimeSpan.FromMinutes(5);
        Assert.Equal(CircuitState.HalfOpen, cb.State);
        await Assert.ThrowsAsync<HttpRequestException>(() => ad.FetchAsync(new[] { "x" }, TimeSpan.FromHours(1)));   // failed probe re-opens
        Assert.Equal(CircuitState.Open, cb.State);
        t += TimeSpan.FromMinutes(5); src.Fail = false;
        await ad.FetchAsync(new[] { "x" }, TimeSpan.FromHours(1));
        Assert.Equal(CircuitState.Closed, cb.State);
    }

    [Fact]
    public void A_success_resets_the_consecutive_failure_count()
    {
        var cb = new CircuitBreaker(5);
        for (var i = 0; i < 4; i++) cb.RecordFailure();
        cb.RecordSuccess();
        for (var i = 0; i < 4; i++) cb.RecordFailure();
        Assert.Equal(CircuitState.Closed, cb.State);
    }

    // ---------- US-2.3
    const string Jd = "We are hiring a senior backend engineer to build billing APIs in C# and .NET with PostgreSQL. You will design services, mentor engineers and own reliability.";
    static NormalizedJob Job(string src, string id, string company, string title, string loc, string jd, DateTimeOffset posted, bool direct, string? url = null)
        => new(src, id, company, title, loc, jd, posted, url ?? $"https://{src}/{id}", direct);

    [Fact]
    public void Identical_jd_on_linkedin_and_greenhouse_collapses_to_one_row_with_greenhouse_primary()
    {
        var s = new InMemoryListingStore();
        var a = s.Upsert(Job("linkedin", "li1", "Acme Inc.", "Sr. Backend Engineer", "Pune, Maharashtra, India", Jd, Now.AddHours(-3), false), Now);
        var b = s.Upsert(Job("greenhouse", "gh1", "ACME", "Senior Backend Engineer", "Pune, India", "<p>" + Jd + "</p>", Now.AddHours(-2), true, "https://boards.greenhouse.io/acme/jobs/1"), Now);
        Assert.Equal(UpsertOutcome.Created, a.Outcome); Assert.Equal(UpsertOutcome.Merged, b.Outcome);
        var l = Assert.Single(s.All());
        Assert.Equal("https://boards.greenhouse.io/acme/jobs/1", l.SourceUrl); Assert.Equal("greenhouse", l.SourcePlatform); Assert.True(l.IsDirectAts);
        Assert.Equal(2, l.Sources.Count);
    }

    [Fact]
    public void Reverse_order_keeps_greenhouse_primary_and_does_not_downgrade()
    {
        var s = new InMemoryListingStore();
        s.Upsert(Job("greenhouse", "gh1", "Acme", "Backend Engineer", "Pune", Jd, Now, true), Now);
        s.Upsert(Job("linkedin", "li1", "Acme", "Backend Engineer", "Pune", Jd, Now, false), Now);
        Assert.Equal("greenhouse", Assert.Single(s.All()).SourcePlatform);
    }

    [Fact]
    public void Reingesting_the_same_source_job_is_idempotent()
    {
        var s = new InMemoryListingStore(); var j = Job("lever", "x", "Acme", "Dev", "Remote", Jd, Now, true);
        s.Upsert(j, Now);
        Assert.Equal(UpsertOutcome.Unchanged, s.Upsert(j, Now.AddMinutes(30)).Outcome);
        Assert.Single(Assert.Single(s.All()).Sources);
    }

    [Fact]
    public void Different_jd_for_same_title_is_kept_separate()
    {
        var s = new InMemoryListingStore();
        s.Upsert(Job("lever", "1", "Acme", "Backend Engineer", "Pune", Jd, Now, true), Now);
        s.Upsert(Job("lever", "2", "Acme", "Backend Engineer", "Pune", "Completely different role focused on frontend design systems, accessibility, typography, animation, css architecture and visual QA for consumer mobile apps.", Now, true), Now);
        Assert.Equal(2, s.All().Count);
    }

    [Fact]
    public void Different_locations_or_companies_are_not_merged()
    {
        var s = new InMemoryListingStore();
        s.Upsert(Job("lever", "1", "Acme", "Dev", "Pune", Jd, Now, true), Now);
        s.Upsert(Job("lever", "2", "Acme", "Dev", "Mumbai", Jd, Now, true), Now);
        s.Upsert(Job("lever", "3", "Globex", "Dev", "Pune", Jd, Now, true), Now);
        Assert.Equal(3, s.All().Count);
    }

    [Fact]
    public void Listing_reposted_after_more_than_30_days_is_flagged_stale_repost()
    {
        var s = new InMemoryListingStore();
        s.Upsert(Job("linkedin", "1", "Acme", "Dev", "Pune", Jd, Now.AddDays(-45), false), Now.AddDays(-45));
        Assert.False(Assert.Single(s.All()).StaleRepost);
        s.Upsert(Job("linkedin", "2", "Acme", "Dev", "Pune", Jd, Now, false), Now);
        Assert.True(Assert.Single(s.All()).StaleRepost);
    }

    [Fact]
    public void Repost_within_30_days_is_not_flagged()
    {
        var s = new InMemoryListingStore();
        s.Upsert(Job("linkedin", "1", "Acme", "Dev", "Pune", Jd, Now.AddDays(-10), false), Now);
        s.Upsert(Job("linkedin", "2", "Acme", "Dev", "Pune", Jd, Now, false), Now);
        Assert.False(Assert.Single(s.All()).StaleRepost);
    }

    [Fact]
    public void Normalization_and_simhash_basics()
    {
        Assert.Equal(Canonical.Company("Acme Pvt. Ltd."), Canonical.Company("ACME"));
        Assert.Equal("senior backend engineer", Canonical.Title("Sr. Backend  Engineer!"));
        Assert.Equal("remote", Canonical.Location("Remote - India"));
        Assert.Equal(0, SimHash.Distance(SimHash.Compute(Jd), SimHash.Compute("<b>" + Jd + "</b>")));
        Assert.True(SimHash.Distance(SimHash.Compute(Jd), SimHash.Compute("Pastry chef wanted for artisan bakery, croissants, sourdough, early mornings, tips.")) > 10);
    }
}

sealed class FixedTime : TimeProvider { readonly DateTimeOffset _t; public FixedTime(DateTimeOffset t) => _t = t; public override DateTimeOffset GetUtcNow() => _t; }
