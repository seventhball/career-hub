using JobPilot.Api.Domain;
using JobPilot.Api.Parsing;
using JobPilot.Api.Security;
using JobPilot.Api.Storage;

namespace JobPilot.Api.Endpoints;

public static class ProfileEndpoints
{
    // TODO(US-0.1 auth): replace the X-User-Id header with the JWT subject claim.
    static string? UserId(HttpContext c) => c.Request.Headers["X-User-Id"].FirstOrDefault() is { Length: > 0 } u ? u : null;
    static IResult Unauth() => Results.Json(new { error = "X-User-Id header required (placeholder for auth)." }, statusCode: 401);
    static IResult Invalid(List<string> errors) => Results.BadRequest(new { errors });

    public static void MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api");

        // ---- US-1.1 Master Experience Bank
        g.MapPost("/resume/upload", async (HttpContext c, IProfileStore store, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            if (!c.Request.HasFormContentType) return Invalid(new() { "multipart/form-data with a 'file' field is required." });
            var file = (await c.Request.ReadFormAsync()).Files.GetFile("file");
            if (file is null || file.Length == 0) return Invalid(new() { "file is required." });
            if (file.Length > 5_000_000) return Invalid(new() { "file exceeds 5 MB." });
            MasterExperience parsed;
            try
            {
                await using var s = file.OpenReadStream();
                var ms = new MemoryStream(); await s.CopyToAsync(ms); ms.Position = 0;
                parsed = ResumeParser.Parse(ResumeTextExtractor.ExtractLines(ms, file.FileName));
            }
            catch (NotSupportedException ex) { return Invalid(new() { ex.Message }); }
            catch (Exception) { return Invalid(new() { "Could not read the file; it may be corrupt or password protected." }); }
            // Parsed output is a draft: user reviews/tags skills and PUTs it before it becomes the source of truth.
            return Results.Ok(new { draft = parsed, validation = MasterExperienceValidator.Validate(parsed, DateOnly.FromDateTime(tp.GetUtcNow().Date)) });
        });

        g.MapGet("/master-experience", (HttpContext c, IProfileStore store) =>
            UserId(c) is { } u ? Results.Ok(store.GetMaster(u) ?? MasterExperience.Empty) : Unauth());

        g.MapPut("/master-experience", (HttpContext c, MasterExperience body, IProfileStore store, TimeProvider tp) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var errs = MasterExperienceValidator.Validate(body, DateOnly.FromDateTime(tp.GetUtcNow().Date));
            if (errs.Count > 0) return Invalid(errs);
            store.SaveMaster(u, body);
            return Results.Ok(body);
        });

        // ---- US-1.2 Search profiles
        g.MapGet("/search-profiles", (HttpContext c, IProfileStore s) => UserId(c) is { } u ? Results.Ok(s.ListProfiles(u)) : Unauth());
        g.MapGet("/search-profiles/{id:guid}", (HttpContext c, Guid id, IProfileStore s) =>
            UserId(c) is not { } u ? Unauth() : s.GetProfile(u, id) is { } p ? Results.Ok(p) : Results.NotFound());
        g.MapPost("/search-profiles", (HttpContext c, SearchProfileInput i, IProfileStore s, IIngestionScheduler sch) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var errs = SearchProfileRules.Validate(i); if (errs.Count > 0) return Invalid(errs);
            var p = SearchProfileRules.Build(Guid.NewGuid(), i);
            s.SaveProfile(u, p);
            if (p.Active) sch.ScheduleNextRun(u, p.Id);
            return Results.Created($"/api/search-profiles/{p.Id}", p);
        });
        g.MapPut("/search-profiles/{id:guid}", (HttpContext c, Guid id, SearchProfileInput i, IProfileStore s, IIngestionScheduler sch) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var existing = s.GetProfile(u, id); if (existing is null) return Results.NotFound();
            var errs = SearchProfileRules.Validate(i); if (errs.Count > 0) return Invalid(errs);
            var p = SearchProfileRules.Build(id, i);
            s.SaveProfile(u, p);
            if (p.Active && !existing.Active) sch.ScheduleNextRun(u, id);   // toggling active schedules the next run
            return Results.Ok(p);
        });
        g.MapDelete("/search-profiles/{id:guid}", (HttpContext c, Guid id, IProfileStore s) =>
            UserId(c) is not { } u ? Unauth() : s.DeleteProfile(u, id) ? Results.NoContent() : Results.NotFound());

        // ---- US-1.3 Q&A vault (values encrypted at rest; responses mask sensitive values unless ?reveal=true)
        g.MapGet("/qa-vault", (HttpContext c, bool? reveal, IProfileStore s, IFieldEncryptor enc) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var items = s.GetVault(u).Select(x =>
            {
                var plain = enc.Decrypt(x.Stored);
                return new QaEntry(x.Key, x.Sensitive && reveal != true ? QaVaultRules.Mask(plain) : plain, x.Sensitive, x.Custom);
            });
            return Results.Ok(items);
        });
        g.MapPut("/qa-vault", (HttpContext c, List<QaEntry> body, IProfileStore s, IFieldEncryptor enc) =>
        {
            if (UserId(c) is not { } u) return Unauth();
            var errs = QaVaultRules.Validate(body); if (errs.Count > 0) return Invalid(errs);
            var rows = body.Select(e =>
            {
                var std = QaVaultRules.StandardKeys.TryGetValue(e.Key.Trim(), out var sens);
                var sensitive = e.Sensitive || sens;
                return (e.Key.Trim(), enc.Encrypt(e.Value), sensitive, !std);   // every value is encrypted, not just sensitive ones
            });
            s.SaveVault(u, rows);
            return Results.NoContent();
        });
    }
}
