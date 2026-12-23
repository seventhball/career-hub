using System.Text.Json;
using JobPilot.Api.Connectors;
using JobPilot.Api.Domain;
using JobPilot.Api.Ingestion;
using JobPilot.Api.Storage;
using Microsoft.EntityFrameworkCore;

namespace JobPilot.Api.Persistence;

public sealed class PostgresProfileStore : IProfileStore
{
    readonly IDbContextFactory<JobPilotDbContext> _f; readonly TimeProvider _time;
    public PostgresProfileStore(IDbContextFactory<JobPilotDbContext> f, TimeProvider time) { _f = f; _time = time; }

    // ---- master experience
    public MasterExperience? GetMaster(string userId)
    {
        using var db = _f.CreateDbContext();
        var row = db.MasterExperiences.AsNoTracking().FirstOrDefault(x => x.UserId == userId);
        return row is null ? null : JsonSerializer.Deserialize<MasterExperience>(row.Json, Json.Options);
    }

    public void SaveMaster(string userId, MasterExperience m)
    {
        using var db = _f.CreateDbContext();
        var json = JsonSerializer.Serialize(m, Json.Options);
        var row = db.MasterExperiences.FirstOrDefault(x => x.UserId == userId);
        if (row is null) db.MasterExperiences.Add(new() { UserId = userId, Json = json, UpdatedAt = _time.GetUtcNow() });
        else { row.Json = json; row.UpdatedAt = _time.GetUtcNow(); }
        db.SaveChanges();
    }

    // ---- Q&A vault (values arrive already encrypted)
    public IReadOnlyList<(string Key, string Stored, bool Sensitive, bool Custom)> GetVault(string userId)
    {
        using var db = _f.CreateDbContext();
        return db.QaVault.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Position).ToList()
            .Select(x => (x.Key, x.StoredValue, x.Sensitive, x.Custom)).ToList();
    }

    public void SaveVault(string userId, IEnumerable<(string Key, string Stored, bool Sensitive, bool Custom)> items)
    {
        using var db = _f.CreateDbContext();
        using var tx = db.Database.BeginTransaction();
        db.QaVault.RemoveRange(db.QaVault.Where(x => x.UserId == userId));
        db.SaveChanges();
        var i = 0;
        foreach (var it in items) db.QaVault.Add(new() { UserId = userId, Key = it.Key, StoredValue = it.Stored, Sensitive = it.Sensitive, Custom = it.Custom, Position = i++ });
        db.SaveChanges();
        tx.Commit();
    }

    // ---- search profiles
    static SearchProfile ToDomain(SearchProfileRow r) => new(r.Id, r.Name, r.IncludeTitles, r.ExcludeTitles, r.Locations,
        r.WorkModes.Select(Enum.Parse<WorkMode>).ToList(), r.MinSalary, Enum.Parse<Freshness>(r.Freshness), r.CompanyBlocklist, r.CompanyWatchlist, r.Active);

    static void Fill(SearchProfileRow r, string userId, SearchProfile p)
    {
        r.Id = p.Id; r.UserId = userId; r.Name = p.Name; r.IncludeTitles = p.IncludeTitles; r.ExcludeTitles = p.ExcludeTitles;
        r.Locations = p.Locations; r.WorkModes = p.WorkModes.Select(w => w.ToString()).ToList(); r.MinSalary = p.MinSalary;
        r.Freshness = p.Freshness.ToString(); r.CompanyBlocklist = p.CompanyBlocklist; r.CompanyWatchlist = p.CompanyWatchlist; r.Active = p.Active;
    }

    public IReadOnlyList<SearchProfile> ListProfiles(string userId)
    {
        using var db = _f.CreateDbContext();
        return db.SearchProfiles.AsNoTracking().Where(x => x.UserId == userId).OrderBy(x => x.Name).ToList().Select(ToDomain).ToList();
    }

    public SearchProfile? GetProfile(string userId, Guid id)
    {
        using var db = _f.CreateDbContext();
        var r = db.SearchProfiles.AsNoTracking().FirstOrDefault(x => x.Id == id && x.UserId == userId);   // user scoping enforced in the query
        return r is null ? null : ToDomain(r);
    }

    public void SaveProfile(string userId, SearchProfile p)
    {
        using var db = _f.CreateDbContext();
        var r = db.SearchProfiles.FirstOrDefault(x => x.Id == p.Id && x.UserId == userId);
        if (r is null) { r = new(); Fill(r, userId, p); db.SearchProfiles.Add(r); } else Fill(r, userId, p);
        db.SaveChanges();
    }

    public bool DeleteProfile(string userId, Guid id)
    {
        using var db = _f.CreateDbContext();
        return db.SearchProfiles.Where(x => x.Id == id && x.UserId == userId).ExecuteDelete() > 0;
    }
}

