using System.Text.Json;
using System.Text.Json.Serialization;
using JobPilot.Api.Domain;
using JobPilot.Api.Ingestion;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace JobPilot.Api.Persistence;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
}

/// Persistence rows are kept separate from domain records so the domain stays storage-agnostic.
public class MasterExperienceRow { public string UserId { get; set; } = ""; public string Json { get; set; } = "{}"; public DateTimeOffset UpdatedAt { get; set; } }

public class QaVaultRow
{
    public string UserId { get; set; } = ""; public string Key { get; set; } = "";
    public string StoredValue { get; set; } = "";           // AES-256-GCM ciphertext, never plaintext
    public bool Sensitive { get; set; } public bool Custom { get; set; }
    public int Position { get; set; }
}

public class SearchProfileRow
{
    public Guid Id { get; set; } public string UserId { get; set; } = ""; public string Name { get; set; } = "";
    public List<string> IncludeTitles { get; set; } = new(); public List<string> ExcludeTitles { get; set; } = new();
    public List<string> Locations { get; set; } = new(); public List<string> WorkModes { get; set; } = new();
    public int? MinSalary { get; set; } public string Freshness { get; set; } = "";
    public List<string> CompanyBlocklist { get; set; } = new(); public List<string> CompanyWatchlist { get; set; } = new();
    public bool Active { get; set; }
}

public class DeadLetterRow
{
    public long Id { get; set; } public string Source { get; set; } = ""; public string? Board { get; set; }
    public string? SourceId { get; set; } public string Reason { get; set; } = ""; public DateTimeOffset At { get; set; }
}

public class JobMatchRow
{
    public Guid Id { get; set; } public string UserId { get; set; } = ""; public Guid JobListingId { get; set; }
    public string PayloadJson { get; set; } = "{}"; public int FitScore { get; set; } public string Status { get; set; } = "New";
}

public class TailoredResumeRow
{
    public Guid Id { get; set; } public string UserId { get; set; } = ""; public Guid JobListingId { get; set; }
    public string PayloadJson { get; set; } = "{}"; public DateTimeOffset CreatedAt { get; set; } public DateTimeOffset? ApprovedAt { get; set; }
}

public class OutreachMessageRow
{
    public Guid Id { get; set; } public string UserId { get; set; } = ""; public Guid JobListingId { get; set; }
    public string PayloadJson { get; set; } = "{}";
}

public class ApplicationRow
{
    public Guid Id { get; set; } public string UserId { get; set; } = ""; public Guid JobListingId { get; set; }
    public string CanonicalHash { get; set; } = ""; public string PayloadJson { get; set; } = "{}"; public DateTimeOffset UpdatedAt { get; set; }
}

public class JobPilotDbContext : DbContext
{
    public JobPilotDbContext(DbContextOptions<JobPilotDbContext> o) : base(o) { }

    public DbSet<MasterExperienceRow> MasterExperiences => Set<MasterExperienceRow>();
    public DbSet<QaVaultRow> QaVault => Set<QaVaultRow>();
    public DbSet<SearchProfileRow> SearchProfiles => Set<SearchProfileRow>();
    public DbSet<JobListing> JobListings => Set<JobListing>();
    public DbSet<DeadLetterRow> DeadLetters => Set<DeadLetterRow>();
    public DbSet<JobMatchRow> JobMatches => Set<JobMatchRow>();
    public DbSet<TailoredResumeRow> TailoredResumes => Set<TailoredResumeRow>();
    public DbSet<OutreachMessageRow> OutreachMessages => Set<OutreachMessageRow>();
    public DbSet<ApplicationRow> Applications => Set<ApplicationRow>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        var isPg = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        var listCmp = new ValueComparer<List<string>>(
            (a, c) => JsonSerializer.Serialize(a, Json.Options) == JsonSerializer.Serialize(c, Json.Options),
            v => JsonSerializer.Serialize(v, Json.Options).GetHashCode(),
            v => JsonSerializer.Deserialize<List<string>>(JsonSerializer.Serialize(v, Json.Options), Json.Options)!);

        b.Entity<MasterExperienceRow>(e =>
        {
            e.ToTable("master_experience").HasKey(x => x.UserId);
            e.Property(x => x.UserId).HasColumnName("user_id");
            var jp = e.Property(x => x.Json).HasColumnName("master_experience_json");
            if (isPg) jp.HasColumnType("jsonb");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });

