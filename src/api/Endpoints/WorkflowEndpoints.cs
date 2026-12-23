using JobPilot.Api.Connectors;
using JobPilot.Api.Domain;
using JobPilot.Api.Export;
using JobPilot.Api.Ingestion;
using JobPilot.Api.Security;
using JobPilot.Api.Storage;

namespace JobPilot.Api.Endpoints;

public record RunIngestionRequest(string Source, string BoardId, string? CompanyName);
public record ImportJobRequest(string Company, string Title, string Location, string Description, string? Url);
public record RunMatchRequest(Guid? ProfileId);
public record UpdateTailoredRequest(string Summary, List<TailoredRole> Roles);
public record UpdateOutreachRequest(string? Subject, string Body);
public record CreateApplicationRequest(Guid JobListingId, Guid? ApprovedResumeId, string? Notes);
public record UpdateStageRequest(ApplicationStage Stage);
public record UpdateNotesRequest(string Notes);

public static class WorkflowEndpoints
{
    static string? UserId(HttpContext c) => c.Request.Headers["X-User-Id"].FirstOrDefault() is { Length: > 0 } u ? u : null;
    static IResult Unauth() => Results.Json(new { error = "X-User-Id header required." }, statusCode: 401);

    public static void MapWorkflowEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api");

        // ---- Ingestion & Job Listings (Epic 2 API)
        g.MapPost("/ingestion/run", async (HttpContext c, RunIngestionRequest req, IngestionRunner runner, CancellationToken ct) =>
        {
            if (UserId(c) is null) return Unauth();
            if (string.IsNullOrWhiteSpace(req.Source) || string.IsNullOrWhiteSpace(req.BoardId))
                return Results.BadRequest(new { error = "source and boardId are required." });
            try
            {
                var summary = await runner.RunAsync(req.Source.Trim(), new BoardRef(req.BoardId.Trim(), req.CompanyName?.Trim() ?? req.BoardId.Trim()), ct);
                return Results.Ok(summary);
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });

        g.MapPost("/jobs/import", (HttpContext c, ImportJobRequest req, IListingStore store, TimeProvider tp) =>
        {
            if (UserId(c) is null) return Unauth();
            if (string.IsNullOrWhiteSpace(req.Company) || string.IsNullOrWhiteSpace(req.Title))
                return Results.BadRequest(new { error = "company and title are required." });
            var now = tp.GetUtcNow();
            var url = string.IsNullOrWhiteSpace(req.Url) ? $"manual://{Guid.NewGuid():N}" : req.Url.Trim();
            var job = new NormalizedJob("manual", Guid.NewGuid().ToString("N"), req.Company.Trim(), req.Title.Trim(),
                req.Location?.Trim() ?? "Remote", req.Description ?? "", now, url, false);
            return Results.Ok(store.Upsert(job, now));
        });

        g.MapGet("/jobs", (HttpContext c, IListingStore store) =>
            UserId(c) is null ? Unauth() : Results.Ok(store.All().OrderByDescending(j => j.PostedAt)));

        // ---- Epic 3: Hybrid Matching & Explainable Curation
        g.MapPost("/matches/run", (HttpContext c, RunMatchRequest? req, IProfileStore profiles, IListingStore listings, IJobWorkflowStore wf, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var master = profiles.GetMaster(u);
            if (master is null) return Results.BadRequest(new { error = "Save Master Experience first." });
            var profile = req?.ProfileId is { } pid
                ? profiles.GetProfile(u, pid)
                : profiles.ListProfiles(u).FirstOrDefault(p => p.Active) ?? profiles.ListProfiles(u).FirstOrDefault();

            var now = tp.GetUtcNow();
            var jobs = listings.All();
            var scored = jobs.Select(j => MatchingEngine.Score(u, master, j, profile, now)).ToList();
            wf.SaveMatches(u, scored);
            return Results.Ok(new { scoredCount = scored.Count });
        });

        g.MapGet("/matches", (HttpContext c, bool? includeDismissed, IListingStore listings, IJobWorkflowStore wf) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var jobsById = listings.All().ToDictionary(j => j.Id);
            var list = wf.ListMatches(u)
                .Where(m => includeDismissed == true || m.Status != MatchStatus.Dismissed)
                .Select(m => new { match = m, job = jobsById.GetValueOrDefault(m.JobListingId) })
                .Where(x => x.job is not null);
            return Results.Ok(list);
        });

