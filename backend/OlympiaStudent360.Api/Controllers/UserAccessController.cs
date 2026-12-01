using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Controllers;

[Route("api/user-access")]
[ApiController]
[Authorize(Roles = "Admin,SchoolAdministration,Principal")]
public sealed class UserAccessController(
    AppDbContext context,
    UserManager<ApplicationUser> userManager) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<UserAccessManagementDto>> Get()
    {
        var teachers = await userManager.GetUsersInRoleAsync("Teacher");
        // These tables contain only teacher access assignments and are small. Loading them once
        // also avoids the MySQL provider trying to translate an empty local teacher-id collection
        // when the school has not created any Teacher accounts yet.
        var grants = await context.TeacherAccessGrants.AsNoTracking()
            .ToListAsync();
        var classes = await context.TeacherClassAccesses.AsNoTracking()
            .ToListAsync();
        var schoolLevels = await context.TeacherSchoolLevelAccesses.AsNoTracking()
            .ToListAsync();

        var gradeLevels = await context.TeacherGradeAccesses.AsNoTracking().ToListAsync();
        var subjects = await context.TeacherSubjectAccesses.AsNoTracking().ToListAsync();

        return Ok(new UserAccessManagementDto
        {
            AvailableScopes = TeacherAccessScopes.Values.ToList(),
            AvailableSubjects = await SubjectOptions(),
            AvailableSchoolLevels = TeacherSchoolLevels.Values.ToList(),
            AvailableGradeLevels = TeacherGradeLevels.Values.ToList(),
            AvailableHomerooms = await context.StudentProfiles.AsNoTracking().CurrentRoster(context)
                .Where(item => item.Homeroom != null && item.Homeroom != "")
                .Select(item => item.Homeroom!)
                .Distinct().OrderBy(item => item).ToListAsync(),
            Users = teachers.OrderBy(item => item.FullName).ThenBy(item => item.UserName)
                .Select(user => new TeacherAccessUserDto
                {
                    UserId = user.Id,
                    Username = user.UserName!,
                    Email = user.Email,
                    FullName = user.FullName,
                    SubjectKeys = subjects.Where(item => item.UserId == user.Id).Select(item => item.SubjectKey).Order().ToList(),
                    Scopes = grants.Where(item => item.UserId == user.Id).Select(item => item.Scope).DefaultIfEmpty(TeacherAccessScopes.All).ToList(),
                    Homerooms = classes.Where(item => item.UserId == user.Id).Select(item => item.Homeroom).OrderBy(item => item).ToList(),
                    SchoolLevels = schoolLevels.Where(item => item.UserId == user.Id)
                        .Select(item => item.SchoolLevel).OrderBy(item => item).ToList(),
                    GradeLevels = UserAccessService.NormalizeGradeLevels(gradeLevels.Where(item => item.UserId == user.Id)
                        .Select(item => item.GradeLevel))
                }).ToList()
        });
    }

    [HttpPut("{userId}")]
    public async Task<ActionResult<TeacherAccessUserDto>> Update(
        string userId,
        [FromBody] UpdateTeacherAccessDto model)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null || !await userManager.IsInRoleAsync(user, "Teacher")) return NotFound();

        var validationError = UserAccessService.ValidateRequestedScopes(model.Scopes)
            ?? UserAccessService.ValidateRequestedGrades(model.GradeLevels);
        if (validationError != null) return BadRequest(new { Message = validationError });
        var scopes = UserAccessService.NormalizeScopes(model.Scopes);
        if (scopes.Count == 0)
            return BadRequest(new { Message = "Select at least one access scope." });

        var homerooms = UserAccessService.NormalizeHomerooms(model.Homerooms);
        var schoolLevels = UserAccessService.NormalizeSchoolLevels(model.SchoolLevels);
        var gradeLevels = UserAccessService.NormalizeGradeLevels(model.GradeLevels);
        var department = scopes.Contains(TeacherAccessScopes.DepartmentHead) || scopes.Contains(TeacherAccessScopes.DepartmentDeputy);
        var subjectKeys = (model.SubjectKeys ?? []).Distinct(StringComparer.Ordinal).Order().ToList();
        if (department)
        {
            if (scopes.Contains(TeacherAccessScopes.DepartmentHead) && scopes.Contains(TeacherAccessScopes.DepartmentDeputy))
                return BadRequest(new { Message = "Choose department head or deputy." });
            var available = (await SubjectOptions()).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
            if (subjectKeys.Count == 0 || subjectKeys.Count > 500 || subjectKeys.Any(key => !available.Contains(key)))
                return BadRequest(new { Message = "Select valid source subjects for department access." });
            if (scopes.Contains(TeacherAccessScopes.DepartmentDeputy) && schoolLevels.Count == 0)
                return BadRequest(new { Message = "Select school levels for the department deputy." });
        }
        if (scopes.Contains(TeacherAccessScopes.Class) && homerooms.Count == 0)
            return BadRequest(new { Message = "Select at least one class for class access." });

        if (scopes.Contains(TeacherAccessScopes.Class))
        {
            var availableHomerooms = await context.StudentProfiles.AsNoTracking().CurrentRoster(context)
                .Where(item => item.Homeroom != null && item.Homeroom != "")
                .Select(item => item.Homeroom!).Distinct().ToListAsync();
            if (homerooms.Except(availableHomerooms, StringComparer.OrdinalIgnoreCase).Any())
                return BadRequest(new { Message = "One or more selected classes are invalid." });
        }
        if (scopes.Contains(TeacherAccessScopes.SchoolLevel) && schoolLevels.Count == 0)
            return BadRequest(new { Message = "Select at least one school level for school-level access." });

        if (scopes.Contains(TeacherAccessScopes.Grade) && gradeLevels.Count == 0)
            return BadRequest(new { Message = "Select at least one grade for grade access." });

        var existingGrades = await context.TeacherGradeAccesses.Where(item => item.UserId == userId).ToListAsync();
        context.TeacherGradeAccesses.RemoveRange(existingGrades);
        var existingGrants = await context.TeacherAccessGrants.Where(item => item.UserId == userId).ToListAsync();
        var existingClasses = await context.TeacherClassAccesses.Where(item => item.UserId == userId).ToListAsync();
        var existingSchoolLevels = await context.TeacherSchoolLevelAccesses
            .Where(item => item.UserId == userId).ToListAsync();
        context.TeacherAccessGrants.RemoveRange(existingGrants);
        context.TeacherClassAccesses.RemoveRange(existingClasses);
        context.TeacherSchoolLevelAccesses.RemoveRange(existingSchoolLevels);
        context.TeacherSubjectAccesses.RemoveRange(await context.TeacherSubjectAccesses.Where(item => item.UserId == userId).ToListAsync());
        if (department) context.TeacherSubjectAccesses.AddRange(subjectKeys.Select(key =>
            new TeacherSubjectAccess { UserId = userId, SubjectKey = key }));
        context.TeacherAccessGrants.AddRange(scopes.Select(scope => new TeacherAccessGrant
        {
            UserId = userId,
            Scope = scope
        }));
        if (scopes.Contains(TeacherAccessScopes.Class))
        {
            context.TeacherClassAccesses.AddRange(homerooms.Select(homeroom => new TeacherClassAccess
            {
                UserId = userId,
                Homeroom = homeroom
            }));
        }
        if (scopes.Contains(TeacherAccessScopes.SchoolLevel) || scopes.Contains(TeacherAccessScopes.DepartmentDeputy))
        {
            context.TeacherSchoolLevelAccesses.AddRange(schoolLevels.Select(schoolLevel =>
                new TeacherSchoolLevelAccess
                {
                    UserId = userId,
                    SchoolLevel = schoolLevel
                }));
        }
        if (scopes.Contains(TeacherAccessScopes.Grade))
        {
            context.TeacherGradeAccesses.AddRange(gradeLevels.Select(grade =>
                new TeacherGradeAccess { UserId = userId, GradeLevel = grade }));
        }
        await context.SaveChangesAsync();

        return Ok(new TeacherAccessUserDto
        {
            UserId = user.Id,
            Username = user.UserName!,
            Email = user.Email,
            FullName = user.FullName,
            Scopes = scopes,
            SubjectKeys = department ? subjectKeys : [],
            Homerooms = scopes.Contains(TeacherAccessScopes.Class) ? homerooms : [],
            SchoolLevels = scopes.Contains(TeacherAccessScopes.SchoolLevel) || scopes.Contains(TeacherAccessScopes.DepartmentDeputy) ? schoolLevels : [],
            GradeLevels = scopes.Contains(TeacherAccessScopes.Grade) ? gradeLevels : []
        });
    }

    private async Task<List<SubjectAccessOption>> SubjectOptions()
    {
        var accounts = await context.CanvasAccounts.AsNoTracking()
            .Where(account => context.CanvasCourses.Any(course => course.CanvasAccountId == account.CanvasAccountId))
            .Select(account => new { account.CanvasAccountId, account.Name }).ToListAsync();
        var result = accounts.Select(account => new SubjectAccessOption("canvas:" + account.CanvasAccountId,
            "Canvas · " + (account.Name ?? account.CanvasAccountId.ToString()))).ToList();
        var samples = context.SisWarehouseRecords.AsNoTracking().Where(row => row.Endpoint == "gradebooks" && !row.IsDeleted && row.SubjectId != null)
            .GroupBy(row => row.SubjectId).Select(group => group.Min(row => row.Id));
        var payloads = await context.SisWarehouseRecords.AsNoTracking().Where(row => samples.Contains(row.Id))
            .Select(row => new { row.SubjectId, row.PayloadJson }).ToListAsync();
        foreach (var row in payloads)
        {
            using var doc = JsonDocument.Parse(row.PayloadJson);
            result.Add(new SubjectAccessOption("sis:" + row.SubjectId,
                "SIS · " + (SisSync.SisJson.Text(SisSync.SisJson.Child(doc.RootElement, "subject"), "name", 255) ?? row.SubjectId)));
        }
        return result.OrderBy(item => item.Name).ToList();
    }
}
