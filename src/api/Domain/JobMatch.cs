using System.Text.RegularExpressions;
using JobPilot.Api.Ingestion;

namespace JobPilot.Api.Domain;

public enum MatchStatus { New, Shortlisted, Dismissed }

public record JobMatch(
    Guid Id,
    string UserId,
    Guid JobListingId,
    int FitScore,
    bool HardFilterPassed,
    List<string> HardFilterReasons,
    List<string> MatchedStrengths,
    List<string> MissingMandatory,
    List<string> MissingNiceToHave,
    string RecommendedResume,
    MatchStatus Status,
    DateTimeOffset ScoredAt);

public static class MatchingEngine
{
    static readonly Regex TokenRx = new(@"[\p{L}\p{N}#+.]{2,}", RegexOptions.Compiled);

    public static (bool Passed, List<string> Reasons) EvaluateHardFilter(
        JobListing job, SearchProfile? profile, DateTimeOffset now)
    {
        if (profile is null) return (true, new());
        var reasons = new List<string>();

        if (profile.CompanyBlocklist.Any(b => b.Equals(job.Company.Trim(), StringComparison.OrdinalIgnoreCase)))
            reasons.Add($"Company '{job.Company}' is on blocklist.");

        if (now - job.PostedAt > TimeSpan.FromHours(profile.MaxAgeHours))
            reasons.Add($"Posted > {profile.MaxAgeHours}h ago.");

        var titleLower = job.Title.ToLowerInvariant();
        if (profile.ExcludeTitles.Any(x => titleLower.Contains(x.ToLowerInvariant())))
            reasons.Add("Title matches excluded term.");

        if (profile.IncludeTitles.Count > 0 && !profile.IncludeTitles.Any(x => titleLower.Contains(x.ToLowerInvariant())))
            reasons.Add("Title does not match includeTitles.");

        var mode = InferWorkMode(job);
        if (profile.WorkModes.Count > 0 && !profile.WorkModes.Contains(mode))
            reasons.Add($"Work mode '{mode}' not in profile.");

        if (profile.Locations.Count > 0 && mode != WorkMode.Remote)
        {
            var locLower = job.Location.ToLowerInvariant();
            if (!profile.Locations.Any(l => locLower.Contains(l.ToLowerInvariant())))
                reasons.Add($"Location '{job.Location}' not in profile.");
        }

        return (reasons.Count == 0, reasons);
    }

    public static WorkMode InferWorkMode(JobListing job)
    {
        var text = $"{job.Location} {job.Title}".ToLowerInvariant();
        if (text.Contains("remote")) return WorkMode.Remote;
        if (text.Contains("hybrid")) return WorkMode.Hybrid;
        return WorkMode.Onsite;
    }

    public static double ComputeCosineSimilarity(string a, string b)
    {
        var ta = Tokenize(a);
        var tb = Tokenize(b);
        if (ta.Count == 0 || tb.Count == 0) return 0.0;

        double dot = 0, normA = 0, normB = 0;
        foreach (var (k, va) in ta)
        {
            normA += va * va;
            if (tb.TryGetValue(k, out var vb)) dot += va * vb;
        }
        foreach (var vb in tb.Values) normB += vb * vb;
        return normA == 0 || normB == 0 ? 0.0 : dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }

    static Dictionary<string, int> Tokenize(string s)
    {
        var plain = SimHash.StripHtml(s).ToLowerInvariant();
        var dict = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match m in TokenRx.Matches(plain))
        {
            var w = m.Value;
            dict[w] = dict.GetValueOrDefault(w) + 1;
        }
        return dict;
    }

    public static JobMatch Score(string userId, MasterExperience master, JobListing job, SearchProfile? profile, DateTimeOffset now)
    {
        var (passed, reasons) = EvaluateHardFilter(job, profile, now);
        var jdPlain = SimHash.StripHtml(job.DescriptionRaw);
        var jdLower = jdPlain.ToLowerInvariant();

        var verifiedSkills = master.Skills
            .Where(s => s.Status == SkillStatus.Verified)
            .Select(s => s.Name.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var resumeText = string.Join(" ",
            master.Roles.SelectMany(r => new[] { r.Title, r.Company }.Concat(r.Bullets)))
            + " " + string.Join(" ", verifiedSkills);

        var cosine = ComputeCosineSimilarity(resumeText, $"{job.Title} {jdPlain}");

        var matchedSkills = verifiedSkills.Where(s => ContainsTerm(jdLower, s)).ToList();
        var skillRatio = verifiedSkills.Count == 0 ? 0.0 : (double)matchedSkills.Count / Math.Max(1, Math.Min(verifiedSkills.Count, 8));
        skillRatio = Math.Min(1.0, skillRatio);

        var rawScore = (int)Math.Round((cosine * 0.55 + skillRatio * 0.45) * 100);
        if (!passed) rawScore = Math.Min(rawScore, 45);
        rawScore = Math.Clamp(rawScore, 0, 100);

        var strengths = new List<string>();
        foreach (var s in matchedSkills.Take(4)) strengths.Add($"Verified skill match: {s}");
        foreach (var r in master.Roles.Take(2))
        {
            if (strengths.Count >= 5) break;
            strengths.Add($"Relevant experience: {r.Title} at {r.Company}");
        }

        var missingMandatory = ExtractMissingKeywords(jdLower, verifiedSkills, master.Skills.Where(s => s.Status == SkillStatus.Excluded).Select(s => s.Name));
        var rec = rawScore >= 60
            ? $"Emphasize {string.Join(", ", matchedSkills.Take(3))} in summary for {job.Title}"
            : "Low overlap; review missing mandatory requirements before applying";

        return new JobMatch(
            Guid.NewGuid(),
            userId,
            job.Id,
            rawScore,
            passed,
            reasons,
            strengths,
            missingMandatory.Take(3).ToList(),
            missingMandatory.Skip(3).Take(3).ToList(),
            rec,
            MatchStatus.New,
            now);
    }

    static bool ContainsTerm(string jdLower, string term)
    {
        var t = term.ToLowerInvariant();
        if (t.Length <= 2) return Regex.IsMatch(jdLower, $@"(?<![a-z0-9]){Regex.Escape(t)}(?![a-z0-9])");
        return jdLower.Contains(t);
    }

    static readonly string[] CommonTech =
    {
        "C#", ".NET", "Java", "Python", "TypeScript", "JavaScript", "Angular", "React", "Node.js",
        "PostgreSQL", "SQL", "Redis", "Kafka", "Docker", "Kubernetes", "AWS", "Azure", "GCP", "Go", "Rust"
    };

    static List<string> ExtractMissingKeywords(string jdLower, IEnumerable<string> verified, IEnumerable<string> excluded)
    {
        var have = new HashSet<string>(verified, StringComparer.OrdinalIgnoreCase);
        var excl = new HashSet<string>(excluded, StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        foreach (var tech in CommonTech)
        {
            if (have.Contains(tech) || excl.Contains(tech)) continue;
            if (ContainsTerm(jdLower, tech)) missing.Add(tech);
        }
        return missing;
    }
}
