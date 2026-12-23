using JobPilot.Api.Ingestion;

namespace JobPilot.Api.Domain;

public enum OutreachTone { Direct, Warm, Executive }
public enum OutreachChannel { ColdEmail, LinkedInNote, ReferralDm }

public record OutreachMessage(
    Guid Id,
    string UserId,
    Guid JobListingId,
    OutreachTone Tone,
    OutreachChannel Channel,
    string? Subject,
    string Body,
    DateTimeOffset UpdatedAt);

public static class OutreachGenerator
{
    public const int LinkedInMaxChars = 299;

    public static List<OutreachMessage> GenerateAll(
        string userId, MasterExperience master, JobListing job, OutreachTone tone, DateTimeOffset now)
    {
        var name = master.FullName ?? "Candidate";
        var latest = master.Roles.FirstOrDefault();
        var roleStr = latest is null ? "Engineer" : $"{latest.Title} at {latest.Company}";
        var verified = master.Skills.Where(s => s.Status == SkillStatus.Verified).Select(s => s.Name).Take(3).ToList();
        var skillStr = verified.Count > 0 ? string.Join(", ", verified) : "backend & full-stack systems";

        var greeting = tone switch
        {
            OutreachTone.Direct => "Hi,",
            OutreachTone.Executive => "Hello,",
            _ => "Hi there,"
        };

        var emailSubject = tone switch
        {
            OutreachTone.Direct => $"{job.Title} — {name} ({skillStr})",
            OutreachTone.Executive => $"Application: {job.Title} at {job.Company}",
            _ => $"Excited about {job.Title} at {job.Company}"
        };

        var emailBody = $"""
            {greeting}

            I recently applied for the {job.Title} role at {job.Company} and wanted to share a quick note. As a {roleStr} working with {skillStr}, I've focused on building reliable, measurable production systems that map closely to what your team is hiring for.

            I'd welcome the chance to connect briefly or share any additional context that would be helpful for the team reviewing applications.

            Best regards,
            {name}
            """;

        var rawNote = tone switch
        {
            OutreachTone.Direct => $"Hi, I applied for {job.Title} at {job.Company}. Background in {skillStr} as {roleStr}. Would love to connect!",
            OutreachTone.Executive => $"Hello, I submitted my application for {job.Title} at {job.Company} bringing experience in {skillStr}. Happy to connect.",
            _ => $"Hi! Just applied for {job.Title} at {job.Company} — excited about the team's work with {skillStr}. Would love to connect!"
        };
        if (rawNote.Length > LinkedInMaxChars)
            rawNote = rawNote[..(LinkedInMaxChars - 3)] + "...";

        var dmBody = $"Hi! I'm a {roleStr} ({skillStr}) and just saw the {job.Title} opening at {job.Company}.\n" +
                     $"I've already tailored my resume to the role and would appreciate any quick advice or a referral if you're open to it.\n" +
                     $"Happy to send over my resume—thanks so much!";

        return new List<OutreachMessage>
        {
            new(Guid.NewGuid(), userId, job.Id, tone, OutreachChannel.ColdEmail, emailSubject, emailBody, now),
            new(Guid.NewGuid(), userId, job.Id, tone, OutreachChannel.LinkedInNote, null, rawNote, now),
            new(Guid.NewGuid(), userId, job.Id, tone, OutreachChannel.ReferralDm, null, dmBody, now),
        };
    }
}

public enum ApplicationStage { Shortlisted, Applied, OutreachSent, Screening, Interview, Offer, Rejected }

public record StageAuditEntry(ApplicationStage From, ApplicationStage To, DateTimeOffset At);

public record ApplicationRecord(
    Guid Id,
    string UserId,
    Guid JobListingId,
    string CanonicalHash,
    string Company,
    string Title,
    string SourceUrl,
    string JdSnapshot,
    Guid? ApprovedResumeId,
    ApplicationStage Stage,
    string Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    List<StageAuditEntry> History);
