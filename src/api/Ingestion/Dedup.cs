using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JobPilot.Api.Connectors;

namespace JobPilot.Api.Ingestion;

public static class Canonical
{
    static readonly Regex Suffix = new(@"\b(inc|llc|ltd|limited|pvt|private|corp|corporation|co|gmbh|plc|technologies|technology)\b", RegexOptions.IgnoreCase);
    static string Squash(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}\s]", " "), @"\s+", " ").Trim();

    public static string Company(string s) => Squash(Suffix.Replace(Squash(s), " ")).Trim();
    public static string Title(string s)
    {
        var t = " " + Squash(s) + " ";
        t = t.Replace(" sr ", " senior ").Replace(" jr ", " junior ").Replace(" engg ", " engineer ").Replace(" dev ", " developer ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }
    /// City-level: first comma segment; anything remote collapses to "remote".
    public static string Location(string s)
    {
        var l = s.ToLowerInvariant();
        if (l.Contains("remote")) return "remote";
        return Squash(l.Split(',')[0]);
    }

    /// Exact identity of (company, title, location). The JD SimHash is a separate, fuzzy check (see SimHash).
    public static string Hash(NormalizedJob j) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes($"{Company(j.Company)}|{Title(j.Title)}|{Location(j.Location)}"))).ToLowerInvariant();
}

public static class SimHash
{
    public static string StripHtml(string s) => Regex.Replace(Regex.Replace(s, "<[^>]+>", " "), @"&[a-z]+;", " ");

    public static ulong Compute(string text)
    {
        var words = Regex.Matches(StripHtml(text).ToLowerInvariant(), @"[\p{L}\p{N}#+.]{3,}").Select(m => m.Value);
        var v = new int[64];
        foreach (var g in words.GroupBy(w => w))
        {
            var h = Fnv64(g.Key);
            for (var i = 0; i < 64; i++) v[i] += ((h >> i) & 1) == 1 ? g.Count() : -g.Count();
        }
        ulong r = 0;
        for (var i = 0; i < 64; i++) if (v[i] > 0) r |= 1UL << i;
        return r;
    }

    public static int Distance(ulong a, ulong b) => System.Numerics.BitOperations.PopCount(a ^ b);

    static ulong Fnv64(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (var b in Encoding.UTF8.GetBytes(s)) { h ^= b; h *= 1099511628211UL; }
        return h;
    }
}

public record ListingSource(string Source, string SourceId, string Url, bool IsDirectAts, DateTimeOffset SeenAt);

public sealed class JobListing
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string CanonicalHash { get; init; } = "";
    public ulong SimHash { get; set; }
    public string Company { get; set; } = ""; public string Title { get; set; } = ""; public string Location { get; set; } = "";
    public string DescriptionRaw { get; set; } = "";
    public string SourceUrl { get; set; } = "";            // primary URL (direct ATS preferred)
    public string SourcePlatform { get; set; } = "";
    public bool IsDirectAts { get; set; }
    public DateTimeOffset PostedAt { get; set; }            // latest posted date seen
    public DateTimeOffset OriginalPostedAt { get; set; }    // earliest posted date seen
    public DateTimeOffset FirstSeenAt { get; set; }
    public bool StaleRepost { get; set; }                   // STALE_REPOST
    public List<ListingSource> Sources { get; } = new();
}

public enum UpsertOutcome { Created, Merged, Unchanged }
public record UpsertResult(UpsertOutcome Outcome, JobListing Listing);

public interface IListingStore
{
    UpsertResult Upsert(NormalizedJob job, DateTimeOffset now);
    IReadOnlyList<JobListing> All();
}

/// Pure dedup rules shared by every IListingStore implementation.
public static class ListingMerger
{
    public const int SimHashMaxDistance = 3;
    public const int RepostDays = 30;

    /// Same identity (caller already bucketed by canonical hash) and a (near-)identical JD.
    /// Empty descriptions can't be compared, so they match on identity alone.
    public static JobListing? FindMatch(IEnumerable<JobListing> bucket, NormalizedJob job, ulong sim) =>
        bucket.FirstOrDefault(l => string.IsNullOrWhiteSpace(job.DescriptionRaw) || string.IsNullOrWhiteSpace(l.DescriptionRaw)
                                   || SimHash.Distance(l.SimHash, sim) <= SimHashMaxDistance);

    public static JobListing Create(NormalizedJob job, string hash, ulong sim, DateTimeOffset now)
    {
        var l = new JobListing
        {
            CanonicalHash = hash, SimHash = sim, Company = job.Company, Title = job.Title, Location = job.Location,
            DescriptionRaw = job.DescriptionRaw, SourceUrl = job.Url, SourcePlatform = job.Source, IsDirectAts = job.IsDirectAts,
            PostedAt = job.PostedAt, OriginalPostedAt = job.PostedAt, FirstSeenAt = now,
        };
        l.Sources.Add(new(job.Source, job.SourceId, job.Url, job.IsDirectAts, now));
        return l;
    }

    /// Merges `job` into `hit`; returns true when anything changed.
    public static bool Merge(JobListing hit, NormalizedJob job, ulong sim, DateTimeOffset now)
    {
        var changed = false;
        if (!hit.Sources.Any(s => s.Source == job.Source && s.SourceId == job.SourceId))
        { hit.Sources.Add(new(job.Source, job.SourceId, job.Url, job.IsDirectAts, now)); changed = true; }

        if (job.IsDirectAts && !hit.IsDirectAts)   // upgrade primary link to the direct ATS
        {
            hit.SourceUrl = job.Url; hit.SourcePlatform = job.Source; hit.IsDirectAts = true;
            if (job.DescriptionRaw.Length > 0) { hit.DescriptionRaw = job.DescriptionRaw; hit.SimHash = sim; }
            changed = true;
        }
        if (job.PostedAt < hit.OriginalPostedAt) { hit.OriginalPostedAt = job.PostedAt; changed = true; }
        if (job.PostedAt > hit.PostedAt) { hit.PostedAt = job.PostedAt; changed = true; }
        if (!hit.StaleRepost && hit.PostedAt - hit.OriginalPostedAt > TimeSpan.FromDays(RepostDays)) { hit.StaleRepost = true; changed = true; }
        return changed;
    }
}

/// In-memory. Used in tests and when no connection string is configured.
public sealed class InMemoryListingStore : IListingStore
{
    public const int SimHashMaxDistance = ListingMerger.SimHashMaxDistance;
    public const int RepostDays = ListingMerger.RepostDays;
    readonly Dictionary<string, List<JobListing>> _byHash = new();
    readonly object _lock = new();

    public IReadOnlyList<JobListing> All() { lock (_lock) return _byHash.Values.SelectMany(x => x).ToList(); }

    public UpsertResult Upsert(NormalizedJob job, DateTimeOffset now)
    {
        lock (_lock)
        {
            var hash = Canonical.Hash(job); var sim = SimHash.Compute(job.DescriptionRaw);
            var bucket = _byHash.TryGetValue(hash, out var b) ? b : _byHash[hash] = new();
            var hit = ListingMerger.FindMatch(bucket, job, sim);
            if (hit is null) { var l = ListingMerger.Create(job, hash, sim, now); bucket.Add(l); return new(UpsertOutcome.Created, l); }
            return new(ListingMerger.Merge(hit, job, sim, now) ? UpsertOutcome.Merged : UpsertOutcome.Unchanged, hit);
        }
    }
}
