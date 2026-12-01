using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace OlympiaStudent360.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddStudent360ReviewFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SubjectId",
                table: "SisWarehouseRecords",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE `SisWarehouseRecords`
                SET `SubjectId` = JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.subject.id'))
                WHERE `Endpoint` = 'gradebooks' AND `SubjectId` IS NULL
                  AND JSON_VALID(`PayloadJson`)
                  AND CHAR_LENGTH(JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.subject.id'))) BETWEEN 1 AND 100
                  AND JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.subject.id')) REGEXP '^[0-9]+$';
                """);

            migrationBuilder.CreateTable(
                name: "MasterClasses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false),
                    GradeLevel = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MasterClasses", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "StudentHealthSurveys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StudentProfileId = table.Column<int>(type: "int", nullable: false),
                    SurveyDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Title = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false),
                    Results = table.Column<string>(type: "varchar(10000)", maxLength: 10000, nullable: false),
                    Recommendations = table.Column<string>(type: "varchar(5000)", maxLength: 5000, nullable: true),
                    RecordedByUserId = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false),
                    RecordedByName = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentHealthSurveys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StudentHealthSurveys_StudentProfiles_StudentProfileId",
                        column: x => x.StudentProfileId,
                        principalTable: "StudentProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "TeacherSubjectAccesses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    UserId = table.Column<string>(type: "varchar(255)", maxLength: 255, nullable: false),
                    SubjectKey = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeacherSubjectAccesses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeacherSubjectAccesses_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MasterClassCourses",
                columns: table => new
                {
                    MasterClassId = table.Column<int>(type: "int", nullable: false),
                    CanvasCourseId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MasterClassCourses", x => new { x.MasterClassId, x.CanvasCourseId });
                    table.ForeignKey(
                        name: "FK_MasterClassCourses_CanvasCourses_CanvasCourseId",
                        column: x => x.CanvasCourseId,
                        principalTable: "CanvasCourses",
                        principalColumn: "CanvasCourseId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MasterClassCourses_MasterClasses_MasterClassId",
                        column: x => x.MasterClassId,
                        principalTable: "MasterClasses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_SisWarehouseRecords_Endpoint_SubjectId",
                table: "SisWarehouseRecords",
                columns: new[] { "Endpoint", "SubjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_MasterClassCourses_CanvasCourseId",
                table: "MasterClassCourses",
                column: "CanvasCourseId");

            migrationBuilder.CreateIndex(
                name: "IX_StudentHealthSurveys_StudentProfileId_SurveyDate",
                table: "StudentHealthSurveys",
                columns: new[] { "StudentProfileId", "SurveyDate" });

            migrationBuilder.CreateIndex(
                name: "IX_TeacherSubjectAccesses_UserId_SubjectKey",
                table: "TeacherSubjectAccesses",
                columns: new[] { "UserId", "SubjectKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MasterClassCourses");

            migrationBuilder.DropTable(
                name: "StudentHealthSurveys");

            migrationBuilder.DropTable(
                name: "TeacherSubjectAccesses");

            migrationBuilder.DropTable(
                name: "MasterClasses");

            migrationBuilder.DropIndex(
                name: "IX_SisWarehouseRecords_Endpoint_SubjectId",
                table: "SisWarehouseRecords");

            migrationBuilder.DropColumn(
                name: "SubjectId",
                table: "SisWarehouseRecords");
        }
    }
}
