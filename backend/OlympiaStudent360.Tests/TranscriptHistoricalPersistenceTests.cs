using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Entities;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed partial class MySqlResilienceTests
{
    [MySqlFact]
    public async Task HistoricalTranscriptPersistsWithoutCanvasAndInvalidFollowUpDoesNotWrite()
    {
        await using var test = await TestDatabase.CreateAsync(); await using var db = test.Open();
        var student = new StudentProfile { SISUserId = "vpt07-transfer", FullName = "Transfer student", GradeLevel = "12" };
        db.StudentProfiles.Add(student); await db.SaveChangesAsync();
        var model = new TranscriptRecordDto { EnrollmentSummary = "Transferred in August 2026.", Years = [
            new() { AcademicYear = "2023-2024", GradeLevel = "9", SchoolName = "Previous school", HistoricalSubjects = [
                new() { SubjectCode = "transfer-math", SubjectName = "Mathematics", Scale = "ten-point", Semester1 = "8", Semester2 = "9", Credit = 1 }] },
            new() { AcademicYear = "2024-2025", GradeLevel = "10", DisplayMode = "narrative", StudyNotes = "Different curriculum.", SourceTranscriptUrl = "https://school.example.org/report.pdf" },
            new() { AcademicYear = "2026-2027", GradeLevel = "12", IbCorePoints = 2, IbPredictedTotal = "40-", IbSubjects = [
                new() { SubjectCode = "math", SubjectName = "Mathematics", Level = "HL", PredictedGrade = "7-", Term1 = "6.5" },
                new() { SubjectCode = "tok", SubjectName = "Theory of Knowledge", Level = "CORE", PredictedGrade = "B" }] }
        ] };
        Assert.Equal(1, TranscriptValue(await TranscriptController(db).SaveRecord(student.Id, model)).Revision);
        await using var readDb = test.Open();
        var result = TranscriptValue(await TranscriptController(readDb).GetOverallTranscript(student.Id));
        Assert.Equal(3, result.Years.Count);
        var grade = Assert.Single(result.Years.Single(year => year.AcademicYear == "2023-2024").Grades);
        Assert.Equal(86.7, Assert.Single(grade.Subjects).YearAverage); Assert.Equal(3.7, grade.Gpa);
        Assert.True(grade.Subjects[0].IsHistorical);
        Assert.Null(Assert.Single(result.Years.Single(year => year.AcademicYear == "2024-2025").Grades).Gpa);
        Assert.Equal("40-", result.Record.Years.Single(year => year.GradeLevel == "12").IbPredictedTotal);
        Assert.Contains(result.SubjectOptions, row => row.SubjectCode == "transfer-math");
        model.Years[0].HistoricalSubjects[0].Semester1 = "95";
        Assert.IsType<BadRequestObjectResult>((await TranscriptController(db).SaveRecord(student.Id, model)).Result);
        Assert.Equal(1, (await readDb.StudentTranscriptRecords.AsNoTracking().SingleAsync()).Revision);
        Assert.Empty(await readDb.CanvasCourseScores.ToListAsync());
    }

    [MySqlFact]
    public async Task HistoricalImportCannotReplaceCanvasEvenWhenTheSavedYearIsNarrative()
    {
        await using var test = await TestDatabase.CreateAsync(); await using var db = test.Open();
        var student = new StudentProfile { SISUserId = "vpt07-canvas", FullName = "Scoped student", GradeLevel = "12" };
        var course = new CanvasCourse { CanvasCourseId = 501, Name = "2324 Math 9E1.1", CanvasGradeLevel = "9", EnrollmentTermName = "2023-2024" };
        var enrollment = new CanvasEnrollment { CanvasEnrollmentId = 501, CanvasUserId = 1, Student = student, Course = course };
        db.CanvasCourseScores.Add(new() { WarehouseScoreFactId = 5011, Student = student, Enrollment = enrollment, GradingPeriodTitle = "S1F", GradesOverrideScore = 80 });
        await db.SaveChangesAsync();
        var model = new TranscriptRecordDto { Years = [new() { AcademicYear = "2023-2024", GradeLevel = "9", DisplayMode = "narrative", StudyNotes = "Review original document." }] };
        Assert.Equal(1, TranscriptValue(await TranscriptController(db).SaveRecord(student.Id, model)).Revision);
        model.Years[0].DisplayMode = "grades";
        model.Years[0].HistoricalSubjects = [new() { SubjectCode = "MATH", SubjectName = "Imported Math", Scale = "ten-point", FullYear = "10", Credit = 1 }];
        var rejected = Assert.IsType<BadRequestObjectResult>((await TranscriptController(db).SaveRecord(student.Id, model)).Result);
        Assert.Contains("Canvas", System.Text.Json.JsonSerializer.Serialize(rejected.Value));
        await using var readDb = test.Open();
        Assert.Equal(80, (await readDb.CanvasCourseScores.SingleAsync()).GradesOverrideScore);
        Assert.Equal(1, (await readDb.StudentTranscriptRecords.SingleAsync()).Revision);
    }
}
