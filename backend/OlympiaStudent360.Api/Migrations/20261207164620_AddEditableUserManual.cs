using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace OlympiaStudent360.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddEditableUserManual : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UserManuals",
                columns: table => new
                {
                    Language = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    ChaptersJson = table.Column<string>(type: "longtext", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    UpdatedBy = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserManuals", x => x.Language);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            // MySQL DDL can commit before migration history. Preserve school edits on retries.
            migrationBuilder.Sql("""
                INSERT IGNORE INTO `UserManuals` (`Language`, `ChaptersJson`, `Revision`)
                VALUES ('en', '[]', 0), ('vi', '[]', 0);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserManuals");
        }
    }
}
