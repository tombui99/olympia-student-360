using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Entities;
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

        var snapshot = await db.CanvasDashboardAggregateBuilds.AsNoTracking()
            .Where(b => b.SchemaVersion >= CanvasDashboardAggregateService.ReportSchemaVersion)
            .OrderByDescending(b => b.Id).Select(b => new
            {
                b.Id, b.CompletedAtUtc,
                CanvasSyncUtc = db.CanvasSyncRuns.Where(run => run.Id == b.LastCompletedSyncRunId &&
                    run.Status == "completed").Select(run => run.CompletedAtUtc).FirstOrDefault()
            }).FirstOrDefaultAsync(ct);
        if (snapshot == null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { Message = "Semester grades are being prepared. Retry after Canvas reporting completes." });
        if (request.SnapshotId.HasValue && request.SnapshotId != snapshot.Id)
            return Conflict(new { Message = "Semester grades changed. Refresh the report before continuing." });

        var students = access.ApplyStudentScope(db.StudentProfiles.AsNoTracking());
        if (!string.IsNullOrEmpty(request.Grade))
            students = students.Where(s => (s.GradeLevel ?? s.CanvasGradeLevel) == request.Grade);
        if (!string.IsNullOrEmpty(request.Homeroom))
            students = students.Where(s => s.Homeroom == request.Homeroom);

        // A transcript subject can span multiple Canvas accounts. Select the subject once,
        // then include every visible course that contributes to that subject's average.
        var facts = db.CanvasSemesterGrades.AsNoTracking().Where(f => f.AcademicYear == request.AcademicYear &&
            (f.Term == request.Term || f.HasCourseMark) && students.Any(s => s.Id == f.StudentProfileId));
        var courses = db.CanvasCourses.AsNoTracking();
        var directory = await courses.Where(c => db.CanvasSemesterGrades.Any(f =>
                f.AcademicYear == request.AcademicYear && f.CanvasCourseId == c.CanvasCourseId))
            .OrderBy(c => c.CanvasCourseId).Select(c => new { c.CanvasCourseId, c.SisCourseId, c.CourseCode,
            c.Name, c.CanvasGradeLevel, c.EnrollmentTermName, c.CanvasAccountId }).ToListAsync(ct);
        var subjects = directory.ToDictionary(c => c.CanvasCourseId,
            c => resolver.Resolve(c.CanvasCourseId, c.SisCourseId, c.CourseCode, c.Name ?? c.CourseCode ?? "—"));
        long[]? selectedCourseIds = null;
        if (request.SelectedSubjects.Length > 0)
        {
            var ids = (await CanvasReportFilters.AccountAndDescendantIds(db, request.SelectedSubjects, ct)).ToHashSet();
            var selected = directory.Where(c => c.CanvasAccountId.HasValue && ids.Contains(c.CanvasAccountId.Value))
                .Select(c => subjects[c.CanvasCourseId].Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            selectedCourseIds = directory.Where(c => selected.Contains(subjects[c.CanvasCourseId].Code) &&
                    (c.EnrollmentTermName == null || !DashboardPeriodNormalizer.IsAcademicYear(c.EnrollmentTermName) ||
                        DashboardPeriodNormalizer.AcademicYear(c.EnrollmentTermName) == request.AcademicYear))
                .Select(c => c.CanvasCourseId).ToArray();
            courses = courses.WhereMatchesAnyValue(c => c.CanvasCourseId, selectedCourseIds);
        }

        // Re-evaluate authorization and roster membership even for a warm page or export.
        // Transcript revisions invalidate cached results without scanning authored JSON on each page.
        var people = await (from student in students
            where facts.Any(f => f.StudentProfileId == student.Id)
            join record in db.StudentTranscriptRecords.AsNoTracking() on student.Id equals record.StudentProfileId into records
            from authored in records.DefaultIfEmpty()
            select new
            {
                student.Id, Code = student.SISStudentCode ?? student.SISUserId,
                student.Email, student.SISUserId, student.FullName, Grade = student.GradeLevel ?? student.CanvasGradeLevel,
                student.Homeroom, Revision = authored == null ? 0 : authored.Revision
            }).ToDictionaryAsync(s => s.Id, ct);
        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            snapshot.Id, access.Current.UserId, access.Current.CacheKey, request.AcademicYear, request.Term,
            request.Grade, request.Homeroom, Subjects = request.SelectedSubjects.Distinct().Order(), selectedCourseIds,
            Students = people.Values.OrderBy(s => s.Id), Courses = directory
        })));
        if (request.ReportVersion != null && request.ReportVersion != version)
            return Conflict(new { Message = "The report scope changed. Refresh the report before continuing." });

        var semester = request.Term == "hk1" ? 1 : 2;
        var cacheKey = "semester-gradebook:" + version;
        List<SemesterGradeRow>? ordered = null;
        if (cache != null) cache.TryGetValue<List<SemesterGradeRow>>(cacheKey, out ordered);
        if (ordered == null)
        {
            ordered = await BuildRows();
            // Never publish a mixed generation if a refresh committed between the reads.
            if (!await db.CanvasDashboardAggregateBuilds.AsNoTracking().AnyAsync(b => b.Id == snapshot.Id, ct))
                return Conflict(new { Message = "Semester grades changed. Refresh the report before continuing." });
            cache?.Set(cacheKey, ordered, AppMemoryCache.Entry(TimeSpan.FromMinutes(3),
                size: Math.Max(1, (ordered.Count + 999) / 1000)));
        }
        var columns = SemesterWorkbook.CourseworkColumns(ordered);
        if (export)
            return File(SemesterWorkbook.Create(ordered, semester),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                $"Bang-diem-{request.AcademicYear}-HK{semester}.xlsx");

        var page = Math.Min(request.Page, Math.Max(1, (int)Math.Ceiling(ordered.Count / (double)request.PageSize)));
        return Ok(new { CourseworkColumns = columns, Items = ordered.Skip((page - 1) * request.PageSize).Take(request.PageSize),
            TotalCount = ordered.Count, Page = page, request.PageSize, SnapshotId = snapshot.Id, snapshot.CompletedAtUtc, snapshot.CanvasSyncUtc,
            ReportVersion = version });

        async Task<List<SemesterGradeRow>> BuildRows()
        {
            // Keep the year-wide course evidence for cohort resolution, including annual marks.
            // The course join enforces the same subject and school-level scope as the options endpoint.
            var contributions = await facts.Where(f => courses.Any(c => c.CanvasCourseId == f.CanvasCourseId))
                .ToListAsync(ct);
            var courseGrades = directory.ToDictionary(c => c.CanvasCourseId,
                c => TranscriptRules.HistoricalGrade(c.Name, c.CourseCode, c.CanvasGradeLevel));
            var cohorts = contributions.Where(f => f.HasCourseMark).GroupBy(f => f.StudentProfileId)
                .ToDictionary(g => g.Key, g => TranscriptRules.CohortGrade(
                    g.DistinctBy(f => f.CanvasCourseId).Select(f => courseGrades[f.CanvasCourseId])));
            // Transcript edits, identity and class membership can change independently of Canvas.
            var records = await db.StudentTranscriptRecords.AsNoTracking()
                .Where(r => facts.Any(f => f.StudentProfileId == r.StudentProfileId && f.HasCourseMark))
                .ToListAsync(ct);
            var overrides = records.ToDictionary(r => r.StudentProfileId, r => TranscriptMarks.ReadRecord(r).Years
                .FirstOrDefault(year => year.AcademicYear == request.AcademicYear)?.GradeLevel);
            bool Eligible(CanvasSemesterGrade fact)
            {
                if (!fact.HasCourseMark) return false;
                var grade = TranscriptMarks.StudentGrade(courseGrades[fact.CanvasCourseId],
                    overrides.GetValueOrDefault(fact.StudentProfileId), cohorts.GetValueOrDefault(fact.StudentProfileId));
                return int.TryParse(grade, out var level) && level is >= 5 and <= 12;
            }

            var labels = subjects.Values.DistinctBy(s => s.Code).ToDictionary(s => s.Code, s => s.Name);
            var codes = directory.ToDictionary(c => c.CanvasCourseId, c => c.CourseCode?.Trim());
            var rows = new List<SemesterGradeRow>();
            var groups = contributions.Where(f => f.Term == request.Term && subjects.ContainsKey(f.CanvasCourseId))
                .GroupBy(f => (Student: f.StudentProfileId, Subject: subjects[f.CanvasCourseId].Code));
            foreach (var group in groups)
            {
                var key = group.Key;
                if (!people.TryGetValue(key.Student, out var student)) continue;
                var visible = group.Where(f => f.HasAssessment || Eligible(f)).ToList();
                if (visible.Count == 0) continue;
                var courseCodes = visible.Select(f => codes[f.CanvasCourseId]).OfType<string>().Where(code => code.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
                var average = TranscriptMarks.WeightedAverage(visible.Where(Eligible)
                    .Select(f => (f.TranscriptCount > 0 ? (double?)(f.TranscriptSum / f.TranscriptCount) : null, f.TranscriptCount)));
                rows.Add(new SemesterGradeRow(student.Id, student.Code, SchoolUsername(student.Email, student.SISUserId),
                    student.FullName, student.Grade, student.Homeroom, labels[key.Subject], string.Join(", ", courseCodes),
                    Coursework(visible),
                    Mean(visible.Sum(f => f.Hs2Sum), visible.Sum(f => f.Hs2Count)),
                    Mean(visible.Sum(f => f.Hs3Sum), visible.Sum(f => f.Hs3Count)),
                    average.HasValue ? RoundMark((decimal)average.Value / 10m) : null));
            }
            return rows.OrderBy(r => r.Homeroom).ThenBy(r => r.Name).ThenBy(r => r.StudentId)
                .ThenBy(r => r.Subject).ThenBy(r => r.CanvasCourseCode).ToList();
        }
    }

    private static Dictionary<string, double?> Coursework(IEnumerable<CanvasSemesterGrade> visible)
    {
        var totals = new Dictionary<string, CanvasSemesterGradeBuilder.GroupPoints>();
        foreach (var row in visible)
        {
            if (row.AssessmentPoints == null) continue;
            var points = JsonSerializer.Deserialize<Dictionary<string, CanvasSemesterGradeBuilder.GroupPoints>>(row.AssessmentPoints)!;
            foreach (var (name, contribution) in points)
            {
                if (!name.StartsWith("HS1", StringComparison.Ordinal)) continue;
                if (!totals.TryGetValue(name, out var group)) totals[name] = group = new();
                group.Earned += contribution.Earned;
                group.Possible += contribution.Possible;
            }
        }
        return totals.ToDictionary(pair => pair.Key, pair => pair.Value.Mark());
    }

    private static double? Mean(decimal total, int count) => count == 0 ? null : RoundMark(total / count);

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
