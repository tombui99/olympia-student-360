using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Entities;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed partial class MySqlResilienceTests
{
    private static CustomForm StudentLookupForm() => new()
    {
        Title = "Student lookup test", DefinitionJson = "{}",
        CreatedByUserId = "form-admin", CreatedByName = "Form administrator"
    };

    [MySqlTheory]
    [InlineData("OS009999-99")]
    [InlineData("  os009999-99  ")]
    [InlineData("student.test")]
    [InlineData("  STUDENT.TEST  ")]
    public async Task CustomFormVerificationAcceptsSisCodeAndLegacyUsername(string input)
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var form = StudentLookupForm();
        var student = new StudentProfile
        {
            SISStudentCode = "OS009999-99", SISUserId = "student.test", FullName = "Test student",
            SISIsActive = true, GradeLevel = "8", Homeroom = "8A"
        };
        db.CustomForms.Add(form);
        db.StudentProfiles.Add(student);
        await db.SaveChangesAsync();

        var controller = new PublicCustomFormsController(db);
        var verified = SubjectResult(await controller.Verify(form.PublicId, new() { StudentId = input }));

        Assert.Equal(student.Id, verified.StudentProfileId);
        Assert.Equal(student.SISStudentCode, verified.StudentId);
        Assert.Equal(student.FullName, verified.StudentName);
        Assert.Equal("8", verified.GradeLevel);
        Assert.Equal("8A", verified.Homeroom);
        var session = await db.CustomFormAccessSessions.SingleAsync();
        Assert.Equal(student.Id, session.StudentProfileId);
        Assert.Equal(form.Id, session.CustomFormId);
        Assert.True(session.ExpiresAt > DateTime.UtcNow);
    }

    [MySqlFact]
    public async Task CustomFormVerificationPrefersSisCodeOverAnotherStudentsUsername()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var form = StudentLookupForm();
        db.CustomForms.Add(form);
        db.StudentProfiles.Add(new() { SISUserId = "OS009999-99", FullName = "Username match", SISIsActive = true });
        var codeOwner = new StudentProfile
        {
            SISStudentCode = "OS009999-99", SISUserId = "code.owner", FullName = "Code match", SISIsActive = true
        };
        db.StudentProfiles.Add(codeOwner);
        await db.SaveChangesAsync();

        var verified = SubjectResult(await new PublicCustomFormsController(db)
            .Verify(form.PublicId, new() { StudentId = "OS009999-99" }));
        Assert.Equal(codeOwner.Id, verified.StudentProfileId);
    }

    [MySqlTheory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("OS009999")]
    [InlineData("unknown")]
    [InlineData("OS-INACTIVE")]
    [InlineData("inactive.student")]
    [InlineData("OS-DELETED")]
    [InlineData("deleted.student")]
    public async Task CustomFormVerificationRejectsInvalidOrNonRosterStudents(string? input)
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var form = StudentLookupForm();
        db.CustomForms.Add(form);
        db.StudentProfiles.AddRange(
            new() { SISStudentCode = "OS009999-99", SISUserId = "active.student", FullName = "Active", SISIsActive = true },
            new() { SISStudentCode = "OS-INACTIVE", SISUserId = "inactive.student", FullName = "Inactive", SISIsActive = false },
            new() { SISStudentCode = "OS-DELETED", SISUserId = "deleted.student", FullName = "Deleted", SISIsActive = true, SISIsDeleted = true });
        await db.SaveChangesAsync();

        var result = await new PublicCustomFormsController(db).Verify(form.PublicId, new() { StudentId = input });

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Empty(await db.CustomFormAccessSessions.ToListAsync());
    }

    [MySqlTheory]
    [InlineData("student-email")]
    [InlineData("parent-email")]
    [InlineData("parent-phone")]
    public async Task CustomFormContactLookupReturnsVerifiableSisCodesWithLegacyFallback(string contact)
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var form = StudentLookupForm();
        db.CustomForms.Add(form);
        foreach (var code in new string?[] { "OS009999-99", null })
        {
            var student = new StudentProfile
            {
                SISStudentCode = code, SISUserId = code == null ? "legacy.student" : "coded.student",
                FullName = code == null ? "Legacy student" : "Coded student", Email = "student@example.test",
                SISIsActive = true, CanvasGradeLevel = "8"
            };
            student.Parents.Add(new()
            {
                SISUserId = student.SISUserId, FullName = "Test parent",
                Email = "parent@example.test", PhoneNumber = "+84 (90) 123-4567"
            });
            db.StudentProfiles.Add(student);
        }
        await db.SaveChangesAsync();
        var controller = new PublicCustomFormsController(db);
        var lookup = contact switch
        {
            "student-email" => new LookupFormStudentDto { Email = " STUDENT@example.test " },
            "parent-email" => new LookupFormStudentDto { Email = " PARENT@example.test " },
            _ => new LookupFormStudentDto { Phone = "+84 90 123 4567" }
        };

        var lookupResult = await controller.LookupStudents(form.PublicId, lookup);
        var candidates = Assert.IsAssignableFrom<IEnumerable<FormStudentCandidateDto>>(
            Assert.IsType<OkObjectResult>(lookupResult.Result).Value).ToList();

        Assert.Equal(new[] { "OS009999-99", "legacy.student" }, candidates.Select(candidate => candidate.StudentId));
        foreach (var candidate in candidates)
        {
            var verified = SubjectResult(await controller.Verify(form.PublicId, new() { StudentId = candidate.StudentId }));
            Assert.Equal(candidate.StudentId, verified.StudentId);
            Assert.Equal(candidate.StudentName, verified.StudentName);
            Assert.Equal("8", verified.GradeLevel);
        }
    }

    [MySqlFact]
    public async Task CustomFormSisCodeSubmissionKeepsResponseIdentityAndDuplicateProtection()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var form = StudentLookupForm();
        form.AllowMultipleSubmissions = false;
        var student = new StudentProfile
        {
            SISStudentCode = "OS009999-99", SISUserId = "student.test", FullName = "Test student", SISIsActive = true
        };
        db.CustomForms.Add(form);
        db.StudentProfiles.Add(student);
        await db.SaveChangesAsync();
        var controller = new PublicCustomFormsController(db);
        var verified = SubjectResult(await controller.Verify(form.PublicId, new() { StudentId = student.SISStudentCode }));

        Assert.IsType<OkObjectResult>(await controller.Submit(form.PublicId, new() { AccessToken = verified.AccessToken }));
        Assert.Equal(student.Id, (await db.CustomFormResponses.SingleAsync()).StudentProfileId);
        foreach (var id in new[] { student.SISStudentCode, student.SISUserId })
            Assert.IsType<ConflictObjectResult>((await controller.Verify(form.PublicId, new() { StudentId = id })).Result);

        var (access, _) = ReviewAccess(db, new("form-admin", "Admin", new HashSet<string>(), [], []));
        var admin = new CustomFormsController(db, access);
        var response = Assert.Single(SubjectResult(await admin.Responses(form.Id)).Items);
        Assert.Equal(student.SISStudentCode, response.StudentId);
        Assert.Equal(student.SISStudentCode, SubjectResult(await admin.ResponseDetail(form.Id, response.Id)).StudentId);
        var export = Assert.IsType<FileContentResult>(await admin.Export(form.Id));
        using var stream = new MemoryStream(export.FileContents);
        using var workbook = SpreadsheetDocument.Open(stream, false);
        var row = workbook.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Row>().Skip(1).Single();
        Assert.Equal(student.SISStudentCode, row.Elements<Cell>().ElementAt(1).InnerText);
    }
}
