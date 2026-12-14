using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Migrations;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed class CustomFormBranchingTests
{
    internal static CustomFormDefinitionDto Reference() =>
        CustomFormsController.Definition(MatchStudentHealthFormToSchoolReference.DefinitionJson);

    internal static Dictionary<string, JsonElement> Answers(bool changed = true, bool allergies = false, bool activity = false, bool meals = false) => new()
    {
        ["health_school_level"] = JsonSerializer.SerializeToElement("Mầm non /Kindergarten"),
        ["health_date_of_birth"] = JsonSerializer.SerializeToElement("2015-01-01"),
        ["health_gender"] = JsonSerializer.SerializeToElement("Nam / Male"),
        ["health_changed"] = JsonSerializer.SerializeToElement(Reference().Sections[1].Questions[0].Options[changed ? 1 : 0]),
        ["health_allergies"] = JsonSerializer.SerializeToElement(allergies ? "Có/ Yes" : "Không/ No"),
        ["health_activity"] = JsonSerializer.SerializeToElement(activity ? "Có/ Yes" : "Không/ No"),
        ["health_meals"] = JsonSerializer.SerializeToElement(meals ? "Có/ Yes" : "Không/ No")
    };

    [Fact]
    public void ReferenceContainsAllSchoolFieldsExceptNameAndClass()
    {
        var definition = Reference();
        var questions = definition.Sections.SelectMany(s => s.Questions).ToList();
        Assert.Equal(11, questions.Count);
        Assert.Equal(7, questions.Count(q => q.Required));
        Assert.Null(CustomFormPath.ValidateBranches(definition));
        Assert.All(questions.Where(q => q.Id.EndsWith("_detail") || q.Id == "health_other"),
            q => { Assert.False(q.Required); Assert.Equal("shortText", q.Type); });
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void HealthPathsMatchAllCombinations(bool allergies, bool activity, bool meals)
    {
        var definition = Reference();
        var answers = Answers(allergies: allergies, activity: activity, meals: meals);
        var ids = CustomFormPath.ReachableQuestions(definition, answers).Select(q => q.Id).ToHashSet();
        Assert.Equal(allergies, ids.Contains("health_allergies_detail"));
        Assert.Equal(activity, ids.Contains("health_activity_detail"));
        Assert.Equal(meals, ids.Contains("health_meals_detail"));
        Assert.Contains("health_other", ids);
        Assert.Null(PublicCustomFormsController.ValidateAnswers(definition, answers));
    }

    [Fact]
    public void NoChangePathIgnoresHiddenRequiredAnswersAndDiscardsHiddenData()
    {
        var answers = Answers(changed: false);
        answers["health_allergies_detail"] = JsonSerializer.SerializeToElement("stale");
        Assert.Null(PublicCustomFormsController.ValidateAnswers(Reference(), answers));
        Assert.Equal(4, answers.Count);
        Assert.DoesNotContain("health_allergies_detail", answers.Keys);
    }

    [Fact]
    public void MissingBranchAnswerCannotBypassRequiredHealthQuestions()
    {
        var answers = Answers();
        answers.Remove("health_allergies");
        Assert.Contains("is required", PublicCustomFormsController.ValidateAnswers(Reference(), answers));
        Assert.DoesNotContain("health_activity", answers.Keys);
    }

    [Fact]
    public void InvalidBranchAnswerCannotBypassValidation()
    {
        var answers = Answers();
        answers["health_allergies"] = JsonSerializer.SerializeToElement("invalid");
        Assert.Contains("invalid option", PublicCustomFormsController.ValidateAnswers(Reference(), answers));
    }

    [Theory]
    [InlineData("self")]
    [InlineData("missing")]
    [InlineData("earlier")]
    [InlineData("cross-section")]
    public void QuestionRoutesMustPointForwardWithinTheSameSection(string kind)
    {
        var definition = Reference();
        var question = definition.Sections[1].Questions[1];
        question.Branches[0].TargetQuestionId = kind switch
        {
            "self" => question.Id,
            "earlier" => "health_changed",
            "cross-section" => "health_gender",
            _ => "not-a-question"
        };
        Assert.Contains("later question", CustomFormPath.ValidateBranches(definition));
    }

    [Fact]
    public void RejectsAmbiguousDestinationsAndDeletedAnswerOptions()
    {
        var definition = Reference();
        var question = definition.Sections[1].Questions[0];
        question.Branches[0].TargetQuestionId = "health_allergies";
        Assert.Contains("exactly one", CustomFormPath.ValidateBranches(definition));
        question.Branches[0].TargetQuestionId = null;
        question.Options.RemoveAt(0);
        Assert.Contains("missing answer", CustomFormPath.ValidateBranches(definition));
    }

    [Fact]
    public void LegacySectionBranchStillValidatesRemainingQuestionsInTheSection()
    {
        var definition = Reference();
        var section = definition.Sections[1];
        var gate = section.Questions[0];
        gate.BranchingMode = null;
        gate.Branches.RemoveAt(1);
        var required = section.Questions[1];
        required.Branches.Clear();
        required.BranchingMode = null;
        section.Questions = [gate, required];
        var answers = Answers(changed: false);
        answers.Remove(required.Id);
        Assert.Contains("is required", PublicCustomFormsController.ValidateAnswers(definition, answers));
    }

    [Theory]
    [InlineData("+84 (90) 123-4567")]
    [InlineData("0901234567")]
    [InlineData("0084901234567")]
    [InlineData("+84 0901234567")]
    public void VietnamesePhoneLookupMatchesDomesticAndInternationalStorage(string input) =>
        Assert.Equal(new[] { "0901234567", "84901234567" },
            PublicCustomFormsController.PhoneLookupValues(input).Order().ToArray());

    [Fact]
    public void InternationalPhoneLookupIsAnExactMatch() =>
        Assert.Equal(new[] { "12025550123" }, PublicCustomFormsController.PhoneLookupValues("+1 202 555 0123"));
}

public sealed partial class MySqlResilienceTests
{
    [MySqlTheory]
    [InlineData("+84 (90) 123-4567", "090 123 4567")]
    [InlineData("0901234567", "+84 90 123 4567")]
    public async Task CustomFormPhoneLookupMatchesBothSisStorageFormats(string stored, string input)
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var form = StudentLookupForm();
        var student = new StudentProfile
        {
            SISUserId = "phone.test", FullName = "Phone test", SISIsActive = true,
            PhoneNumber = stored
        };
        db.CustomForms.Add(form);
        db.StudentProfiles.Add(student);
        await db.SaveChangesAsync();
        var result = await new PublicCustomFormsController(db).LookupStudents(form.PublicId, new() { Phone = input });
        var candidates = Assert.IsAssignableFrom<IEnumerable<FormStudentCandidateDto>>(
            Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(student.SISUserId, Assert.Single(candidates).StudentId);
    }

    [MySqlTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HealthFormUpgradePreservesExistingQuestionIdsAndOnlyChangesTheRequestedForm(bool camelCase)
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = test.Open();
        var reference = CustomFormBranchingTests.Reference();
        var health = reference.Sections[1];
        foreach (var question in health.Questions) { question.Id = "existing_" + question.Id; question.Branches.Clear(); question.BranchingMode = null; }
        health.Questions.Reverse();
        var oldDefinition = new CustomFormDefinitionDto { Sections = [health] };
        var form = StudentLookupForm();
        form.Title = "PHIẾU CẬP NHẬT THÔNG TIN SỨC KHỎE HỌC SINH/ STUDENT HEALTH INFORMATION UPDATE FORM";
        form.PublicId = "dac338a8baf33c1f971c1326";
        form.DefinitionJson = JsonSerializer.Serialize(oldDefinition, camelCase ? new JsonSerializerOptions(JsonSerializerDefaults.Web) : new JsonSerializerOptions());
        var other = StudentLookupForm();
        db.CustomForms.AddRange(form, other);
        await db.SaveChangesAsync();
        var originalJson = form.DefinitionJson;
        Assert.Contains("20261214090000_MatchStudentHealthFormToSchoolReference", db.Database.GetMigrations());

        async Task ApplyUpgrade()
        {
            await db.Database.OpenConnectionAsync();
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = MatchStudentHealthFormToSchoolReference.UpgradeSql();
            await command.ExecuteNonQueryAsync();
        }

        await ApplyUpgrade();
        await db.Entry(form).ReloadAsync();
        await db.Entry(other).ReloadAsync();
        Assert.Equal("{}", other.DefinitionJson);
        Assert.NotEqual(originalJson, form.DefinitionJson);
        var updated = CustomFormsController.Definition(form.DefinitionJson);
        Assert.Equal(11, updated.Sections.Sum(s => s.Questions.Count));
        Assert.All(updated.Sections[1].Questions, q => Assert.StartsWith("existing_", q.Id));
        Assert.Null(CustomFormPath.ValidateBranches(updated));
        Assert.Equal("dac338a8baf33c1f971c1326", form.PublicId);

        var firstUpgrade = form.DefinitionJson;
        await ApplyUpgrade();
        await db.Entry(form).ReloadAsync();
        Assert.Equal(firstUpgrade, form.DefinitionJson);
    }
}
