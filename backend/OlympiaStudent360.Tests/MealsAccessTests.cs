using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed partial class MySqlResilienceTests
{
    [Fact]
    public void MealsScopeDoesNotGrantOtherStudentDataAreas()
    {
        var meals = ReviewSnapshot(TeacherAccessScopes.Meals);
        Assert.True(meals.CanAccessMeals);
        Assert.False(meals.CanAccessAcademic);
        Assert.False(meals.CanAccessHealth);
        Assert.False(meals.CanAccessBus);
        Assert.False(meals.CanAccessWorkspace);
        Assert.False(meals.CanAccessForms);
        Assert.False(meals.CanAccessCareerGuidance);
        Assert.True(ReviewSnapshot(TeacherAccessScopes.All).CanAccessMeals);
        Assert.True((meals with { Role = "SchoolAdministration" }).CanAccessMeals);
        Assert.True((meals with { Role = "Admin" }).CanAccessMeals);
    }

    [MySqlFact]
    public async Task MealsGrantPersistsInBothEditorsAndRevocationBlocksExistingSessions()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var services = new ServiceCollection().AddLogging().AddSingleton(db);
        services.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<AppDbContext>();
        await using var provider = services.BuildServiceProvider();
        var users = provider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = provider.GetRequiredService<RoleManager<IdentityRole>>();
        Assert.True((await roles.CreateAsync(new IdentityRole("Teacher"))).Succeeded);
        var accounts = new AdminUsersController(users, roles, db)
        { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        var created = Assert.IsType<AdminUserDto>(Assert.IsType<ObjectResult>((await accounts.CreateUser(new()
        {
            Username = "meals.teacher", FullName = "Meals teacher", Password = "Meals-test-123!",
            Role = "Teacher", AccessScopes = [" meals "]
        })).Result).Value);
        Assert.Equal(new[] { TeacherAccessScopes.Meals }, created.AccessScopes);

        var editor = new UserAccessController(db, users);
        var settings = Assert.IsType<UserAccessManagementDto>(Assert.IsType<OkObjectResult>((await editor.Get()).Result).Value);
        Assert.Contains(TeacherAccessScopes.Meals, settings.AvailableScopes);
        Assert.Equal(created.AccessScopes, Assert.Single(settings.Users).Scopes);

        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, created.Id), new Claim(ClaimTypes.Role, "Teacher")
        ], "test"));
        var accessor = new HttpContextAccessor();
        var accessService = new UserAccessService(db, accessor);
        var auth = new AuthController(users, roles, null!, accessService)
        { ControllerContext = new() { HttpContext = new DefaultHttpContext { User = principal } } };
        async Task<bool> CurrentCapability() => Assert.IsType<CurrentUserDto>(
            Assert.IsType<OkObjectResult>((await auth.Me()).Result).Value).Access.CanAccessMeals;
        async Task AssertPaths(bool allowed)
        {
            foreach (var endpoint in new[] { "options", "summary", "details" })
            {
                var http = new DefaultHttpContext { User = principal };
                http.Request.Path = "/api/reports/student-meals/" + endpoint;
                http.Response.Body = new MemoryStream();
                accessor.HttpContext = http;
                var nextCalled = false;
                await new UserAccessMiddleware(_ => { nextCalled = true; return Task.CompletedTask; })
                    .InvokeAsync(http, accessService);
                Assert.Equal(allowed, nextCalled);
                Assert.Equal(allowed ? 200 : 403, http.Response.StatusCode);
                Assert.Equal(allowed, accessService.Current.CanAccessMeals);
            }
        }
        Assert.True(await CurrentCapability());
        await AssertPaths(true);
        Assert.IsType<OkObjectResult>((await editor.Update(created.Id,
            new UpdateTeacherAccessDto { Scopes = [TeacherAccessScopes.Academic] })).Result);
        Assert.False(await CurrentCapability());
        await AssertPaths(false);

        Assert.IsType<OkObjectResult>((await editor.Update(created.Id, new UpdateTeacherAccessDto
        { Scopes = [TeacherAccessScopes.Academic, TeacherAccessScopes.Meals] })).Result);
        Assert.True(await CurrentCapability());
        await AssertPaths(true);
        Assert.IsType<OkObjectResult>((await accounts.UpdateUser(created.Id, new UpdateAdminUserDto
        { FullName = "Meals teacher", Role = "Teacher", AccessScopes = [TeacherAccessScopes.Academic] })).Result);
        Assert.False(await CurrentCapability());
        await AssertPaths(false);

        // Direct endpoint checks also protect filters, drilldowns and Excel data requests.
        foreach (var scope in new[] { "Academic", "Class", "SchoolLevel", "Grade", "DepartmentHead", "Health", "Bus", "UCC" })
        {
            var controller = new ErpMealReportsController(db, ReviewAccess(db, ReviewSnapshot(scope)).Service);
            Assert.IsType<ForbidResult>((await controller.Options()).Result);
            Assert.IsType<ForbidResult>((await controller.Summary(export: true)).Result);
            Assert.IsType<ForbidResult>((await controller.Details("ordered-no-ticket", "student", "any")).Result);
        }
    }

    [MySqlFact]
    public async Task MealsOnlyAccessAndCombinedStudentScopesApplyToOptionsSummaryDetailsAndExport()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var first = new StudentProfile { SISUserId = "meal-eight", FullName = "Eight", GradeLevel = "8", Homeroom = "8A" };
        var second = new StudentProfile { SISUserId = "meal-nine", FullName = "Nine", GradeLevel = "9", Homeroom = "9A" };
        db.StudentProfiles.AddRange(first, second);
        var day = new DateTime(2026, 11, 1);
        foreach (var student in new[] { first, second })
        {
            db.ErpMealStatuses.Add(new()
            {
                Student = student, ErpStudentId = student.SISUserId!, MealDate = day, Meal = "Trưa",
                OrderStatus = "Có đặt ăn", TicketStatus = "Không lấy phiếu ăn", Feed = ErpMealFeeds.MissingTicket,
                SourceRecordKey = student.SISUserId!, MatchStatus = "matched"
            });
            db.ErpCanteenPurchases.Add(new()
            {
                Student = student, ErpStudentId = student.SISUserId!, PurchaseDate = day, Quantity = 2,
                SourceRecordKey = student.SISUserId!, MatchStatus = "matched"
            });
        }
        await db.SaveChangesAsync();
        await new ErpMealReportAggregateService(db).RebuildAsync();
        var access = ReviewAccess(db, ReviewSnapshot(TeacherAccessScopes.Meals));
        var controller = new ErpMealReportsController(db, access.Service);
        foreach (var snapshot in new[]
        {
            ReviewSnapshot("Meals"), ReviewSnapshot("All"),
            ReviewSnapshot("Meals", "Class") with { Homerooms = ["8A"] },
            ReviewSnapshot("Meals", "Grade") with { GradeLevels = ["8"] },
            ReviewSnapshot("Meals", "SchoolLevel") with { SchoolLevels = [TeacherSchoolLevels.LowerSecondary] }
        })
        {
            access.Http.Items[UserAccessService.HttpContextItemKey] = snapshot;
            var expectedClasses = snapshot.RestrictsStudents ? new[] { "8A" } : new[] { "8A", "9A" };
            var options = Assert.IsType<ErpMealReportOptionsDto>(Assert.IsType<OkObjectResult>((await controller.Options()).Result).Value);
            Assert.Equal(expectedClasses, options.Classes);
            foreach (var report in new[] { "ordered-no-ticket", "ordered-not-eaten", "coffee-frequency" })
            {
                var summary = Assert.IsType<ErpMealReportPageDto>(Assert.IsType<OkObjectResult>(
                    (await controller.Summary(report, "class", export: true)).Result).Value);
                Assert.Equal(expectedClasses, summary.Items.Select(item => item.Key).Order().ToArray());
                var details = Assert.IsType<ErpMealReportDetailsPageDto>(Assert.IsType<OkObjectResult>(
                    (await controller.Details(report, "class", "9A")).Result).Value);
                Assert.Equal(snapshot.RestrictsStudents ? 0 : 1, details.TotalCount);
            }
        }
    }
}
