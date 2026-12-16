using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Controllers;

[ApiController, Authorize, Route("api/reports/school-indicators")]
public sealed class SchoolIndicatorReportsController(AppDbContext db, UserAccessService access) : ControllerBase
{
    [HttpGet("{report}")]
    public async Task<ActionResult<SchoolIndicatorSection[]>> Report(string report, string academicYear,
        string term = "all", int? month = null, string? weekStart = null, CancellationToken ct = default)
    {
        if (!DashboardPeriodNormalizer.IsAcademicYear(academicYear) || term is not ("all" or "hk1" or "hk2"))
            return BadRequest();
        var error = CanvasActivityPeriodFilter.Validate(academicYear, month, weekStart);
        if (error != null) return BadRequest(error);
        var (start, end) = DashboardPeriodNormalizer.PeriodRange(academicYear, term);
        if (ReportDateFilter.Range(academicYear, month, weekStart) is { } range)
        {
            start = start > range.Start ? start : range.Start;
            end = end < range.End ? end : range.End;
        }

        switch (report)
        {
            case "discipline-monthly":
            case "safety-by-grade":
                if (!access.Current.CanAccessBehaviour) return Forbid();
                if (!await db.ImportedReportBuilds.AsNoTracking().AnyAsync(ct))
                    return StatusCode(503, new { Message = "Report aggregates are being prepared." });
                return Ok(await Behaviour(start, end, report == "safety-by-grade", ct));
            case "injury-by-class":
                if (!access.Current.CanAccessHealth) return Forbid();
                return Ok(await Injuries(start, end, ct));
            case "mental-goals":
                if (!access.Current.CanAccessMentalHealth) return Forbid();
                return Ok(await MentalGoals(start, end, ct));
            default:
                return NotFound();
        }
    }

    private async Task<SchoolIndicatorSection[]> Behaviour(DateTime start, DateTime end, bool safety, CancellationToken ct)
    {
        var records = await access.ApplyStudentScope(db.ImportedReportAggregates.AsNoTracking()
                .Where(row => row.Source == "student-behaviours" && row.Category == "Concerning" &&
                    row.EventDay >= start && row.EventDay < end), row => row.Student)
            .GroupBy(row => new { row.EventDay.Year, row.EventDay.Month, row.Grade, row.Homeroom, row.Type })
            .Select(group => new
            {
                group.Key.Year, group.Key.Month, group.Key.Grade, group.Key.Homeroom, group.Key.Type,
                Count = group.Sum(row => row.RecordCount)
            }).ToListAsync(ct);

        var months = records.GroupBy(row => new { row.Year, row.Month }).OrderByDescending(group => group.Key.Year)
            .ThenByDescending(group => group.Key.Month).ToList();
        if (safety)
            return [new("safety", months.SelectMany(month => month.GroupBy(row => row.Grade)
                .OrderBy(group => int.TryParse(group.Key, out var grade) ? grade : int.MaxValue)
                .Select(group => new SchoolIndicatorRow(month.Key.Year, month.Key.Month, group.Key,
                    group.Where(row => row.Type?.StartsWith("An toàn_", StringComparison.OrdinalIgnoreCase) == true)
                        .Sum(row => row.Count), group.Sum(row => row.Count)))).ToArray())];

        var byType = months.SelectMany(month => month.GroupBy(row => row.Type)
            .OrderByDescending(group => group.Sum(row => row.Count)).ThenBy(group => group.Key)
            .Select(group => new SchoolIndicatorRow(month.Key.Year, month.Key.Month, group.Key,
                group.Sum(row => row.Count), month.Sum(row => row.Count)))).ToArray();
        var byClass = months.SelectMany(month => month.Where(row => !string.IsNullOrWhiteSpace(row.Homeroom))
            .GroupBy(row => row.Homeroom).OrderBy(group => group.Sum(row => row.Count)).ThenBy(group => group.Key)
            .Select(group => new SchoolIndicatorRow(month.Key.Year, month.Key.Month, group.Key,
                group.Sum(row => row.Count), month.Sum(row => row.Count)))).ToArray();
        return [new("violations", byType), new("classes", byClass)];
    }

    private async Task<SchoolIndicatorSection[]> Injuries(DateTime start, DateTime end, CancellationToken ct)
    {
        var rows = await access.ApplyStudentOrHomeroomScope(db.StudentHealthVisits.AsNoTracking()
                .Where(row => !row.SisIsDeleted && row.ExamTime >= start && row.ExamTime < end),
                row => row.Student, row => row.ClassName)
            .Where(row => row.ClassName != null && row.ClassName != "")
            .GroupBy(row => new { row.ExamTime.Year, row.ExamTime.Month, row.ClassName, row.Classification })
            .Select(group => new
            {
                group.Key.Year, group.Key.Month, group.Key.ClassName, group.Key.Classification,
                Count = group.Count()
            }).ToListAsync(ct);
        var classes = rows.GroupBy(row => new { row.Year, row.Month, row.ClassName })
            .Select(group => new SchoolIndicatorRow(group.Key.Year, group.Key.Month, group.Key.ClassName,
                group.Where(row => row.Classification?.StartsWith("Chấn thương", StringComparison.OrdinalIgnoreCase) == true)
                    .Sum(row => row.Count), group.Sum(row => row.Count)));
        return [new("injuries", classes.OrderByDescending(row => row.Year).ThenByDescending(row => row.Month)
            .ThenByDescending(row => row.Count).ThenBy(row => row.Group).ToArray())];
    }

    private async Task<SchoolIndicatorSection[]> MentalGoals(DateTime start, DateTime end, CancellationToken ct)
    {
        var progress = await access.ApplyStudentScope(db.StudentSupportActions.AsNoTracking()
                .Where(row => row.Category == "MentalHealth" && row.ActionDate >= start && row.ActionDate < end),
                row => row.Student)
            .OrderByDescending(row => row.ActionDate).ThenByDescending(row => row.Id)
            .Select(row => new { row.StudentProfileId, row.ActionDate, row.Progress }).ToListAsync(ct);
        var rows = progress.DistinctBy(row => (row.StudentProfileId, row.ActionDate.Year, row.ActionDate.Month))
            .GroupBy(row => (row.ActionDate.Year, row.ActionDate.Month))
            .Select(month => new SchoolIndicatorRow(month.Key.Year, month.Key.Month, null,
                month.Count(row => row.Progress == "GoalAchieved"),
                month.Count(row => row.Progress != "NotYetAssessed"),
                month.Count(row => row.Progress == "NotYetAssessed"))).ToArray();
        return [new("goals", rows)];
    }
}

public sealed record SchoolIndicatorSection(string Key, SchoolIndicatorRow[] Rows);
public sealed record SchoolIndicatorRow(int Year, int Month, string? Group, int Count, int Total, int Pending = 0);
