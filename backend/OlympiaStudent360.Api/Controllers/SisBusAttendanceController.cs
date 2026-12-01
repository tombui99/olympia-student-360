using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;
using OlympiaStudent360.Api.SisSync;

namespace OlympiaStudent360.Api.Controllers;

[ApiController, Authorize, Route("api/sis-bus-attendance")]
public sealed class SisBusAttendanceController(AppDbContext db, UserAccessService access) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SisBusPage>> List(string? from, string? to, int? studentId = null,
        string? search = null, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        if (!access.Current.CanAccessBus) return Forbid();
        if (!DateTime.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
            !DateTime.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ||
            start.Year < 1900 || end.Year > 2200 || start > end || end - start > TimeSpan.FromDays(3660) || page < 1 || pageSize is < 1 or > 100)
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
            await db.SisSyncStates.AsNoTracking().AnyAsync(state => state.Endpoint == "bus/attendances" && state.LastSuccessfulWatermark != null, ct)));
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
