using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.SisSync;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed class SisBusOptionsTests
{
    [Fact]
    public async Task DefaultResourcesIncludeBusAndCheckAccessRequiresBusScope()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Sis:ClientId"] = "test", ["Sis:ClientSecret"] = "test"
        }).Build();
        var options = SisEtlOptions.FromConfiguration(config);
        Assert.Contains("bus/attendances", options.Resources);
        var requests = 0;
        using var http = new HttpClient(new SisHandler((_, _) =>
        {
            requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                """{"access_token":"test","token_type":"Bearer","expires_in":3600,"scope":"catalog.read students.read courses.read health-visits.read gradebooks.read"}""") });
        }));
        var error = await Assert.ThrowsAsync<SisApiException>(() => new SisApiClient(http, options).CheckScopesAsync(default));
        Assert.Contains("bus.read", error.Message);
        Assert.Equal(1, requests);
    }
}

public sealed partial class MySqlResilienceTests
{
    private static object BusLog(bool deleted = false, string route = "Route 1", bool dropOff = true,
        string studentUserId = "120345", string date = "2026-11-03", string id = "bus-1") => new
    {
        id, date, student = new { user_id = studentUserId, full_name = "New student" },
        school = new { id = "10" }, school_year = new { id = "278" }, homeroom_class = new { name = "6H1" },
        pick_up = new
        {
            route = new { code = "B01", name = route }, default_boarding_time = "6h30",
            boarded_at = "2026-11-03T06:31:00+07:00", alighted_at = (string?)null,
            monitor = new { full_name = "Monitor" }, note = "Called parent\nAt gate"
        },
        drop_off = dropOff ? new { route = new { code = "B02", name = "Route 2" }, default_alighting_time = "16h00" } : null,
        is_deleted = deleted, updated_at = "2026-11-03T08:00:00+07:00"
    };

    [MySqlFact]
    public async Task SisBusSyncPopulatesLogsAndReportsAndAppliesCorrectionsReplayAndDeletion()
    {
        await using var test = await TestDatabase.CreateAsync(migrate: true);
        await using var db = test.Open();
        // A completed roster import must not prevent a newly enabled bus feed from bootstrapping.
        using (var http = SisFixtures.Http([SisFixtures.Student()]))
            await new SisSyncRunner().RunAsync(db, http, SisFixtures.Options(), false, default);
        var queries = new List<string>();
        var options = SisFixtures.Options(bus: true);
        using (var http = SisFixtures.Http([SisFixtures.Student()], busAttendances: [BusLog()], busQueries: queries))
            await new SisSyncRunner().RunAsync(db, http, options, false, default);
        Assert.Contains(queries, query => query.Contains("from_date=2026-11-01") && query.Contains("to_date=2026-11-30"));
        Assert.All(queries, query => Assert.DoesNotContain("updated_since", query));
        var access = ReviewAccess(db, ReviewSnapshot("All"));
        var controller = new SisBusAttendanceController(db, access.Service);
        var page = Assert.IsType<SisBusPage>(Assert.IsType<OkObjectResult>((await controller.List("2026-11-01", "2026-11-30")).Result).Value);
        var log = Assert.Single(page.Items);
        Assert.True(page.SourceAvailable);
        Assert.Equal("B01", log.PickUp!.RouteCode);
        Assert.Equal("6h30", log.PickUp.DefaultTime);
        Assert.Equal("Called parent\nAt gate", log.PickUp.Note);
        Assert.Null(log.PickUp.AlightedAt);
        Assert.Equal("B02", log.DropOff!.RouteCode);

        var reports = new ImportedReportAggregateService(db, new CanvasReportingPeriodService(db));
        await reports.RefreshIfNeededAsync();
        var summary = Assert.IsType<SisBusSummary>(Assert.IsType<OkObjectResult>((await controller.Summary("2026-11-01", "2026-11-30")).Result).Value);
        Assert.Equal(2, summary.TotalTrips);
        Assert.Equal(1, summary.DistinctStudents);
        Assert.Equal(1, summary.PickUps);
        Assert.Equal(1, summary.DropOffs);
        Assert.Equal(2, summary.Distribution.Count);
        Assert.Empty(await db.StudentBusAttendanceRecords.ToListAsync());
        Assert.All(await db.StudentRiskSnapshots.ToListAsync(), row => Assert.Equal(0, row.RiskBusCount));

        queries.Clear();
        using (var http = SisFixtures.Http([SisFixtures.Student()], busAttendances: [BusLog(route: "Corrected route", dropOff: false)], busQueries: queries))
            await new SisSyncRunner().RunAsync(db, http, options, false, default);
        Assert.Contains(queries, query => query.Contains("updated_since="));
        await reports.RefreshIfNeededAsync();
        summary = Assert.IsType<SisBusSummary>(Assert.IsType<OkObjectResult>((await controller.Summary("2026-11-01", "2026-11-30")).Result).Value);
        Assert.Equal(1, summary.TotalTrips);
        Assert.Equal("Corrected route", Assert.Single(summary.Distribution).Label);
        Assert.Single(await db.SisWarehouseRecords.Where(row => row.Endpoint == "bus/attendances").ToListAsync());
        var changes = await db.ImportedReportChanges.CountAsync();
        using (var http = SisFixtures.Http([SisFixtures.Student()], busAttendances: [BusLog(route: "Corrected route", dropOff: false)]))
            await new SisSyncRunner().RunAsync(db, http, options, false, default);
        Assert.Equal(changes, await db.ImportedReportChanges.CountAsync());
        Assert.Equal(0, await reports.RefreshIfNeededAsync());

        using (var http = SisFixtures.Http([SisFixtures.Student()], busAttendances: [BusLog(deleted: true)]))
            await new SisSyncRunner().RunAsync(db, http, options, false, default);
        await reports.RefreshIfNeededAsync();
        summary = Assert.IsType<SisBusSummary>(Assert.IsType<OkObjectResult>((await controller.Summary("2026-11-01", "2026-11-30")).Result).Value);
        Assert.Equal(0, summary.TotalTrips);
        Assert.Empty(await db.ImportedReportAggregates.Where(row => row.Source == "sis-bus-attendance").ToListAsync());
        Assert.True((await db.SisWarehouseRecords.AsNoTracking().SingleAsync(row => row.Endpoint == "bus/attendances")).IsDeleted);
        page = Assert.IsType<SisBusPage>(Assert.IsType<OkObjectResult>((await controller.List("2026-11-01", "2026-11-30")).Result).Value);
        Assert.Empty(page.Items);
    }