public sealed class PostgresListingStore : IListingStore
{
    readonly IDbContextFactory<JobPilotDbContext> _f;
    public PostgresListingStore(IDbContextFactory<JobPilotDbContext> f) => _f = f;

    public IReadOnlyList<JobListing> All()
    {
        using var db = _f.CreateDbContext();
        return db.JobListings.AsNoTracking().ToList().OrderBy(x => x.FirstSeenAt).ToList();
    }

    /// A transaction-scoped advisory lock on the canonical hash serialises concurrent ingestion of the same job,
    /// so two workers can never insert duplicates of one listing.
    public UpsertResult Upsert(NormalizedJob job, DateTimeOffset now)
    {
        using var db = _f.CreateDbContext();
        using var tx = db.Database.BeginTransaction();
        var hash = Canonical.Hash(job); var sim = SimHash.Compute(job.DescriptionRaw);
        if (db.Database.IsNpgsql())
            db.Database.ExecuteSqlInterpolated($"SELECT pg_advisory_xact_lock(hashtext({hash}))");
        var bucket = db.JobListings.Where(x => x.CanonicalHash == hash).ToList();
        var hit = ListingMerger.FindMatch(bucket, job, sim);
        UpsertResult result;
        if (hit is null)
        {
            var l = ListingMerger.Create(job, hash, sim, now);
            db.JobListings.Add(l); result = new(UpsertOutcome.Created, l);
        }
        else
        {
            var changed = ListingMerger.Merge(hit, job, sim, now);
            if (changed) db.Entry(hit).Property(x => x.Sources).IsModified = true;   // list mutated in place
            result = new(changed ? UpsertOutcome.Merged : UpsertOutcome.Unchanged, hit);
        }
        db.SaveChanges(); tx.Commit();
        return result;
    }
}

public sealed class PostgresDeadLetterQueue : IDeadLetterQueue
{
    readonly IDbContextFactory<JobPilotDbContext> _f;
    public PostgresDeadLetterQueue(IDbContextFactory<JobPilotDbContext> f) => _f = f;

    public void Add(DeadLetter d)
    {
        using var db = _f.CreateDbContext();
        db.DeadLetters.Add(new() { Source = d.Source, Board = d.Board, SourceId = d.SourceId, Reason = d.Reason, At = d.At });
        db.SaveChanges();
    }

    public IReadOnlyList<DeadLetter> Items
    {
        get
        {
            using var db = _f.CreateDbContext();
            return db.DeadLetters.AsNoTracking().OrderBy(x => x.Id).ToList().Select(x => new DeadLetter(x.Source, x.Board, x.SourceId, x.Reason, x.At)).ToList();
        }
    }
}

public sealed class EfJobWorkflowStore : IJobWorkflowStore
{
    readonly IDbContextFactory<JobPilotDbContext> _f;
    public EfJobWorkflowStore(IDbContextFactory<JobPilotDbContext> f) => _f = f;

