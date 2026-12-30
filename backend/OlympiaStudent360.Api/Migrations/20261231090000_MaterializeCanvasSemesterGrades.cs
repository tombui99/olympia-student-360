using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261231090000_MaterializeCanvasSemesterGrades")]
public sealed class MaterializeCanvasSemesterGrades : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE IF NOT EXISTS `CanvasSemesterGrades` (
            `AcademicYear` varchar(9) NOT NULL,
            `Term` varchar(3) NOT NULL,
            `StudentProfileId` int NOT NULL,
            `CanvasCourseId` bigint NOT NULL,
            `HasAssessment` tinyint(1) NOT NULL,
            `HasCourseMark` tinyint(1) NOT NULL,
            `Hs2Count` int NOT NULL,
            `Hs2Sum` decimal(28,16) NOT NULL,
            `Hs3Count` int NOT NULL,
            `Hs3Sum` decimal(28,16) NOT NULL,
            `TranscriptCount` int NOT NULL,
            `TranscriptSum` double NOT NULL,
            PRIMARY KEY (`AcademicYear`, `Term`, `StudentProfileId`, `CanvasCourseId`),
            INDEX `IX_CanvasSemesterGrades_Roster` (`AcademicYear`, `StudentProfileId`, `Term`),
            INDEX `IX_CanvasSemesterGrades_CanvasCourseId` (`CanvasCourseId`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable("CanvasSemesterGrades");
}
