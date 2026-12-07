using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OlympiaStudent360.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSubjectAccessOrganization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SubjectAccessOrganizations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    LayoutJson = table.Column<string>(type: "longtext", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubjectAccessOrganizations", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            // MySQL can commit the table before EF records the migration. Retrying the seed
            // must preserve any arrangement already saved by an administrator.
            migrationBuilder.Sql("""
                INSERT IGNORE INTO `SubjectAccessOrganizations` (`Id`, `LayoutJson`, `Revision`)
                VALUES (1, JSON_OBJECT(), 0);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SubjectAccessOrganizations");
        }
    }
}
