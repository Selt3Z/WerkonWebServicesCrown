using Crown.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crown.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(AppDbContext))]
    [Migration("20261229120000_TimesheetAndTabNumber")]
    public class TimesheetAndTabNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TabNumber",
                table: "PersonnelPeople",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TimesheetMarks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimesheetMarks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TimesheetMarks_PersonnelPeople_PersonId",
                        column: x => x.PersonId,
                        principalTable: "PersonnelPeople",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TimesheetMarkChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PersonId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OldCode = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    NewCode = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    Comment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ChangedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TimesheetMarkChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TimesheetMarkChanges_PersonnelPeople_PersonId",
                        column: x => x.PersonId,
                        principalTable: "PersonnelPeople",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetMarks_PersonId_WorkDate",
                table: "TimesheetMarks",
                columns: new[] { "PersonId", "WorkDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TimesheetMarkChanges_PersonId_WorkDate",
                table: "TimesheetMarkChanges",
                columns: new[] { "PersonId", "WorkDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "TimesheetMarkChanges");
            migrationBuilder.DropTable(name: "TimesheetMarks");
            migrationBuilder.DropColumn(name: "TabNumber", table: "PersonnelPeople");
        }
    }
}
