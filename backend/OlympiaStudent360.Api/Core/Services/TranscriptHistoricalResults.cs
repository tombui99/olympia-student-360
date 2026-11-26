using System.Globalization;
using System.Text.RegularExpressions;
using OlympiaStudent360.Api.Core.DTOs;

namespace OlympiaStudent360.Api.Core.Services;

/// <summary>School-authored transfer records; never writes to Canvas assessment data.</summary>
public static partial class TranscriptHistoricalResults
{
    private static readonly Dictionary<string, double> Letters = new(StringComparer.Ordinal)
    {
        ["A+"] = 95, ["A"] = 90, ["A-"] = 80, ["B+"] = 75, ["B"] = 70, ["B-"] = 65,
        ["C+"] = 60, ["C"] = 55, ["C-"] = 50, ["D+"] = 45, ["D"] = 40, ["D-"] = 0
    };

    public static double? Score(string? value, string scale)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value == "Pass") return 100;
        if (value == "Fail") return 0;
        if (scale == "letter") return Letters.TryGetValue(value, out var score) ? score : null;
        if (!NumberPattern().IsMatch(value) || !double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) return null;
        if (scale == "percentage") return number is >= 0 and <= 100 ? number : null;
        if (scale == "ten-point") return number is >= 0 and <= 10 ? number * 10 : null;
        return scale == "gpa" ? Letters.Values.Select(mark => (double?)mark).FirstOrDefault(mark => TranscriptRules.ToGpa(mark!.Value) == number) : null;
    }

    public static string? Validate(TranscriptYearRecordDto year)
    {
        if (year.HistoricalSubjects == null || year.HistoricalSubjects.Count > 100 || year.SchoolName?.Length > 255 ||
            year.StudyNotes?.Length > 2000 || year.DisplayMode is not (null or "" or "grades" or "narrative") ||
            year.IbCorePoints is < 0 or > 3 || year.IbPredictedTotal != null && !TotalPattern().IsMatch(year.IbPredictedTotal))
            return $"{year.AcademicYear}: invalid historical results, study notes or IB total.";
        if (!string.IsNullOrEmpty(year.SourceTranscriptUrl) && (year.SourceTranscriptUrl.Length > 2048 ||
            !Uri.TryCreate(year.SourceTranscriptUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo)))
            return $"{year.AcademicYear}: the original transcript link must be a valid HTTPS URL without credentials.";
        if ((year.HistoricalSubjects.Count > 0 || year.DisplayMode == "narrative") && (!int.TryParse(year.GradeLevel, out var grade) || grade is < 5 or > 10))
            return $"{year.AcademicYear}: previous-school annual results require grade 5–10. Use IB subject rows for grades 11–12.";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in year.HistoricalSubjects)
        {
            if (row == null || row.SubjectCode == null || !CodePattern().IsMatch(row.SubjectCode) || !seen.Add(row.SubjectCode) ||
                string.IsNullOrWhiteSpace(row.SubjectName) || row.SubjectName.Length > 255 || row.SubjectName.Any(char.IsControl) ||
                row.Scale is not ("ten-point" or "percentage" or "letter" or "gpa") || !double.IsFinite(row.Credit) || row.Credit is < 0 or > 2)
                return $"{year.AcademicYear}: use unique subject codes, subject names, a supported score scale and credits between 0 and 2.";
            var fields = new[] { (Name: "S1F", Mark: row.Semester1), (Name: "S2F", Mark: row.Semester2), (Name: "YR", Mark: row.FullYear) };
            var marks = fields.Where(field => !string.IsNullOrEmpty(field.Mark)).ToArray();
            if (marks.Length == 0) return $"{year.AcademicYear}, {row.SubjectName}: enter at least one S1F, S2F or YR result.";
            var invalid = marks.FirstOrDefault(field => field.Mark!.Length > 16 || Score(field.Mark, row.Scale) == null);
            if (invalid.Mark != null)
            {
                var expected = row.Scale switch { "ten-point" => "0–10", "percentage" => "0–100", "letter" => "A+ to D-", _ => "Olympia GPA grade points from 0.7 to 4.2" };
                return $"{year.AcademicYear}, {row.SubjectName}: {invalid.Name} must use {row.Scale} ({expected}), or Pass/Fail.";
            }
            if (marks.Any(field => field.Mark is "Pass" or "Fail") && marks.Any(field => field.Mark is not ("Pass" or "Fail")))
                return $"{year.AcademicYear}, {row.SubjectName}: do not mix Pass/Fail and numeric or letter grades within a subject.";
        }
        return null;
    }

    public static string? SourceConflict(TranscriptRecordDto record, SchoolTranscriptDto source)
    {
        foreach (var year in record.Years)
        foreach (var row in year.HistoricalSubjects)
            if (source.Years.Where(item => item.AcademicYear == year.AcademicYear).SelectMany(item => item.Grades).SelectMany(item => item.Subjects)
                .Any(subject => !subject.IsHistorical && subject.SubjectCode.Equals(row.SubjectCode, StringComparison.OrdinalIgnoreCase)))
                return $"{year.AcademicYear}, {row.SubjectName}: this subject code is already used by Canvas. Use a different code for previous-school results.";
        return null;
    }

    public static void Apply(List<SchoolTranscriptYearDto> years, TranscriptRecordDto record, string? selectedYear = null, string? selectedGrade = null)
    {
        foreach (var entry in record.Years.Where(row => (row.HistoricalSubjects.Count > 0 || row.DisplayMode == "narrative" || row.IbSubjects.Count > 0) &&
            !string.IsNullOrEmpty(row.GradeLevel) && (selectedYear == null || row.AcademicYear == selectedYear) && (selectedGrade == null || row.GradeLevel == selectedGrade)))
        {
            var year = years.FirstOrDefault(row => row.AcademicYear == entry.AcademicYear);
            if (year == null) { year = new() { AcademicYear = entry.AcademicYear, ShowAverage = entry.ShowAverage ?? false }; years.Add(year); }
            var grade = year.Grades.FirstOrDefault(row => row.GradeLevel == entry.GradeLevel);
            if (grade == null) { grade = new() { GradeLevel = entry.GradeLevel! }; year.Grades.Add(grade); }
            foreach (var row in entry.HistoricalSubjects)
            {
                if (grade.Subjects.Any(subject => subject.SubjectCode.Equals(row.SubjectCode, StringComparison.OrdinalIgnoreCase))) continue;
                var s1 = Score(row.Semester1, row.Scale); var s2 = Score(row.Semester2, row.Scale);
                var passFail = new[] { row.Semester1, row.Semester2, row.FullYear }.Any(mark => mark is "Pass" or "Fail");
                grade.Subjects.Add(new() { SubjectCode = row.SubjectCode, Subject = row.SubjectName, EnglishName = row.SubjectName,
                    Semester1Final = s1, Semester2Final = s2, YearAverage = Score(row.FullYear, row.Scale) ??
                        (passFail ? s1.HasValue && s2.HasValue ? s1 >= 50 && s2 >= 50 ? 100 : 0 : null :
                            row.Scale is "letter" or "gpa" ? null : TranscriptRules.AnnualAverage(s1, s2, null)),
                    Credit = row.Credit, IsHistorical = true, IsPassFail = passFail,
                    HistoricalScale = row.Scale, HistoricalSemester1 = row.Semester1, HistoricalSemester2 = row.Semester2, HistoricalFullYear = row.FullYear });
            }
            if (entry.DisplayMode == "narrative") grade.Subjects.Clear();
            grade.Gpa = TranscriptRules.AnnualGpa(grade.Subjects);
            grade.Semester1Gpa = grade.Gpa == null ? TranscriptRules.Semester1Gpa(grade.Subjects) : null;
            grade.TotalSubjects = grade.Subjects.Count; grade.SubjectPage = 1; grade.SubjectPageSize = grade.Subjects.Count;
            grade.TotalSubjectPages = grade.Subjects.Count == 0 ? 0 : 1;
            grade.AverageScore = grade.Subjects.Count > 0 && grade.Subjects.All(subject => subject.YearAverage.HasValue && subject.HistoricalScale is not ("letter" or "gpa"))
                ? grade.Subjects.Average(subject => subject.YearAverage) : null;
            year.AverageScore = year.Grades.Count > 0 && year.Grades.All(row => row.AverageScore.HasValue) ? year.Grades.Average(row => row.AverageScore) : null;
        }
    }

    [GeneratedRegex(@"^\d+(?:\.\d+)?\z")] private static partial Regex NumberPattern();
    [GeneratedRegex(@"^[a-zA-Z0-9][a-zA-Z0-9_-]{0,99}\z")] private static partial Regex CodePattern();
    [GeneratedRegex(@"^(?:[0-9]|[1-3][0-9]|4[0-5])[+-]?\z")] private static partial Regex TotalPattern();
}