    [MySqlFact]
    public async Task SisBusReportsRespectStudentScopeDatesDirectionsAndPreserveManualExceptions()
    {
        await using var test = await TestDatabase.CreateAsync(migrate: true);
        await using var db = test.Open();
        var other = JsonSerializer.SerializeToNode(SisFixtures.Student())!;
        other["id"] = "other-id"; other["student_user_id"] = "other-user";
        other["student_code"] = "OS002"; other["username"] = "other"; other["email"] = "other@school.test";
        other["homeroom_class"]!["name"] = "6H2";
        using (var http = SisFixtures.Http([SisFixtures.Student(), other], busAttendances: [
            BusLog(), BusLog(studentUserId: "other-user", id: "other-log"),
            BusLog(studentUserId: "unknown-user", id: "unlinked"), BusLog(date: "2026-11-20", id: "later")]))
            await new SisSyncRunner().RunAsync(db, http, SisFixtures.Options(bus: true), false, default);
        var student = await db.StudentProfiles.SingleAsync(row => row.SchoolOnlineUserId == "120345");
        db.StudentBusAttendanceRecords.Add(new StudentBusAttendanceRecord
        { StudentProfileId = student.Id, AttendanceDate = new DateTime(2026, 11, 3), ViolationType = "Seatbelt", TripDirection = "Pick-up" });
        await db.SaveChangesAsync();
        await new ImportedReportAggregateService(db, new CanvasReportingPeriodService(db)).RefreshIfNeededAsync();
        var access = ReviewAccess(db, ReviewSnapshot("Bus", "Class") with { Homerooms = ["6H1"] });
        var controller = new SisBusAttendanceController(db, access.Service);
        var summary = Assert.IsType<SisBusSummary>(Assert.IsType<OkObjectResult>((await controller.Summary("2026-11-01", "2026-11-10", "direction")).Result).Value);
        Assert.Equal(2, summary.TotalTrips);
        Assert.Equal(1, summary.DistinctStudents);
        Assert.Equal(new[] { "drop_off", "pick_up" }, summary.Distribution.Select(row => row.Label).Order().ToArray());
        var page = Assert.IsType<SisBusPage>(Assert.IsType<OkObjectResult>((await controller.List("2026-11-01", "2026-11-10")).Result).Value);
        Assert.Equal(1, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Equal(1, await db.ImportedReportAggregates.Where(row => row.Source == "student-bus-attendance").SumAsync(row => row.RecordCount));
        summary = Assert.IsType<SisBusSummary>(Assert.IsType<OkObjectResult>((await controller.Summary("2026-11-11", "2026-11-19")).Result).Value);
        Assert.Equal(0, summary.TotalTrips);
        Assert.IsType<BadRequestObjectResult>((await controller.Summary("2026-11-30", "2026-11-01")).Result);
        Assert.IsType<BadRequestObjectResult>((await controller.Summary("2026-11-01", "2026-11-30", "invalid")).Result);
        access.Http.Items[UserAccessService.HttpContextItemKey] = ReviewSnapshot("Academic");
        Assert.IsType<ForbidResult>((await controller.Summary("2026-11-01", "2026-11-30")).Result);
    }

    [MySqlFact]
    public async Task SisBusFailedPaginationKeepsWatermarkAndReplayDoesNotDuplicateTrips()
    {
        await using var test = await TestDatabase.CreateAsync(migrate: true);
        await using var db = test.Open();
        var options = SisFixtures.Options(bus: true);
        using (var http = SisFixtures.Http([SisFixtures.Student()], busAttendances: [BusLog()]))
            await new SisSyncRunner().RunAsync(db, http, options, false, default);
        using (var http = SisFixtures.Http([SisFixtures.Student()], watermark: "2026-11-04T08:00:00+07:00", busAttendances: [BusLog()], failBus: true))
            await Assert.ThrowsAsync<SisApiException>(() => new SisSyncRunner().RunAsync(db, http, options, false, default));
        Assert.Equal(SisFixtures.Watermark, (await db.SisSyncStates.SingleAsync(row => row.Endpoint == "bus/attendances")).LastSuccessfulWatermark);
        using (var http = SisFixtures.Http([SisFixtures.Student()], watermark: "2026-11-04T08:00:00+07:00", busAttendances: [BusLog()]))
            await new SisSyncRunner().RunAsync(db, http, options, false, default);
        Assert.Single(await db.SisWarehouseRecords.Where(row => row.Endpoint == "bus/attendances").ToListAsync());
        await new ImportedReportAggregateService(db, new CanvasReportingPeriodService(db)).RefreshIfNeededAsync();
        Assert.Equal(2, await db.ImportedReportAggregates.Where(row => row.Source == "sis-bus-attendance").SumAsync(row => row.RecordCount));
    }
}
