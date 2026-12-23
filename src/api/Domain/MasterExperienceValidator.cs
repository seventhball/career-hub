namespace JobPilot.Api.Domain;

public static class MasterExperienceValidator
{
    public static List<string> Validate(MasterExperience? m, DateOnly today)
    {
        var errors = new List<string>();
        if (m is null) return new() { "Body is required." };
        if (m.Roles is null || m.Education is null || m.Skills is null)
            return new() { "roles, education and skills are required." };

        for (var i = 0; i < m.Roles.Count; i++)
        {
            var r = m.Roles[i];
            var p = $"roles[{i}]";
            if (string.IsNullOrWhiteSpace(r.Company)) errors.Add($"{p}.company is required.");
            if (string.IsNullOrWhiteSpace(r.Title)) errors.Add($"{p}.title is required.");
            if (r.StartDate == default) errors.Add($"{p}.startDate is required.");
            else
            {
                if (r.StartDate > today) errors.Add($"{p}.startDate cannot be in the future.");
                if (r.EndDate is { } end && end < r.StartDate) errors.Add($"{p}.endDate is before startDate.");
            }
            if (r.Bullets is null) errors.Add($"{p}.bullets is required.");
        }

        foreach (var (name, count) in m.Skills.Where(s => !string.IsNullOrWhiteSpace(s.Name))
                     .GroupBy(s => s.Name.Trim().ToLowerInvariant()).Select(g => (g.Key, g.Select(s => s.Status).Distinct().Count())))
            if (count > 1) errors.Add($"skill '{name}' has conflicting statuses.");
        if (m.Skills.Any(s => string.IsNullOrWhiteSpace(s.Name))) errors.Add("skills[].name is required.");
        if (m.Education.Any(e => string.IsNullOrWhiteSpace(e.Institution))) errors.Add("education[].institution is required.");
        return errors;
    }
}
