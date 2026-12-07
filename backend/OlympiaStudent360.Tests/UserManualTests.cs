using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;
using Xunit;

namespace OlympiaStudent360.Tests;

public class UserManualTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("vi")]
    public void ShippedManualsAreCompleteValidAndCoverDataPipelines(string language)
    {
        var chapters = UserManualContent.Defaults(language);
        Assert.Equal(20, chapters.Count);
        Assert.Null(UserManualContent.Validate(new() { Chapters = chapters }));
        Assert.Contains(chapters, chapter => chapter.Id == "data-pipeline");
        Assert.Contains(chapters, chapter => chapter.Id == "learning-gradebooks");
        Assert.Contains(chapters, chapter => chapter.Id == "transcripts");
        Assert.Contains(chapters, chapter => chapter.Id == "maintaining-guide");
    }

    [Theory]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,hello", false)]
    [InlineData("//evil.example", false)]
    [InlineData("/\\evil.example", false)]
    [InlineData("https://example.test\nunsafe", false)]
    [InlineData("https://school.example/guide", true)]
    [InlineData("mailto:help@school.example", true)]
    [InlineData("/reports", true)]
    public void RichTextLinksOnlyAllowSafeSchemesAndLocalPaths(string link, bool expected) =>
        Assert.Equal(expected, UserManualContent.SafeLink(link));

    [Theory]
    [InlineData("blank")]
    [InlineData("duplicate")]
    [InlineData("format")]
    [InlineData("link")]
    [InlineData("not-integer")]
    [InlineData("no-newline")]
    [InlineData("too-long")]
    public void ContentValidationRejectsInvalidDocuments(string scenario)
    {
        var chapters = UserManualContent.Defaults("en");
        switch (scenario)
        {
            case "blank": chapters[0].Content.Ops = [new() { Insert = "\n" }]; break;
            case "duplicate": chapters[1].Id = chapters[0].Id; break;
            case "format": chapters[0].Content.Ops[0].Attributes = new() { ["onerror"] = JsonSerializer.SerializeToElement("alert(1)") }; break;
            case "link": chapters[0].Content.Ops[0].Attributes = new() { ["link"] = JsonSerializer.SerializeToElement("javascript:alert(1)") }; break;
            case "not-integer": chapters[0].Content.Ops[0].Attributes = new() { ["header"] = JsonSerializer.SerializeToElement("1") }; break;
            case "no-newline": chapters[0].Content.Ops = [new() { Insert = "Hello" }]; break;
            case "too-long": chapters[0].Content.Ops = [new() { Insert = new string('a', 200001) + "\n" }]; break;
        }
        Assert.NotNull(UserManualContent.Validate(new() { Chapters = chapters }));
    }
}

public sealed partial class MySqlResilienceTests
{
    [MySqlFact]
    public async Task UserManualApiEnforcesEditorRolesAndPersistsLanguagesSeparately()
    {
        await using var test = await TestDatabase.CreateAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddScoped(_ => test.Open());
        builder.Services.AddControllers().AddApplicationPart(typeof(UserManualController).Assembly);
        builder.Services.AddAuthentication("manual-test").AddScheme<AuthenticationSchemeOptions, ManualTestAuth>("manual-test", _ => { });
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var client = app.GetTestClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/user-manual/en")).StatusCode);

        var initial = UserManualContent.Defaults("en");
        var change = new UpdateUserManualDto { Chapters = initial };
        foreach (var role in new[] { "Teacher", "Principal", "Student" })
        {
            client.DefaultRequestHeaders.Remove("X-Test-Role");
            client.DefaultRequestHeaders.Add("X-Test-Role", role);
            var guide = await client.GetFromJsonAsync<UserManualDto>("/api/user-manual/en");
            Assert.False(guide!.CanEdit);
            Assert.Equal(20, guide.Chapters.Count);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/user-manual/en", change)).StatusCode);
        }
        client.DefaultRequestHeaders.Remove("X-Test-Role");
        client.DefaultRequestHeaders.Add("X-Test-Role", "SchoolAdministration");
        initial[0].Title = "School-specific welcome";
        var save = await client.PutAsJsonAsync("/api/user-manual/en", change);
        save.EnsureSuccessStatusCode();
        var saved = await save.Content.ReadFromJsonAsync<UserManualDto>();
        Assert.True(saved!.CanEdit);
        Assert.Equal(1, saved.Revision);
        Assert.NotNull(saved.UpdatedAtUtc);
        Assert.Equal("Guide editor", saved.UpdatedBy);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync("/api/user-manual/en", change)).StatusCode);
        Assert.Equal("School-specific welcome", (await client.GetFromJsonAsync<UserManualDto>("/api/user-manual/en"))!.Chapters[0].Title);
        Assert.Equal(0, (await client.GetFromJsonAsync<UserManualDto>("/api/user-manual/vi"))!.Revision);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/user-manual/fr")).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Test-Role");
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");
        change.Revision = 1;
        change.Chapters[0].Content.Ops[0].Attributes = new() { ["link"] = JsonSerializer.SerializeToElement("javascript:alert(1)") };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/user-manual/en", change)).StatusCode);
        change.Chapters[0].Content.Ops[0].Attributes = null;
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/user-manual/en", change)).StatusCode);
    }

    [MySqlFact]
    public async Task UserManualMigrationCanResumeWithoutReplacingSchoolEdits()
    {
        await using var test = await TestDatabase.CreateAsync(migrate: true);
        await using var db = test.Open();
        Assert.Equal(2, await db.UserManuals.CountAsync());
        await db.Database.ExecuteSqlRawAsync("UPDATE `UserManuals` SET `Revision` = 4 WHERE `Language` = 'en'");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM `__EFMigrationsHistory` WHERE `MigrationId` = '20261207164620_AddEditableUserManual'");
        await db.MigrateWithRecoveryAsync();
        Assert.Equal(2, await db.UserManuals.CountAsync());
        Assert.Equal(4, (await db.UserManuals.AsNoTracking().SingleAsync(row => row.Language == "en")).Revision);
    }

    private sealed class ManualTestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role = Request.Headers["X-Test-Role"].FirstOrDefault();
            if (role is null) return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new(ClaimTypes.Name, "Guide editor"), new(ClaimTypes.Role, role)], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
