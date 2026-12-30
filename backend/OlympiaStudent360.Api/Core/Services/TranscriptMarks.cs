using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Entities;

namespace OlympiaStudent360.Api.Core.Services;

internal static class TranscriptMarks
{
    internal static readonly JsonSerializerOptions RecordJsonOptions = new(JsonSerializerDefaults.Web);

    internal static TranscriptRecordDto ReadRecord(StudentTranscriptRecord? record)
    {
        if (record == null) return new();
        var value = JsonSerializer.Deserialize<TranscriptRecordDto>(record.RecordJson, RecordJsonOptions) ?? new();
        value.Revision = record.Revision;
        return value;
    }

    internal static IQueryable<CanvasCourseScore> ForAcademicYear(IQueryable<CanvasCourseScore> scores,
        IEnumerable<string?> labels, string academicYear)
    {
        var terms = labels.OfType<string>().Distinct().ToArray();
        var aliases = terms.Where(term => DashboardPeriodNormalizer.AcademicYear(term) == academicYear).Append(academicYear);
        var otherYears = terms.Where(term => DashboardPeriodNormalizer.IsAcademicYear(term) && DashboardPeriodNormalizer.AcademicYear(term) != academicYear);
        var (start, end) = DashboardPeriodNormalizer.AcademicYearRange(academicYear);
        return scores.WhereMatchesNone(score => score.Enrollment!.Course!.EnrollmentTermName, otherYears)
            .WhereMatchesAny(score => score.Enrollment!.Course!.EnrollmentTermName, aliases,
                score => score.GradingPeriodEndDate >= start && score.GradingPeriodEndDate < end);
    }

    internal sealed class CourseMark
    {
        public required string AcademicYear { get; init; }
        public int? StudentProfileId { get; init; }
        public DateTime? GradingPeriodEndDate { get; init; }
        public string? GradeLevel { get; init; }
        public DateTime? StartAt { get; init; }
        public DateTime? EndAt { get; init; }
        public long CanvasCourseId { get; init; }
        public string? SisCourseId { get; init; }
        public string? CourseCode { get; init; }
        public required string CourseName { get; init; }
        public required string Term { get; init; }
        public double? Average { get; init; }
        public int RecordCount { get; init; }
    }

    internal static string? StudentGrade(string? courseGrade, string? authoredGrade, string? cohortGrade)
    {
        if (int.TryParse(courseGrade, out var level) && level is >= 1 and <= 4) return null;
        return authoredGrade ?? cohortGrade ?? courseGrade;
    }

    internal static string? Cohort(IEnumerable<CourseMark> marks) =>
        TranscriptRules.CohortGrade(marks.DistinctBy(m => m.CanvasCourseId)
            .Select(m => TranscriptRules.HistoricalGrade(m.CourseName, m.CourseCode, m.GradeLevel)));

    internal static IQueryable<CanvasCourseScore> EligibleScores(IQueryable<CanvasCourseScore> scores) =>
        scores
            .Where(score =>
                (score.GradingPeriodStartDate == null || score.GradingPeriodStartDate <= DateTime.UtcNow) &&
                score.Enrollment!.Course!.EnrollmentTermName != null &&
                score.Enrollment.Course.EnrollmentTermName != "" &&
                score.Student != null &&
                (score.EnrollmentOverrideScore != null || score.GradesOverrideScore != null ||
                    score.CurrentScore != null || score.FinalScore != null));

    internal static IQueryable<CanvasCourseScore> WithAssessmentEvidence(
        IQueryable<CanvasCourseScore> scores, IQueryable<CanvasSubmission> submissions)
    {
        // Materialize one set of qualified IDs in SQL. An OR + correlated EXISTS makes MySQL
        // repeat a student-wide submission lookup for every score and for every aggregate query.
        var overridden = scores.Where(score => score.EnrollmentOverrideScore != null || score.GradesOverrideScore != null)
            .Select(score => score.Id);
        var graded = submissions.AsNoTracking().Where(submission => submission.StudentProfileId != null && submission.Score != null &&
            submission.Excused != true && submission.Assignment != null &&
            !submission.Assignment.OmitFromFinalGrade && submission.Assignment.PointsPossible > 0);
        var supported = from score in scores
            where score.EnrollmentOverrideScore == null && score.GradesOverrideScore == null
            join submission in graded on new { Student = score.StudentProfileId!.Value, Course = score.Enrollment!.CanvasCourseId }
                equals new { Student = submission.StudentProfileId!.Value, Course = submission.CanvasCourseId }
            where (score.GradingPeriodStartDate == null ||
                    (submission.Assignment!.DueAt ?? submission.CachedDueDate ?? submission.GradedAt) >= score.GradingPeriodStartDate) &&
                (score.GradingPeriodEndDate == null ||
                    (submission.Assignment!.DueAt ?? submission.CachedDueDate ?? submission.GradedAt) <= score.GradingPeriodEndDate)
            select score.Id;
        return scores.Join(overridden.Union(supported), score => score.Id, id => id, (score, _) => score);
    }

