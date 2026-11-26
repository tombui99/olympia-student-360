using System.Text.Json;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Services;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed class TranscriptHistoricalResultsTests
{
    private static TranscriptYearRecordDto Year(params TranscriptHistoricalSubjectDto[] rows) => new()
    { AcademicYear = "2023-2024", GradeLevel = "9", HistoricalSubjects = rows.ToList(), SchoolName = "Previous school" };
    private static TranscriptHistoricalSubjectDto Subject(string scale = "ten-point", string? s1 = "8", string? s2 = "9", string? year = null) => new()
    { SubjectCode = "transfer-math", SubjectName = "Mathematics", Scale = scale, Semester1 = s1, Semester2 = s2, FullYear = year, Credit = 1 };

    [Theory]
    [InlineData("ten-point", "0", 0)] [InlineData("ten-point", "10", 100)]
    [InlineData("percentage", "87.5", 87.5)] [InlineData("letter", "A+", 95)]
    [InlineData("letter", "D-", 0)] [InlineData("gpa", "4.2", 95)] [InlineData("gpa", "0.7", 0)]
    [InlineData("ten-point", "Pass", 100)] [InlineData("letter", "Fail", 0)]
    public void ConvertsOnlyTheDeclaredSchoolScale(string scale, string mark, double expected) =>
        Assert.Equal(expected, TranscriptHistoricalResults.Score(mark, scale));

    [Theory]
    [InlineData("ten-point", "10.1")] [InlineData("ten-point", "-1")] [InlineData("percentage", "101")]
    [InlineData("gpa", "3.8")] [InlineData("letter", "A++")] [InlineData("ten-point", "8,5")]
    [InlineData("ten-point", "NaN")] [InlineData("ten-point", "8\n")] [InlineData("unknown", "8")]
    public void RejectsOutOfRangeOrAmbiguousMarks(string scale, string mark) =>
        Assert.Null(TranscriptHistoricalResults.Score(mark, scale));

    [Fact]
    public void PreviousSchoolYearsAppearWithoutAnyCanvasEnrollmentAndCalculateGpa()
    {
        var year = Year(Subject());
        year.HistoricalSubjects.Add(new() { SubjectCode = "transfer-history", SubjectName = "History", Scale = "letter", FullYear = "A+", Credit = .5 });
        year.HistoricalSubjects.Add(new() { SubjectCode = "transfer-service", SubjectName = "Service", Scale = "letter", FullYear = "Pass", Credit = 1 });
        var record = new TranscriptRecordDto { Years = [year] };
        Assert.Null(TranscriptRules.Validate(record));
        List<SchoolTranscriptYearDto> years = [];
        TranscriptHistoricalResults.Apply(years, record);
        var grade = Assert.Single(Assert.Single(years).Grades);
        Assert.Equal(86.7, grade.Subjects[0].YearAverage);
        Assert.Equal(3.87, grade.Gpa);
        Assert.Equal(3, grade.TotalSubjects);
        Assert.True(grade.Subjects.All(row => row.IsHistorical));
        Assert.True(grade.Subjects[2].IsPassFail);
        Assert.Equal("A+", grade.Subjects[1].HistoricalFullYear);
        Assert.Null(grade.AverageScore); // Letter results do not imply exact percentage scores.
    }

    [Fact]
    public void LetterAndGpaSemesterResultsDoNotInventAnAnnualMark()
    {
        foreach (var scale in new[] { "letter", "gpa" })
        {
            var row = Subject(scale, scale == "letter" ? "A+" : "4.2", scale == "letter" ? "B" : "3");
            List<SchoolTranscriptYearDto> years = [];
            TranscriptHistoricalResults.Apply(years, new() { Years = [Year(row)] });
            var grade = Assert.Single(years[0].Grades);
            Assert.Null(grade.Subjects[0].YearAverage); Assert.Null(grade.Gpa); Assert.Equal(4.2, grade.Semester1Gpa);
        }
    }

    [Fact]
    public void ValidationRejectsDuplicatesEmptyMarksMixedScalesUnsafeLinksAndInvalidIbFields()
    {
        var year = Year(Subject()); var record = new TranscriptRecordDto { Years = [year] };
        year.HistoricalSubjects.Add(Subject()); Assert.NotNull(TranscriptRules.Validate(record)); year.HistoricalSubjects.RemoveAt(1);
        year.HistoricalSubjects[0].Semester1 = "Pass"; Assert.NotNull(TranscriptRules.Validate(record)); year.HistoricalSubjects[0].Semester1 = "8";
        year.SourceTranscriptUrl = "javascript:alert(1)"; Assert.NotNull(TranscriptRules.Validate(record));
        year.SourceTranscriptUrl = "https://username:password@example.org/report.pdf"; Assert.NotNull(TranscriptRules.Validate(record));
        year.SourceTranscriptUrl = "https://school.example.org/report.pdf"; Assert.Null(TranscriptRules.Validate(record));
        year.HistoricalSubjects[0].Credit = double.PositiveInfinity; Assert.NotNull(TranscriptRules.Validate(record)); year.HistoricalSubjects[0].Credit = 0;
        year.GradeLevel = "11"; Assert.NotNull(TranscriptRules.Validate(record)); year.GradeLevel = "9";
        year.IbPredictedTotal = "46"; Assert.NotNull(TranscriptRules.Validate(record)); year.IbPredictedTotal = null;
        year.IbCorePoints = 4; Assert.NotNull(TranscriptRules.Validate(record));
    }

    [Fact]
    public void CanvasConflictsAreRejectedAndExistingSourceMarksArePreserved()
    {
        var canvas = new TranscriptSubjectDto { SubjectCode = "math", Subject = "Canvas Math", Semester1Final = 82, Semester2Final = 90, YearAverage = 87.3, Credit = 1 };
        var source = new SchoolTranscriptDto { Years = [new() { AcademicYear = "2023-2024", Grades = [new() { GradeLevel = "9", Subjects = [canvas] }] }] };
        var year = Year(Subject()); year.HistoricalSubjects[0].SubjectCode = "MATH";
        var record = new TranscriptRecordDto { Years = [year] };
        Assert.NotNull(TranscriptHistoricalResults.SourceConflict(record, source));
        year.HistoricalSubjects[0].SubjectCode = "transfer-math";
        Assert.Null(TranscriptHistoricalResults.SourceConflict(record, source));
        TranscriptHistoricalResults.Apply(source.Years, record);
        Assert.Equal(82, canvas.Semester1Final); Assert.Equal(87.3, canvas.YearAverage);
        Assert.Equal(2, source.Years[0].Grades[0].Subjects.Count);
    }

    [Fact]
    public void NarrativeYearsUseNotesAndOriginalTranscriptWithoutAFabricatedGpa()
    {
        var year = Year(Subject()); year.DisplayMode = "narrative"; year.StudyNotes = "Different curriculum. See original transcript.";
        year.SourceTranscriptUrl = "https://school.example.org/transcript.pdf";
        var record = new TranscriptRecordDto { Years = [year], EnrollmentSummary = "Enrolled in August 2026." };
        Assert.Null(TranscriptRules.Validate(record));
        List<SchoolTranscriptYearDto> years = [];
        TranscriptHistoricalResults.Apply(years, record);
        Assert.Empty(years[0].Grades[0].Subjects); Assert.Null(years[0].Grades[0].Gpa);
        var roundTrip = JsonSerializer.Deserialize<TranscriptRecordDto>(JsonSerializer.Serialize(record))!;
        Assert.Equal(year.StudyNotes, roundTrip.Years[0].StudyNotes);
        Assert.Equal(year.SourceTranscriptUrl, roundTrip.Years[0].SourceTranscriptUrl);
        Assert.Single(roundTrip.Years[0].HistoricalSubjects);
        Assert.Equal(record.EnrollmentSummary, roundTrip.EnrollmentSummary);
    }

    [Theory]
    [InlineData("6+", "6.5", true)] [InlineData("7-", "1.5", true)]
    [InlineData("7.5", "6.5", false)] [InlineData("6+", "7.5", false)] [InlineData("6-", "6.25", false)]
    public void IbPredictionsAllowQualificationsAndTermsAllowOnlyHalfPointSteps(string prediction, string term, bool valid)
    {
        var record = new TranscriptRecordDto { Years = [new() { AcademicYear = "2026-2027", GradeLevel = "12", IbCorePoints = 2, IbPredictedTotal = "40-",
            IbSubjects = [new() { SubjectCode = "math", SubjectName = "Mathematics", Level = "HL", PredictedGrade = prediction, Term1 = term },
                new() { SubjectCode = "tok", SubjectName = "TOK", Level = "CORE", PredictedGrade = "B" }] }] };
        Assert.Equal(valid, TranscriptRules.Validate(record) == null);
    }
}
