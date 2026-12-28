using Crown.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crown.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(AppDbContext))]
    [Migration("20261228100000_InspectionRemarkResolved")]
    public class InspectionRemarkResolved : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsResolved",
                table: "BrigadeInspectionRemarks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ResolvedAt",
                table: "BrigadeInspectionRemarks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_BrigadeInspectionRemarks_IsResolved",
                table: "BrigadeInspectionRemarks",
                column: "IsResolved");

            // Раньше закрытие шло календарной датой устранения. Ручной текст даты устранением не считается.
            migrationBuilder.Sql(
                """
                UPDATE "BrigadeInspectionRemarks" AS r
                SET "IsResolved" = TRUE,
                    "ResolvedAt" = NOW()
                FROM "BrigadeInspections" AS i
                WHERE r."InspectionId" = i."Id"
                  AND i."FixDate" IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BrigadeInspectionRemarks_IsResolved",
                table: "BrigadeInspectionRemarks");

            migrationBuilder.DropColumn(
                name: "ResolvedAt",
                table: "BrigadeInspectionRemarks");

            migrationBuilder.DropColumn(
                name: "IsResolved",
                table: "BrigadeInspectionRemarks");
        }
    }
}
