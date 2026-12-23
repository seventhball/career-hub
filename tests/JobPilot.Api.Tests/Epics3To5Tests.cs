using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using JobPilot.Api.Domain;
using JobPilot.Api.Export;
using JobPilot.Api.Ingestion;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace JobPilot.Api.Tests;

public class Epics3To5Tests : IClassFixture<WebApplicationFactory<Program>>
{
    static readonly JsonSerializerOptions J = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    readonly WebApplicationFactory<Program> _f;
    public Epics3To5Tests(WebApplicationFactory<Program> f) => _f = f;

    HttpClient Client(string user = "u_epic35")
    {
        var c = _f.CreateClient();
        c.DefaultRequestHeaders.Add("X-User-Id", user);
        return c;
    }

    static MasterExperience SampleMaster() => new(
        "Jane Doe",
        new()
        {
            new("Acme Corp", "Senior Backend Engineer", new DateOnly(2021, 1, 1), null,
                new() { "Built billing APIs in C# and PostgreSQL serving 2M users", "Cut p99 latency by 40%" }),
        },
        new() { new("State University", "B.Tech CS", 2018) },
        new()
        {
            new("C#", SkillStatus.Verified),
            new("PostgreSQL", SkillStatus.Verified),
            new(".NET", SkillStatus.Verified),
            new("Oracle SQL", SkillStatus.Excluded),
        });

    [Fact]
    public void FactVerification_rejects_excluded_skills_altered_dates_and_invented_metrics()
    {
        var master = SampleMaster();
        var job = new JobListing
        {
            Company = "Stripe", Title = "Backend Engineer", Location = "Remote",
            DescriptionRaw = "Looking for C#, PostgreSQL, Oracle SQL experience.",
            PostedAt = DateTimeOffset.UtcNow
        };

        var tailored = ResumeTailorService.Generate("u1", master, job, DateTimeOffset.UtcNow);
        Assert.True(tailored.VerificationPassed);
        Assert.DoesNotContain("Oracle SQL", tailored.VerifiedSkills, StringComparer.OrdinalIgnoreCase);

        // Adversarial: inject excluded skill & invented metric
        var bad = tailored with
        {
            Summary = tailored.Summary + " Used Oracle SQL to save 99% cost.",
            Roles = new() { tailored.Roles[0] with { StartDate = new DateOnly(2019, 1, 1) } }
        };
        var violations = FactVerificationChecker.Check(master, bad);
        Assert.Contains(violations, v => v.Code == "EXCLUDED_SKILL");
        Assert.Contains(violations, v => v.Code == "INVENTED_METRIC");
        Assert.Contains(violations, v => v.Code == "ALTERED_DATES");
    }

    [Fact]
    public void Export_renders_valid_docx_and_ats_safe_pdf()
    {
        var master = SampleMaster();
        var job = new JobListing { Company = "Linear", Title = "Backend Engineer", Location = "Remote", DescriptionRaw = "C# .NET PostgreSQL", PostedAt = DateTimeOffset.UtcNow };
        var tailored = ResumeTailorService.Generate("u1", master, job, DateTimeOffset.UtcNow);

        var docx = ResumeDocumentExporter.RenderDocx(tailored);
        Assert.True(docx.Length > 1000);

        var pdf = ResumeDocumentExporter.RenderPdf(tailored);
        var lint = ResumeDocumentExporter.LintPdf(pdf, "Jane Doe");
        Assert.True(lint.Passed, string.Join("; ", lint.Warnings));
        Assert.True(lint.NameInTop3Lines);
        Assert.True(lint.ZeroType3Fonts);
        Assert.True(lint.ZeroDashGlitches);
        Assert.InRange(lint.PageCount, 1, 2);
    }

    [Fact]
    public void Outreach_enforces_strict_300_char_linkedin_guardrail()
    {
        var master = SampleMaster();
        var job = new JobListing { Company = "VeryLongCompanyNameInc", Title = "Principal Distributed Systems Backend Engineer", Location = "Remote", DescriptionRaw = "C#", PostedAt = DateTimeOffset.UtcNow };
        var msgs = OutreachGenerator.GenerateAll("u1", master, job, OutreachTone.Direct, DateTimeOffset.UtcNow);

        var note = Assert.Single(msgs, m => m.Channel == OutreachChannel.LinkedInNote);
        Assert.True(note.Body.Length < 300, $"Note length was {note.Body.Length}");
    }

    [Fact]
    public async Task End_to_end_match_tailor_approve_and_idempotent_apply()
    {
        var c = Client("u_e2e");

        // 1. Save master experience
        var putMaster = await c.PutAsJsonAsync("/api/master-experience", SampleMaster(), J);
        putMaster.EnsureSuccessStatusCode();

        // 2. Import a job
        var imp = await c.PostAsJsonAsync("/api/jobs/import", new
        {
            company = "Figma",
            title = "Senior Backend Engineer",
            location = "Remote",
            description = "Build scalable C# and .NET services backed by PostgreSQL.",
            url = "https://figma.com/jobs/123"
        }, J);
        imp.EnsureSuccessStatusCode();

        // 3. Score matches
        var run = await c.PostAsJsonAsync("/api/matches/run", new { }, J);
        run.EnsureSuccessStatusCode();

        var matches = await c.GetFromJsonAsync<JsonElement[]>("/api/matches", J);
        Assert.NotNull(matches);
        Assert.NotEmpty(matches);
        var matchId = matches![0].GetProperty("match").GetProperty("id").GetGuid();
        var jobId = matches[0].GetProperty("job").GetProperty("id").GetGuid();

        // 4. Shortlist
        var sl = await c.PostAsync($"/api/matches/{matchId}/shortlist", null);
        sl.EnsureSuccessStatusCode();

        // 5. Tailor & Approve
        var tailorRes = await c.PostAsync($"/api/tailor/{jobId}", null);
        tailorRes.EnsureSuccessStatusCode();
        var tailored = await tailorRes.Content.ReadFromJsonAsync<TailoredResume>(J);
        Assert.NotNull(tailored);
        Assert.True(tailored!.VerificationPassed);

        var approveRes = await c.PostAsync($"/api/tailor/{tailored.Id}/approve", null);
        approveRes.EnsureSuccessStatusCode();

        // 6. Apply twice -> idempotent (only 1 application record)
        var a1 = await c.PostAsJsonAsync("/api/applications", new { jobListingId = jobId, approvedResumeId = tailored.Id, notes = "Applied via portal" }, J);
        Assert.Equal(HttpStatusCode.Created, a1.StatusCode);
        var a2 = await c.PostAsJsonAsync("/api/applications", new { jobListingId = jobId, approvedResumeId = tailored.Id, notes = "Duplicate click" }, J);
        Assert.Equal(HttpStatusCode.OK, a2.StatusCode);

        var apps = await c.GetFromJsonAsync<ApplicationRecord[]>("/api/applications", J);
        Assert.Single(apps!);

        // 7. Kanban stage transition
        var patch = await c.PatchAsJsonAsync($"/api/applications/{apps![0].Id}/stage", new { stage = ApplicationStage.Interview }, J);
        patch.EnsureSuccessStatusCode();
        var updated = await patch.Content.ReadFromJsonAsync<ApplicationRecord>(J);
        Assert.Equal(ApplicationStage.Interview, updated!.Stage);
        Assert.Equal(2, updated.History.Count);
    }
}
