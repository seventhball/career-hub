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

/// In-memory implementation. TODO(architect): replace with PostgreSQL (EF Core + Npgsql) behind this interface.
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

public interface IIngestionScheduler { void ScheduleNextRun(string userId, Guid profileId); }

/// Records scheduling requests; the real implementation will enqueue on the BullMQ/SQS bus.
public sealed class InMemoryIngestionScheduler : IIngestionScheduler
{
    public ConcurrentQueue<(string UserId, Guid ProfileId, DateTimeOffset At)> Scheduled { get; } = new();
    public void ScheduleNextRun(string userId, Guid profileId) => Scheduled.Enqueue((userId, profileId, DateTimeOffset.UtcNow));
}
