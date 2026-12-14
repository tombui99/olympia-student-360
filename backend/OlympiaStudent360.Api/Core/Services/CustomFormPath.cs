using System.Text.Json;
using OlympiaStudent360.Api.Core.DTOs;

namespace OlympiaStudent360.Api.Core.Services;

internal static class CustomFormPath
{
    internal sealed record SectionPath(List<FormQuestionDto> Questions, string? NextSectionId, bool Pending);

    internal static SectionPath TraceSection(FormSectionDto section, Dictionary<string, JsonElement> answers)
    {
        var questions = new List<FormQuestionDto>();
        string? nextSection = null;
        for (var index = 0; index < section.Questions.Count; index++)
        {
            var question = section.Questions[index];
            questions.Add(question);
            if (question.Type is not ("multipleChoice" or "dropdown")) continue;
            var immediate = question.BranchingMode == "immediate" || question.Branches.Any(b => b.TargetQuestionId != null);
            var answer = answers.TryGetValue(question.Id, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            if (immediate && question.Required && (answer == null || !question.Options.Contains(answer)))
                return new(questions, nextSection, true);
            var branch = question.Branches.FirstOrDefault(b => b.Value == answer);
            if (branch?.TargetSectionId is { Length: > 0 } sectionId)
            {
                nextSection = sectionId;
                if (immediate) break;
            }
            if (branch?.TargetQuestionId is { Length: > 0 } questionId)
            {
                var target = section.Questions.FindIndex(q => q.Id == questionId);
                if (target <= index) return new(questions, nextSection, true);
                index = target - 1;
            }
        }
        return new(questions, nextSection, false);
    }

    internal static List<FormQuestionDto> ReachableQuestions(CustomFormDefinitionDto definition, Dictionary<string, JsonElement> answers)
    {
        var questions = new List<FormQuestionDto>();
        var visited = new HashSet<int>();
        var index = 0;
        while (index >= 0 && index < definition.Sections.Count && visited.Add(index))
        {
            var path = TraceSection(definition.Sections[index], answers);
            questions.AddRange(path.Questions);
            if (path.Pending || path.NextSectionId == "__submit") break;
            index = path.NextSectionId != null
                ? definition.Sections.FindIndex(s => s.Id == path.NextSectionId) : index + 1;
        }
        return questions;
    }

    internal static string? ValidateBranches(CustomFormDefinitionDto definition)
    {
        for (var sectionIndex = 0; sectionIndex < definition.Sections.Count; sectionIndex++)
        {
            var section = definition.Sections[sectionIndex];
            for (var questionIndex = 0; questionIndex < section.Questions.Count; questionIndex++)
            {
                var question = section.Questions[questionIndex];
                if (question.BranchingMode is not (null or "immediate" or "section")) return "Invalid branching mode.";
                if (question.Branches.Count == 0) continue;
                if (question.Type is not ("multipleChoice" or "dropdown")) return "Only single-choice questions can branch.";
                if (question.Branches.Select(b => b.Value).Distinct().Count() != question.Branches.Count)
                    return "Each answer can have only one branch.";
                foreach (var branch in question.Branches)
                {
                    if (!question.Options.Contains(branch.Value)) return "A branch refers to a missing answer option.";
                    var toQuestion = !string.IsNullOrWhiteSpace(branch.TargetQuestionId);
                    var toSection = !string.IsNullOrWhiteSpace(branch.TargetSectionId);
                    if (toQuestion == toSection) return "Each branch needs exactly one destination.";
                    if (toQuestion && section.Questions.FindIndex(q => q.Id == branch.TargetQuestionId) <= questionIndex)
                        return "A branch must point to a later question in the same section.";
                    if (toSection && branch.TargetSectionId != "__submit" &&
                        definition.Sections.FindIndex(s => s.Id == branch.TargetSectionId) <= sectionIndex)
                        return "A branch must point to a later section.";
                }
            }
        }
        return null;
    }
}
