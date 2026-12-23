using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace JobPilot.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dead_letters",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    source = table.Column<string>(type: "text", nullable: false),
                    board = table.Column<string>(type: "text", nullable: true),
                    source_id = table.Column<string>(type: "text", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dead_letters", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "job_listings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    canonical_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sim_hash = table.Column<long>(type: "bigint", nullable: false),
                    company_name = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    location = table.Column<string>(type: "text", nullable: false),
                    jd_raw_text = table.Column<string>(type: "text", nullable: false),
                    source_url = table.Column<string>(type: "text", nullable: false),
                    source_platform = table.Column<string>(type: "text", nullable: false),
                    is_direct_ats = table.Column<bool>(type: "boolean", nullable: false),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    original_posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    stale_repost = table.Column<bool>(type: "boolean", nullable: false),
                    sources = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_listings", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "master_experience",
                columns: table => new
                {
                    user_id = table.Column<string>(type: "text", nullable: false),
                    master_experience_json = table.Column<string>(type: "jsonb", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_master_experience", x => x.user_id);
                });

            migrationBuilder.CreateTable(
                name: "qa_vault",
                columns: table => new
                {
                    user_id = table.Column<string>(type: "text", nullable: false),
                    key = table.Column<string>(type: "text", nullable: false),
                    stored_value = table.Column<string>(type: "text", nullable: false),
                    sensitive = table.Column<bool>(type: "boolean", nullable: false),
                    custom = table.Column<bool>(type: "boolean", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_qa_vault", x => new { x.user_id, x.key });
                });

            migrationBuilder.CreateTable(
                name: "search_profiles",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    include_titles = table.Column<List<string>>(type: "text[]", nullable: false),
                    exclude_titles = table.Column<List<string>>(type: "text[]", nullable: false),
                    locations = table.Column<List<string>>(type: "text[]", nullable: false),
                    work_modes = table.Column<List<string>>(type: "text[]", nullable: false),
                    min_salary = table.Column<int>(type: "integer", nullable: true),
                    freshness = table.Column<string>(type: "text", nullable: false),
                    company_blocklist = table.Column<List<string>>(type: "text[]", nullable: false),
                    company_watchlist = table.Column<List<string>>(type: "text[]", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_search_profiles", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_job_listings_canonical_hash",
                table: "job_listings",
                column: "canonical_hash");

            migrationBuilder.CreateIndex(
                name: "IX_search_profiles_user_id",
                table: "search_profiles",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dead_letters");

            migrationBuilder.DropTable(
                name: "job_listings");

            migrationBuilder.DropTable(
                name: "master_experience");

            migrationBuilder.DropTable(
                name: "qa_vault");

            migrationBuilder.DropTable(
                name: "search_profiles");
        }
    }
}
