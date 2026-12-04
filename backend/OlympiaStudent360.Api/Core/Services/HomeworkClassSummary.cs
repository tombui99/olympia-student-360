using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Controllers;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Core.Services;

public sealed record HomeworkSummarySubject(long Id, string Name);
public sealed record HomeworkSummaryCell(long SubjectId, int Students, int ScoredStudents, int AchievedStudents, double? Rate);
public sealed record HomeworkSummaryClass(string? Grade, string? Homeroom, List<HomeworkSummaryCell> Cells);

public static class HomeworkClassSummary
{
    public static async Task<(List<HomeworkSummarySubject> Subjects, List<HomeworkSummaryClass> Classes)> BuildAsync(
        AppDbContext db, UserAccessService access, IQueryable<CanvasDashboardMetricAggregate> facts,
        LearningReportQuery request, CancellationToken token)
    {
        var courseIds = await facts.Select(fact => fact.CanvasCourseId).Distinct().ToListAsync(token);
        var subjects = await CanvasReportFilters.VisibleSubaccounts(db, courseIds, token);
        // With no subject selection, put the four requested core subjects side by side.
        // Explicit selections can compare any of the school's available subjects.
        if (request.SubaccountIds.Count == 0)
        {
            var resolver = new TranscriptSubjectResolver(Microsoft.Extensions.Options.Options.Create(new TranscriptSubjectOptions()));
            var core = subjects.Where(subject => new[] { "math", "literature", "science", "english", "academic-english" }
                .Contains(resolver.Resolve(0, null, null, subject.Name).Code)).ToList();
            subjects = core;
        }
        var scores = await facts.Where(fact => fact.MetricKey == CanvasDashboardAggregateService.SubmissionScoreAverage)
            .GroupBy(fact => new { fact.StudentProfileId, fact.Course.CanvasAccountId })
            .Select(group => new { group.Key.StudentProfileId, group.Key.CanvasAccountId,
                Sum = group.Sum(fact => fact.ValueSum), Count = group.Sum(fact => fact.SampleCount) }).ToListAsync(token);
        var roster = await access.ApplyStudentScope(db.CanvasEnrollments.AsNoTracking(), row => row.Student)
            .Where(row => row.Student != null && row.StudentProfileId != null && row.Type == "StudentEnrollment")
            .WhereMatchesAnyValue(row => row.CanvasCourseId, courseIds)
            .Select(row => new { StudentId = row.StudentProfileId!.Value, row.Course!.CanvasAccountId,
                row.Student!.Homeroom, Grade = row.Student.GradeLevel ?? row.Student.CanvasGradeLevel })
            .Distinct().ToListAsync(token);
        var scoresByStudent = scores.ToDictionary(row => (row.StudentProfileId, row.CanvasAccountId));
        var classes = roster.GroupBy(row => new { row.Grade, row.Homeroom })
            .OrderBy(group => int.TryParse(group.Key.Grade, out var grade) ? grade : 99).ThenBy(group => group.Key.Homeroom)
            .Select(group => new HomeworkSummaryClass(group.Key.Grade, group.Key.Homeroom, subjects.Select(subject =>
            {
                var students = group.Where(row => row.CanvasAccountId.HasValue && subject.AccountIds.Contains(row.CanvasAccountId.Value))
                    .GroupBy(row => row.StudentId).Select(student =>
                    {
                        // Sum sufficient statistics across the subject's grade-specific course accounts.
                        var scoreSum = student.Sum(row => scoresByStudent.GetValueOrDefault((row.StudentId, row.CanvasAccountId))?.Sum ?? 0);
                        var scoreCount = student.Sum(row => scoresByStudent.GetValueOrDefault((row.StudentId, row.CanvasAccountId))?.Count ?? 0);
                        return (Count: scoreCount, Achieved: scoreCount > 0 && scoreSum >= request.MinScore * scoreCount);
                    }).ToList();
                return new HomeworkSummaryCell(subject.Id, students.Count, students.Count(row => row.Count > 0),
                    students.Count(row => row.Achieved), students.Count == 0 ? null : Math.Round(students.Count(row => row.Achieved) * 100.0 / students.Count, 1));
            }).ToList())).Where(row => row.Cells.Any(cell => cell.Students > 0)).ToList();
        return (subjects.Select(subject => new HomeworkSummarySubject(subject.Id, subject.Name)).ToList(), classes);
    }
}
