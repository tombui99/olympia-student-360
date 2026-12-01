using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Controllers;

[ApiController, Authorize, Route("api/students/{studentId:int}/health-surveys")]
public sealed class StudentHealthSurveysController(AppDbContext db, UserAccessService access) : ControllerBase
{
    private async Task<bool> Visible(int studentId, CancellationToken ct) =>
        await access.ApplyStudentScope(db.StudentProfiles).AnyAsync(student => student.Id == studentId, ct);

    [HttpGet]
    public async Task<IActionResult> List(int studentId, int page = 1, CancellationToken ct = default)
    {
        if (!access.Current.CanAccessHealth) return Forbid();
        if (!await Visible(studentId, ct)) return NotFound();
        if (page < 1) return BadRequest();
        var query = db.StudentHealthSurveys.AsNoTracking().Where(row => row.StudentProfileId == studentId);
        var total = await query.CountAsync(ct);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / 10d)));
        return Ok(new { Items = await query.OrderByDescending(row => row.SurveyDate).ThenByDescending(row => row.Id)
            .Skip((page - 1) * 10).Take(10).Select(row => new
            { row.Id, row.SurveyDate, row.Title, row.Results, row.Recommendations, row.RecordedByName, row.UpdatedAt }).ToListAsync(ct),
            TotalCount = total, Page = page, PageSize = 10 });
    }

    [HttpPost]
    public async Task<IActionResult> Create(int studentId, SaveHealthSurvey request, CancellationToken ct)
    {
        if (!access.Current.CanAccessHealth) return Forbid();
        if (!await Visible(studentId, ct)) return NotFound();
        var error = Validate(request);
        if (error != null) return BadRequest(new { Message = error });
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId)) return Unauthorized();
        var user = await db.Users.AsNoTracking().Where(user => user.Id == userId)
            .Select(user => new { user.FullName, user.UserName }).SingleOrDefaultAsync(ct);
        var row = new StudentHealthSurvey { StudentProfileId = studentId, RecordedByUserId = userId,
            RecordedByName = user?.FullName ?? user?.UserName ?? User.Identity?.Name ?? userId };
        Apply(row, request);
        db.StudentHealthSurveys.Add(row);
        await db.SaveChangesAsync(ct);
        return Created($"/api/students/{studentId}/health-surveys/{row.Id}", new { row.Id });
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int studentId, int id, SaveHealthSurvey request, CancellationToken ct)
    {
        if (!access.Current.CanAccessHealth) return Forbid();
        if (!await Visible(studentId, ct)) return NotFound();
        var error = Validate(request);
        if (error != null) return BadRequest(new { Message = error });
        var row = await db.StudentHealthSurveys.SingleOrDefaultAsync(row => row.Id == id && row.StudentProfileId == studentId, ct);
        if (row is null) return NotFound();
        Apply(row, request);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static string? Validate(SaveHealthSurvey request) =>
        request.SurveyDate == default || request.SurveyDate.Year < 1900 || request.SurveyDate.Year > 2200 ||
        string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Results)
            ? "Enter the survey date, title and results." : null;

    private static void Apply(StudentHealthSurvey row, SaveHealthSurvey request)
    {
        row.SurveyDate = request.SurveyDate.Date;
        row.Title = request.Title.Trim(); row.Results = request.Results.Trim();
        row.Recommendations = string.IsNullOrWhiteSpace(request.Recommendations) ? null : request.Recommendations.Trim();
        row.UpdatedAt = DateTime.UtcNow;
    }
}

public sealed record SaveHealthSurvey
{
    public DateTime SurveyDate { get; init; }
    [Required, MaxLength(255)] public string Title { get; init; } = "";
    [Required, MaxLength(10000)] public string Results { get; init; } = "";
    [MaxLength(5000)] public string? Recommendations { get; init; }
}
