namespace JobPilot.Api.Domain;

public enum SkillStatus { Unreviewed, Verified, Excluded }

public record SkillTag(string Name, SkillStatus Status);

public record Role(string Company, string Title, DateOnly StartDate, DateOnly? EndDate, List<string> Bullets);

public record Education(string Institution, string? Degree, int? EndYear);

public record MasterExperience(
    string? FullName,
    List<Role> Roles,
    List<Education> Education,
    List<SkillTag> Skills)
{
    public static MasterExperience Empty => new(null, new(), new(), new());
}
