using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;
using Xunit;

namespace OlympiaStudent360.Tests;

public class SubjectOrganizationTests
{
    [Fact]
    public void ReconcileKeepsManualOrderAndNewSubjectsVisible()
    {
        var result = SubjectOrganizationRules.Reconcile(new SubjectOrganizationDto
        {
            Revision = 4,
            Groups = [new() { Id = "math", Name = " Math ", SubjectKeys = ["sis:2", "sis:retired", "sis:1"] }],
            UngroupedSubjectKeys = ["sis:3"]
        }, ["sis:1", "sis:2", "sis:3", "sis:4"]);
        Assert.Equal(4, result.Revision);
        Assert.Equal("Math", result.Groups[0].Name);
        Assert.Equal(new[] { "sis:2", "sis:1" }, result.Groups[0].SubjectKeys);
        Assert.Equal(new[] { "sis:3", "sis:4" }, result.UngroupedSubjectKeys);
    }

    [Theory]
    [InlineData("duplicate-key")]
    [InlineData("unknown-key")]
    [InlineData("duplicate-name")]
    [InlineData("duplicate-id")]
    [InlineData("blank-name")]
    [InlineData("null-group")]
    [InlineData("null-keys")]
    public void ValidationRejectsAmbiguousOrInvalidLayouts(string scenario)
    {
        var model = new SubjectOrganizationDto
        {
            Groups = [new() { Id = "a", Name = "Math", SubjectKeys = ["sis:1"] }, new() { Id = "b", Name = "Languages" }]
        };
        switch (scenario)
        {
            case "duplicate-key": model.UngroupedSubjectKeys = ["sis:1"]; break;
            case "unknown-key": model.UngroupedSubjectKeys = ["canvas:999"]; break;
            case "duplicate-name": model.Groups[1].Name = " math "; break;
            case "duplicate-id": model.Groups[1].Id = "a"; break;
            case "blank-name": model.Groups[0].Name = " "; break;
            case "null-group": model.Groups.Add(null!); break;
            case "null-keys": model.Groups[0].SubjectKeys = null!; break;
        }
        Assert.NotNull(SubjectOrganizationRules.Validate(model, ["sis:1"]));
    }
}

public sealed partial class MySqlResilienceTests
{
    [MySqlFact]
    public async Task SubjectOrganizationPersistsAcrossAdminsWithoutChangingGrantsAndRejectsStaleWrites()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        db.SisWarehouseRecords.AddRange(new[] { "math", "advanced", "english" }.Select(id => new SisWarehouseRecord
        {
            SourceKey = "test", Endpoint = "gradebooks", RecordKey = id, SourceId = id, SubjectId = id,
            PayloadJson = JsonSerializer.Serialize(new { subject = new { id, name = id } }), LastSeenScanId = "test"
        }));
        await db.SaveChangesAsync();
        var services = new ServiceCollection().AddLogging().AddSingleton(db);
        services.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<OlympiaStudent360.Api.Data.AppDbContext>();
        await using var provider = services.BuildServiceProvider();
        var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = provider.GetRequiredService<RoleManager<IdentityRole>>();
        await roles.CreateAsync(new IdentityRole("Teacher"));
        var teacher = new ApplicationUser { UserName = "head", FullName = "Head" };
        Assert.True((await users.CreateAsync(teacher)).Succeeded);
        await users.AddToRoleAsync(teacher, "Teacher");
        db.TeacherSubjectAccesses.Add(new TeacherSubjectAccess { UserId = teacher.Id, SubjectKey = "sis:math" });
        await db.SaveChangesAsync();
        var controller = new UserAccessController(db, users);
        var initial = Assert.IsType<UserAccessManagementDto>(Assert.IsType<OkObjectResult>((await controller.Get()).Result).Value);
        Assert.Equal(0, initial.SubjectOrganization.Revision);
        var model = new SubjectOrganizationDto
        {
            Groups = [new() { Id = "math", Name = "Mathematics", SubjectKeys = ["sis:math", "sis:advanced"] }],
        };
        var saved = Assert.IsType<SubjectOrganizationDto>(Assert.IsType<OkObjectResult>((await controller.UpdateSubjectOrganization(model)).Result).Value);
        Assert.Equal(1, saved.Revision);
        Assert.Equal(new[] { "sis:english" }, saved.UngroupedSubjectKeys);
        Assert.IsType<ConflictObjectResult>((await controller.UpdateSubjectOrganization(model)).Result);
        await using var other = test.Open();
        var reloadedController = new UserAccessController(other, users);
        var reloaded = Assert.IsType<UserAccessManagementDto>(Assert.IsType<OkObjectResult>((await reloadedController.Get()).Result).Value);
        Assert.Equal(new[] { "sis:math", "sis:advanced" }, reloaded.SubjectOrganization.Groups[0].SubjectKeys);
        Assert.Equal("sis:math", (await other.TeacherSubjectAccesses.SingleAsync()).SubjectKey);
        Assert.IsType<BadRequestObjectResult>((await controller.UpdateSubjectOrganization(new()
        {
            Revision = 1, UngroupedSubjectKeys = ["canvas:999"]
        })).Result);
    }

    [MySqlFact]
    public async Task SubjectOrganizationMigrationCanResumeAfterItsTableWasCreated()
    {
        await using var test = await TestDatabase.CreateAsync(migrate: true);
        await using var db = test.Open();
        Assert.Equal(0, (await db.SubjectAccessOrganizations.SingleAsync()).Revision);
        await db.Database.ExecuteSqlRawAsync("UPDATE `SubjectAccessOrganizations` SET `Revision` = 7 WHERE `Id` = 1");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM `__EFMigrationsHistory` WHERE `MigrationId` = '20261207161912_AddSubjectAccessOrganization'");
        await db.MigrateWithRecoveryAsync();
        db.ChangeTracker.Clear();
        Assert.Single(await db.SubjectAccessOrganizations.ToListAsync());
        Assert.Equal(7, (await db.SubjectAccessOrganizations.SingleAsync()).Revision);
    }
}
