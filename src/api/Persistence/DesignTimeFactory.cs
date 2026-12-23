using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace JobPilot.Api.Persistence;

/// Used only by `dotnet ef` to build migrations; never connects.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<JobPilotDbContext>
{
    public JobPilotDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<JobPilotDbContext>().UseNpgsql("Host=localhost;Database=design_time").Options);
}
