using System;
using Crown.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crown.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(AppDbContext))]
    [Migration("20261210170000_FeedbackMessages")]
    public class FeedbackMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AwaitingStaff",
                table: "FeedbackReports",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastActivityAt",
                table: "FeedbackReports",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero));

            migrationBuilder.Sql(
                """
                UPDATE "FeedbackReports"
                SET "LastActivityAt" = "CreatedAt",
                    "AwaitingStaff" = TRUE;
                """);

            migrationBuilder.CreateTable(
                name: "FeedbackMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FeedbackReportId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AuthorUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorDisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsStaff = table.Column<bool>(type: "boolean", nullable: false),
                    Body = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FeedbackMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FeedbackMessages_FeedbackReports_FeedbackReportId",
                        column: x => x.FeedbackReportId,
                        principalTable: "FeedbackReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Старые обращения: исходный Body → первое сообщение треда.
            migrationBuilder.Sql(
                """
                INSERT INTO "FeedbackMessages" ("Id", "FeedbackReportId", "CreatedAt", "AuthorUserId", "AuthorDisplayName", "IsStaff", "Body")
                SELECT gen_random_uuid(), r."Id", r."CreatedAt", r."UserId", r."DisplayName", FALSE, r."Body"
                FROM "FeedbackReports" r
                WHERE NOT EXISTS (
                    SELECT 1 FROM "FeedbackMessages" m WHERE m."FeedbackReportId" = r."Id"
                );
                """);

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackReports_AwaitingStaff",
                table: "FeedbackReports",
                column: "AwaitingStaff");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackReports_LastActivityAt",
                table: "FeedbackReports",
                column: "LastActivityAt");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackMessages_CreatedAt",
                table: "FeedbackMessages",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_FeedbackMessages_FeedbackReportId",
                table: "FeedbackMessages",
                column: "FeedbackReportId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "FeedbackMessages");

            migrationBuilder.DropIndex(
                name: "IX_FeedbackReports_AwaitingStaff",
                table: "FeedbackReports");

            migrationBuilder.DropIndex(
                name: "IX_FeedbackReports_LastActivityAt",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "AwaitingStaff",
                table: "FeedbackReports");

            migrationBuilder.DropColumn(
                name: "LastActivityAt",
                table: "FeedbackReports");
        }
    }
}
