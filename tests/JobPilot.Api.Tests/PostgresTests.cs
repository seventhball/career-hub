using System.Net;
using System.Net.Http.Json;
using JobPilot.Api.Connectors;
using JobPilot.Api.Domain;
using JobPilot.Api.Ingestion;
using JobPilot.Api.Persistence;
using JobPilot.Api.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JobPilot.Api.Tests;

/// Runs only when JOBPILOT_TEST_PG points at a disposable PostgreSQL database, e.g.
///   Host=127.0.0.1;Port=54329;Database=jobpilot_test;Username=jobpilot
/// WARNING: the database is wiped (all tables dropped and recreated via migrations).
public sealed class FactPgAttribute : FactAttribute
{
    public const string Var = "JOBPILOT_TEST_PG";
    public FactPgAttribute() { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Var))) Skip = $"Set {Var} to run Postgres integration tests."; }
}

public class PostgresFixture : IDisposable
{
    public string? Conn { get; } = Environment.GetEnvironmentVariable(FactPgAttribute.Var);
    public IDbContextFactory<JobPilotDbContext>? Factory { get; }
    public PostgresFixture()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        var sc = new ServiceCollection().AddDbContextFactory<JobPilotDbContext>(o => o.UseNpgsql(Conn)).BuildServiceProvider();
        Factory = sc.GetRequiredService<IDbContextFactory<JobPilotDbContext>>();
        using var db = Factory.CreateDbContext();
        db.Database.EnsureDeleted();
        db.Database.Migrate();   // also proves the committed migration matches the model
    }
    public void Clean()
    {
        using var db = Factory!.CreateDbContext();
        db.Database.ExecuteSqlRaw("TRUNCATE master_experience, qa_vault, search_profiles, job_listings, dead_letters, job_matches, tailored_resumes, outreach_messages, applications RESTART IDENTITY");
    }
    public void Dispose() { }
}

public class PostgresTests : IClassFixture<PostgresFixture>
{
    readonly PostgresFixture _pg;
    static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    public PostgresTests(PostgresFixture pg) => _pg = pg;

    [FactPg]
    public void Master_experience_roundtrips_through_jsonb_and_upserts()
    {
        _pg.Clean(); var s = new PostgresProfileStore(_pg.Factory!, TimeProvider.System);
        Assert.Null(s.GetMaster("u"));
        var m = new MasterExperience("Jane", new() { new Role("Acme", "Dev", new DateOnly(2020, 1, 1), null, new() { "did x" }) }, new() { new("MIT", "BS", 2019) },
            new() { new("C#", SkillStatus.Verified), new("Oracle SQL", SkillStatus.Excluded) });
        s.SaveMaster("u", m);
        var got = s.GetMaster("u")!;
        Assert.Equal(new DateOnly(2020, 1, 1), got.Roles[0].StartDate); Assert.Null(got.Roles[0].EndDate);
        Assert.Equal(SkillStatus.Excluded, got.Skills[1].Status);
        s.SaveMaster("u", m with { FullName = "Jane D" });
        Assert.Equal("Jane D", s.GetMaster("u")!.FullName);
        Assert.Null(s.GetMaster("other"));
    }

    [FactPg]
    public void Search_profiles_crud_and_user_scoping()
    {
        _pg.Clean(); var s = new PostgresProfileStore(_pg.Factory!, TimeProvider.System);
        var p = SearchProfileRules.Build(Guid.NewGuid(), new("Backend", new() { "backend" }, new() { "intern" }, new() { "Pune" }, new() { WorkMode.Remote, WorkMode.Hybrid }, 100, Freshness.H48, new() { "BadCo" }, new() { "GoodCo" }, true));
        s.SaveProfile("a", p);
        var got = s.GetProfile("a", p.Id)!;
        Assert.Equal(new[] { WorkMode.Remote, WorkMode.Hybrid }, got.WorkModes); Assert.Equal(Freshness.H48, got.Freshness);
        Assert.Equal(new[] { "BadCo" }, got.CompanyBlocklist); Assert.True(got.Active); Assert.Equal(48, got.MaxAgeHours);
        Assert.Null(s.GetProfile("b", p.Id));                       // other user cannot read it
        Assert.ThrowsAny<DbUpdateException>(() => s.SaveProfile("b", p with { Name = "hijack" }));   // another user cannot overwrite (or reuse the id of) a's profile
        Assert.Equal("Backend", s.GetProfile("a", p.Id)!.Name);
        Assert.False(s.DeleteProfile("b", p.Id)); Assert.NotNull(s.GetProfile("a", p.Id));
        s.SaveProfile("a", got with { Name = "Renamed", Active = false });
        Assert.Equal("Renamed", Assert.Single(s.ListProfiles("a")).Name);
        Assert.True(s.DeleteProfile("a", p.Id)); Assert.Empty(s.ListProfiles("a"));
    }

