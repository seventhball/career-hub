using System.Text.RegularExpressions;
using JobPilot.Api.Ingestion;

namespace JobPilot.Api.Domain;

public record TailoredRole(string Company, string Title, DateOnly StartDate, DateOnly? EndDate, List<string> Bullets);

public record FactCheckViolation(string Code, string Detail);

public record AtsLintReport(
    bool Passed,
    bool NameInTop3Lines,
    bool ZeroType3Fonts,
    bool ZeroDashGlitches,
    int PageCount,
    List<string> Warnings);

public record TailoredResume(
    Guid Id,
    string UserId,
    Guid JobListingId,
    string FullName,
    string Summary,
    List<TailoredRole> Roles,
    List<Education> Education,
    List<string> VerifiedSkills,
    bool VerificationPassed,
    List<FactCheckViolation> Violations,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ApprovedAt);

public static class FactVerificationChecker
{
    static readonly Regex NumberRx = new(@"\b\d+(?:\.\d+)?%?\b", RegexOptions.Compiled);

    static readonly Dictionary<string, string[]> SkillAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PostgreSQL"] = new[] { "postgres", "postgresql" },
        ["Oracle SQL"] = new[] { "oracle sql", "oracle" },
        ["JavaScript"] = new[] { "javascript", "js" },
        ["TypeScript"] = new[] { "typescript", "ts" },
        ["Kubernetes"] = new[] { "kubernetes", "k8s" },
    };

    public static List<FactCheckViolation> Check(MasterExperience master, TailoredResume tailored)
    {
        var violations = new List<FactCheckViolation>();
        var tailoredFullText = BuildTailoredText(tailored);
        var tailoredLower = tailoredFullText.ToLowerInvariant();

        // 1. Excluded skills must never appear anywhere in tailored output
        foreach (var ex in master.Skills.Where(s => s.Status == SkillStatus.Excluded))
        {
            var terms = SkillAliases.TryGetValue(ex.Name, out var aliases)
                ? aliases
                : new[] { ex.Name.Trim().ToLowerInvariant() };

            if (tailored.VerifiedSkills.Any(s => terms.Any(t => s.Equals(t, StringComparison.OrdinalIgnoreCase))))
                violations.Add(new("EXCLUDED_SKILL", $"Excluded skill '{ex.Name}' appeared in skills list."));

            foreach (var term in terms)
            {
                if (string.IsNullOrWhiteSpace(term)) continue;
                var pattern = $@"(?<![a-z0-9]){Regex.Escape(term)}(?![a-z0-9])";
                if (Regex.IsMatch(tailoredLower, pattern))
                {
                    violations.Add(new("EXCLUDED_SKILL", $"Excluded skill '{ex.Name}' detected in tailored text."));
                    break;
                }
            }
        }

        // 2. Employer names and dates must match MasterExperience exactly
        if (tailored.Roles.Count != master.Roles.Count)
        {
            violations.Add(new("ROLE_COUNT_MISMATCH", "Tailored role count differs from Master Experience."));
        }
        else
        {
            for (var i = 0; i < master.Roles.Count; i++)
            {
                var m = master.Roles[i];
                var t = tailored.Roles[i];
                if (!string.Equals(m.Company, t.Company, StringComparison.Ordinal))
                    violations.Add(new("ALTERED_COMPANY", $"Company '{t.Company}' does not match '{m.Company}'."));
                if (m.StartDate != t.StartDate || m.EndDate != t.EndDate)
                    violations.Add(new("ALTERED_DATES", $"Dates altered for '{m.Company}'."));
            }
        }

        // 3. No newly invented numbers/metrics in summary or bullets
        var masterText = string.Join(" ", master.Roles.SelectMany(r => new[] { r.Company, r.Title }.Concat(r.Bullets)))
                         + " " + string.Join(" ", master.Education.Select(e => e.EndYear?.ToString() ?? ""));
        var allowedNumbers = new HashSet<string>(NumberRx.Matches(masterText).Select(m => m.Value));

        var checkedText = tailored.Summary + " " + string.Join(" ", tailored.Roles.SelectMany(r => r.Bullets));
        foreach (Match m in NumberRx.Matches(checkedText))
        {
            if (!allowedNumbers.Contains(m.Value))
                violations.Add(new("INVENTED_METRIC", $"Number '{m.Value}' is not present in Master Experience."));
        }

        return violations;
    }

    static string BuildTailoredText(TailoredResume t) =>
        t.Summary + " " + string.Join(" ", t.VerifiedSkills) + " " +
        string.Join(" ", t.Roles.SelectMany(r => new[] { r.Company, r.Title }.Concat(r.Bullets)));
}

public static class ResumeTailorService
{
    public static TailoredResume Generate(string userId, MasterExperience master, JobListing job, DateTimeOffset now)
    {
        var jdLower = SimHash.StripHtml(job.DescriptionRaw).ToLowerInvariant();
        var verifiedSkills = master.Skills
            .Where(s => s.Status == SkillStatus.Verified)
            .Select(s => s.Name.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Rank verified skills that appear in the JD first
        var prioritizedSkills = verifiedSkills
            .OrderByDescending(s => jdLower.Contains(s.ToLowerInvariant()))
            .ToList();

        var topMatched = prioritizedSkills.Where(s => jdLower.Contains(s.ToLowerInvariant())).Take(4).ToList();
        var skillPhrase = topMatched.Count > 0
            ? string.Join(", ", topMatched)
            : string.Join(", ", prioritizedSkills.Take(4));

        var latestTitle = master.Roles.FirstOrDefault()?.Title ?? "Software Engineer";
        var summary = string.IsNullOrWhiteSpace(skillPhrase)
            ? $"{latestTitle} targeting {job.Title} at {job.Company}."
            : $"{latestTitle} with verified experience in {skillPhrase}, aligned with {job.Title} at {job.Company}.";

        // Reorder bullets within each role by JD keyword overlap (never altering facts or dates)
        var jdWords = Regex.Matches(jdLower, @"[a-z0-9#+.]{3,}").Select(m => m.Value).ToHashSet();
        var roles = master.Roles.Select(r =>
        {
            var sortedBullets = r.Bullets
                .OrderByDescending(b => Regex.Matches(b.ToLowerInvariant(), @"[a-z0-9#+.]{3,}").Count(m => jdWords.Contains(m.Value)))
                .ToList();
            return new TailoredRole(r.Company, r.Title, r.StartDate, r.EndDate, sortedBullets);
        }).ToList();

        var draft = new TailoredResume(
            Guid.NewGuid(), userId, job.Id,
            master.FullName ?? "Candidate",
            summary, roles, master.Education, prioritizedSkills,
            true, new(), now, null);

        var violations = FactVerificationChecker.Check(master, draft);
        return draft with { VerificationPassed = violations.Count == 0, Violations = violations };
    }
}
