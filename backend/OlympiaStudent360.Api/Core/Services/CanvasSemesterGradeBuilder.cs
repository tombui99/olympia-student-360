using System.Text.Json;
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
        {
            await existing.ExecuteDeleteAsync(ct);
            await db.CanvasGradebookDetails.ExecuteDeleteAsync(ct);
            await db.CanvasGradebookTotals.ExecuteDeleteAsync(ct);
        }
        else
        {
            if (changed.Length == 0) return;
            foreach (var idsToClear in changed.Chunk(256))
            {
                await existing.WhereMatchesAnyValue(g => g.CanvasCourseId, idsToClear).ExecuteDeleteAsync(ct);
                await db.CanvasGradebookDetails.WhereMatchesAnyValue(g => g.CanvasCourseId, idsToClear).ExecuteDeleteAsync(ct);
                await db.CanvasGradebookTotals.WhereMatchesAnyValue(g => g.CanvasCourseId, idsToClear).ExecuteDeleteAsync(ct);
            }
        }

        var directory = await db.CanvasCourses.AsNoTracking()
            .Select(c => new { c.CanvasCourseId, c.EnrollmentTermName }).ToDictionaryAsync(
                c => c.CanvasCourseId, c => c.EnrollmentTermName, ct);
        var ids = changed ?? directory.Keys.Order().ToArray();
        // Bound memory during an initial backfill. A removed course has already been cleared.
        foreach (var batch in ids.Where(directory.ContainsKey).Chunk(16))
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

            var details = new List<CanvasGradebookDetail>();
            var totals = new Dictionary<(int Student, long Course, string Year, string Term), CanvasGradebookTotal>();
            var points = new Dictionary<CanvasSemesterGrade, Dictionary<string, GroupPoints>>();
            var rules = new Dictionary<long, CanvasGroupRules>();
            var candidates = new Dictionary<(CanvasSemesterGrade Row, string Category, long Group), List<CanvasGroupRules.Mark>>();
            var work = db.CanvasSubmissions.AsNoTracking()
                .Where(s => s.StudentProfileId != null && s.Assignment != null && s.Assignment.Published)
                .WhereMatchesAnyValue(s => s.CanvasCourseId, batch)
                .Select(s => new
                {
                    s.Id, s.CanvasSubmissionId, s.CanvasAssignmentId, s.CanvasCourseId, s.SubmittedAt,
                    s.WorkflowState, s.Missing, s.Late, s.Grade, s.Excused,
                    s.Assignment!.AssignmentGroupId, s.Assignment!.AssignmentGroupRules,
                    Student = s.StudentProfileId!.Value, Group = s.Assignment!.AssignmentGroupName,
                    Due = s.CachedDueDate ?? s.Assignment!.DueAt,
                    Possible = s.Assignment!.PointsPossible, s.Assignment!.OmitFromFinalGrade,
                    // A student can resubmit after a grade was recorded. Canvas retains the
                    // previous numeric mark until the teacher replaces or clears it.
                    Score = s.Excused != true && (s.WorkflowState == "graded" ||
                        s.WorkflowState == "submitted" && s.GradedAt != null) ? s.Score : null
                });
            var groups = new Dictionary<string, string?>();
            var skippedGroups = new HashSet<long>();
            await foreach (var mark in work.AsAsyncEnumerable().WithCancellation(ct))
            {
                if (!directory.TryGetValue(mark.CanvasCourseId, out var label)) continue;
                var year = DashboardPeriodNormalizer.AcademicYear(label ?? "", mark.Due);
                if (!DashboardPeriodNormalizer.IsAcademicYear(year)) continue;
                var group = mark.Group ?? "";
                if (!groups.TryGetValue(group, out var category))
                    groups[group] = category = CanvasReportFilters.AssessmentForGroup(group)
                        ?? CanvasReportFilters.CategoryForGroup(group);
                if (category == null && mark.Score.HasValue) skippedGroups.Add(mark.CanvasAssignmentId);
                var term = TermFor(year, group, mark.Due);
                if (term == "YR" && mark.Due == null)
                {
                    var courseTerm = DashboardPeriodNormalizer.Term(label ?? "");
                    if (courseTerm is "hk1" or "hk2") term = courseTerm;
                }
                var detail = new CanvasGradebookDetail
                {
                    SubmissionKey = mark.Id, CanvasSubmissionId = mark.CanvasSubmissionId,
                    StudentProfileId = mark.Student, CanvasCourseId = mark.CanvasCourseId,
                    CanvasAssignmentId = mark.CanvasAssignmentId, AcademicYear = year, Term = term,
                    Category = category, DueAt = mark.Due, SubmittedAt = mark.SubmittedAt,
                    Score = mark.Score, PointsPossible = mark.Possible, Grade = mark.Grade,
                    WorkflowState = mark.WorkflowState, Missing = mark.Missing, Late = mark.Late,
                    Excused = mark.Excused == true,
                    Submitted = mark.SubmittedAt != null || mark.WorkflowState is "submitted" or "graded" or "pending_review"
                };
                details.Add(detail);
                var key = (mark.Student, mark.CanvasCourseId, year, term);
                if (!totals.TryGetValue(key, out var total))
                    totals[key] = total = new CanvasGradebookTotal
                    {
                        StudentProfileId = mark.Student, CanvasCourseId = mark.CanvasCourseId,
                        AcademicYear = year, Term = term
                    };
                total.Total++;
                if (detail.Excused) { total.Excused++; continue; }
                if (detail.Submitted) total.Submitted++;
                if (detail.Missing) total.Missing++;
                if (detail.Late) total.Late++;

                if (term == "YR" || category is null or "GPA" || mark.OmitFromFinalGrade) continue;
                var row = Get(mark.Student, mark.CanvasCourseId, year, term);
                row.HasAssessment = true;
                if (mark.Score == null || mark.Possible is null or < 0) continue;
                if (!points.TryGetValue(row, out var buckets)) points[row] = buckets = new();
                if (!buckets.TryGetValue(category, out var bucket)) buckets[category] = bucket = new();
                var entry = new CanvasGroupRules.Mark(mark.CanvasAssignmentId, (decimal)mark.Score.Value, (decimal)mark.Possible.Value);
                if (mark.AssignmentGroupId is long groupId && mark.AssignmentGroupRules != null)
                {
                    if (!rules.ContainsKey(groupId))
                        rules[groupId] = JsonSerializer.Deserialize<CanvasGroupRules>(mark.AssignmentGroupRules)!;
                    var groupKey = (row, category, groupId);
                    if (!candidates.TryGetValue(groupKey, out var items)) candidates[groupKey] = items = new();
                    items.Add(entry);
                }
                else bucket.Add(entry);
            }
            if (skippedGroups.Count > 0)
                Console.WriteLine($"Canvas gradebook: {skippedGroups.Count} graded assignments with no mapped coefficient " +
                    $"in course batch {batch[0]}–{batch[^1]}. Available in assignment detail only.");
            // Apply rules per Canvas group and student before merging equivalent coefficients.
            foreach (var (key, items) in candidates)
            {
                var bucket = points[key.Row][key.Category];
                foreach (var item in rules[key.Group].Counted(items)) bucket.Add(item);
            }
            await MySqlRowBatchWriter.InsertAsync(db, details, ct);
            await MySqlRowBatchWriter.InsertAsync(db, totals.Values, ct);
            foreach (var (row, buckets) in points)
            {
                // Keep the existing scalar columns readable during an App Runner rolling upgrade.
                if (buckets.TryGetValue("HS2", out var mid) && mid.Possible > 0)
                {
                    row.Hs2Sum = mid.Earned * 10 / mid.Possible;
                    row.Hs2Count = 1;
                }
                if (buckets.TryGetValue("HS3", out var final) && final.Possible > 0)
                {
                    row.Hs3Sum = final.Earned * 10 / final.Possible;
                    row.Hs3Count = 1;
                }
                row.AssessmentPoints = JsonSerializer.Serialize(buckets);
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

    private string TermFor(string year, string group, DateTime? due)
    {
        // A semester-prefixed Canvas column owns the grade even for an undated or rescheduled test.
        var label = DashboardPeriodNormalizer.Term(group);
        if (label is "hk1" or "hk2") return label;
        if (!due.HasValue) return "YR";
        foreach (var term in new[] { "hk1", "hk2" })
        {
            if (!_periods.TryGetValue((year, term), out var period))
            {
                var (start, end) = DashboardPeriodNormalizer.PeriodRange(year, term);
                period = new CanvasReportingPeriod(year, term, start, end);
                _periods.Add((year, term), period);
            }
            if (due.Value >= period.Start && due.Value < period.End) return term;
        }
        return "YR";
    }

    internal sealed class GroupPoints
    {
        public decimal Earned { get; set; }
        public decimal Possible { get; set; }
        internal void Add(CanvasGroupRules.Mark mark)
        {
            Earned += mark.Earned;
            Possible += mark.Possible;
        }

        public double? Mark() => Possible > 0
            ? (double)Math.Round(Earned * 10m / Possible, 1, MidpointRounding.AwayFromZero)
            : null;
    }
}
