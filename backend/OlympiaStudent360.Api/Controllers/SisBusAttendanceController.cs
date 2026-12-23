using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;
using OlympiaStudent360.Api.SisSync;

namespace OlympiaStudent360.Api.Controllers;

[ApiController, Authorize, Route("api/sis-bus-attendance")]
public sealed class SisBusAttendanceController(AppDbContext db, UserAccessService access) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<ActionResult<SisBusSummary>> Summary(string? from, string? to,
        string dimension = "route", CancellationToken ct = default)
    {
        if (!access.Current.CanAccessBus) return Forbid();
        if (!TryRange(from, to, out var start, out var end) || dimension is not ("route" or "direction"))
            return BadRequest(new { Message = "Choose a valid date range and bus report dimension." });
        var available = await SourceAvailableAsync(db, ct);
        if (!available) return Ok(new SisBusSummary(0, 0, 0, 0, [], false));
        if (!await db.ImportedReportBuilds.AsNoTracking().AnyAsync(build => build.SchemaVersion >= ReportRefreshPlan.ImportedSchemaVersion, ct))
            return StatusCode(503, new { Message = "Report aggregates are being prepared." });
        var query = access.ApplyStudentScope(db.ImportedReportAggregates.AsNoTracking()
            .Where(row => row.Source == "sis-bus-attendance" && row.EventDay >= start && row.EventDay < end.AddDays(1)),
            row => row.Student);
        return Ok(await SummarizeAsync(query, dimension, null, ct));
    }

    internal static async Task<SisBusSummary> SummarizeAsync(IQueryable<ImportedReportAggregate> query,
        string dimension, int? distributionLimit, CancellationToken ct)
    {
        var totals = await query.GroupBy(_ => 1).Select(group => new
        {
            Trips = group.Sum(row => row.RecordCount),
            Students = group.Select(row => row.StudentProfileId).Distinct().Count(),
            PickUps = group.Sum(row => row.Status == "pick_up" ? row.RecordCount : 0),
            DropOffs = group.Sum(row => row.Status == "drop_off" ? row.RecordCount : 0)
        }).SingleOrDefaultAsync(ct);
        var distribution = query.GroupBy(row => new
        {
            Label = dimension == "direction" ? row.Status : row.Type,
            Code = dimension == "direction" ? null : row.Category
        }).Select(group => new
        {
            group.Key.Label, group.Key.Code,
            Trips = group.Sum(row => row.RecordCount),
            Students = group.Select(row => row.StudentProfileId).Distinct().Count()
        }).OrderByDescending(row => row.Trips).ThenBy(row => row.Label).ThenBy(row => row.Code);
        var groups = distributionLimit == 0 ? [] :
            await (distributionLimit is int limit ? distribution.Take(limit) : distribution).ToListAsync(ct);
        return new SisBusSummary(totals?.Trips ?? 0, totals?.Students ?? 0, totals?.PickUps ?? 0, totals?.DropOffs ?? 0,
            groups.Select(row => new SisBusDistribution(row.Label, row.Code, row.Trips, row.Students)).ToList(), true);
    }

    [HttpGet]
    public async Task<ActionResult<SisBusPage>> List(string? from, string? to, int? studentId = null,
        string? search = null, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        if (!access.Current.CanAccessBus) return Forbid();
        if (!TryRange(from, to, out var start, out var end) || page < 1 || pageSize is < 1 or > 100)
            return BadRequest(new { Message = "Choose a valid date range and page." });
        var students = access.ApplyStudentScope(db.StudentProfiles.AsNoTracking());
        if (studentId != null) students = students.Where(student => student.Id == studentId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim()[..Math.Min(search.Trim().Length, 100)];
            var pattern = "%" + term.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";
            students = students.Where(student => EF.Functions.Like(student.FullName, pattern, "!") ||
                student.Homeroom != null && EF.Functions.Like(student.Homeroom, pattern, "!") ||
                student.SISStudentCode != null && EF.Functions.Like(student.SISStudentCode, pattern, "!"));
        }
        var query = from row in db.SisWarehouseRecords.AsNoTracking()
            join student in students on row.StudentUserId equals student.SchoolOnlineUserId
            where row.Endpoint == "bus/attendances" && !row.IsDeleted && row.RecordDate >= start && row.RecordDate < end.AddDays(1)
            select new { row.Id, row.SourceId, row.RecordDate, row.PayloadJson, StudentId = student.Id, student.FullName, student.Homeroom };
        var total = await query.CountAsync(ct);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var documents = await query.OrderByDescending(row => row.RecordDate).ThenBy(row => row.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var items = documents.Select(row =>
        {
            using var doc = JsonDocument.Parse(row.PayloadJson);
            var source = doc.RootElement;
            return new SisBusRow(row.SourceId, row.StudentId, row.FullName,
                SisJson.Text(SisJson.Child(source, "homeroom_class"), "name", 255) ?? row.Homeroom,
                row.RecordDate!.Value.ToString("yyyy-MM-dd"), Trip(SisJson.Child(source, "pick_up"), "default_boarding_time"),
                Trip(SisJson.Child(source, "drop_off"), "default_alighting_time"));
        }).ToList();
        return Ok(new SisBusPage(items, total, page, pageSize,
            await SourceAvailableAsync(db, ct)));
    }

    internal static Task<bool> SourceAvailableAsync(AppDbContext db, CancellationToken ct) => db.SisSyncStates.AsNoTracking()
        .AnyAsync(state => state.Endpoint == "bus/attendances" && state.LastSuccessfulWatermark != null, ct);

    private static bool TryRange(string? from, string? to, out DateTime start, out DateTime end)
    {
        var validStart = DateTime.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start);
        var validEnd = DateTime.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end);
        return validStart && validEnd && start.Year >= 1900 && end.Year <= 2200 && start <= end && end - start <= TimeSpan.FromDays(3660);
    }

    public static SisBusTrip? Trip(JsonElement value, string defaultTime)
    {
        if (value.ValueKind != JsonValueKind.Object) return null;
        var route = SisJson.Child(value, "route");
        var monitor = SisJson.Child(value, "monitor");
        return new SisBusTrip(SisJson.Text(route, "code", 255), SisJson.Text(route, "name", 255),
            SisJson.Text(value, defaultTime, 255), SisJson.Text(value, "boarded_at", 100),
            SisJson.Text(value, "alighted_at", 100), SisJson.Text(monitor, "full_name", 255), SisJson.Text(value, "note", 10000));
    }
}

public sealed record SisBusTrip(string? RouteCode, string? RouteName, string? DefaultTime,
    string? BoardedAt, string? AlightedAt, string? Monitor, string? Note);
public sealed record SisBusRow(string Id, int StudentId, string Name, string? Homeroom,
    string Date, SisBusTrip? PickUp, SisBusTrip? DropOff);
public sealed record SisBusPage(List<SisBusRow> Items, int TotalCount, int Page, int PageSize, bool SourceAvailable);
public sealed record SisBusDistribution(string? Label, string? Code, int Trips, int Students);
public sealed record SisBusSummary(int TotalTrips, int DistinctStudents, int PickUps, int DropOffs,
    List<SisBusDistribution> Distribution, bool SourceAvailable);