    internal static Task<List<CourseMark>> CourseMarks(IQueryable<CanvasCourseScore> scores,
        bool byStudent, CancellationToken cancellationToken) =>
        scores
            .GroupBy(score => new
            {
                AcademicYear = score.Enrollment!.Course!.EnrollmentTermName!,
                StudentProfileId = byStudent
                    ? score.StudentProfileId : null,
                score.GradingPeriodEndDate,
                GradeLevel = score.Enrollment!.Course!.CanvasGradeLevel,
                score.Enrollment.Course.StartAt,
                score.Enrollment.Course.EndAt,
                score.Enrollment.Course.CanvasCourseId,
                score.Enrollment.Course.SisCourseId,
                score.Enrollment.Course.CourseCode,
                CourseName = score.Enrollment.Course.Name ?? score.Enrollment.Course.CourseCode ?? "—",
                Term = score.GradingPeriodTitle ?? score.Enrollment.Course.EnrollmentTermName!
            })
            .Select(group => new CourseMark
            {
                AcademicYear = group.Key.AcademicYear,
                StudentProfileId = group.Key.StudentProfileId,
                GradingPeriodEndDate = group.Key.GradingPeriodEndDate,
                GradeLevel = group.Key.GradeLevel,
                StartAt = group.Key.StartAt,
                EndAt = group.Key.EndAt,
                CanvasCourseId = group.Key.CanvasCourseId,
                SisCourseId = group.Key.SisCourseId,
                CourseCode = group.Key.CourseCode,
                CourseName = group.Key.CourseName,
                Term = group.Key.Term,
                // Canvas current_score excludes ungraded assignments, while final_score treats
                // them as zero. For a live transcript, prefer the meaningful current result.
                Average = group.Average(score => score.EnrollmentOverrideScore ?? score.GradesOverrideScore ??
                    score.CurrentScore ?? (score.FinalScore == 0 && score.CurrentGrade == null &&
                        score.FinalGrade == null ? null : score.FinalScore)),
                RecordCount = group.Count(score => score.EnrollmentOverrideScore != null ||
                    score.GradesOverrideScore != null || score.CurrentScore != null ||
                    score.FinalScore != null && (score.FinalScore != 0 ||
                        score.CurrentGrade != null || score.FinalGrade != null))
            })
            .ToListAsync(cancellationToken);

    internal static bool IsSemester(string value, int semester)
        => DashboardPeriodNormalizer.Term(value)
            .Equals($"hk{semester}", StringComparison.OrdinalIgnoreCase);

    internal static bool IsYear(string value)
    {
        var normalized = value.Trim().ToLowerInvariant();
        return normalized is "all" or "cả năm" or "year" or "full year" or "yr" or "year final";
    }

    internal static string NormalizeTerm(string value)
    {
        var normalized = value.Trim();
        if (IsYear(normalized) || DashboardPeriodNormalizer.IsAcademicYear(normalized)) return "YR";
        var canonical = DashboardPeriodNormalizer.Term(normalized);
        return canonical is "hk1" or "hk2" ? canonical : normalized;
    }

    internal static double? WeightedAverage(IEnumerable<(double? Average, int Count)> values)
    {
        var rows = values.Where(value => value.Average != null && value.Count > 0).ToList();
        if (rows.Count == 0) return null;
        var count = rows.Sum(value => value.Count);
        return Math.Round(rows.Sum(value => value.Average!.Value * value.Count) / count, 1,
            MidpointRounding.AwayFromZero);
    }
}