        g.MapPost("/matches/{id:guid}/shortlist", (HttpContext c, Guid id, IJobWorkflowStore wf) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var m = wf.GetMatch(u, id); if (m is null) return Results.NotFound();
            var updated = m with { Status = MatchStatus.Shortlisted };
            wf.UpdateMatch(updated);
            return Results.Ok(updated);
        });

        g.MapPost("/matches/{id:guid}/dismiss", (HttpContext c, Guid id, IJobWorkflowStore wf) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var m = wf.GetMatch(u, id); if (m is null) return Results.NotFound();
            var updated = m with { Status = MatchStatus.Dismissed };
            wf.UpdateMatch(updated);
            return Results.Ok(updated);
        });

        // ---- Epic 4: Grounded Tailoring, Diff & ATS-Safe Export
        g.MapPost("/tailor/{jobId:guid}", (HttpContext c, Guid jobId, IProfileStore profiles, IListingStore listings, IJobWorkflowStore wf, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var master = profiles.GetMaster(u); if (master is null) return Results.BadRequest(new { error = "Master Experience required." });
            var job = listings.All().FirstOrDefault(j => j.Id == jobId); if (job is null) return Results.NotFound();
            var tailored = ResumeTailorService.Generate(u, master, job, tp.GetUtcNow());
            wf.SaveTailored(tailored);
            return Results.Ok(tailored);
        });

        g.MapGet("/tailor/{id:guid}", (HttpContext c, Guid id, IJobWorkflowStore wf) =>
            UserId(c) is not { } u ? Unauth() : wf.GetTailored(u, id) is { } t ? Results.Ok(t) : Results.NotFound());

        g.MapPut("/tailor/{id:guid}", (HttpContext c, Guid id, UpdateTailoredRequest req, IProfileStore profiles, IJobWorkflowStore wf) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var existing = wf.GetTailored(u, id); if (existing is null) return Results.NotFound();
            if (existing.ApprovedAt is not null) return Results.BadRequest(new { error = "Approved resume is locked." });
            var master = profiles.GetMaster(u); if (master is null) return Results.BadRequest(new { error = "Master Experience required." });

            var updated = existing with { Summary = req.Summary, Roles = req.Roles };
            var violations = FactVerificationChecker.Check(master, updated);
            updated = updated with { VerificationPassed = violations.Count == 0, Violations = violations };
            wf.SaveTailored(updated);
            return Results.Ok(updated);
        });

        g.MapPost("/tailor/{id:guid}/approve", (HttpContext c, Guid id, IJobWorkflowStore wf, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var existing = wf.GetTailored(u, id); if (existing is null) return Results.NotFound();
            if (!existing.VerificationPassed)
                return Results.BadRequest(new { error = "Cannot approve resume with fact-verification violations.", violations = existing.Violations });
            var approved = existing with { ApprovedAt = tp.GetUtcNow() };
            wf.SaveTailored(approved);
            return Results.Ok(approved);
        });

        g.MapGet("/tailor/{id:guid}/lint", (HttpContext c, Guid id, IJobWorkflowStore wf) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var t = wf.GetTailored(u, id); if (t is null) return Results.NotFound();
            var pdf = ResumeDocumentExporter.RenderPdf(t);
            return Results.Ok(ResumeDocumentExporter.LintPdf(pdf, t.FullName));
        });

        g.MapGet("/tailor/{id:guid}/export", (HttpContext c, Guid id, string? format, IJobWorkflowStore wf) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var t = wf.GetTailored(u, id); if (t is null) return Results.NotFound();
            if (string.Equals(format, "docx", StringComparison.OrdinalIgnoreCase))
            {
                var bytes = ResumeDocumentExporter.RenderDocx(t);
                return Results.File(bytes, "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "tailored-resume.docx");
            }
            var pdf = ResumeDocumentExporter.RenderPdf(t);
            return Results.File(pdf, "application/pdf", "tailored-resume.pdf");
        });

        // ---- Epic 5: Outreach, Assisted Apply Packet & Kanban CRM
        g.MapPost("/outreach/{jobId:guid}/generate", (HttpContext c, Guid jobId, OutreachTone? tone, IProfileStore profiles, IListingStore listings, IJobWorkflowStore wf, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var master = profiles.GetMaster(u); if (master is null) return Results.BadRequest(new { error = "Master Experience required." });
            var job = listings.All().FirstOrDefault(j => j.Id == jobId); if (job is null) return Results.NotFound();
            var msgs = OutreachGenerator.GenerateAll(u, master, job, tone ?? OutreachTone.Warm, tp.GetUtcNow());
            wf.SaveOutreachBatch(u, jobId, msgs);
            return Results.Ok(msgs);
        });

        g.MapGet("/outreach/{jobId:guid}", (HttpContext c, Guid jobId, IJobWorkflowStore wf) =>
            UserId(c) is not { } u ? Unauth() : Results.Ok(wf.ListOutreach(u, jobId)));

        g.MapPut("/outreach/{id:guid}", (HttpContext c, Guid id, UpdateOutreachRequest req, IJobWorkflowStore wf, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var msg = wf.GetOutreach(u, id); if (msg is null) return Results.NotFound();
            if (msg.Channel == OutreachChannel.LinkedInNote && req.Body.Length >= 300)
                return Results.BadRequest(new { error = "LinkedIn connection note must be strictly under 300 characters." });
            var updated = msg with { Subject = req.Subject, Body = req.Body, UpdatedAt = tp.GetUtcNow() };
            wf.UpdateOutreach(updated);
            return Results.Ok(updated);
        });

        g.MapGet("/apply-packet/{jobId:guid}", (HttpContext c, Guid jobId, IProfileStore profiles, IListingStore listings, IJobWorkflowStore wf, IFieldEncryptor enc) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var job = listings.All().FirstOrDefault(j => j.Id == jobId); if (job is null) return Results.NotFound();
            var resume = wf.GetLatestTailoredForJob(u, jobId);
            var vault = profiles.GetVault(u).Select(v => new { key = v.Key, value = enc.Decrypt(v.Stored), sensitive = v.Sensitive }).ToList();
            var outreach = wf.ListOutreach(u, jobId);
            var existingApp = wf.GetApplicationByJob(u, jobId);
            return Results.Ok(new { job, resume, vault, outreach, application = existingApp });
        });

        g.MapPost("/applications", (HttpContext c, CreateApplicationRequest req, IListingStore listings, IJobWorkflowStore wf, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var existing = wf.GetApplicationByJob(u, req.JobListingId);
            if (existing is not null) return Results.Ok(existing); // Idempotent per (user_id, job_id)
            var job = listings.All().FirstOrDefault(j => j.Id == req.JobListingId); if (job is null) return Results.NotFound();
            var now = tp.GetUtcNow();
            var appRec = new ApplicationRecord(
                Guid.NewGuid(), u, job.Id, job.CanonicalHash, job.Company, job.Title, job.SourceUrl,
                job.DescriptionRaw, req.ApprovedResumeId ?? wf.GetLatestTailoredForJob(u, job.Id)?.Id,
                ApplicationStage.Applied, req.Notes ?? "", now, now,
                new List<StageAuditEntry> { new(ApplicationStage.Shortlisted, ApplicationStage.Applied, now) });
            wf.SaveApplication(appRec);
            return Results.Created($"/api/applications/{appRec.Id}", appRec);
        });

        g.MapGet("/applications", (HttpContext c, IJobWorkflowStore wf) =>
            UserId(c) is not { } u ? Unauth() : Results.Ok(wf.ListApplications(u)));

        g.MapPatch("/applications/{id:guid}/stage", (HttpContext c, Guid id, UpdateStageRequest req, IJobWorkflowStore wf, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var appRec = wf.GetApplication(u, id); if (appRec is null) return Results.NotFound();
            if (appRec.Stage == req.Stage) return Results.Ok(appRec);
            var now = tp.GetUtcNow();
            var hist = appRec.History.ToList();
            hist.Add(new StageAuditEntry(appRec.Stage, req.Stage, now));
            var updated = appRec with { Stage = req.Stage, UpdatedAt = now, History = hist };
            wf.SaveApplication(updated);
            return Results.Ok(updated);
        });

        g.MapPatch("/applications/{id:guid}/notes", (HttpContext c, Guid id, UpdateNotesRequest req, IJobWorkflowStore wf, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var appRec = wf.GetApplication(u, id); if (appRec is null) return Results.NotFound();
            var updated = appRec with { Notes = req.Notes, UpdatedAt = tp.GetUtcNow() };
            wf.SaveApplication(updated);
            return Results.Ok(updated);
        });
    }
}
