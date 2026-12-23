using Crown.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Crown.Api.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(AppDbContext))]
    [Migration("20261223100000_RequestIgnoreCheckMinutes")]
    public class RequestIgnoreCheckMinutes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Старые инсталлы хранили часы. 0 остаётся выключенным, иначе часы * 60 (потолок 7 суток).
            // Ключ переименовываем, чтобы «2» не прочиталось как 2 минуты.
            migrationBuilder.Sql(
                """
                UPDATE "AppSettings"
                SET "Key" = 'RequestIgnoreCheckMinutes',
                    "Value" = CASE
                        WHEN TRIM("Value") !~ '^-?[0-9]+$' THEN '120'
                        WHEN CAST(TRIM("Value") AS integer) <= 0 THEN '0'
                        WHEN CAST(TRIM("Value") AS integer) > 168 THEN '10080'
                        ELSE (CAST(TRIM("Value") AS integer) * 60)::text
                    END
                WHERE "Key" = 'RequestIgnoreCheckHours'
                  AND NOT EXISTS (
                      SELECT 1 FROM "AppSettings" WHERE "Key" = 'RequestIgnoreCheckMinutes');

                DELETE FROM "AppSettings" WHERE "Key" = 'RequestIgnoreCheckHours';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE "AppSettings"
                SET "Key" = 'RequestIgnoreCheckHours',
                    "Value" = CASE
                        WHEN TRIM("Value") !~ '^-?[0-9]+$' THEN '2'
                        WHEN CAST(TRIM("Value") AS integer) <= 0 THEN '0'
                        ELSE (CAST(TRIM("Value") AS integer) / 60)::text
                    END
                WHERE "Key" = 'RequestIgnoreCheckMinutes'
                  AND NOT EXISTS (
                      SELECT 1 FROM "AppSettings" WHERE "Key" = 'RequestIgnoreCheckHours');

                DELETE FROM "AppSettings" WHERE "Key" = 'RequestIgnoreCheckMinutes';
                """);
        }
    }
}