    [FactPg]
    public void Qa_vault_replaces_atomically_and_keeps_order()
    {
        _pg.Clean(); var s = new PostgresProfileStore(_pg.Factory!, TimeProvider.System);
        s.SaveVault("u", new[] { ("b", "cipher1", false, true), ("a", "cipher2", true, false) });
        s.SaveVault("u", new[] { ("z", "cipher3", false, true), ("a", "cipher4", true, false) });
        Assert.Equal(new[] { "z", "a" }, s.GetVault("u").Select(x => x.Key));
        Assert.Equal("cipher4", s.GetVault("u")[1].Stored);
    }

    [FactPg]
    public void Listing_upsert_merges_across_sources_and_persists()
    {
        _pg.Clean(); var st = new PostgresListingStore(_pg.Factory!);
        const string jd = "We are hiring a senior backend engineer to build billing APIs in C# and .NET with PostgreSQL. You will design services, mentor engineers and own reliability.";
        var a = st.Upsert(new("linkedin", "li1", "Acme Inc.", "Sr. Backend Engineer", "Pune, India", jd, Now.AddHours(-3), "https://li/1", false), Now);
        var b = st.Upsert(new("greenhouse", "gh1", "ACME", "Senior Backend Engineer", "Pune", "<p>" + jd + "</p>", Now.AddHours(-2), "https://gh/1", true), Now);
        Assert.Equal((UpsertOutcome.Created, UpsertOutcome.Merged), (a.Outcome, b.Outcome));
        var l = Assert.Single(st.All());
        Assert.Equal("https://gh/1", l.SourceUrl); Assert.True(l.IsDirectAts); Assert.Equal(2, l.Sources.Count);
        Assert.Equal(UpsertOutcome.Unchanged, st.Upsert(new("greenhouse", "gh1", "ACME", "Senior Backend Engineer", "Pune", jd, Now.AddHours(-2), "https://gh/1", true), Now).Outcome);
        Assert.Equal(l.SimHash, Assert.Single(st.All()).SimHash);   // ulong <-> bigint round trip is lossless
    }

    [FactPg]
    public void Stale_repost_flag_persists()
    {
        _pg.Clean(); var st = new PostgresListingStore(_pg.Factory!);
        st.Upsert(new("linkedin", "1", "Acme", "Dev", "Pune", "same jd text here for dedup purposes", Now.AddDays(-45), "u1", false), Now);
        st.Upsert(new("linkedin", "2", "Acme", "Dev", "Pune", "same jd text here for dedup purposes", Now, "u2", false), Now);
        Assert.True(Assert.Single(st.All()).StaleRepost);
    }

    [FactPg]
    public async Task Concurrent_ingestion_of_the_same_job_never_creates_duplicates()
    {
        _pg.Clean(); var st = new PostgresListingStore(_pg.Factory!);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Task.Run(() =>
            st.Upsert(new($"src{i}", $"id{i}", "Acme", "Backend Engineer", "Pune", "identical job description for the race test", Now, $"https://x/{i}", false), Now))));
        var l = Assert.Single(st.All());
        Assert.Equal(12, l.Sources.Count);
    }

    [FactPg]
    public void Dead_letters_persist_in_order()
    {
        _pg.Clean(); var q = new PostgresDeadLetterQueue(_pg.Factory!);
        q.Add(new("greenhouse", "acme", null, "HTTP 429", Now)); q.Add(new("lever", "x", "7", "bad job", Now));
        Assert.Equal(new[] { "greenhouse", "lever" }, q.Items.Select(i => i.Source)); Assert.Equal("7", q.Items[1].SourceId);
    }

    [FactPg]
    public async Task Api_end_to_end_stores_vault_values_encrypted_in_the_database()
    {
        _pg.Clean();
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:JobPilot"] = _pg.Conn })));
        var c = app.CreateClient(); c.DefaultRequestHeaders.Add("X-User-Id", "e2e");
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync("/api/qa-vault", new[] { new QaEntry("expected_ctc", "4500000", false, false) })).StatusCode);
        using var db = _pg.Factory!.CreateDbContext();
        var raw = db.Database.SqlQueryRaw<string>("SELECT stored_value AS \"Value\" FROM qa_vault").ToList();
        Assert.DoesNotContain("4500000", Assert.Single(raw));
        var back = await c.GetFromJsonAsync<List<QaEntry>>("/api/qa-vault?reveal=true", new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Equal("4500000", Assert.Single(back!).Value);
    }
}
