using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed partial class MySqlResilienceTests
{
    [Fact]
    public async Task SchoolOverviewEndpointsRequireAnExplicitLeadershipRole()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(SchoolOverviewController).Assembly);
        builder.Services.AddAuthentication("overview-test")
            .AddScheme<AuthenticationSchemeOptions, ManualTestAuth>("overview-test", _ => { });
        builder.Services.AddAuthorization();
        // Use invalid filters so allowed requests reach MVC without needing a database.
        builder.Services.AddScoped<OlympiaStudent360.Api.Data.AppDbContext>(_ => new(new()));
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var client = app.GetTestClient();

        foreach (var path in new[] { "/api/reports/school-overview?year=invalid",
            "/api/reports/school-overview/operations?year=invalid",
            "/api/reports/school-overview/detail?year=invalid&term=all&grade=5" })
        {
            using var anonymous = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            foreach (var role in new[] { "Teacher", "Principal", "BOD", "Admin", "SchoolAdministration" })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Add("X-Test-Role", role);
                using var response = await client.SendAsync(request);
                Assert.Equal(role is "Admin" or "SchoolAdministration" ? HttpStatusCode.BadRequest : HttpStatusCode.Forbidden,
                    response.StatusCode);
            }
        }
    }

    [MySqlFact]
    public async Task SchoolOverviewKeepsBenchmarksSeparateAndReconcilesAggregateAndDrilldownMeasures()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var now = DateTime.UtcNow;
        var year = DashboardPeriodNormalizer.AcademicYear(now);
        var start = DashboardPeriodNormalizer.AcademicYearRange(year).Start;
        var olderYear = DashboardPeriodNormalizer.AcademicYear(start.AddDays(-1));
        var primary = new StudentProfile
        {
            SISUserId = "primary-overview", SchoolOnlineUserId = "120345", SISIsActive = true,
            FullName = "Primary fixture", GradeLevel = "4", Homeroom = "4A"
        };
        var flagged = new StudentProfile
        {
            SISUserId = "flagged-overview", SISIsActive = true, FullName = "Flagged fixture",
            GradeLevel = "5", Homeroom = "5A"
        };
        var onTrack = new StudentProfile
        {
            SISUserId = "on-track-overview", SISIsActive = true, FullName = "On track fixture",
            GradeLevel = "5", Homeroom = "5B"
        };
        var math = new CanvasCourse { CanvasCourseId = 700, CanvasAccountId = 70, Name = "Math 5", CanvasGradeLevel = "5" };
        db.StudentProfiles.AddRange(primary, flagged, onTrack);
        db.CanvasAccounts.Add(new CanvasAccount { CanvasAccountId = 70, Name = "G5_Math" });
        db.CanvasCourses.Add(math);
        await db.SaveChangesAsync();

        db.SisWarehouseRecords.AddRange(PrimaryMark("501", "SEMESTER_1", "FINAL", "C"),
            PrimaryMark("502", "SEMESTER_2", "FINAL", "H"), PrimaryMark("503", "SEMESTER_2", "REGULAR", "C"));
        db.CanvasDashboardAggregateBuilds.Add(new CanvasDashboardAggregateBuild { SchemaVersion = 7, CompletedAtUtc = now });
        db.ImportedReportBuilds.Add(new ImportedReportBuild { SchemaVersion = 1, CompletedAtUtc = now });
        db.CanvasLeadershipReportAggregates.AddRange(
            CanvasFact(flagged, true, 40), CanvasFact(onTrack, true, 50),
            CanvasFact(flagged, false, submitted: 3, late: 1), CanvasFact(onTrack, false, submitted: 1),
            CanvasFact(primary, true, 10));
        db.StudentRiskSnapshots.AddRange(Snapshot(flagged, year, "High"), Snapshot(onTrack, year, "None"),
            Snapshot(flagged, olderYear, "High"));
        db.StudentSupportActions.AddRange(Action("InProgress"), Action("FollowUpRequired"), Action("Completed"));
        db.ImportedReportAggregates.AddRange(Safety("An toàn_Incident", 2, start), Safety("Other concern", 9, start),
            Safety("An toàn_Old", 5, start.AddDays(-1)));
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var controller = new SchoolOverviewController(db, cache);
        var school = Assert.IsType<SchoolOverview>(Assert.IsType<OkObjectResult>((await controller.Summary(year)).Result).Value);
        var board = Assert.IsType<SchoolOverview>(Assert.IsType<OkObjectResult>(
            (await controller.Summary(year, view: "bod")).Result).Value);
        Assert.Equal(3, school.Headlines.Enrolled);
        Assert.Equal(new SchoolOverviewRate(3, 4), school.Headlines.OnTime);
        Assert.Equal(1, school.Headlines.Flagged);
        Assert.Equal(new SchoolOverviewRate(1, 1), school.Headlines.Support);
        Assert.Equal(2, school.Headlines.Safety);
        Assert.Equal(new SchoolOverviewAttainment("sis", "primary", new(1, 1)), school.Headlines.Attainment[0]);
        Assert.Equal(new SchoolOverviewAttainment("canvas", "middle", new(1, 2)), school.Headlines.Attainment[1]);
        var firstTerm = Assert.IsType<SchoolOverview>(Assert.IsType<OkObjectResult>(
            (await controller.Summary(year, term: "hk1")).Result).Value);
        Assert.Equal(new SchoolOverviewAttainment("sis", "primary", new(0, 1)), firstTerm.Headlines.Attainment[0]);
        Assert.Equal(JsonSerializer.Serialize(school.Headlines), JsonSerializer.Serialize(board.Headlines));
        Assert.Empty(board.Grades);
        Assert.Empty(board.Subjects);
        Assert.Equal(new[] { "primary", "middle" }, board.Levels.Select(level => level.Level));
        Assert.Equal(new[] { 1, 2 }, board.Levels.Select(level => level.Enrolled!.Value));
        Assert.DoesNotContain(flagged.FullName, JsonSerializer.Serialize(board));

        var mathRow = Assert.Single(school.Subjects, row => row.Source == "canvas" && row.Grade == "5");
        var grade = await Detail("5");
        Assert.Equal(school.Headlines.Flagged, grade.Homerooms.Sum(row => row.Flagged));
        Assert.Equal(flagged.FullName, Assert.Single(grade.Students).Name);
        Assert.Equal(1, grade.StudentTotal);
        var subject = await Detail("5", mathRow.Key);
        Assert.Equal(2, subject.Homerooms.Length);
        Assert.Empty(subject.Students);
        Assert.All(subject.Homerooms, row => Assert.Null(row.Flagged));

        var historical = Assert.IsType<SchoolOverview>(Assert.IsType<OkObjectResult>(
            (await controller.Summary(olderYear)).Result).Value);
        Assert.Null(historical.Headlines.Flagged);
        Assert.Null(historical.Headlines.Support);
        Assert.Equal(5, historical.Headlines.Safety);

        db.RestrictAcademicSubjects = true;
        var restricted = Assert.IsType<SchoolOverview>(Assert.IsType<OkObjectResult>(
            (await controller.Summary(year)).Result).Value);
        Assert.Empty(restricted.Headlines.Attainment);
        Assert.Empty(restricted.Subjects);

        async Task<SchoolOverviewDetail> Detail(string grade, string? subject = null) =>
            Assert.IsType<SchoolOverviewDetail>(Assert.IsType<OkObjectResult>(
                (await controller.Detail(year, "all", grade, subject)).Result).Value);

        SisWarehouseRecord PrimaryMark(string id, string semester, string stage, string letter)
        {
            var mark = JsonSerializer.SerializeToNode(SisGradebookFixtures.Cell(id, 4, letter: letter))!;
            mark["school_year"]!["name"] = JsonValue.Create(year);
            mark["semester"] = semester;
            mark["stage"] = stage;
            return new SisWarehouseRecord
            {
                SourceKey = "test", Endpoint = "gradebooks", RecordKey = id, SourceId = id,
                SchoolYearId = "277", StudentUserId = primary.SchoolOnlineUserId, RecordType = "4",
                PayloadJson = mark.ToJsonString(), LastSeenScanId = "test"
            };
        }

        CanvasLeadershipReportAggregate CanvasFact(StudentProfile student, bool isFinal, double score = 0,
            int submitted = 0, int late = 0) => new()
        {
            StudentProfileId = student.Id, CanvasCourseId = math.CanvasCourseId, AcademicYear = year, Term = "hk1",
            IsFinalCourseScore = isFinal, ScoreSum = score, ScoreCount = isFinal ? 1 : 0, Submitted = submitted, Late = late
        };
        StudentRiskSnapshot Snapshot(StudentProfile student, string academicYear, string risk) => new()
        {
            StudentProfileId = student.Id, AcademicYear = academicYear, Term = "all", AsOfUtc = now,
            RiskLevelWithBus = risk, RiskLevelWithoutBus = risk, RiskFlagsWithBusJson = "[]", RiskFlagsWithoutBusJson = "[]"
        };
        StudentSupportAction Action(string status) => new()
        {
            StudentProfileId = flagged.Id, AcademicYear = year, Term = "hk1", ActionDate = start,
            Category = "Learning", Title = "Math support", Goal = "Meet benchmark", ActionTaken = "Practice",
            Status = status, Progress = "NotYetAssessed", CreatedByUserId = "test", CreatedByName = "Test"
        };
        ImportedReportAggregate Safety(string type, int count, DateTime day) => new()
        {
            Source = "student-behaviours", Category = "Concerning", Type = type, Grade = "5",
            StudentProfileId = flagged.Id, StudentKey = "test", StudentName = flagged.FullName,
            EventDay = day, LatestEvent = day, RecordCount = count
        };
    }

    [MySqlFact]
    public async Task SchoolOverviewShowsPeriodClinicAndTransportTotalsWithOperationalBreakdownsOnlyForSchoolView()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var now = DateTime.UtcNow;
        var year = DashboardPeriodNormalizer.AcademicYear(now);
        var (start, end) = DashboardPeriodNormalizer.PeriodRange(year, "hk1");
        var controller = new SchoolOverviewController(db);
        var unbuilt = await Read("school");
        Assert.Null(unbuilt.Clinic);
        Assert.Null(unbuilt.Transport.Trips);
        Assert.Null(unbuilt.Transport.Exceptions);

        db.StudentProfiles.AddRange(new StudentProfile { Id = 100, SISUserId = "first", FullName = "First fixture" },
            new StudentProfile { Id = 200, SISUserId = "second", FullName = "Second fixture" });
        db.ImportedReportBuilds.Add(new ImportedReportBuild { SchemaVersion = ReportRefreshPlan.ImportedSchemaVersion, CompletedAtUtc = now });
        db.ImportedReportAggregates.AddRange(
            Fact("student-health-visits", start, 100, "5", 2, category: "Chấn thương nhẹ"),
            Fact("student-health-visits", start.AddDays(1), 100, "5", 1, category: "Bệnh lý"),
            Fact("student-health-visits", start, 200, null, 1, category: "Chấn thương"),
            Fact("student-health-visits", end, 200, "9", 3),
            Fact("student-health-visits", start.AddDays(-1), 200, "9", 2),
            Fact("sis-bus-attendance", start, 100, "5", 3, "Đông", "R1", "pick_up"),
            Fact("sis-bus-attendance", start, 100, "5", 2, "Đông", "R1", "drop_off"),
            Fact("sis-bus-attendance", start, 200, "9", 1, "Tây", "R2", "drop_off"),
            Fact("sis-bus-attendance", end, 100, "5", 8, "Đông", "R1", "drop_off"),
            Fact("student-bus-attendance", start, 100, "5", 1, "Seatbelt"),
            Fact("student-bus-attendance", end, 200, "9", 4, "Late pick-up"));
        await db.SaveChangesAsync();
        var awaitingSync = await Read("school");
        Assert.Null(awaitingSync.Transport.Trips);
        Assert.Equal(1, awaitingSync.Transport.Exceptions);

        db.SisSyncStates.Add(new SisSyncState
        {
            SourceKey = "test", Endpoint = "bus/attendances", FilterKey = "test", FiltersJson = "{}",
            LastSuccessfulWatermark = "test"
        });
        await db.SaveChangesAsync();
        var school = await Read("school");
        var clinic = Assert.IsType<SchoolOverviewClinic>(school.Clinic);
        Assert.Equal((4, 2, 3), (clinic.Visits, clinic.Students, clinic.Injuries));
        Assert.Equal(new SchoolOverviewClinicGrade("5", 3, 2), clinic.ByGrade[0]);
        Assert.Equal(new SchoolOverviewClinicGrade("—", 1, 1), clinic.ByGrade[1]);
        var trips = Assert.IsType<SisBusSummary>(school.Transport.Trips);
        Assert.Equal((6, 2, 3, 3), (trips.TotalTrips, trips.DistinctStudents, trips.PickUps, trips.DropOffs));
        Assert.Equal(new SisBusDistribution("Đông", "R1", 5, 1), trips.Distribution[0]);
        Assert.Equal(1, school.Transport.Exceptions);
        Assert.Contains(DashboardPeriodNormalizer.AcademicYear(start.AddDays(-1)), school.Years);

        var board = await Read("bod");
        Assert.Equal(clinic.Visits, board.Clinic!.Visits);
        Assert.Equal(clinic.Injuries, board.Clinic.Injuries);
        Assert.Equal(trips.TotalTrips, board.Transport.Trips!.TotalTrips);
        Assert.Empty(board.Clinic.ByGrade);
        Assert.Empty(board.Transport.Trips.Distribution);
        Assert.DoesNotContain("First fixture", JsonSerializer.Serialize(board));

        var summaryOnly = Assert.IsType<SchoolOverview>(Assert.IsType<OkObjectResult>(
            (await controller.Summary(year, "hk1", includeOperations: false)).Result).Value);
        Assert.Null(summaryOnly.Clinic);
        Assert.Null(summaryOnly.Transport.Trips);
        Assert.Null(summaryOnly.Transport.Exceptions);
        var operations = Assert.IsType<SchoolOverviewOperations>(Assert.IsType<OkObjectResult>(
            (await controller.Operations(year, "hk1")).Result).Value);
        Assert.Equal(JsonSerializer.Serialize(clinic), JsonSerializer.Serialize(operations.Clinic));
        Assert.Equal(JsonSerializer.Serialize(school.Transport), JsonSerializer.Serialize(operations.Transport));

        async Task<SchoolOverview> Read(string view) =>
            Assert.IsType<SchoolOverview>(Assert.IsType<OkObjectResult>(
                (await controller.Summary(year, "hk1", view)).Result).Value);

        static ImportedReportAggregate Fact(string source, DateTime day, int id, string? grade, int count,
            string? type = null, string? category = null, string? status = null) => new()
        {
            Source = source, EventDay = day, LatestEvent = day, StudentProfileId = id,
            StudentKey = $"test:{id}", StudentName = id == 100 ? "First fixture" : "Second fixture",
            Grade = grade, RecordCount = count, Type = type, Category = category, Status = status,
        };
    }

    [MySqlFact]
    public async Task SchoolOverviewPagesFlaggedStudentsWithoutChangingHomeroomTotals()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var now = DateTime.UtcNow;
        var year = DashboardPeriodNormalizer.AcademicYear(now);
        var students = new[] { Student("z", "Zoey"), Student("a", "Ana"), Student("m", "Mateo") };
        db.StudentProfiles.AddRange(students);
        db.ImportedReportBuilds.Add(new ImportedReportBuild { SchemaVersion = 1, CompletedAtUtc = now });
        await db.SaveChangesAsync();
        db.StudentRiskSnapshots.AddRange(students.Select(student => new StudentRiskSnapshot
        {
            StudentProfileId = student.Id, AcademicYear = year, Term = "all", AsOfUtc = now,
            RiskLevelWithBus = "High", RiskLevelWithoutBus = "High", RiskFlagsWithBusJson = "[]", RiskFlagsWithoutBusJson = "[]"
        }));
        await db.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var controller = new SchoolOverviewController(db, cache);
        var first = await Read(1);
        var last = await Read(50);
        Assert.Equal(new[] { "Ana", "Mateo" }, first.Students.Select(student => student.Name));
        Assert.Equal("Zoey", Assert.Single(last.Students).Name);
        Assert.Equal((3, 1, 2), (first.StudentTotal, first.StudentPage, first.StudentPageSize));
        Assert.Equal((3, 2, 2), (last.StudentTotal, last.StudentPage, last.StudentPageSize));
        Assert.Equal(3, Assert.Single(last.Homerooms).Flagged);
        Assert.IsType<BadRequestResult>((await controller.Detail(year, "all", "5", studentPageSize: 101)).Result);

        async Task<SchoolOverviewDetail> Read(int page) => Assert.IsType<SchoolOverviewDetail>(Assert.IsType<OkObjectResult>(
            (await controller.Detail(year, "all", "5", studentPage: page, studentPageSize: 2)).Result).Value);

        static StudentProfile Student(string id, string name) => new()
        {
            SISUserId = id, SISIsActive = true, FullName = name, GradeLevel = "5", Homeroom = "5A"
        };
    }
}
