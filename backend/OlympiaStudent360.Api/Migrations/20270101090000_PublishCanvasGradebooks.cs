using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20270101090000_PublishCanvasGradebooks")]
public sealed class PublishCanvasGradebooks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex("IX_CanvasEnrollments_GradebookOptions", "CanvasEnrollments",
            new[] { "CanvasCourseId", "StudentProfileId" });
        migrationBuilder.AddColumn<string>("AssessmentPoints", "CanvasSemesterGrades", type: "text", nullable: true);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `CanvasGradebookDetails` (
                `AcademicYear` varchar(9) NOT NULL,
                `Term` varchar(3) NOT NULL,
                `StudentProfileId` int NOT NULL,
                `CanvasCourseId` bigint NOT NULL,
                `SubmissionKey` int NOT NULL,
                `CanvasSubmissionId` bigint NOT NULL,
                `CanvasAssignmentId` bigint NOT NULL,
                `DueAt` datetime(6) NULL,
                `SubmittedAt` datetime(6) NULL,
                `Score` double NULL,
                `PointsPossible` double NULL,
                `Grade` varchar(50) NULL,
                `WorkflowState` varchar(50) NULL,
                `Category` varchar(12) NULL,
                `Submitted` tinyint(1) NOT NULL,
                `Late` tinyint(1) NOT NULL,
                `Missing` tinyint(1) NOT NULL,
                `Excused` tinyint(1) NOT NULL,
                PRIMARY KEY (`SubmissionKey`),
                INDEX `IX_CanvasGradebookDetails_1` (`AcademicYear`, `Term`, `StudentProfileId`, `CanvasCourseId`),
                INDEX `IX_CanvasGradebookDetails_2` (`CanvasCourseId`, `AcademicYear`, `Term`),
                INDEX `IX_CanvasGradebookDetails_3` (`CanvasAssignmentId`),
                INDEX `IX_CanvasGradebookDetails_4` (`AcademicYear`, `DueAt`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
            """);
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS `CanvasGradebookTotals` (
                `AcademicYear` varchar(9) NOT NULL,
                `Term` varchar(3) NOT NULL,
                `StudentProfileId` int NOT NULL,
                `CanvasCourseId` bigint NOT NULL,
                `Total` int NOT NULL,
                `Submitted` int NOT NULL,
                `Late` int NOT NULL,
                `Missing` int NOT NULL,
                `Excused` int NOT NULL,
                PRIMARY KEY (`AcademicYear`, `Term`, `StudentProfileId`, `CanvasCourseId`),
                INDEX `IX_CanvasGradebookTotals_1` (`CanvasCourseId`, `AcademicYear`, `Term`),
                INDEX `IX_CanvasGradebookTotals_2` (`AcademicYear`, `StudentProfileId`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("CanvasGradebookDetails");
        migrationBuilder.DropTable("CanvasGradebookTotals");
        migrationBuilder.DropIndex("IX_CanvasEnrollments_GradebookOptions", "CanvasEnrollments");
        migrationBuilder.DropColumn("AssessmentPoints", "CanvasSemesterGrades");
    }
}
