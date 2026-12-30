using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Services;

namespace OlympiaStudent360.Api.Controllers;

public sealed partial class SubjectGradebooksController
{
    [HttpPost("semester")]
    public async Task<IActionResult> Semester(SubjectGradebookQuery request,
        [FromServices] TranscriptSubjectResolver resolver, CancellationToken ct, [FromQuery] bool export = false)
    {
        if (!access.Current.CanAccessAcademic) return Forbid();
        if (!DashboardPeriodNormalizer.IsAcademicYear(request.AcademicYear) || request.Term is not ("hk1" or "hk2") ||
            !request.ValidSubjects || !request.AllSubjects && request.SelectedSubjects.Length == 0 ||
            request.Grade?.Length > 2 || request.Homeroom?.Length > 100 ||
            request.Page is < 1 or > 100000 || request.PageSize is < 1 or > 1000)
            return BadRequest(new { Message = "Select a school year, semester and subjects." });

        var students = access.ApplyStudentScope(db.StudentProfiles.AsNoTracking());
        if (!string.IsNullOrEmpty(request.Grade))
            students = students.Where(s => (s.GradeLevel ?? s.CanvasGradeLevel) == request.Grade);
        if (!string.IsNullOrEmpty(request.Homeroom))
            students = students.Where(s => s.Homeroom == request.Homeroom);

        // A transcript subject can span multiple Canvas accounts. Select the subject once,
        // then include every visible course that contributes to that subject's average.
        var courses = db.CanvasCourses.AsNoTracking();
        var directory = await courses.Select(c => new { c.CanvasCourseId, c.SisCourseId, c.CourseCode,
            c.Name, c.EnrollmentTermName, c.CanvasAccountId }).ToListAsync(ct);
        var subjects = directory.ToDictionary(c => c.CanvasCourseId,
            c => resolver.Resolve(c.CanvasCourseId, c.SisCourseId, c.CourseCode, c.Name ?? c.CourseCode ?? "—"));
        if (request.SelectedSubjects.Length > 0)
        {
            var ids = (await CanvasReportFilters.AccountAndDescendantIds(db, request.SelectedSubjects, ct)).ToHashSet();
            var selected = directory.Where(c => c.CanvasAccountId.HasValue && ids.Contains(c.CanvasAccountId.Value))
                .Select(c => subjects[c.CanvasCourseId].Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var visibleIds = directory.Where(c => selected.Contains(subjects[c.CanvasCourseId].Code) &&
                    (c.EnrollmentTermName == null || !DashboardPeriodNormalizer.IsAcademicYear(c.EnrollmentTermName) ||
                        DashboardPeriodNormalizer.AcademicYear(c.EnrollmentTermName) == request.AcademicYear))
                .Select(c => c.CanvasCourseId).ToList();
            courses = courses.WhereMatchesAnyValue(c => c.CanvasCourseId, visibleIds);
        }

        var (start, end) = DashboardPeriodNormalizer.AcademicYearRange(request.AcademicYear);
        var period = await new CanvasReportingPeriodService(db).ResolveAsync(request.AcademicYear, request.Term);

        // Prefer the student's due date. An undated assessment needs both a known school year
        // and an explicit semester in its Canvas group, e.g. HK1-HS2 or CHK1.
        var yearCourses = directory.Where(c => c.EnrollmentTermName != null &&
                DashboardPeriodNormalizer.AcademicYear(c.EnrollmentTermName) == request.AcademicYear)
            .Select(c => c.CanvasCourseId).ToHashSet();
        var submissions = db.CanvasSubmissions.AsNoTracking().Where(s => s.StudentProfileId != null &&
            students.Any(student => student.Id == s.StudentProfileId) &&
            courses.Any(course => course.CanvasCourseId == s.CanvasCourseId) &&
            s.Assignment != null && s.Assignment.Published && s.Assignment.AssignmentGroupName != null &&
            ((s.CachedDueDate ?? s.Assignment.DueAt) == null ||
                (s.CachedDueDate ?? s.Assignment.DueAt) >= period.Start &&
                (s.CachedDueDate ?? s.Assignment.DueAt) < period.End &&
                (s.CachedDueDate ?? s.Assignment.DueAt) >= start &&
                (s.CachedDueDate ?? s.Assignment.DueAt) < end));
        var names = await submissions.Select(s => s.Assignment!.AssignmentGroupName).Distinct().ToListAsync(ct);
        var groups = names.OfType<string>().Where(n => CanvasReportFilters.CategoryForGroup(n) is "HS2" or "HS3").ToList();
        var marks = await submissions.WhereMatchesAny(s => s.Assignment!.AssignmentGroupName, groups)
            .Select(s => new
            {
                Student = s.StudentProfileId!.Value, s.CanvasCourseId,
                Group = s.Assignment!.AssignmentGroupName,
                Due = s.CachedDueDate ?? s.Assignment!.DueAt,
                Possible = s.Assignment!.PointsPossible,
                Score = s.Excused != true && s.WorkflowState == "graded" ? s.Score : null
            }).ToListAsync(ct);

        // Unlike whole transcripts, these queries must retain the viewer's Canvas course filters.
        var scores = TranscriptMarks.EligibleScores(db.CanvasCourseScores.AsNoTracking())
            .Where(s => s.StudentProfileId != null && students.Any(student => student.Id == s.StudentProfileId) &&
                courses.Any(c => c.CanvasCourseId == s.Enrollment!.CanvasCourseId));
        scores = TranscriptMarks.ForAcademicYear(scores, directory.Select(c => c.EnrollmentTermName), request.AcademicYear);
        var averages = await TranscriptMarks.CourseMarks(
            TranscriptMarks.WithAssessmentEvidence(scores, db.CanvasSubmissions), true, ct);
        var semester = request.Term == "hk1" ? 1 : 2;
        var yearMarks = averages.Where(m => m.StudentProfileId.HasValue && subjects.ContainsKey(m.CanvasCourseId) &&
            DashboardPeriodNormalizer.AcademicYear(m.AcademicYear, m.GradingPeriodEndDate) == request.AcademicYear).ToList();
        var cohorts = yearMarks.GroupBy(m => m.StudentProfileId!.Value)
            .ToDictionary(g => g.Key, g => TranscriptMarks.Cohort(g));
        var records = await db.StudentTranscriptRecords.AsNoTracking()
            .Where(r => students.Any(s => s.Id == r.StudentProfileId)).ToListAsync(ct);
        var overrides = records.ToDictionary(r => r.StudentProfileId, r => TranscriptMarks.ReadRecord(r).Years
            .FirstOrDefault(year => year.AcademicYear == request.AcademicYear)?.GradeLevel);

        // Match the individual transcript's grade grouping before combining course averages.
        string? TranscriptGrade(TranscriptMarks.CourseMark mark)
        {
            var student = mark.StudentProfileId!.Value;
            var grade = TranscriptRules.HistoricalGrade(mark.CourseName, mark.CourseCode, mark.GradeLevel);
            return TranscriptMarks.StudentGrade(grade, overrides.GetValueOrDefault(student), cohorts.GetValueOrDefault(student));
        }

        var results = yearMarks.Where(m => TranscriptMarks.IsSemester(TranscriptMarks.NormalizeTerm(m.Term), semester))
            .Select(m => new { Mark = m, Grade = TranscriptGrade(m) })
            .Where(x => int.TryParse(x.Grade, out var grade) && grade is >= 5 and <= 12)
            .ToLookup(x => (Student: x.Mark.StudentProfileId!.Value, Subject: subjects[x.Mark.CanvasCourseId].Code),
                x => x.Mark);
        var assessments = marks.Where(m => subjects.ContainsKey(m.CanvasCourseId) &&
                (m.Due.HasValue || yearCourses.Contains(m.CanvasCourseId) &&
                    DashboardPeriodNormalizer.Term(m.Group!) == request.Term))
            .ToLookup(m => (m.Student, Subject: subjects[m.CanvasCourseId].Code));
        var people = await students.Select(s => new { s.Id, Code = s.SISStudentCode ?? s.SISUserId,
            s.Email, s.SISUserId, s.FullName, Grade = s.GradeLevel ?? s.CanvasGradeLevel, s.Homeroom })
            .ToDictionaryAsync(s => s.Id, ct);
        var labels = subjects.Values.DistinctBy(s => s.Code).ToDictionary(s => s.Code, s => s.Name);
        var codes = directory.ToDictionary(c => c.CanvasCourseId, c => c.CourseCode?.Trim());
        var rows = new List<SemesterGradeRow>();
        foreach (var key in results.Select(g => g.Key).Union(assessments.Select(g => g.Key)))
        {
            if (!people.TryGetValue(key.Student, out var student)) continue;
            var work = assessments[key].ToLookup(m => CanvasReportFilters.CategoryForGroup(m.Group),
                m => (m.Score, m.Possible));
            var courseCodes = assessments[key].Select(m => m.CanvasCourseId)
                .Union(results[key].Select(m => m.CanvasCourseId))
                .Select(id => codes[id]).OfType<string>().Where(code => code.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
            var average = TranscriptMarks.WeightedAverage(results[key].Select(m => (m.Average, m.RecordCount)));
            rows.Add(new SemesterGradeRow(student.Id, student.Code, SchoolUsername(student.Email, student.SISUserId),
                student.FullName, student.Grade, student.Homeroom, labels[key.Subject], string.Join(", ", courseCodes),
                AssessmentMean(work["HS2"]), AssessmentMean(work["HS3"]),
                average.HasValue ? RoundMark((decimal)average.Value / 10m) : null));
        }
        var ordered = rows.OrderBy(r => r.Homeroom).ThenBy(r => r.Name).ThenBy(r => r.StudentId)
            .ThenBy(r => r.Subject).ToList();
        if (export)
            return File(SemesterWorkbook.Create(ordered, semester),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"Bang-diem-{request.AcademicYear}-HK{semester}.xlsx");

        var page = Math.Min(request.Page, Math.Max(1, (int)Math.Ceiling(rows.Count / (double)request.PageSize)));
        return Ok(new { Items = ordered.Skip((page - 1) * request.PageSize).Take(request.PageSize),
            TotalCount = rows.Count, Page = page, request.PageSize });
    }

    // Canvas stores raw points per assignment, while transcript course scores are percentages.
    // Normalize before the arithmetic mean so a 50-point assessment carries the same weight as a 10-point one.
    internal static double? AssessmentMean(IEnumerable<(double? Score, double? Possible)> marks)
    {
        decimal total = 0;
        var count = 0;
        foreach (var (score, possible) in marks)
        {
            if (score is null || possible is null or <= 0) continue;
            total += (decimal)score.Value * 10m / (decimal)possible.Value;
            count++;
        }
        return count == 0 ? null : RoundMark(total / count);
    }

    private static double RoundMark(decimal value) =>
        (double)Math.Round(value, 1, MidpointRounding.AwayFromZero);

    private static string SchoolUsername(string? email, string sisUserId)
    {
        const string suffix = "@theolympiaschools.edu.vn";
        var address = email?.Trim();
        if (address?.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) == true)
            return address[..^suffix.Length];

        var username = sisUserId.Trim();
        return username.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? username[..^suffix.Length] : username;
    }
}