    public IReadOnlyList<JobMatch> ListMatches(string userId)
    {
        using var db = _f.CreateDbContext();
        return db.JobMatches.AsNoTracking().Where(x => x.UserId == userId).OrderByDescending(x => x.FitScore).ToList()
            .Select(x => JsonSerializer.Deserialize<JobMatch>(x.PayloadJson, Json.Options)!).ToList();
    }

    public JobMatch? GetMatch(string userId, Guid id)
    {
        using var db = _f.CreateDbContext();
        var r = db.JobMatches.AsNoTracking().FirstOrDefault(x => x.UserId == userId && x.Id == id);
        return r is null ? null : JsonSerializer.Deserialize<JobMatch>(r.PayloadJson, Json.Options);
    }

    public void SaveMatches(string userId, IEnumerable<JobMatch> matches)
    {
        using var db = _f.CreateDbContext();
        foreach (var m in matches)
        {
            var existing = db.JobMatches.FirstOrDefault(x => x.UserId == userId && x.JobListingId == m.JobListingId);
            if (existing is not null)
            {
                var prev = JsonSerializer.Deserialize<JobMatch>(existing.PayloadJson, Json.Options)!;
                var updated = m with { Id = prev.Id, Status = prev.Status };
                existing.FitScore = updated.FitScore;
                existing.Status = updated.Status.ToString();
                existing.PayloadJson = JsonSerializer.Serialize(updated, Json.Options);
            }
            else
            {
                db.JobMatches.Add(new()
                {
                    Id = m.Id, UserId = userId, JobListingId = m.JobListingId,
                    FitScore = m.FitScore, Status = m.Status.ToString(),
                    PayloadJson = JsonSerializer.Serialize(m, Json.Options)
                });
            }
        }
        db.SaveChanges();
    }

    public void UpdateMatch(JobMatch match)
    {
        using var db = _f.CreateDbContext();
        var r = db.JobMatches.FirstOrDefault(x => x.UserId == match.UserId && x.Id == match.Id);
        if (r is null) return;
        r.FitScore = match.FitScore;
        r.Status = match.Status.ToString();
        r.PayloadJson = JsonSerializer.Serialize(match, Json.Options);
        db.SaveChanges();
    }

    public IReadOnlyList<TailoredResume> ListTailored(string userId)
    {
        using var db = _f.CreateDbContext();
        return db.TailoredResumes.AsNoTracking().Where(x => x.UserId == userId).ToList()
            .Select(x => JsonSerializer.Deserialize<TailoredResume>(x.PayloadJson, Json.Options)!)
            .OrderByDescending(x => x.CreatedAt).ToList();
    }

    public TailoredResume? GetTailored(string userId, Guid id)
    {
        using var db = _f.CreateDbContext();
        var r = db.TailoredResumes.AsNoTracking().FirstOrDefault(x => x.UserId == userId && x.Id == id);
        return r is null ? null : JsonSerializer.Deserialize<TailoredResume>(r.PayloadJson, Json.Options);
    }

    public TailoredResume? GetLatestTailoredForJob(string userId, Guid jobListingId)
    {
        using var db = _f.CreateDbContext();
        var rows = db.TailoredResumes.AsNoTracking().Where(x => x.UserId == userId && x.JobListingId == jobListingId)
            .ToList().OrderByDescending(x => x.ApprovedAt.HasValue).ThenByDescending(x => x.CreatedAt).ToList();
        return rows.Count == 0 ? null : JsonSerializer.Deserialize<TailoredResume>(rows[0].PayloadJson, Json.Options);
    }

    public void SaveTailored(TailoredResume resume)
    {
        using var db = _f.CreateDbContext();
        var r = db.TailoredResumes.FirstOrDefault(x => x.UserId == resume.UserId && x.Id == resume.Id);
        var json = JsonSerializer.Serialize(resume, Json.Options);
        if (r is null)
            db.TailoredResumes.Add(new() { Id = resume.Id, UserId = resume.UserId, JobListingId = resume.JobListingId, CreatedAt = resume.CreatedAt, ApprovedAt = resume.ApprovedAt, PayloadJson = json });
        else
        { r.ApprovedAt = resume.ApprovedAt; r.PayloadJson = json; }
        db.SaveChanges();
    }

