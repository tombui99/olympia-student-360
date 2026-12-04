using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.SisSync;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed partial class MySqlResilienceTests
{
    [MySqlFact]
    public async Task SisCoursesSupplySecondarySubjectsWithoutImportingSecondaryMarks()
    {
        await using var test = await TestDatabase.CreateAsync(migrate: true);
        await using var db = test.Open();
        using var http = SisFixtures.Http([SisFixtures.Student()], courses: [new {
            id = "700", subject = new { id = "77", name = "Hóa học" },
            school = new { id = "10" }, school_year = new { id = "278" },
            is_deleted = false, updated_at = "2026-10-31T08:00:00+07:00"
        }]);
        await new SisSyncRunner().RunAsync(db, http, SisFixtures.Options(courses: true), true, default);
        Assert.Equal("77", (await db.SisWarehouseRecords.SingleAsync(row => row.Endpoint == "courses")).SubjectId);
        var resolver = new TranscriptSubjectResolver(Options.Create(new TranscriptSubjectOptions()));
        var subject = Assert.Single(await SisSubjectAccessCatalog.LoadAsync(db, resolver));
        Assert.Equal("Hóa học", subject.Name); Assert.Equal("chemistry", subject.CanonicalCode);
        Assert.Empty(await db.SisWarehouseRecords.Where(row => row.Endpoint == "gradebooks").ToListAsync());
    }

    [MySqlFact]
    public async Task SisCourseSubjectMigrationBackfillsOldDocumentsIdempotently()
    {
        await using var test = await TestDatabase.CreateAsync(targetMigration: "20261130100054_AddStudent360ReviewFeatures");
        await using var db = test.Open();
        db.SisWarehouseRecords.Add(new() { SourceKey = "migration", Endpoint = "courses", RecordKey = "700", SourceId = "700",
            PayloadJson = """{"subject":{"id":"77","name":"Hóa học"}}""", LastSeenScanId = "migration" });
        await db.SaveChangesAsync();
        await db.GetService<IMigrator>().MigrateAsync();
        Assert.Equal("77", (await db.SisWarehouseRecords.AsNoTracking().SingleAsync()).SubjectId);
        await db.GetService<IMigrator>().MigrateAsync();
        Assert.Equal("77", (await db.SisWarehouseRecords.AsNoTracking().SingleAsync()).SubjectId);
    }

    [MySqlFact]
    public async Task HomeworkClassSummaryAndDrilldownUseTheSameThresholdCoefficientAndClass()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        db.CanvasDashboardAggregateBuilds.Add(new() { SchemaVersion = 7, CompletedAtUtc = DateTime.UtcNow });
        var course = new CanvasCourse { CanvasCourseId = 70, CanvasAccountId = 7, Name = "2627 Toán/Math 7H4", CanvasGradeLevel = "7", EnrollmentTermName = "2026-2027" };
        db.CanvasAccounts.Add(new() { CanvasAccountId = 7, Name = "G7_Math" });
        var assignment = new CanvasAssignment { CanvasAssignmentId = 71, Course = course, AssignmentGroupName = "HK1-HS1.1" };
        var otherAssignment = new CanvasAssignment { CanvasAssignmentId = 72, Course = course, AssignmentGroupName = "HK1-HS1.2" };
        db.CanvasAssignments.AddRange(assignment, otherAssignment);
        for (var index = 0; index < 5; index++)
        {
            var student = new StudentProfile { SISUserId = "feedback-" + index, FullName = "Student " + index,
                GradeLevel = "7", Homeroom = index < 4 ? "7H4" : "7H3" };
            db.CanvasEnrollments.Add(new() { CanvasEnrollmentId = 100 + index, Course = course, Student = student, Type = "StudentEnrollment" });
            void Fact(CanvasAssignment item, double score) => db.CanvasDashboardMetricAggregates.Add(new()
            {
                Course = course, Student = student, Assignment = item, AcademicYear = "2026-2027", Term = "hk1",
                MetricKey = CanvasDashboardAggregateService.SubmissionScoreAverage, ValueSum = score, SampleCount = 1,
                AcademicPeriodStart = new(2026, 11, 1), AcademicActivityDate = new(2026, 11, 16)
            });
            if (index != 3) Fact(assignment, index == 2 ? 0 : index == 1 ? 80 : 90);
            Fact(otherAssignment, 100); // Must not leak through the HS1.1 selection.
        }
        await db.SaveChangesAsync();
        var controller = new LearningReportsController(db, new UserAccessService(db, new HttpContextAccessor()));
        var query = new LearningReportQuery { ReportKey = "homework-achievement", AcademicYear = "2026-2027", Term = "hk1",
            AssessmentCategory = "HS1.1", Month = 11, WeekStart = "2026-11-16", MinScore = 80 };
        var result = SubjectResult(await controller.Run(query, default));
        Assert.Equal("Math", Assert.Single(result.SummarySubjects!).Name);
        var cell = Assert.Single(result.ClassSummary!.Single(row => row.Homeroom == "7H4").Cells);
        Assert.Equal(4, cell.Students); Assert.Equal(3, cell.ScoredStudents); Assert.Equal(2, cell.AchievedStudents); Assert.Equal(50, cell.Rate);
        var detail = SubjectResult(await controller.Run(query with { DetailSubjectId = cell.SubjectId, Grade = "7", Homeroom = "7H4" }, default));
        Assert.Equal(cell.AchievedStudents, detail.TotalCount);
        Assert.All(detail.Rows, row => Assert.Equal("7H4", row.Homeroom));
        Assert.Equal(2, SubjectResult(await controller.Run(query with { DetailSubjectId = cell.SubjectId, Homeroom = "7H4", MinScore = 10 }, default)).TotalCount);
        Assert.Equal(3, SubjectResult(await controller.Run(query with { DetailSubjectId = cell.SubjectId, Homeroom = "7H4", MinScore = 0 }, default)).TotalCount);
        var noData = SubjectResult(await controller.Run(query with { AssessmentCategory = "HS1.3" }, default));
        Assert.Empty(noData.Rows);
        Assert.Empty(await db.CanvasSubmissions.ToListAsync()); // Entire report uses persisted aggregates.
    }

    [MySqlFact]
    public async Task StudentTranscriptHasOneCohortPerYearAndCumulativeGpaIncludesCurrentSemester()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var student = new StudentProfile { SISUserId = "feedback-transcript", FullName = "Feedback transcript", GradeLevel = "12" };
        long id = 100;
        void Course(string name, string code, string year, string structuredGrade, double s1, double? s2 = null)
        {
            var courseId = ++id;
            var course = new CanvasCourse { CanvasCourseId = courseId, Name = name, CourseCode = code,
                CanvasGradeLevel = structuredGrade, EnrollmentTermName = year };
            var enrollment = new CanvasEnrollment { CanvasEnrollmentId = courseId, Course = course, Student = student,
                CanvasUserId = 1, Type = "StudentEnrollment" };
            db.CanvasCourseScores.Add(new() { WarehouseScoreFactId = ++id, Enrollment = enrollment, Student = student,
                CurrentScore = s1, EnrollmentOverrideScore = s1, GradingPeriodId = 1, GradingPeriodTitle = "HK1" });
            if (s2.HasValue) db.CanvasCourseScores.Add(new() { WarehouseScoreFactId = ++id, Enrollment = enrollment, Student = student,
                CurrentScore = s2, EnrollmentOverrideScore = s2, GradingPeriodId = 2, GradingPeriodTitle = "HK2" });
        }
        Course("Toán/Math 11QT", "Math", "2025-2026", "10", 90, 90);
        Course("Chemistry 11QT", "Chemistry", "2025-2026", "11", 90, 90);
        Course("English OIDP2", "English", "2025-2026", "10", 90, 90);
        Course("Basketball G12", "Basketball", "2026-2027", "12", 80);
        Course("Personal Development 12H1", "Personal Development", "2026-2027", "12", 20);
        await db.SaveChangesAsync();
        var controller = new TranscriptsController(db, new UserAccessService(db, new HttpContextAccessor()),
            new TranscriptSubjectResolver(Options.Create(new TranscriptSubjectOptions())));
        var transcript = SubjectResult(await controller.GetOverallTranscript(studentId: student.Id, excludedSubjects: ["personal-development"]));
        Assert.Equal(2, transcript.Years.Count);
        var previous = Assert.Single(transcript.Years[0].Grades);
        Assert.Equal("11", previous.GradeLevel); Assert.Equal(4, previous.Gpa);
        Assert.Equal(3, previous.Subjects.Count);
        var current = Assert.Single(transcript.Years[1].Grades);
        Assert.Null(current.Gpa); Assert.Equal(3.7, current.Semester1Gpa);
        Assert.Equal("basketball", Assert.Single(current.Subjects).SubjectCode);
        Assert.Equal(3.85, transcript.OverallGpa);
    }
}
