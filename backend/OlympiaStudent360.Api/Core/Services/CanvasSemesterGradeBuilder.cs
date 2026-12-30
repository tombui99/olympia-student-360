using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Core.Services;

/// <summary>
/// Runs inside the Canvas report publication transaction. Retain course boundaries for access
/// control and unrounded totals for subjects spanning more than one Canvas course.
/// </summary>
internal sealed class CanvasSemesterGradeBuilder(AppDbContext db, List<CanvasReportingPeriod> periods)
{
    private readonly Dictionary<(string Year, string Term), CanvasReportingPeriod> _periods =
        periods.ToDictionary(p => (p.AcademicYear, p.Term));

    internal async Task RefreshAsync(long[]? changed, CancellationToken ct)
    {
        if (db.RestrictAcademicSubjects || db.RestrictAcademicSchoolLevels)
            throw new InvalidOperationException("Semester publication requires an unrestricted importer.");
        var existing = db.CanvasSemesterGrades;
        if (changed == null)
            await existing.ExecuteDeleteAsync(ct);
        else
        {
            if (changed.Length == 0) return;
            foreach (var idsToClear in changed.Chunk(256))
                await existing.WhereMatchesAnyValue(g => g.CanvasCourseId, idsToClear).ExecuteDeleteAsync(ct);
        }

        var directory = await db.CanvasCourses.AsNoTracking()
            .Select(c => new { c.CanvasCourseId, c.EnrollmentTermName }).ToDictionaryAsync(
                c => c.CanvasCourseId, c => c.EnrollmentTermName, ct);
        var ids = changed ?? directory.Keys.Order().ToArray();
        var assignments = db.CanvasAssignments.AsNoTracking().Where(a => a.Published);
        if (changed is { Length: <= 256 })
            assignments = assignments.WhereMatchesAnyValue(a => a.CanvasCourseId, changed);
        var categories = (await assignments
            .Select(a => a.AssignmentGroupName).Distinct().ToListAsync(ct)).OfType<string>()
            .Where(name => CanvasReportFilters.CategoryForGroup(name) is "HS2" or "HS3").ToList();

        // Bound memory during an initial backfill. A removed course has already been cleared.
        foreach (var batch in ids.Where(directory.ContainsKey).Chunk(64))
        {
            var rows = new Dictionary<(int Student, long Course, string Year, string Term), CanvasSemesterGrade>();
            CanvasSemesterGrade Get(int student, long course, string year, string term)
            {
                var key = (student, course, year, term);
                if (!rows.TryGetValue(key, out var row))
                    rows[key] = row = new CanvasSemesterGrade
                    {
                        StudentProfileId = student, CanvasCourseId = course, AcademicYear = year, Term = term
                    };
                return row;
            }

            var work = db.CanvasSubmissions.AsNoTracking()
                .Where(s => s.StudentProfileId != null && s.Assignment != null && s.Assignment.Published)
                .WhereMatchesAnyValue(s => s.Assignment!.CanvasCourseId, batch)
                .WhereMatchesAny(s => s.Assignment!.AssignmentGroupName, categories)
                .Select(s => new
                {
                    Student = s.StudentProfileId!.Value, CanvasCourseId = s.Assignment!.CanvasCourseId,
                    Group = s.Assignment!.AssignmentGroupName!,
                    Due = s.CachedDueDate ?? s.Assignment!.DueAt,
                    Possible = s.Assignment!.PointsPossible,
                    Score = s.Excused != true && s.WorkflowState == "graded" ? s.Score : null
                });
            await foreach (var mark in work.AsAsyncEnumerable().WithCancellation(ct))
            {
                if (!directory.TryGetValue(mark.CanvasCourseId, out var label)) continue;
                var year = mark.Due.HasValue ? DashboardPeriodNormalizer.AcademicYear(mark.Due.Value)
                    : DashboardPeriodNormalizer.AcademicYear(label ?? "");
                if (!DashboardPeriodNormalizer.IsAcademicYear(year)) continue;
                var category = CanvasReportFilters.CategoryForGroup(mark.Group);
                if (category is not ("HS2" or "HS3")) continue;
                foreach (var term in Terms(year, mark.Group, mark.Due))
                {
                    var row = Get(mark.Student, mark.CanvasCourseId, year, term);
                    row.HasAssessment = true;
                    var value = Normalize(mark.Score, mark.Possible);
                    if (value == null) continue;
                    if (category == "HS2")
                    {
                        row.Hs2Sum += value.Value;
                        row.Hs2Count++;
                    }
                    else
                    {
                        row.Hs3Sum += value.Value;
                        row.Hs3Count++;
                    }
                }
            }

            var scores = TranscriptMarks.EligibleScores(db.CanvasCourseScores.AsNoTracking())
                .Where(s => s.StudentProfileId != null)
                .WhereMatchesAnyValue(s => s.Enrollment!.CanvasCourseId, batch);
            var evidence = db.CanvasSubmissions.WhereMatchesAnyValue(s => s.CanvasCourseId, batch);
            var marks = await TranscriptMarks.CourseMarks(
                TranscriptMarks.WithAssessmentEvidence(scores, evidence), true, ct);
            foreach (var mark in marks)
            {
                var year = DashboardPeriodNormalizer.AcademicYear(mark.AcademicYear, mark.GradingPeriodEndDate);
                if (!DashboardPeriodNormalizer.IsAcademicYear(year)) continue;
                var term = TranscriptMarks.NormalizeTerm(mark.Term);
                // Other periods still participate in the school-year cohort, never in a semester mean.
                if (term is not ("hk1" or "hk2")) term = "YR";
                var row = Get(mark.StudentProfileId!.Value, mark.CanvasCourseId, year, term);
                row.HasCourseMark = true;
                if (mark.Average == null || mark.RecordCount <= 0) continue;
                row.TranscriptSum += mark.Average.Value * mark.RecordCount;
                row.TranscriptCount += mark.RecordCount;
            }
            await MySqlRowBatchWriter.InsertAsync(db, rows.Values, ct);
        }
    }

    private IEnumerable<string> Terms(string year, string group, DateTime? due)
    {
        if (!due.HasValue)
        {
            var label = DashboardPeriodNormalizer.Term(group);
            if (label is "hk1" or "hk2") yield return label;
            yield break;
        }
        foreach (var term in new[] { "hk1", "hk2" })
        {
            if (!_periods.TryGetValue((year, term), out var period))
            {
                var (start, end) = DashboardPeriodNormalizer.PeriodRange(year, term);
                period = new CanvasReportingPeriod(year, term, start, end);
                _periods.Add((year, term), period);
            }
            if (due.Value >= period.Start && due.Value < period.End) yield return term;
        }
    }

    internal static decimal? Normalize(double? score, double? possible) =>
        score == null || possible is null or <= 0 ? null : (decimal)score.Value * 10m / (decimal)possible.Value;
}
