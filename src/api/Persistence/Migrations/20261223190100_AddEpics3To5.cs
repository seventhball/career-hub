using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JobPilot.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEpics3To5 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "applications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    JobListingId = table.Column<Guid>(type: "uuid", nullable: false),
                    CanonicalHash = table.Column<string>(type: "text", nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_applications", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "job_matches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    JobListingId = table.Column<Guid>(type: "uuid", nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    FitScore = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_matches", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "outreach_messages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    JobListingId = table.Column<Guid>(type: "uuid", nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outreach_messages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "tailored_resumes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    JobListingId = table.Column<Guid>(type: "uuid", nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tailored_resumes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_applications_UserId_JobListingId",
                table: "applications",
                columns: new[] { "UserId", "JobListingId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_job_matches_UserId_JobListingId",
                table: "job_matches",
                columns: new[] { "UserId", "JobListingId" });

            migrationBuilder.CreateIndex(
                name: "IX_outreach_messages_UserId_JobListingId",
                table: "outreach_messages",
                columns: new[] { "UserId", "JobListingId" });

            migrationBuilder.CreateIndex(
                name: "IX_tailored_resumes_UserId_JobListingId",
                table: "tailored_resumes",
                columns: new[] { "UserId", "JobListingId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "applications");

            migrationBuilder.DropTable(
                name: "job_matches");

            migrationBuilder.DropTable(
                name: "outreach_messages");

            migrationBuilder.DropTable(
                name: "tailored_resumes");
        }
    }
}
