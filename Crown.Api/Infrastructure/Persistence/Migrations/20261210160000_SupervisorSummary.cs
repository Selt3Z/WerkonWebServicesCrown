using System;
using Crown.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crown.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(AppDbContext))]
    [Migration("20261210160000_SupervisorSummary")]
    public class SupervisorSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SupervisorVisits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BrigadeUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    BrigadeName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BrigadeNumberSnapshot = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    WellNumber = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    OilField = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Workshop = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Enterprise = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Contractor = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    RepairCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    WorkType = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    WorkDuringVisit = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    VisitDate = table.Column<DateOnly>(type: "date", nullable: false),
                    StartedAt = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    EndedAt = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    SupervisorName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisorVisits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisorVisits_AspNetUsers_BrigadeUserId",
                        column: x => x.BrigadeUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SupervisorViolations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VisitId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    ViolationTypeText = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    IsManual = table.Column<bool>(type: "boolean", nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    MeasuresTaken = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    StopHours = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    PenaltyHours = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    FixProposal = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupervisorViolations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupervisorViolations_StoppageActItems_ActItemId",
                        column: x => x.ActItemId,
                        principalTable: "StoppageActItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SupervisorViolations_SupervisorVisits_VisitId",
                        column: x => x.VisitId,
                        principalTable: "SupervisorVisits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SupervisorVisits_BrigadeUserId",
                table: "SupervisorVisits",
                column: "BrigadeUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisorVisits_VisitDate",
                table: "SupervisorVisits",
                column: "VisitDate");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisorViolations_ActItemId",
                table: "SupervisorViolations",
                column: "ActItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupervisorViolations_VisitId",
                table: "SupervisorViolations",
                column: "VisitId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "SupervisorViolations");
            migrationBuilder.DropTable(name: "SupervisorVisits");
        }
    }
}
