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
        return db.JobListings.AsNoTracking().OrderBy(x => x.FirstSeenAt).ToList();
    }

    /// A transaction-scoped advisory lock on the canonical hash serialises concurrent ingestion of the same job,
    /// so two workers can never insert duplicates of one listing.
    public UpsertResult Upsert(NormalizedJob job, DateTimeOffset now)
    {
        using var db = _f.CreateDbContext();
        using var tx = db.Database.BeginTransaction();
        var hash = Canonical.Hash(job); var sim = SimHash.Compute(job.DescriptionRaw);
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
