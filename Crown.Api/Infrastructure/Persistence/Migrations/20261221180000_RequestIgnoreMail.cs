using System;
using Crown.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crown.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(AppDbContext))]
    [Migration("20261221180000_RequestIgnoreMail")]
    public class RequestIgnoreMail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "IgnoreNotifyUserId",
                table: "AspNetUsers",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "IgnoreAckMailSentAt",
                table: "ServiceRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "IgnoreWorkMailSentAt",
                table: "ServiceRequests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_IgnoreNotifyUserId",
                table: "AspNetUsers",
                column: "IgnoreNotifyUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequests_IgnoreAckMailSentAt",
                table: "ServiceRequests",
                column: "IgnoreAckMailSentAt");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRequests_IgnoreWorkMailSentAt",
                table: "ServiceRequests",
                column: "IgnoreWorkMailSentAt");

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_AspNetUsers_IgnoreNotifyUserId",
                table: "AspNetUsers",
                column: "IgnoreNotifyUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Фейковые *@local больше не почта: поле пустое, пока админ не заполнит.
            migrationBuilder.Sql(
                """
                UPDATE "AspNetUsers"
                SET "Email" = NULL, "NormalizedEmail" = NULL, "EmailConfirmed" = FALSE
                WHERE "Email" IS NOT NULL AND LOWER("Email") LIKE '%@local';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_AspNetUsers_IgnoreNotifyUserId",
                table: "AspNetUsers");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_IgnoreNotifyUserId",
                table: "AspNetUsers");

            migrationBuilder.DropIndex(
                name: "IX_ServiceRequests_IgnoreAckMailSentAt",
                table: "ServiceRequests");

            migrationBuilder.DropIndex(
                name: "IX_ServiceRequests_IgnoreWorkMailSentAt",
                table: "ServiceRequests");

            migrationBuilder.DropColumn(
                name: "IgnoreNotifyUserId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "IgnoreAckMailSentAt",
                table: "ServiceRequests");

            migrationBuilder.DropColumn(
                name: "IgnoreWorkMailSentAt",
                table: "ServiceRequests");
        }
    }
}
