using System.Collections.Concurrent;
using JobPilot.Api.Domain;

namespace JobPilot.Api.Storage;

public interface IProfileStore
{
    MasterExperience? GetMaster(string userId);
    void SaveMaster(string userId, MasterExperience m);
    IReadOnlyList<(string Key, string Stored, bool Sensitive, bool Custom)> GetVault(string userId);
    void SaveVault(string userId, IEnumerable<(string Key, string Stored, bool Sensitive, bool Custom)> items);
    IReadOnlyList<SearchProfile> ListProfiles(string userId);
    SearchProfile? GetProfile(string userId, Guid id);
    void SaveProfile(string userId, SearchProfile p);
    bool DeleteProfile(string userId, Guid id);
}

public interface IJobWorkflowStore
{
    // Epic 3: Matches
    IReadOnlyList<JobMatch> ListMatches(string userId);
    JobMatch? GetMatch(string userId, Guid id);
    void SaveMatches(string userId, IEnumerable<JobMatch> matches);
    void UpdateMatch(JobMatch match);

    // Epic 4: Tailored Resumes
    IReadOnlyList<TailoredResume> ListTailored(string userId);
    TailoredResume? GetTailored(string userId, Guid id);
    TailoredResume? GetLatestTailoredForJob(string userId, Guid jobListingId);
    void SaveTailored(TailoredResume resume);

    // Epic 5: Outreach & Applications
    IReadOnlyList<OutreachMessage> ListOutreach(string userId, Guid jobListingId);
    OutreachMessage? GetOutreach(string userId, Guid id);
    void SaveOutreachBatch(string userId, Guid jobListingId, IEnumerable<OutreachMessage> messages);
    void UpdateOutreach(OutreachMessage message);

    IReadOnlyList<ApplicationRecord> ListApplications(string userId);
    ApplicationRecord? GetApplication(string userId, Guid id);
    ApplicationRecord? GetApplicationByJob(string userId, Guid jobListingId);
    void SaveApplication(ApplicationRecord app);
}

/// In-memory implementation for unit tests and quick local runs.
public sealed class InMemoryProfileStore : IProfileStore
{
    readonly ConcurrentDictionary<string, MasterExperience> _master = new();
    readonly ConcurrentDictionary<string, List<(string, string, bool, bool)>> _vault = new();
    readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, SearchProfile>> _profiles = new();

    public MasterExperience? GetMaster(string u) => _master.GetValueOrDefault(u);
    public void SaveMaster(string u, MasterExperience m) => _master[u] = m;
    public IReadOnlyList<(string, string, bool, bool)> GetVault(string u) => _vault.GetValueOrDefault(u) ?? new();
    public void SaveVault(string u, IEnumerable<(string, string, bool, bool)> items) => _vault[u] = items.ToList();
    public IReadOnlyList<SearchProfile> ListProfiles(string u) => _profiles.GetValueOrDefault(u)?.Values.OrderBy(p => p.Name).ToList() ?? new();
    public SearchProfile? GetProfile(string u, Guid id) => _profiles.GetValueOrDefault(u)?.GetValueOrDefault(id);
    public void SaveProfile(string u, SearchProfile p) => _profiles.GetOrAdd(u, _ => new())[p.Id] = p;
    public bool DeleteProfile(string u, Guid id) => _profiles.GetValueOrDefault(u)?.TryRemove(id, out _) ?? false;
}

public sealed class InMemoryJobWorkflowStore : IJobWorkflowStore
{
    readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, JobMatch>> _matches = new();
    readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, TailoredResume>> _tailored = new();
    readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, OutreachMessage>> _outreach = new();
    readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, ApplicationRecord>> _apps = new();

    public IReadOnlyList<JobMatch> ListMatches(string u) =>
        _matches.GetValueOrDefault(u)?.Values.OrderByDescending(m => m.FitScore).ToList() ?? new();

    public JobMatch? GetMatch(string u, Guid id) => _matches.GetValueOrDefault(u)?.GetValueOrDefault(id);

    public void SaveMatches(string u, IEnumerable<JobMatch> matches)
    {
        var dict = _matches.GetOrAdd(u, _ => new());
        foreach (var m in matches)
        {
            // Keep existing Shortlisted/Dismissed decision if same job was already scored
            var existing = dict.Values.FirstOrDefault(x => x.JobListingId == m.JobListingId);
            if (existing is not null)
                dict[existing.Id] = m with { Id = existing.Id, Status = existing.Status };
            else
                dict[m.Id] = m;
        }
    }

    public void UpdateMatch(JobMatch m) => _matches.GetOrAdd(m.UserId, _ => new())[m.Id] = m;

    public IReadOnlyList<TailoredResume> ListTailored(string u) =>
        _tailored.GetValueOrDefault(u)?.Values.OrderByDescending(t => t.CreatedAt).ToList() ?? new();

    public TailoredResume? GetTailored(string u, Guid id) => _tailored.GetValueOrDefault(u)?.GetValueOrDefault(id);

    public TailoredResume? GetLatestTailoredForJob(string u, Guid jobListingId) =>
        _tailored.GetValueOrDefault(u)?.Values
            .Where(t => t.JobListingId == jobListingId)
            .OrderByDescending(t => t.ApprovedAt.HasValue)
            .ThenByDescending(t => t.CreatedAt)
            .FirstOrDefault();

    public void SaveTailored(TailoredResume r) => _tailored.GetOrAdd(r.UserId, _ => new())[r.Id] = r;

    public IReadOnlyList<OutreachMessage> ListOutreach(string u, Guid jobListingId) =>
        _outreach.GetValueOrDefault(u)?.Values.Where(o => o.JobListingId == jobListingId).OrderBy(o => o.Channel).ToList() ?? new();

    public OutreachMessage? GetOutreach(string u, Guid id) => _outreach.GetValueOrDefault(u)?.GetValueOrDefault(id);

    public void SaveOutreachBatch(string u, Guid jobListingId, IEnumerable<OutreachMessage> messages)
    {
        var dict = _outreach.GetOrAdd(u, _ => new());
        foreach (var old in dict.Values.Where(o => o.JobListingId == jobListingId).Select(o => o.Id).ToList())
            dict.TryRemove(old, out _);
        foreach (var m in messages) dict[m.Id] = m;
    }

    public void UpdateOutreach(OutreachMessage m) => _outreach.GetOrAdd(m.UserId, _ => new())[m.Id] = m;

    public IReadOnlyList<ApplicationRecord> ListApplications(string u) =>
        _apps.GetValueOrDefault(u)?.Values.OrderByDescending(a => a.UpdatedAt).ToList() ?? new();

    public ApplicationRecord? GetApplication(string u, Guid id) => _apps.GetValueOrDefault(u)?.GetValueOrDefault(id);

    public ApplicationRecord? GetApplicationByJob(string u, Guid jobListingId) =>
        _apps.GetValueOrDefault(u)?.Values.FirstOrDefault(a => a.JobListingId == jobListingId);

    public void SaveApplication(ApplicationRecord app) => _apps.GetOrAdd(app.UserId, _ => new())[app.Id] = app;
}

public interface IIngestionScheduler { void ScheduleNextRun(string userId, Guid profileId); }

/// Records scheduling requests; the real implementation will enqueue on the BullMQ/SQS bus.
public sealed class InMemoryIngestionScheduler : IIngestionScheduler
{
    public ConcurrentQueue<(string UserId, Guid ProfileId, DateTimeOffset At)> Scheduled { get; } = new();
    public void ScheduleNextRun(string userId, Guid profileId) => Scheduled.Enqueue((userId, profileId, DateTimeOffset.UtcNow));
}
