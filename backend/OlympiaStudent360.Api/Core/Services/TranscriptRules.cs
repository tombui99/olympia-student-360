using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OlympiaStudent360.Api.Core.DTOs;

namespace OlympiaStudent360.Api.Core.Services;

public static partial class TranscriptRules
{
    private static readonly HashSet<string> PassFailCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "service-learning", "cas", "experiential-activities", "local-education"
    };

    public static bool IsPassFail(string code) => PassFailCodes.Contains(code);

    public static double? AnnualAverage(double? semester1, double? semester2, double? explicitYear)
    {
        return semester1.HasValue && semester2.HasValue
            ? Math.Round((semester1.Value + 2 * semester2.Value) / 3, 1, MidpointRounding.AwayFromZero)
            : explicitYear;
    }

    public static double? AnnualGpa(IEnumerable<TranscriptSubjectDto> subjects)
    {
        var eligible = GpaSubjects(subjects).ToList();
        var results = eligible.Select(subject => AnnualResult(subject)).ToList();
        return results.Any(score => score == null) ? null
            : WeightedGpa(eligible.Zip(results, (subject, score) => (score!.Value, subject.Credit)));
    }

    // A confirmed half-year course has an annual result from its one taught semester.
    // Full-year courses keep YR blank until both semesters are available.
    public static double? AnnualResult(TranscriptSubjectDto subject) => subject.YearAverage ??
        (subject.Credit == .5 ? subject.Semester1Final ?? subject.Semester2Final : null);

    public static double DefaultCredit(IEnumerable<(DateTime? Start, DateTime? End)> coursePeriods,
        string? subjectCode = null, double? semester1 = null, double? semester2 = null, double? completedAnnual = null)
    {
        // TOS confirmed these electives are half-year offerings in its 1 December review.
        // Apply this only when a completed annual result confirms the single taught semester;
        // a current year with S2 still pending retains its full-year default.
        if (subjectCode is "ielts" or "entrepreneurship" && completedAnnual.HasValue &&
            semester1.HasValue != semester2.HasValue) return .5;
        var periods = coursePeriods.ToList();
        if (periods.Count == 0 || periods.Any(period => period.Start == null || period.End == null || period.End <= period.Start)) return 1;
        // Use the recorded offering duration, never the absence of a semester's marks.
        return (periods.Max(period => period.End!.Value) - periods.Min(period => period.Start!.Value)).TotalDays <= 200 ? .5 : 1;
    }

    // Resolve one cohort per student's school year from distinct course evidence. A stray
    // course in a different grade must not create an extra transcript grade or shift history.
    public static string? CohortGrade(IEnumerable<string?> courseGrades)
    {
        var ranked = courseGrades.Where(grade => int.TryParse(grade, out var n) && n is >= 5 and <= 12)
            .GroupBy(grade => grade).OrderByDescending(group => group.Count()).ToList();
        return ranked.Count == 0 || ranked.Count > 1 && ranked[0].Count() == ranked[1].Count()
            ? null : ranked[0].Key;
    }

    public static double? Semester1Gpa(IEnumerable<TranscriptSubjectDto> subjects) =>
        WeightedGpa(GpaSubjects(subjects).Where(subject => subject.Semester1Final.HasValue)
            .Select(subject => (subject.Semester1Final!.Value, subject.Credit)));

    private static IEnumerable<TranscriptSubjectDto> GpaSubjects(IEnumerable<TranscriptSubjectDto> subjects) =>
        subjects.Where(subject => subject.Credit > 0 && !subject.IsPassFail && !IsPassFail(subject.SubjectCode));

    private static double? WeightedGpa(IEnumerable<(double Score, double Credit)> scores)
    {
        var totalCredit = 0.0;
        var totalPoints = 0.0;
        foreach (var (score, credit) in scores)
        {
            totalCredit += credit;
            totalPoints += ToGpa(score) * credit;
        }
        return totalCredit == 0 ? null : Math.Round(totalPoints / totalCredit, 2, MidpointRounding.AwayFromZero);
    }

    public static double ToGpa(double score) => score >= 95 ? 4.2 : score >= 90 ? 4 : score >= 80 ? 3.7 :
        score >= 75 ? 3.3 : score >= 70 ? 3 : score >= 65 ? 2.7 : score >= 60 ? 2.3 : score >= 55 ? 2 :
        score >= 50 ? 1.7 : score >= 45 ? 1.3 : score >= 40 ? 1 : .7;

    public static string? HistoricalGrade(string? courseName, string? courseCode, string? courseGrade)
    {
        foreach (var value in new[] { courseName, courseCode })
        {
            var match = ClassPattern().Match(value ?? "");
            if (match.Success) return int.Parse(match.Groups["grade"].Value).ToString();
        }
        return int.TryParse(courseGrade, out var grade) && grade is >= 1 and <= 12 ? grade.ToString() : null;
    }

    // Course totals are live Canvas totals until the course (or school year) has ended.
    public static bool AnnualTotalAvailable(string academicYear, DateTime? courseEnd, DateTime now)
    {
        if (courseEnd.HasValue) return courseEnd.Value <= now;
        var start = DashboardPeriodNormalizer.AcademicYearStart(academicYear);
        return start != int.MinValue && new DateTime(start + 1, 6, 1) <= now;
    }

    public static string InternationalName(string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var ordered = parts.Length < 2 ? parts : new[] { parts[^1] }.Concat(parts.Skip(1).SkipLast(1)).Append(parts[0]);
        var normalized = string.Join(' ', ordered).Normalize(NormalizationForm.FormD);
        return string.Concat(normalized.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
            .Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormC);
    }

    public static string? Validate(TranscriptRecordDto record)
    {
        if (record.Revision < 0 || record.TranscriptName?.Length > 255 || record.Notes?.Length > 2000 || record.EnrollmentSummary?.Length > 2000 || record.SecondarySummary?.Length > 2000 ||
            record.IbCorePoints is < 0 or > 3 || record.Years == null || record.Years.Count > 20)
            return "Invalid transcript information or field length.";
        if (new[] { record.EnrollmentDate, record.GraduationDate, record.GraduationExamDate, record.IbReleaseDate }
            .Any(date => date.HasValue && (date.Value.Year < 1900 || date.Value.Year > 2200)))
            return "Invalid transcript date.";
        if (record.EnrollmentDate > record.GraduationDate) return "Enrollment must precede graduation.";
        if (record.Years.Any(year => year == null)) return "Invalid academic year entry.";
        if (record.Years.Select(year => year.AcademicYear).Distinct().Count() != record.Years.Count)
            return "Each academic year may occur once.";
        foreach (var year in record.Years)
        {
            if (year == null) return "Invalid academic year entry.";
            var historicalError = TranscriptHistoricalResults.Validate(year);
            if (historicalError != null) return historicalError;
            if (!DashboardPeriodNormalizer.IsAcademicYear(year.AcademicYear) ||
                DashboardPeriodNormalizer.AcademicYear(year.AcademicYear) != year.AcademicYear ||
                !string.IsNullOrWhiteSpace(year.GradeLevel) &&
                (!int.TryParse(year.GradeLevel, out var grade) || grade is < 1 or > 12) ||
                year.Credits == null || year.Credits.Count > 100 || year.IbSubjects == null || year.IbSubjects.Count > 30)
                return "Invalid academic year, grade or subject list.";
            if (year.Bilingual is { } bilingual &&
                (!ValidPeriodResults(bilingual.ExperientialActivities, IsPassMark) ||
                 !ValidPeriodResults(bilingual.LocalEducation, IsPassMark) ||
                 !ValidPeriodResults(bilingual.Conduct, IsEvaluation) ||
                 !ValidPeriodResults(bilingual.Academic, IsEvaluation)))
                return "Use Pass or Fail for supplemental subjects and up to 60 characters per evaluation.";
            if (year.IbSubjects.Count > 0 && (!int.TryParse(year.GradeLevel, out var ibGrade) || ibGrade is < 11 or > 12))
                return "IB entries require a recorded grade of 11 or 12 for that academic year.";
            if (year.Credits.Any(row => row == null || !ValidCode(row.SubjectCode) || !double.IsFinite(row.Credit) || row.Credit is < 0 or > 2 ||
                row.EnglishName?.Length > 255 || row.VietnameseName?.Length > 255) ||
                year.Credits.Select(row => row.SubjectCode).Distinct(StringComparer.OrdinalIgnoreCase).Count() != year.Credits.Count)
                return "Credits must be between 0 and 2, with one entry per subject.";
            if (year.IbSubjects.Any(row => row == null)) return "Invalid IB subject entry.";
            if (year.IbSubjects.Select(row => row.SubjectCode).Distinct(StringComparer.OrdinalIgnoreCase).Count() != year.IbSubjects.Count)
                return "IB subjects must have unique subject codes within each year.";
            foreach (var row in year.IbSubjects)
                if (row == null || !ValidCode(row.SubjectCode) || string.IsNullOrWhiteSpace(row.SubjectName) || row.SubjectName.Length > 255 ||
                    row.SubjectName.Any(char.IsControl) || row.Level is not (null or "" or "HL" or "SL" or "CORE") ||
                    !string.IsNullOrEmpty(row.PredictedGrade) && !IbPredictionPattern().IsMatch(row.PredictedGrade) ||
                    new[] { row.Term1, row.Term2, row.Term3, row.Term4 }
                        .Any(value => !string.IsNullOrEmpty(value) && !IbTermPattern().IsMatch(value)))
                    return "IB predictions must be 1–7 with an optional + or -; term marks must be 1–7 in half-point steps. Core marks may be A–E, Pass or Fail. Levels must be HL, SL or CORE.";
        }
        return null;
    }

    private static bool ValidPeriodResults(TranscriptPeriodResultsDto? results, Func<string?, bool> valid) =>
        results != null && valid(results.Semester1) && valid(results.Semester2) && valid(results.FullYear);

    private static bool IsPassMark(string? value) => value is null or "Pass" or "Fail";

    private static bool IsEvaluation(string? value) => value == null ||
        (value.Length <= 60 && !value.Any(char.IsControl));

    private static bool ValidCode(string? code) => code != null && SubjectCodePattern().IsMatch(code);
    [GeneratedRegex(@"(?<![a-z0-9])(?<grade>1[0-2]|[1-9])(?:[a-z]{1,3}\d{1,2}(?:\.\d+)?|qt|mp)(?![a-z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex ClassPattern();
    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_-]{0,99}$")]
    private static partial Regex SubjectCodePattern();
    [GeneratedRegex(@"^(?:[1-7][+-]?|[A-E]|Pass|Fail)\z")]
    private static partial Regex IbPredictionPattern();
    [GeneratedRegex(@"^(?:[1-6](?:\.5)?|7|[A-E]|Pass|Fail)\z")]
    private static partial Regex IbTermPattern();
}
