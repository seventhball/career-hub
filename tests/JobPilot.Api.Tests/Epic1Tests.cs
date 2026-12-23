using System.Net;
using System.Net.Http.Json;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using JobPilot.Api.Domain;
using JobPilot.Api.Parsing;
using JobPilot.Api.Security;
using JobPilot.Api.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JobPilot.Api.Tests;

public class Epic1Tests : IClassFixture<WebApplicationFactory<Program>>
{
    static readonly System.Text.Json.JsonSerializerOptions J = new(System.Text.Json.JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    readonly WebApplicationFactory<Program> _f;
    public Epic1Tests(WebApplicationFactory<Program> f) => _f = f;

    HttpClient Client(string user = "u1") { var c = _f.CreateClient(); c.DefaultRequestHeaders.Add("X-User-Id", user); return c; }

    const string Resume = """
        Jane Doe
        jane@example.com

        EXPERIENCE
        Acme Corp | Senior Backend Engineer  Jan 2021 - Present
        • Built billing APIs serving 2M users
        • Cut p99 latency by 40%
        Globex | Software Engineer  06/2018 – Dec 2020
        - Migrated monolith to services
        - Mentored 3 juniors

        EDUCATION
        State University | B.Tech Computer Science | 2018

        SKILLS
        C#, .NET, PostgreSQL, Oracle SQL
        """;

    // ---------- US-1.1
    [Fact]
    public void Parser_extracts_all_companies_dates_and_keeps_bullets_with_their_employer()
    {
        var m = ResumeParser.Parse(Resume.Split('\n'));
        Assert.Equal("Jane Doe", m.FullName);
        Assert.Equal(2, m.Roles.Count);
        Assert.Equal(("Acme Corp", "Senior Backend Engineer", new DateOnly(2021, 1, 1), (DateOnly?)null), (m.Roles[0].Company, m.Roles[0].Title, m.Roles[0].StartDate, m.Roles[0].EndDate));
        Assert.Equal(("Globex", new DateOnly(2018, 6, 1), new DateOnly(2020, 12, 1)), (m.Roles[1].Company, m.Roles[1].StartDate, m.Roles[1].EndDate!.Value));
        Assert.Equal(new[] { "Built billing APIs serving 2M users", "Cut p99 latency by 40%" }, m.Roles[0].Bullets);
        Assert.Equal(new[] { "Migrated monolith to services", "Mentored 3 juniors" }, m.Roles[1].Bullets);
        Assert.Single(m.Education); Assert.Equal(2018, m.Education[0].EndYear);
    }

    [Fact]
    public void Parsed_skills_default_to_unreviewed_never_verified()
    {
        var m = ResumeParser.Parse(Resume.Split('\n'));
        Assert.Equal(4, m.Skills.Count);
        Assert.All(m.Skills, s => Assert.Equal(SkillStatus.Unreviewed, s.Status));
    }

    [Fact]
    public void Validator_rejects_bad_dates_empty_fields_and_conflicting_skills()
    {
        var today = new DateOnly(2026, 12, 21);
        var bad = new MasterExperience("x", new()
        {
            new Role("", "Dev", new DateOnly(2020, 1, 1), null, new()),
            new Role("Co", "Dev", new DateOnly(2020, 5, 1), new DateOnly(2020, 1, 1), new()),
            new Role("Co", "Dev", new DateOnly(2030, 1, 1), null, new()),
        }, new(), new() { new("C#", SkillStatus.Verified), new("c#", SkillStatus.Excluded) });
        var errs = MasterExperienceValidator.Validate(bad, today);
        Assert.Contains(errs, e => e.Contains("roles[0].company"));
        Assert.Contains(errs, e => e.Contains("endDate is before"));
        Assert.Contains(errs, e => e.Contains("future"));
        Assert.Contains(errs, e => e.Contains("conflicting"));
    }

    [Fact]
    public async Task Api_rejects_invalid_master_experience_and_persists_valid()
    {
        var c = Client("mx");
        var bad = new MasterExperience("A", new() { new Role("", "T", new DateOnly(2020, 1, 1), null, new()) }, new(), new());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/master-experience", bad)).StatusCode);

        var ok = new MasterExperience("A", new() { new Role("Co", "T", new DateOnly(2020, 1, 1), null, new() { "did x" }) }, new(),
            new() { new("C#", SkillStatus.Verified), new("Oracle SQL", SkillStatus.Excluded) });
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync("/api/master-experience", ok)).StatusCode);
        var got = await c.GetFromJsonAsync<MasterExperience>("/api/master-experience", J);
        Assert.Equal(SkillStatus.Excluded, got!.Skills.Single(s => s.Name == "Oracle SQL").Status);
    }

    [Fact]
    public async Task Upload_docx_returns_parsed_draft()
    {
        var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document, true))
        {
            var main = doc.AddMainDocumentPart(); main.Document = new Document(new Body());
            foreach (var l in Resume.Split('\n')) main.Document.Body!.Append(new Paragraph(new Run(new Text(l.TrimEnd('\r')))));
            main.Document.Save();
        }
        ms.Position = 0;
        var form = new MultipartFormDataContent { { new StreamContent(ms), "file", "resume.docx" } };
        var res = await Client("up").PostAsync("/api/resume/upload", form);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("Acme Corp", body); Assert.Contains("Globex", body);
    }

    [Fact]
    public async Task Upload_rejects_unsupported_type()
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(new byte[] { 1, 2, 3 }), "file", "resume.exe" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await Client("up2").PostAsync("/api/resume/upload", form)).StatusCode);
    }

    // ---------- US-1.2
    static SearchProfileInput Input(bool active = false, Freshness f = Freshness.H24) => new(
        "Backend", new() { "backend" }, new() { "intern" }, new() { "Pune" }, new() { WorkMode.Remote, WorkMode.Hybrid },
        2000000, f, new() { "BadCo" }, new() { "GoodCo" }, active);

    [Fact]
    public async Task SearchProfile_crud_and_validation()
    {
        var c = Client("sp");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/search-profiles", Input() with { Name = " " })).StatusCode);
        var created = await c.PostAsJsonAsync("/api/search-profiles", Input());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var p = (await created.Content.ReadFromJsonAsync<SearchProfile>(J))!;
        Assert.Single(await c.GetFromJsonAsync<List<SearchProfile>>("/api/search-profiles", J) ?? new());
        Assert.Equal(HttpStatusCode.OK, (await c.PutAsJsonAsync($"/api/search-profiles/{p.Id}", Input(f: Freshness.D7))).StatusCode);
        Assert.Equal(168, (await c.GetFromJsonAsync<SearchProfile>($"/api/search-profiles/{p.Id}", J))!.MaxAgeHours);
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/search-profiles/{p.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/search-profiles/{p.Id}")).StatusCode);
    }

    [Fact]
    public async Task Activating_a_profile_schedules_next_ingestion_run()
    {
        var sch = (InMemoryIngestionScheduler)_f.Services.GetRequiredService<IIngestionScheduler>();
        var c = Client("sched");
        var p = (await (await c.PostAsJsonAsync("/api/search-profiles", Input(active: false))).Content.ReadFromJsonAsync<SearchProfile>(J))!;
        Assert.DoesNotContain(sch.Scheduled, s => s.ProfileId == p.Id);
        await c.PutAsJsonAsync($"/api/search-profiles/{p.Id}", Input(active: true));
        Assert.Contains(sch.Scheduled, s => s.ProfileId == p.Id && s.UserId == "sched");
    }

    [Fact]
    public async Task Profiles_are_isolated_per_user()
    {
        var p = (await (await Client("a").PostAsJsonAsync("/api/search-profiles", Input())).Content.ReadFromJsonAsync<SearchProfile>(J))!;
        Assert.Equal(HttpStatusCode.NotFound, (await Client("b").GetAsync($"/api/search-profiles/{p.Id}")).StatusCode);
    }

    [Fact]
    public void Query_evaluation_excludes_blocked_companies_and_stale_postings()
    {
        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var p = SearchProfileRules.Build(Guid.NewGuid(), Input());
        JobCandidate J(string co, string title, double ageH, WorkMode m = WorkMode.Remote) => new(co, title, "Pune", m, now.AddHours(-ageH));
        Assert.True(SearchProfileRules.Matches(p, J("Acme", "Senior Backend Engineer", 3), now));
        Assert.False(SearchProfileRules.Matches(p, J("badco", "Backend Engineer", 1), now));      // blocklist, case-insensitive
        Assert.False(SearchProfileRules.Matches(p, J("Acme", "Backend Engineer", 25), now));       // older than max_age_hours
        Assert.False(SearchProfileRules.Matches(p, J("Acme", "Backend Intern", 1), now));          // excluded term
        Assert.False(SearchProfileRules.Matches(p, J("Acme", "Backend Engineer", 1, WorkMode.Onsite), now));
    }

    // ---------- US-1.3
    [Fact]
    public void Encryptor_roundtrips_and_uses_random_nonce()
    {
        var e = new AesGcmFieldEncryptor(new byte[32]);
        var a = e.Encrypt("secret"); var b = e.Encrypt("secret");
        Assert.NotEqual(a, b); Assert.DoesNotContain("secret", a);
        Assert.Equal("secret", e.Decrypt(a));
        var tampered = Convert.FromBase64String(a); tampered[^1] ^= 1;
        Assert.ThrowsAny<Exception>(() => e.Decrypt(Convert.ToBase64String(tampered)));
        Assert.Throws<ArgumentException>(() => new AesGcmFieldEncryptor(new byte[16]));
    }

    [Fact]
    public async Task QaVault_roundtrip_encrypts_at_rest_and_masks_sensitive_values()
    {
        var c = Client("qa");
        var entries = new List<QaEntry>
        {
            new("notice_period", "30 days", false, false),
            new("expected_ctc", "4500000", false, false),
            new("favourite_color", "blue", false, true),
        };
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync("/api/qa-vault", entries)).StatusCode);

        var stored = _f.Services.GetRequiredService<IProfileStore>().GetVault("qa");
        Assert.All(stored, s => Assert.DoesNotContain(s.Stored, new[] { "30 days", "4500000", "blue" }));
        Assert.All(stored, s => Assert.DoesNotContain("4500000", s.Stored));

        var masked = (await c.GetFromJsonAsync<List<QaEntry>>("/api/qa-vault", J))!;
        Assert.NotEqual("4500000", masked.Single(x => x.Key == "expected_ctc").Value);
        Assert.Equal("30 days", masked.Single(x => x.Key == "notice_period").Value);
        Assert.True(masked.Single(x => x.Key == "favourite_color").Custom);
        var revealed = (await c.GetFromJsonAsync<List<QaEntry>>("/api/qa-vault?reveal=true", J))!;
        Assert.Equal("4500000", revealed.Single(x => x.Key == "expected_ctc").Value);
    }

    [Fact]
    public async Task QaVault_rejects_duplicates_and_empty_values()
    {
        var c = Client("qa2");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/qa-vault", new[] { new QaEntry("a", "1", false, true), new QaEntry("A", "2", false, true) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/qa-vault", new[] { new QaEntry("a", " ", false, true) })).StatusCode);
    }

    [Fact]
    public async Task Requests_without_user_header_are_unauthorized()
        => Assert.Equal(HttpStatusCode.Unauthorized, (await _f.CreateClient().GetAsync("/api/search-profiles")).StatusCode);
}
