using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Data;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed partial class MySqlResilienceTests
{
    private static (UserAccessService Service, DefaultHttpContext Http) ReviewAccess(AppDbContext db, UserAccessSnapshot snapshot)
    {
        var http = new DefaultHttpContext();
        http.Items[UserAccessService.HttpContextItemKey] = snapshot;
        var service = new UserAccessService(db, new HttpContextAccessor { HttpContext = http });
        _ = service.Current;
        return (service, http);
    }

    private static UserAccessSnapshot ReviewSnapshot(params string[] scopes) => new("review-user", "Teacher",
        scopes.ToHashSet(StringComparer.OrdinalIgnoreCase), [], []);

    [Fact]
    public void DepartmentDeputyCannotUseClassOrGradeGrantsToEscapeSchoolLevelAndUccIsSeparate()
    {
        var deputy = new UserAccessSnapshot("deputy", "Teacher",
            new HashSet<string> { "DepartmentDeputy", "Academic", "Class", "Grade" }, ["10A"], [TeacherSchoolLevels.Primary])
        { GradeLevels = ["10"], CanvasCourseIds = [20], SubjectKeys = ["sis:20"] };
        Assert.True(deputy.CanAccessStudent("1A", "1", null));
        Assert.False(deputy.CanAccessStudent("10A", "10", "1"));
        Assert.False(deputy.CanAccessWorkspace);
        Assert.False(deputy.CanAccessAtRisk);
        Assert.False(deputy.CanAccessCareerGuidance);
        Assert.True(ReviewSnapshot("UCC").CanAccessCareerGuidance);
        Assert.False(ReviewSnapshot("UCC").CanAccessAcademic);
        Assert.False(ReviewSnapshot("UCC").CanAccessHealth);
        Assert.False(ReviewSnapshot("Academic").CanAccessCareerGuidance);
    }

    [Fact]
    public void SisBusTripsPreserveSourceTimesFreeTextAndMonitorNotes()
    {
        using var doc = JsonDocument.Parse("""
            {"route":{"id":"9007199254740999","code":"B01","name":"Route 1"},
             "default_boarding_time":"6h30", "boarded_at":"2026-11-30T06:31:00+07:00",
             "alighted_at":null,"monitor":{"full_name":"Monitor"},"note":"Called parent\nAt gate"}
            """);
        var trip = SisBusAttendanceController.Trip(doc.RootElement, "default_boarding_time")!;
        Assert.Equal("B01", trip.RouteCode);
        Assert.Equal("6h30", trip.DefaultTime);
        Assert.Equal("2026-11-30T06:31:00+07:00", trip.BoardedAt);
        Assert.Null(trip.AlightedAt);
        Assert.Equal("Monitor", trip.Monitor);
        Assert.Equal("Called parent\nAt gate", trip.Note);
        Assert.Null(SisBusAttendanceController.Trip(default, "default_boarding_time"));
    }

    [MySqlFact]
    public async Task DeputyHomeroomFallbackCannotExposeRecordsOutsideAssignedSchoolLevel()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var primary = new StudentProfile { SISUserId = "primary", FullName = "Primary", GradeLevel = "2", Homeroom = "2A" };
        var upper = new StudentProfile { SISUserId = "upper", FullName = "Upper", GradeLevel = "10", Homeroom = "10A" };
        db.StudentHealthVisits.AddRange(
            new() { SisVisitId = "primary", Student = primary, ClassName = "2A", FullName = "Primary", ExamTime = DateTime.UtcNow },
            new() { SisVisitId = "upper", Student = upper, ClassName = "10A", FullName = "Upper", ExamTime = DateTime.UtcNow },
            new() { SisVisitId = "unlinked", ClassName = "10A", FullName = "Unlinked", ExamTime = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var snapshot = new UserAccessSnapshot("deputy", "Teacher",
            new HashSet<string> { "DepartmentDeputy", "Health", "Class" }, ["10A"], ["Primary"]);
        var access = ReviewAccess(db, snapshot);
        var visible = access.Service.ApplyStudentOrHomeroomScope(db.StudentHealthVisits.AsNoTracking(),
            visit => visit.Student, visit => visit.ClassName);
        Assert.Equal("primary", Assert.Single(await visible.ToListAsync()).SisVisitId);
        access.Http.Items[UserAccessService.HttpContextItemKey] = snapshot with { SchoolLevels = [] };
        Assert.Empty(await access.Service.ApplyStudentOrHomeroomScope(db.StudentHealthVisits.AsNoTracking(),
            visit => visit.Student, visit => visit.ClassName).ToListAsync());
    }

    [Fact]
    public void GroupRulesApplyToTotalPointsAndRespectProtectedAssignments()
    {
        var rules = JsonSerializer.Deserialize<CanvasGroupRules>(
            """{"drop_lowest":1,"drop_highest":1,"never_drop":["4"]}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var restored = JsonSerializer.Deserialize<CanvasGroupRules>(rules.ForStorage()!)!;
        // Dropping 50/100 improves the group more than dropping 0/1. The 0/10 is protected.
        var counted = restored.Counted([new(1, 50, 100), new(2, 0, 1), new(3, 100, 100), new(4, 0, 10)]);
        Assert.Equal(new long[] { 2, 4 }, counted.Select(item => item.AssignmentId).Order().ToArray());
        Assert.Single(new CanvasGroupRules(1).Counted([new(1, 6, 10)]));
        Assert.Null(new CanvasGroupRules().ForStorage());
    }

    [Fact]
    public void CanvasGroupUsesTotalPointsAndRoundsOnce()
    {
        var group = new CanvasSemesterGradeBuilder.GroupPoints();
        Assert.Null(group.Mark());
        group.Possible = 19;
        group.Earned = 17;
        Assert.Equal(8.9d, group.Mark());
        group.Possible = 50;
        group.Earned = 45;
        Assert.Equal(9d, group.Mark());
        group.Earned = 0;
        Assert.Equal(0d, group.Mark());
    }

    [MySqlFact]
    public async Task SemesterPagesAndExcelReadTheSamePublishedMarksUntilTheNextCompletedImport()
    {
        await using var test = await TestDatabase.CreateAsync(migrate: true);
        await using var db = test.Open();
        var student = new StudentProfile { SISUserId = "test", FullName = "Test", GradeLevel = "8", Homeroom = "8A" };
        var course = new CanvasCourse { CanvasCourseId = 100, Name = "Math 8A", CanvasGradeLevel = "8",
            CourseCode = "Math8", EnrollmentTermName = "2026-2027" };
        var due = new DateTime(2026, 11, 5);
        var work = new CanvasAssignment { CanvasAssignmentId = 500, Course = course, Published = true,
            AssignmentGroupName = "HK1-HS2", PointsPossible = 50, DueAt = due };
        var submission = new CanvasSubmission { Student = student, Assignment = work, CanvasUserId = 4,
            CanvasCourseId = 100, CanvasSubmissionId = 600, WorkflowState = "graded", Score = 45, GradedAt = due };
        db.CanvasSubmissions.Add(submission);
        foreach (var (id, earned, possible) in new[] { (501, 7, 9), (502, 10, 10) })
        {
            db.CanvasSubmissions.Add(new CanvasSubmission
            {
                Student = student, CanvasUserId = 4, CanvasCourseId = 100, CanvasSubmissionId = id + 100,
                WorkflowState = id == 501 ? "submitted" : "graded", Score = earned, GradedAt = due,
                Assignment = new CanvasAssignment { CanvasAssignmentId = id, Course = course, Published = true,
                    AssignmentGroupName = "HK1-HS1.3", PointsPossible = possible }
            });
        }
        // A zero can be a genuine grade. Only a group rule may drop it. These assignments
        // deliberately have no due date, as is common for imported coursework.
        foreach (var (id, score) in new[] { (503, 0), (504, 8), (505, 8) })
        {
            db.CanvasSubmissions.Add(new CanvasSubmission
            {
                Student = student, CanvasUserId = 4, CanvasCourseId = 100, CanvasSubmissionId = id + 100,
                WorkflowState = "graded", Score = score, GradedAt = due,
                Assignment = new CanvasAssignment { CanvasAssignmentId = id, Course = course, Published = true,
                    AssignmentGroupId = 12, AssignmentGroupName = "HK1-HS1.1", PointsPossible = 10,
                    AssignmentGroupRules = new CanvasGroupRules(DropLowest: 1).ForStorage() }
            });
        }
        var enrollment = new CanvasEnrollment { Course = course, Student = student, CanvasEnrollmentId = 400, CanvasUserId = 4 };
        db.CanvasCourseScores.Add(new CanvasCourseScore
        {
            WarehouseScoreFactId = 800, Enrollment = enrollment, Student = student,
            CurrentScore = 86, GradingPeriodTitle = "HK1", GradingPeriodEndDate = new(2026, 12, 30)
        });
        db.CanvasSyncRuns.Add(CompletedRun(due));
        await db.SaveChangesAsync();
        var publisher = new CanvasDashboardAggregateService(db);
        await publisher.RebuildAsync(default);
        var fact = await db.CanvasSemesterGrades.AsNoTracking().SingleAsync();
        Assert.Equal(9m, fact.Hs2Sum);
        Assert.Equal(1, fact.Hs2Count);
        Assert.Equal(86d, fact.TranscriptSum);

        // A new raw mark is invisible until the sync and its report transaction have succeeded.
        submission.Score = 30;
        await db.SaveChangesAsync();
        var access = ReviewAccess(db, ReviewSnapshot("All"));
        var controller = new SubjectGradebooksController(db, access.Service);
        var resolver = new TranscriptSubjectResolver(Microsoft.Extensions.Options.Options.Create(new TranscriptSubjectOptions()));
        var request = new SubjectGradebookQuery { AcademicYear = "2026-2027", Term = "hk1", AllSubjects = true };
        async Task<JsonElement> Page()
        {
            var response = Assert.IsType<OkObjectResult>(await controller.Semester(request, resolver, default));
            return JsonSerializer.SerializeToElement(response.Value);
        }
        var detail = SubjectResult(await controller.Run(request, default));
        Assert.Equal(6, detail.Summary.Total);
        Assert.Equal(0d, detail.Items.Single(x => x.AssignmentId == "503").Score);
        Assert.Equal(45d, detail.Items.Single(x => x.AssignmentId == "500").Score);
        var first = await Page();
        var row = first.GetProperty("Items")[0];
        Assert.Equal(8d, row.GetProperty("Coursework").GetProperty("HS1.1").GetDouble());
        Assert.Equal(8.9d, row.GetProperty("Coursework").GetProperty("HS1.3").GetDouble());
        Assert.Equal(9d, row.GetProperty("Hs2").GetDouble());
        Assert.Equal(8.6d, row.GetProperty("Average").GetDouble());
        var applied = request with { SnapshotId = first.GetProperty("SnapshotId").GetInt32(),
            ReportVersion = first.GetProperty("ReportVersion").GetString() };
        var file = Assert.IsType<FileStreamResult>(await controller.Semester(applied, resolver, default, true));
        using (var workbook = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(file.FileStream, false))
        {
            var data = workbook.WorkbookPart!.WorksheetParts.Single().Worksheet
                .Descendants<DocumentFormat.OpenXml.Spreadsheet.Row>().Last();
            var cells = data.Elements<DocumentFormat.OpenXml.Spreadsheet.Cell>().ToList();
            Assert.Equal("8.0", cells[7].CellValue!.Text);
            Assert.Equal("8.9", cells[9].CellValue!.Text);
            Assert.Equal("9.0", cells[12].CellValue!.Text);
            Assert.Equal("8.6", cells[14].CellValue!.Text);
        }

        access.Http.Items[UserAccessService.HttpContextItemKey] = ReviewSnapshot("Class") with { Homerooms = ["8B"] };
        Assert.Equal(0, (await Page()).GetProperty("TotalCount").GetInt32());
        access.Http.Items[UserAccessService.HttpContextItemKey] = ReviewSnapshot("All");
        var next = CompletedRun(due.AddDays(1));
        next.ReportChangesTracked = true;
        db.CanvasSyncRuns.Add(next);
        db.CanvasReportCourseChanges.Add(new CanvasReportCourseChange { CanvasCourseId = 100, ChangedAtUtc = due });
        await db.SaveChangesAsync();
        await publisher.RefreshIfNeededAsync(default);
        Assert.IsType<ConflictResult>((await controller.Run(request with { SnapshotId = detail.SnapshotId }, default)).Result);
        Assert.Equal(30d, SubjectResult(await controller.Run(request, default)).Items.Single(x => x.AssignmentId == "500").Score);
        Assert.IsType<ConflictObjectResult>(await controller.Semester(applied, resolver, default, true));
        Assert.Equal(6d, (await Page()).GetProperty("Items")[0].GetProperty("Hs2").GetDouble());
    }

    [MySqlFact]
    public async Task GradebookAssignmentChoicesRespectStudentScopeAndDateFiltersRequireDueDates()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var visible = new StudentProfile { SISUserId = "visible", FullName = "Visible", GradeLevel = "8", Homeroom = "8A" };
        var hidden = new StudentProfile { SISUserId = "hidden", FullName = "Hidden", GradeLevel = "8", Homeroom = "8B" };
        var course = new CanvasCourse { CanvasCourseId = 100, Name = "Allowed course", CanvasGradeLevel = "8", EnrollmentTermName = "2026-2027" };
        var other = new CanvasCourse { CanvasCourseId = 200, Name = "Other course", CanvasGradeLevel = "8", EnrollmentTermName = "2026-2027" };
        db.CanvasEnrollments.AddRange(
            new() { CanvasEnrollmentId = 100, Course = course, Student = visible },
            new() { CanvasEnrollmentId = 200, Course = other, Student = hidden });
        var dated = new CanvasAssignment { CanvasAssignmentId = 1001, Course = course, Name = "Dated", Published = true, DueAt = new(2026, 11, 15) };
        var undated = new CanvasAssignment { CanvasAssignmentId = 1002, Course = course, Name = "Undated", Published = true };
        db.CanvasAssignments.Add(new() { CanvasAssignmentId = 2001, Course = other, Name = "Hidden assignment", Published = true });
        db.CanvasSubmissions.AddRange(
            new() { CanvasSubmissionId = 1001, CanvasCourseId = 100, Student = visible, Assignment = dated, SubmittedAt = new(2026, 11, 15) },
            new() { CanvasSubmissionId = 1002, CanvasCourseId = 100, Student = visible, Assignment = undated, SubmittedAt = new(2026, 11, 15) });
        await db.SaveChangesAsync();
        db.CanvasSyncRuns.Add(CompletedRun(new(2026, 12, 15)));
        await db.SaveChangesAsync();
        await new CanvasDashboardAggregateService(db).RebuildAsync(default);
        var access = ReviewAccess(db, ReviewSnapshot("Class") with { Homerooms = ["8A"] });
        var controller = new SubjectGradebooksController(db, access.Service);
        var denied = Assert.IsType<OkObjectResult>(await controller.Assignments(200, null, null, default));
        Assert.Empty(Assert.IsAssignableFrom<IEnumerable<object>>(denied.Value));
        var allowed = Assert.IsType<OkObjectResult>(await controller.Assignments(100, null, "Dated", default));
        Assert.Equal(2, Assert.IsAssignableFrom<IEnumerable<object>>(allowed.Value).Count());
        var request = new SubjectGradebookQuery { AcademicYear = "2026-2027", CourseId = 100 };
        Assert.Equal(2, SubjectResult(await controller.Run(request, default)).TotalCount);
        var totals = await db.CanvasGradebookTotals.OrderBy(row => row.Term).ToListAsync();
        Assert.Equal(2, totals.Count);
        Assert.All(totals, row => Assert.Equal(1, row.Total));
        Assert.Contains(totals, row => row.Term == "hk1");
        Assert.Contains(totals, row => row.Term == "YR");
        Assert.Single(SubjectResult(await controller.Run(request with { AssignmentSearch = "Undated" }, default)).Items);
        Assert.Equal("1001", Assert.Single(SubjectResult(await controller.Run(request with { Month = 11 }, default)).Items).AssignmentId);
        access.Http.Items[UserAccessService.HttpContextItemKey] = ReviewSnapshot("All");
        var options = Assert.IsType<OkObjectResult>(await controller.Options(default));
        Assert.False(JsonSerializer.SerializeToElement(options.Value).GetProperty("CanManageMasterClasses").GetBoolean());
        access.Http.Items[UserAccessService.HttpContextItemKey] = new UserAccessSnapshot("admin", "Admin", new HashSet<string>(), [], []);
        options = Assert.IsType<OkObjectResult>(await controller.Options(default));
        Assert.True(JsonSerializer.SerializeToElement(options.Value).GetProperty("CanManageMasterClasses").GetBoolean());
    }

    [MySqlFact]
    public async Task DepartmentFiltersProtectEveryCanvasFactAndSisMarksAndStayContextSpecific()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var student = new StudentProfile { SISUserId = "department", FullName = "Department student", GradeLevel = "8" };
        db.CanvasAccounts.AddRange(new CanvasAccount { CanvasAccountId = 20, Name = "Math" }, new CanvasAccount { CanvasAccountId = 30, Name = "Science" });
        foreach (var id in new long[] { 20, 30 })
        {
            var course = new CanvasCourse { CanvasCourseId = id, CanvasAccountId = id, Name = "Course " + id,
                CanvasGradeLevel = id == 20 ? "8" : "10" };
            var assignment = new CanvasAssignment { CanvasAssignmentId = id, Course = course, Published = true };
            var enrollment = new CanvasEnrollment { CanvasEnrollmentId = id, Course = course, Student = student };
            db.CanvasAssignments.Add(assignment); db.CanvasEnrollments.Add(enrollment);
            db.CanvasCourseSections.Add(new CanvasCourseSection { CanvasSectionId = id, Course = course });
            db.CanvasSubmissions.Add(new CanvasSubmission { CanvasSubmissionId = id, Assignment = assignment, CanvasCourseId = id, Student = student });
            db.CanvasCourseScores.Add(new CanvasCourseScore { WarehouseScoreFactId = id, Enrollment = enrollment, Student = student, FinalScore = id });
            db.CanvasDashboardMetricAggregates.Add(new CanvasDashboardMetricAggregate { Course = course, Student = student, AcademicYear = "2026-2027", MetricKey = "test" });
            db.CanvasLeadershipReportAggregates.Add(new CanvasLeadershipReportAggregate { Course = course, Student = student, AcademicYear = "2026-2027" });
            db.SisWarehouseRecords.Add(new SisWarehouseRecord { SourceKey = "test", Endpoint = "gradebooks", RecordKey = id.ToString(),
                SourceId = id.ToString(), SubjectId = id.ToString(), PayloadJson = "{}", LastSeenScanId = "test" });
        }
        await db.SaveChangesAsync();
        var snapshot = ReviewSnapshot("DepartmentHead") with { SubjectKeys = ["sis:20"], CanvasCourseIds = [20] };
        var access = ReviewAccess(db, snapshot);
        var transcript = new TranscriptsController(db, access.Service, new TranscriptSubjectResolver(
            Microsoft.Extensions.Options.Options.Create(new TranscriptSubjectOptions())));
        Assert.IsType<ForbidResult>((await transcript.GetOverallTranscript(
            academicYear: "2026-2027", gradeLevel: "8")).Result);
        Assert.Single(await db.CanvasCourses.ToListAsync());
        Assert.Single(await db.CanvasAssignments.ToListAsync());
        Assert.Single(await db.CanvasEnrollments.ToListAsync());
        Assert.Single(await db.CanvasCourseSections.ToListAsync());
        Assert.Single(await db.CanvasSubmissions.ToListAsync());
        Assert.Single(await db.CanvasCourseScores.ToListAsync());
        Assert.Single(await db.CanvasDashboardMetricAggregates.ToListAsync());
        Assert.Single(await db.CanvasLeadershipReportAggregates.ToListAsync());
        Assert.Equal("20", Assert.Single(await db.SisWarehouseRecords.ToListAsync()).SubjectId);
        access.Http.Items[UserAccessService.HttpContextItemKey] = snapshot with { SubjectKeys = ["sis:30"], CanvasCourseIds = [30] };
        _ = access.Service.Current;
        Assert.Equal(30, Assert.Single(await db.CanvasCourses.AsNoTracking().ToListAsync()).CanvasCourseId);
        Assert.Equal("30", Assert.Single(await db.SisWarehouseRecords.AsNoTracking().ToListAsync()).SubjectId);
        access.Http.Items[UserAccessService.HttpContextItemKey] = new UserAccessSnapshot("deputy", "Teacher",
            new HashSet<string> { "DepartmentDeputy" }, [], [TeacherSchoolLevels.LowerSecondary])
            { SubjectKeys = ["sis:20", "sis:30"], CanvasCourseIds = [20, 30] };
        _ = access.Service.Current;
        Assert.Equal(20, Assert.Single(await db.CanvasCourses.AsNoTracking().ToListAsync()).CanvasCourseId);
        Assert.Equal(20, Assert.Single(await db.CanvasAssignments.AsNoTracking().ToListAsync()).CanvasCourseId);
        access.Http.Items[UserAccessService.HttpContextItemKey] = ReviewSnapshot("DepartmentDeputy") with
            { SubjectKeys = ["sis:20"], CanvasCourseIds = [20] };
        _ = access.Service.Current;
        Assert.Empty(await db.CanvasCourses.ToListAsync());
        Assert.Empty(await db.StudentProfiles.ToListAsync());
        await using var unrestricted = test.Open();
        Assert.Equal(2, await unrestricted.CanvasCourses.CountAsync());
        Assert.Equal(2, await unrestricted.CanvasSubmissions.CountAsync());
    }

    [MySqlFact]
    public async Task MasterGradebookCombinesClassesAndFiltersAssignmentsCoefficientsDatesAndExportPages()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var student = new StudentProfile { SISUserId = "gradebook", FullName = "Gradebook student", GradeLevel = "8", Homeroom = "8A" };
        db.CanvasAccounts.Add(new CanvasAccount { CanvasAccountId = 20, Name = "G8_Math" });
        var courses = new[] { 100L, 200L }.Select(id => new CanvasCourse { CanvasCourseId = id, Name = "Math " + id,
            CanvasAccountId = 20, CanvasGradeLevel = "8", EnrollmentTermName = "2026-2027" }).ToArray();
        db.CanvasCourses.AddRange(courses);
        for (var index = 0; index < 5; index++)
        {
            var course = courses[index % 2];
            var assignment = new CanvasAssignment { CanvasAssignmentId = 1000 + index, Course = course, Name = "Task " + index,
                AssignmentGroupName = index == 4 ? "HS3" : "HS1.1", Published = true, PointsPossible = 10, DueAt = new(2026, 11, 30) };
            db.CanvasSubmissions.Add(new CanvasSubmission { CanvasSubmissionId = 2000 + index, Student = student, Assignment = assignment,
                CanvasCourseId = course.CanvasCourseId, CachedDueDate = index == 3 ? new(2026, 12, 7) : null,
                Score = index == 0 ? 0 : 7, WorkflowState = index == 1 ? "unsubmitted" : "graded",
                SubmittedAt = index == 1 ? null : new(2026, 12, 1), Missing = index == 1, Late = index == 2, Excused = index == 4 });
        }
        await db.SaveChangesAsync();
        db.CanvasSyncRuns.Add(CompletedRun(new(2026, 12, 15)));
        await db.SaveChangesAsync();
        await new CanvasDashboardAggregateService(db).RebuildAsync(default);
        var access = ReviewAccess(db, ReviewSnapshot("All")).Service;
        var controller = new SubjectGradebooksController(db, access);
        var master = SubjectResult(await controller.CreateMaster(new SaveMasterClass { Name = "Math 8", GradeLevel = "8", CourseIds = [100, 200] }, default));
        Assert.Equal(2, master.CourseIds.Count);
        var request = new SubjectGradebookQuery { AcademicYear = "2026-2027", MasterClassId = master.Id, AssessmentCategory = "HS1.1", Month = 11, WeekStart = "2026-11-30", PageSize = 2 };
        var first = SubjectResult(await controller.Run(request, default));
        Assert.Equal(3, first.TotalCount);
        Assert.Equal(1, first.Summary.Missing); Assert.Equal(1, first.Summary.Late); Assert.Equal(2, first.Summary.Submitted);
        Assert.Equal(0, first.Items.First(row => row.AssignmentId == "1000").Score);
        var second = SubjectResult(await controller.Run(request with { Page = 2 }, default));
        Assert.Single(second.Items);
        Assert.Equal(3, first.Items.Concat(second.Items).Select(row => row.Id).Distinct().Count());
        Assert.Equal(3, SubjectResult(await controller.Run(request with { PageSize = 1000 }, default)).Items.Count);
        Assert.Equal("1001", Assert.Single(SubjectResult(await controller.Run(request with { Status = "missing" }, default)).Items).AssignmentId);
        Assert.Equal("1002", Assert.Single(SubjectResult(await controller.Run(request with { Status = "late" }, default)).Items).AssignmentId);
        Assert.Equal("1000", Assert.Single(SubjectResult(await controller.Run(request with { AssignmentId = 1000 }, default)).Items).AssignmentId);
        Assert.Equal("1003", Assert.Single(SubjectResult(await controller.Run(request with { Month = 12, WeekStart = "2026-12-07" }, default)).Items).AssignmentId);
        Assert.Empty(SubjectResult(await controller.Run(request with { Homeroom = "8B" }, default)).Items);
        await controller.UpdateMaster(master.Id, new SaveMasterClass { Name = "Math 8 revised", GradeLevel = "8", CourseIds = [100] }, default);
        Assert.Single(await db.MasterClassCourses.ToListAsync());
        Assert.Equal(new[] { "Math 100", "Math 200" }, await db.CanvasCourses.OrderBy(row => row.CanvasCourseId).Select(row => row.Name).ToArrayAsync());
        var denied = new SubjectGradebooksController(db, ReviewAccess(db, ReviewSnapshot("Health")).Service);
        Assert.IsType<ForbidResult>((await denied.Run(request, default)).Result);
    }

    [MySqlFact]
    public async Task SisBusLogUsesSourceDeletionAndStudentScopeWithoutCreatingViolations()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var student = new StudentProfile { SISUserId = "bus", SchoolOnlineUserId = "100", FullName = "Bus student", GradeLevel = "2", Homeroom = "2A" };
        db.StudentProfiles.Add(student);
        db.SisWarehouseRecords.AddRange(Enumerable.Range(1, 3).Select(id => new SisWarehouseRecord { SourceKey = "test", Endpoint = "bus/attendances",
            RecordKey = id.ToString(), SourceId = id.ToString(), StudentUserId = "100", RecordDate = new(2026, 11, 30), IsDeleted = id == 3,
            LastSeenScanId = "test", PayloadJson = """{"pick_up":{"boarded_at":"2026-11-30T06:30:00+07:00","note":"Pick-up note"},"drop_off":{"note":"Return note"}}""" }));
        await db.SaveChangesAsync();
        var access = ReviewAccess(db, ReviewSnapshot("Bus", "Grade") with { GradeLevels = ["2"] });
        var controller = new SisBusAttendanceController(db, access.Service);
        var page = SubjectResult(await controller.List("2026-11-30", "2026-11-30", pageSize: 1));
        Assert.Equal(2, page.TotalCount); Assert.Single(page.Items);
        Assert.Equal("Pick-up note", page.Items[0].PickUp!.Note); Assert.Equal("Return note", page.Items[0].DropOff!.Note);
        Assert.Empty(await db.StudentBusAttendanceRecords.ToListAsync());
        access.Http.Items[UserAccessService.HttpContextItemKey] = ReviewSnapshot("Bus", "Grade") with { GradeLevels = ["8"] };
        Assert.Empty(SubjectResult(await controller.List("2026-11-30", "2026-11-30")).Items);
        access.Http.Items[UserAccessService.HttpContextItemKey] = ReviewSnapshot("UCC");
        Assert.IsType<ForbidResult>((await controller.List("2026-11-30", "2026-11-30")).Result);
    }

    [MySqlFact]
    public async Task HealthSurveysPersistInPrimaryProfileAndRequireHealthAndPopulationAccess()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var student = new StudentProfile { SISUserId = "survey", FullName = "Primary student", GradeLevel = "2", Homeroom = "2A" };
        db.StudentProfiles.Add(student); await db.SaveChangesAsync();
        var access = ReviewAccess(db, ReviewSnapshot("Health", "Grade") with { GradeLevels = ["2"] });
        access.Http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "review-user")], "test"));
        var controller = new StudentHealthSurveysController(db, access.Service) { ControllerContext = new ControllerContext { HttpContext = access.Http } };
        var request = new SaveHealthSurvey { SurveyDate = new(2026, 11, 30), Title = "Annual health survey", Results = "Height: 1.2m\nParent response", Recommendations = "Follow up" };
        Assert.IsType<CreatedResult>(await controller.Create(student.Id, request, default));
        db.ChangeTracker.Clear();
        var stored = await db.StudentHealthSurveys.SingleAsync();
        Assert.Equal(request.Results, stored.Results); Assert.Equal("review-user", stored.RecordedByUserId);
        Assert.IsType<NoContentResult>(await controller.Update(student.Id, stored.Id, request with { Results = "Corrected result" }, default));
        Assert.Equal("Corrected result", (await db.StudentHealthSurveys.AsNoTracking().SingleAsync()).Results);
        Assert.Empty(await db.StudentHealthVisits.IgnoreQueryFilters().ToListAsync());
        access.Http.Items[UserAccessService.HttpContextItemKey] = ReviewSnapshot("Health", "Grade") with { GradeLevels = ["8"] };
        Assert.IsType<NotFoundResult>(await controller.List(student.Id));
        access.Http.Items[UserAccessService.HttpContextItemKey] = ReviewSnapshot("Academic");
        Assert.IsType<ForbidResult>(await controller.Create(student.Id, request, default));
    }

    [MySqlFact]
    public async Task DepartmentEditorValidatesAndPersistsSubjectsAndDeputySchoolLevels()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        db.CanvasAccounts.AddRange(new CanvasAccount { CanvasAccountId = 20, Name = "Math" },
            new CanvasAccount { CanvasAccountId = 21, ParentAccountId = 20, Name = "Math child" },
            new CanvasAccount { CanvasAccountId = 30, Name = "Other" });
        db.CanvasCourses.AddRange(new CanvasCourse { CanvasCourseId = 20, CanvasAccountId = 20, Name = "Math 8H1", CanvasGradeLevel = "8" },
            new CanvasCourse { CanvasCourseId = 21, CanvasAccountId = 21, Name = "Math 10H1", CanvasGradeLevel = "10" },
            new CanvasCourse { CanvasCourseId = 30, CanvasAccountId = 20, Name = "Chemistry 8H1", CanvasGradeLevel = "8" });
        db.SisWarehouseRecords.Add(new SisWarehouseRecord { SourceKey = "test", Endpoint = "gradebooks", RecordKey = "math", SourceId = "math",
            SubjectId = "math", PayloadJson = """{"subject":{"id":"math","name":"Toán"}}""", LastSeenScanId = "test" });
        await db.SaveChangesAsync();
        var services = new ServiceCollection().AddLogging().AddSingleton(db);
        services.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<AppDbContext>();
        await using var provider = services.BuildServiceProvider();
        var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = provider.GetRequiredService<RoleManager<IdentityRole>>();
        await roles.CreateAsync(new IdentityRole("Teacher"));
        var user = new ApplicationUser { UserName = "department.review", FullName = "Department reviewer" };
        Assert.True((await users.CreateAsync(user)).Succeeded); await users.AddToRoleAsync(user, "Teacher");
        var editor = new UserAccessController(db, users);
        Assert.IsType<BadRequestObjectResult>((await editor.Update(user.Id, new UpdateTeacherAccessDto
            { Scopes = ["DepartmentDeputy"], SubjectKeys = ["sis:math"] })).Result);
        var updated = SubjectResult(await editor.Update(user.Id, new UpdateTeacherAccessDto
            { Scopes = ["DepartmentDeputy", "UCC"], SubjectKeys = ["sis:math"], SchoolLevels = ["LowerSecondary"] }));
        Assert.Equal(new[] { "sis:math" }, updated.SubjectKeys);
        var service = new UserAccessService(db, new HttpContextAccessor());
        var snapshot = await service.LoadAsync(user.Id, "Teacher");
        Assert.Equal(new[] { 20L, 21L }, snapshot.CanvasCourseIds);
        Assert.Equal(new[] { "LowerSecondary" }, snapshot.SchoolLevels);
        Assert.True(snapshot.CanAccessCareerGuidance);
        Assert.False(snapshot.CanAccessStudent("10A", "10", null));
        var scoped = ReviewAccess(db, snapshot);
        Assert.Equal(20L, Assert.Single(await db.CanvasCourses.AsNoTracking().ToListAsync()).CanvasCourseId);
        Assert.DoesNotContain(30L, snapshot.CanvasCourseIds); // Same Canvas account, different SIS subject.
        Assert.IsType<BadRequestObjectResult>((await editor.Update(user.Id, new UpdateTeacherAccessDto
            { Scopes = ["DepartmentHead"], SubjectKeys = ["canvas:999"] })).Result);
        Assert.Equal(new[] { "sis:math" }, (await service.LoadAsync(user.Id, "Teacher")).SubjectKeys);
    }

    [MySqlFact]
    public async Task ReviewMigrationBackfillsExistingSisSubjectIdentitiesAndCanResume()
    {
        await using var test = await TestDatabase.CreateAsync(targetMigration: "20261117091700_BlockUnlinkedMicrosoftSignIn");
        await using var db = test.Open();
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO `SisWarehouseRecords` (`SourceKey`,`Endpoint`,`RecordKey`,`SourceId`,`PayloadJson`,`LastSeenScanId`,`SourceUpdatedAtUtc`,`CreatedAt`,`IsDeleted`)
            VALUES ('test','gradebooks','1','1',JSON_OBJECT('subject',JSON_OBJECT('id','9007199254740999')),'test',UTC_TIMESTAMP(),UTC_TIMESTAMP(),0);
            """);
        await db.MigrateWithRecoveryAsync();
        Assert.Equal("9007199254740999", (await db.SisWarehouseRecords.SingleAsync()).SubjectId);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM `__EFMigrationsHistory` WHERE `MigrationId` = '20261130100054_AddStudent360ReviewFeatures'");
        await db.MigrateWithRecoveryAsync();
        Assert.Equal("9007199254740999", (await db.SisWarehouseRecords.SingleAsync()).SubjectId);
    }
}