        b.Entity<QaVaultRow>(e =>
        {
            e.ToTable("qa_vault").HasKey(x => new { x.UserId, x.Key });
            e.Property(x => x.UserId).HasColumnName("user_id"); e.Property(x => x.Key).HasColumnName("key");
            e.Property(x => x.StoredValue).HasColumnName("stored_value"); e.Property(x => x.Position).HasColumnName("position");
            e.Property(x => x.Sensitive).HasColumnName("sensitive"); e.Property(x => x.Custom).HasColumnName("custom");
        });

        b.Entity<SearchProfileRow>(e =>
        {
            e.ToTable("search_profiles").HasKey(x => x.Id);
            e.HasIndex(x => x.UserId);
            e.Property(x => x.Id).HasColumnName("id"); e.Property(x => x.UserId).HasColumnName("user_id"); e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.MinSalary).HasColumnName("min_salary"); e.Property(x => x.Freshness).HasColumnName("freshness");
            e.Property(x => x.Active).HasColumnName("active");

            void ConfigList(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<List<string>> p, string col)
            {
                p.HasColumnName(col);
                if (!isPg)
                {
                    p.HasConversion(
                        v => JsonSerializer.Serialize(v, Json.Options),
                        v => JsonSerializer.Deserialize<List<string>>(v, Json.Options) ?? new(),
                        listCmp);
                }
            }
            ConfigList(e.Property(x => x.IncludeTitles), "include_titles");
            ConfigList(e.Property(x => x.ExcludeTitles), "exclude_titles");
            ConfigList(e.Property(x => x.Locations), "locations");
            ConfigList(e.Property(x => x.WorkModes), "work_modes");
            ConfigList(e.Property(x => x.CompanyBlocklist), "company_blocklist");
            ConfigList(e.Property(x => x.CompanyWatchlist), "company_watchlist");
        });

        b.Entity<JobListing>(e =>
        {
            e.ToTable("job_listings").HasKey(x => x.Id);
            e.HasIndex(x => x.CanonicalHash);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.CanonicalHash).HasColumnName("canonical_hash").HasMaxLength(64);
            // Npgsql has no ulong; store the 64 bits as bigint (reinterpret, not convert).
            e.Property(x => x.SimHash).HasColumnName("sim_hash").HasConversion(v => unchecked((long)v), v => unchecked((ulong)v));
            e.Property(x => x.Company).HasColumnName("company_name"); e.Property(x => x.Title).HasColumnName("title");
            e.Property(x => x.Location).HasColumnName("location"); e.Property(x => x.DescriptionRaw).HasColumnName("jd_raw_text");
            e.Property(x => x.SourceUrl).HasColumnName("source_url"); e.Property(x => x.SourcePlatform).HasColumnName("source_platform");
            e.Property(x => x.IsDirectAts).HasColumnName("is_direct_ats");
            e.Property(x => x.PostedAt).HasColumnName("posted_at"); e.Property(x => x.OriginalPostedAt).HasColumnName("original_posted_at");
            e.Property(x => x.FirstSeenAt).HasColumnName("first_seen_at"); e.Property(x => x.StaleRepost).HasColumnName("stale_repost");
            var sp = e.Property(x => x.Sources).HasColumnName("sources").HasConversion(
                v => JsonSerializer.Serialize(v, Json.Options),
                v => JsonSerializer.Deserialize<List<ListingSource>>(v, Json.Options)!,
                new ValueComparer<List<ListingSource>>((a, c) => JsonSerializer.Serialize(a, Json.Options) == JsonSerializer.Serialize(c, Json.Options),
                    v => JsonSerializer.Serialize(v, Json.Options).GetHashCode(), v => JsonSerializer.Deserialize<List<ListingSource>>(JsonSerializer.Serialize(v, Json.Options), Json.Options)!));
            if (isPg) sp.HasColumnType("jsonb");
        });

        b.Entity<DeadLetterRow>(e =>
        {
            e.ToTable("dead_letters").HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            e.Property(x => x.Source).HasColumnName("source"); e.Property(x => x.Board).HasColumnName("board");
            e.Property(x => x.SourceId).HasColumnName("source_id"); e.Property(x => x.Reason).HasColumnName("reason"); e.Property(x => x.At).HasColumnName("at");
        });

        b.Entity<JobMatchRow>(e =>
        {
            e.ToTable("job_matches").HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.JobListingId });
        });

        b.Entity<TailoredResumeRow>(e =>
        {
            e.ToTable("tailored_resumes").HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.JobListingId });
        });

        b.Entity<OutreachMessageRow>(e =>
        {
            e.ToTable("outreach_messages").HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.JobListingId });
        });

        b.Entity<ApplicationRow>(e =>
        {
            e.ToTable("applications").HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.JobListingId }).IsUnique();
        });
    }
}
