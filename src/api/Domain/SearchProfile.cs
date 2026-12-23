namespace JobPilot.Api.Domain;

public enum WorkMode { Remote, Hybrid, Onsite }
public enum Freshness { H2, H24, H48, D7 }

public record SearchProfile(
    Guid Id, string Name,
    List<string> IncludeTitles, List<string> ExcludeTitles,
    List<string> Locations, List<WorkMode> WorkModes,
    int? MinSalary, Freshness Freshness,
    List<string> CompanyBlocklist, List<string> CompanyWatchlist,
    bool Active)
{
    public int MaxAgeHours => Freshness switch { Freshness.H2 => 2, Freshness.H24 => 24, Freshness.H48 => 48, _ => 168 };
}

public record SearchProfileInput(
    string? Name, List<string>? IncludeTitles, List<string>? ExcludeTitles,
    List<string>? Locations, List<WorkMode>? WorkModes, int? MinSalary, Freshness? Freshness,
    List<string>? CompanyBlocklist, List<string>? CompanyWatchlist, bool? Active);

public record JobCandidate(string Company, string Title, string Location, WorkMode WorkMode, DateTimeOffset PostedAt);

public static class SearchProfileRules
{
    public static List<string> Validate(SearchProfileInput i)
    {
        var e = new List<string>();
        if (string.IsNullOrWhiteSpace(i.Name)) e.Add("name is required.");
        if (i.IncludeTitles is null || i.IncludeTitles.All(string.IsNullOrWhiteSpace)) e.Add("includeTitles needs at least one term.");
        if (i.WorkModes is null || i.WorkModes.Count == 0) e.Add("workModes needs at least one value.");
        if (i.Freshness is null) e.Add("freshness is required.");
        if (i.MinSalary is < 0) e.Add("minSalary cannot be negative.");
        return e;
    }

    public static SearchProfile Build(Guid id, SearchProfileInput i) => new(
        id, i.Name!.Trim(), Clean(i.IncludeTitles), Clean(i.ExcludeTitles), Clean(i.Locations),
        i.WorkModes!.Distinct().ToList(), i.MinSalary, i.Freshness!.Value,
        Clean(i.CompanyBlocklist), Clean(i.CompanyWatchlist), i.Active ?? false);

    static List<string> Clean(List<string>? l) =>
        (l ?? new()).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// Query evaluation: blocklist, freshness window, title include/exclude and work mode.
    public static bool Matches(SearchProfile p, JobCandidate j, DateTimeOffset now)
    {
        if (p.CompanyBlocklist.Any(b => b.Equals(j.Company.Trim(), StringComparison.OrdinalIgnoreCase))) return false;
        if (now - j.PostedAt > TimeSpan.FromHours(p.MaxAgeHours)) return false;
        if (!p.WorkModes.Contains(j.WorkMode)) return false;
        var t = j.Title.ToLowerInvariant();
        if (p.ExcludeTitles.Any(x => t.Contains(x.ToLowerInvariant()))) return false;
        return p.IncludeTitles.Any(x => t.Contains(x.ToLowerInvariant()));
    }
}
