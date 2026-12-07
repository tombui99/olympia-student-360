using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Controllers;

[ApiController]
[Route("api/user-manual")]
[Authorize]
public sealed class UserManualController(AppDbContext db) : ControllerBase
{
    [HttpGet("{language}")]
    public async Task<ActionResult<UserManualDto>> Get(string language, CancellationToken token)
    {
        if (!UserManualContent.IsLanguage(language)) return BadRequest(new { Message = "Choose English or Vietnamese." });
        var manual = await db.UserManuals.AsNoTracking().SingleAsync(row => row.Language == language, token);
        return Ok(ToDto(manual));
    }

    [HttpPut("{language}")]
    [Authorize(Roles = "Admin,SchoolAdministration")]
    [RequestSizeLimit(2_000_000)]
    public async Task<ActionResult<UserManualDto>> Update(string language, UpdateUserManualDto request, CancellationToken token)
    {
        if (!UserManualContent.IsLanguage(language)) return BadRequest(new { Message = "Choose English or Vietnamese." });
        var error = UserManualContent.Validate(request);
        if (error is not null) return BadRequest(new { Message = error });
        var manual = await db.UserManuals.SingleAsync(row => row.Language == language, token);
        if (manual.Revision != request.Revision) return Conflict(new { Code = "manual_conflict" });
        foreach (var chapter in request.Chapters) chapter.Title = chapter.Title.Trim();
        manual.ChaptersJson = JsonSerializer.Serialize(request.Chapters, UserManualContent.JsonOptions);
        manual.Revision++;
        manual.UpdatedAtUtc = DateTime.UtcNow;
        var author = User.FindFirstValue("fullName") ?? User.Identity?.Name ?? "Administrator";
        manual.UpdatedBy = author[..Math.Min(author.Length, 255)];
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateConcurrencyException) { return Conflict(new { Code = "manual_conflict" }); }
        return Ok(ToDto(manual));
    }

    private UserManualDto ToDto(UserManual manual) => new()
    {
        Language = manual.Language,
        Revision = manual.Revision,
        CanEdit = User.IsInRole("Admin") || User.IsInRole("SchoolAdministration"),
        UpdatedAtUtc = manual.UpdatedAtUtc,
        UpdatedBy = manual.UpdatedBy,
        Chapters = manual.ChaptersJson == "[]" ? UserManualContent.Defaults(manual.Language)
            : JsonSerializer.Deserialize<List<ManualChapterDto>>(manual.ChaptersJson, UserManualContent.JsonOptions)!
    };
}