    public IReadOnlyList<OutreachMessage> ListOutreach(string userId, Guid jobListingId)
    {
        using var db = _f.CreateDbContext();
        return db.OutreachMessages.AsNoTracking().Where(x => x.UserId == userId && x.JobListingId == jobListingId).ToList()
            .Select(x => JsonSerializer.Deserialize<OutreachMessage>(x.PayloadJson, Json.Options)!).OrderBy(x => x.Channel).ToList();
    }

    public OutreachMessage? GetOutreach(string userId, Guid id)
    {
        using var db = _f.CreateDbContext();
        var r = db.OutreachMessages.AsNoTracking().FirstOrDefault(x => x.UserId == userId && x.Id == id);
        return r is null ? null : JsonSerializer.Deserialize<OutreachMessage>(r.PayloadJson, Json.Options);
    }

    public void SaveOutreachBatch(string userId, Guid jobListingId, IEnumerable<OutreachMessage> messages)
    {
        using var db = _f.CreateDbContext();
        db.OutreachMessages.RemoveRange(db.OutreachMessages.Where(x => x.UserId == userId && x.JobListingId == jobListingId));
        foreach (var m in messages)
            db.OutreachMessages.Add(new() { Id = m.Id, UserId = userId, JobListingId = jobListingId, PayloadJson = JsonSerializer.Serialize(m, Json.Options) });
        db.SaveChanges();
    }

    public void UpdateOutreach(OutreachMessage message)
    {
        using var db = _f.CreateDbContext();
        var r = db.OutreachMessages.FirstOrDefault(x => x.UserId == message.UserId && x.Id == message.Id);
        if (r is null) return;
        r.PayloadJson = JsonSerializer.Serialize(message, Json.Options);
        db.SaveChanges();
    }

    public IReadOnlyList<ApplicationRecord> ListApplications(string userId)
    {
        using var db = _f.CreateDbContext();
        return db.Applications.AsNoTracking().Where(x => x.UserId == userId).ToList()
            .Select(x => JsonSerializer.Deserialize<ApplicationRecord>(x.PayloadJson, Json.Options)!)
            .OrderByDescending(x => x.UpdatedAt).ToList();
    }

    public ApplicationRecord? GetApplication(string userId, Guid id)
    {
        using var db = _f.CreateDbContext();
        var r = db.Applications.AsNoTracking().FirstOrDefault(x => x.UserId == userId && x.Id == id);
        return r is null ? null : JsonSerializer.Deserialize<ApplicationRecord>(r.PayloadJson, Json.Options);
    }

    public ApplicationRecord? GetApplicationByJob(string userId, Guid jobListingId)
    {
        using var db = _f.CreateDbContext();
        var r = db.Applications.AsNoTracking().FirstOrDefault(x => x.UserId == userId && x.JobListingId == jobListingId);
        return r is null ? null : JsonSerializer.Deserialize<ApplicationRecord>(r.PayloadJson, Json.Options);
    }

    public void SaveApplication(ApplicationRecord app)
    {
        using var db = _f.CreateDbContext();
        var r = db.Applications.FirstOrDefault(x => x.UserId == app.UserId && x.Id == app.Id);
        var json = JsonSerializer.Serialize(app, Json.Options);
        if (r is null)
            db.Applications.Add(new() { Id = app.Id, UserId = app.UserId, JobListingId = app.JobListingId, CanonicalHash = app.CanonicalHash, UpdatedAt = app.UpdatedAt, PayloadJson = json });
        else
        { r.UpdatedAt = app.UpdatedAt; r.PayloadJson = json; }
        db.SaveChanges();
    }
}
