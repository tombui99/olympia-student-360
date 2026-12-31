using Microsoft.Extensions.Caching.Memory;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Controllers;

[ApiController, Authorize, Route("api/subject-gradebooks")]
public sealed partial class SubjectGradebooksController(AppDbContext db, UserAccessService access, IMemoryCache? cache = null) : ControllerBase
{
    private bool CanManageMasters => access.Current.HasAll &&
        access.Current.Role is "Admin" or "SchoolAdministration" or "Principal";

    [HttpGet("options")]
    public async Task<IActionResult> Options(CancellationToken ct)
    {
        if (!access.Current.CanAccessAcademic) return Forbid();
        var viewer = access.Current;
        var build = await db.CanvasDashboardAggregateBuilds.MaxAsync(b => (int?)b.Id, ct);
        var key = $"gradebook-options:{build}:{viewer.UserId}:{viewer.CacheKey}";
        if (cache != null && cache.TryGetValue<object>(key, out var cached)) return Ok(cached);

        var students = access.ApplyStudentScope(db.StudentProfiles.AsNoTracking());
        var enrollments = db.CanvasEnrollments.AsNoTracking().Where(e => e.StudentProfileId != null);
        if (viewer.RestrictsStudents)
            enrollments = enrollments.Where(e => students.Any(student => student.Id == e.StudentProfileId));
        var visibleIds = enrollments.Select(e => e.CanvasCourseId).Distinct();
        var courses = await db.CanvasCourses.AsNoTracking().Where(c => visibleIds.Contains(c.CanvasCourseId))
            .OrderBy(c => c.Name).Select(c => new { Id = c.CanvasCourseId, c.Name,
                Grade = c.CanvasGradeLevel, c.EnrollmentTermName, c.CanvasAccountId }).ToListAsync(ct);
        var courseIds = courses.Select(c => c.Id).ToHashSet();
        var masters = await db.MasterClasses.AsNoTracking()
            .Select(master => new { master.Id, master.Name, Grade = master.GradeLevel,
                CourseIds = master.Courses.Select(c => c.CanvasCourseId).ToList() }).ToListAsync(ct);
        foreach (var master in masters) master.CourseIds.RemoveAll(id => !courseIds.Contains(id));
        var result = new
        {
            Courses = courses,
            MasterClasses = masters.Where(master => master.CourseIds.Count > 0).ToList(),
            Subjects = await CanvasReportFilters.VisibleSubaccounts(db, courses.Where(c => c.CanvasAccountId.HasValue)
                .Select(c => (c.CanvasAccountId!.Value, c.Grade)), ct),
            Cohorts = await students.Where(student => student.Homeroom != null).Select(student => new
            { Grade = student.GradeLevel ?? student.CanvasGradeLevel, student.Homeroom }).Distinct().ToListAsync(ct),
            AcademicYears = courses.Select(course => course.EnrollmentTermName).OfType<string>()
                .Select(label => DashboardPeriodNormalizer.AcademicYear(label)).Where(DashboardPeriodNormalizer.IsAcademicYear)
                .Distinct().OrderDescending().ToList(), CanManageMasterClasses = CanManageMasters
        };
        cache?.Set(key, result, AppMemoryCache.Entry(TimeSpan.FromMinutes(3), size: 2));
        return Ok(result);
    }

    [HttpGet("assignments")]
    public async Task<IActionResult> Assignments(long? courseId, int? masterClassId, string? search, CancellationToken ct,
        [FromQuery] long[]? subjectIds = null)
    {
        if (!access.Current.CanAccessAcademic) return Forbid();
        if (subjectIds is { Length: > 1000 }) return BadRequest();
        var students = access.ApplyStudentScope(db.StudentProfiles.AsNoTracking());
        var query = db.CanvasAssignments.AsNoTracking().Where(assignment => assignment.Published &&
            db.CanvasGradebookDetails.Any(f => f.CanvasAssignmentId == assignment.CanvasAssignmentId &&
                students.Any(student => student.Id == f.StudentProfileId)));
        if (courseId != null) query = query.Where(assignment => assignment.CanvasCourseId == courseId);
        if (masterClassId != null) query = query.Where(assignment => db.MasterClassCourses.Any(course =>
            course.MasterClassId == masterClassId && course.CanvasCourseId == assignment.CanvasCourseId));
        if (subjectIds is { Length: > 0 })
        {
            var ids = await CanvasReportFilters.AccountAndDescendantIds(db, subjectIds, ct);
            query = query.Where(a => a.Course!.CanvasAccountId != null)
                .WhereMatchesAnyValue(a => a.Course!.CanvasAccountId!.Value, ids);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim()[..Math.Min(search.Trim().Length, 100)];
            query = query.Where(assignment => assignment.Name != null && assignment.Name.Contains(term));
        }
        return Ok(await query.OrderBy(assignment => assignment.Name).ThenBy(assignment => assignment.CanvasAssignmentId)
            .Take(500).Select(assignment => new { Id = assignment.CanvasAssignmentId, assignment.Name,
                CourseName = assignment.Course!.Name, assignment.AssignmentGroupName }).ToListAsync(ct));
    }

    [HttpPost("run")]
    public async Task<ActionResult<SubjectGradebookPage>> Run(SubjectGradebookQuery request, CancellationToken ct)
    {
        if (!access.Current.CanAccessAcademic) return Forbid();
        var error = CanvasActivityPeriodFilter.Validate(request.AcademicYear, request.Month, request.WeekStart);
        var category = CanvasReportFilters.CanonicalCategory(request.AssessmentCategory);
        if (error != null || !DashboardPeriodNormalizer.IsAcademicYear(request.AcademicYear) || category is null ||
            request.Term is not ("all" or "hk1" or "hk2") || request.Page < 1 || request.Page > 100000 ||
            request.PageSize is < 1 or > 1000 || request.Grade?.Length > 2 || request.Homeroom?.Length > 100 ||
            request.Status is not ("all" or "submitted" or "missing" or "late" or "unsubmitted" or "excused") ||
            !request.ValidSubjects || !request.AllSubjects && request.SelectedSubjects.Length == 0 &&
                request.CourseId is null && request.MasterClassId is null)
            return BadRequest(new { Message = error ?? "Choose a subject or gradebook and valid report filters." });
        if (request.MasterClassId != null && !await db.MasterClasses.AnyAsync(master =>
            master.Id == request.MasterClassId && master.Courses.Any(), ct)) return NotFound();
        var snapshot = await db.CanvasDashboardAggregateBuilds.AsNoTracking()
            .Where(b => b.SchemaVersion >= CanvasDashboardAggregateService.ReportSchemaVersion)
            .Select(b => (int?)b.Id).MaxAsync(ct);
        if (snapshot == null) return StatusCode(503, new { Message = "Gradebook publication pending." });
        if (request.SnapshotId.HasValue && request.SnapshotId != snapshot) return Conflict();

        var students = access.ApplyStudentScope(db.StudentProfiles.AsNoTracking());
        var courses = db.CanvasCourses.AsNoTracking();
        if (request.CourseId != null) courses = courses.Where(c => c.CanvasCourseId == request.CourseId);
        if (request.MasterClassId != null) courses = courses.Where(c => db.MasterClassCourses.Any(link =>
            link.MasterClassId == request.MasterClassId && link.CanvasCourseId == c.CanvasCourseId));
        if (request.SelectedSubjects.Length > 0)
        {
            var ids = await CanvasReportFilters.AccountAndDescendantIds(db, request.SelectedSubjects, ct);
            courses = courses.Where(c => c.CanvasAccountId != null).WhereMatchesAnyValue(c => c.CanvasAccountId!.Value, ids);
        }
        if (!string.IsNullOrEmpty(request.Homeroom)) students = students.Where(s => s.Homeroom == request.Homeroom);
        var roster = students.Select(student => new { student.Id, Grade = student.GradeLevel ?? student.CanvasGradeLevel });
        var year = DashboardPeriodNormalizer.AcademicYear(request.AcademicYear);
        var query = db.CanvasGradebookDetails.AsNoTracking().Where(r => r.AcademicYear == year &&
            courses.Any(c => c.CanvasCourseId == r.CanvasCourseId) && roster.Any(s => s.Id == r.StudentProfileId));
        var totals = db.CanvasGradebookTotals.AsNoTracking().Where(r => r.AcademicYear == year &&
            courses.Any(c => c.CanvasCourseId == r.CanvasCourseId) && roster.Any(s => s.Id == r.StudentProfileId));
        if (request.Term != "all")
        {
            query = query.Where(r => r.Term == request.Term);
            totals = totals.Where(r => r.Term == request.Term);
        }
        if (!string.IsNullOrEmpty(request.Grade))
        {
            query = query.Where(r => roster.Any(s => s.Id == r.StudentProfileId &&
                (s.Grade ?? courses.Where(c => c.CanvasCourseId == r.CanvasCourseId).Select(c => c.CanvasGradeLevel).FirstOrDefault()) == request.Grade));
            totals = totals.Where(r => roster.Any(s => s.Id == r.StudentProfileId &&
                (s.Grade ?? courses.Where(c => c.CanvasCourseId == r.CanvasCourseId).Select(c => c.CanvasGradeLevel).FirstOrDefault()) == request.Grade));
        }
        if (request.AssignmentId != null) query = query.Where(r => r.CanvasAssignmentId == request.AssignmentId);
        else if (!string.IsNullOrWhiteSpace(request.AssignmentSearch))
        {
            var search = request.AssignmentSearch.Trim();
            query = query.Where(r => db.CanvasAssignments.Any(a => a.CanvasAssignmentId == r.CanvasAssignmentId &&
                a.Name != null && a.Name.Contains(search)));
        }
        if (category == "HS1") query = query.Where(r => r.Category != null && r.Category.StartsWith("HS1"));
        else if (category != "all") query = query.Where(r => r.Category == category);
        var range = ReportDateFilter.Range(request.AcademicYear, request.Month, request.WeekStart);
        if (range != null) query = query.Where(r => r.DueAt >= range.Start && r.DueAt < range.End);
        query = request.Status switch
        {
            "excused" => query.Where(r => r.Excused),
            "missing" => query.Where(r => !r.Excused && r.Missing),
            "late" => query.Where(r => !r.Excused && r.Late),
            "submitted" => query.Where(r => !r.Excused && r.Submitted),
            "unsubmitted" => query.Where(r => !r.Excused && !r.Missing && !r.Submitted),
            _ => query
        };

        // Course totals cover roster, class, subject and semester selections. Only narrower
        // assignment filters need to count individual published facts.
        var useTotals = range == null && request.Status == "all" && category == "all" &&
            request.AssignmentId == null && string.IsNullOrWhiteSpace(request.AssignmentSearch);
        var summary = useTotals
            ? await totals.GroupBy(_ => 1).Select(g => new SubjectGradebookSummary(g.Sum(r => r.Total),
                g.Sum(r => r.Submitted), g.Sum(r => r.Missing), g.Sum(r => r.Late), g.Sum(r => r.Excused)))
                .SingleOrDefaultAsync(ct)
            : await query.GroupBy(_ => 1).Select(g => new SubjectGradebookSummary(g.Count(),
                g.Count(r => !r.Excused && r.Submitted), g.Count(r => !r.Excused && r.Missing),
                g.Count(r => !r.Excused && r.Late), g.Count(r => r.Excused))).SingleOrDefaultAsync(ct);
        summary ??= new(0, 0, 0, 0, 0);
        var total = summary.Total;
        var page = Math.Min(request.Page, Math.Max(1, (int)Math.Ceiling(total / (double)request.PageSize)));
        // Page keys first to avoid sorting every wide student profile and gradebook row.
        var slice = (from student in students
                     join r in query on student.Id equals r.StudentProfileId
                     orderby student.Homeroom, student.FullName, student.Id, r.CanvasCourseId, r.CanvasAssignmentId, r.SubmissionKey
                     select r.SubmissionKey).Skip((page - 1) * request.PageSize).Take(request.PageSize);
        var rows = await (from key in slice
            join detail in db.CanvasGradebookDetails on key equals detail.SubmissionKey
            join profile in students on detail.StudentProfileId equals profile.Id
            join a in db.CanvasAssignments on detail.CanvasAssignmentId equals a.CanvasAssignmentId
            join c in courses on detail.CanvasCourseId equals c.CanvasCourseId
            orderby profile.Homeroom, profile.FullName, profile.Id, detail.CanvasCourseId,
                detail.CanvasAssignmentId, detail.SubmissionKey
            select new SubjectGradebookRow(detail.CanvasSubmissionId.ToString(), profile.Id,
                profile.SISStudentCode ?? profile.SISUserId, profile.FullName,
                profile.GradeLevel ?? profile.CanvasGradeLevel, profile.Homeroom,
                detail.CanvasCourseId.ToString(), c.Name ?? "", detail.CanvasAssignmentId.ToString(),
                a.Name ?? "", a.AssignmentGroupName, detail.DueAt, detail.SubmittedAt, detail.Score,
                detail.PointsPossible, detail.Grade, detail.WorkflowState, detail.Missing, detail.Late, detail.Excused))
            .ToListAsync(ct);
        if (!await db.CanvasDashboardAggregateBuilds.AnyAsync(b => b.Id == snapshot, ct)) return Conflict();
        return Ok(new SubjectGradebookPage(rows, summary, total, page, request.PageSize, snapshot.Value));
    }

    [HttpPost("master-classes"), Authorize(Roles = "Admin,SchoolAdministration,Principal")]
    public Task<ActionResult<MasterClassResult>> CreateMaster(SaveMasterClass request, CancellationToken ct) => SaveMaster(null, request, ct);

    [HttpPut("master-classes/{id:int}"), Authorize(Roles = "Admin,SchoolAdministration,Principal")]
    public Task<ActionResult<MasterClassResult>> UpdateMaster(int id, SaveMasterClass request, CancellationToken ct) => SaveMaster(id, request, ct);

    private async Task<ActionResult<MasterClassResult>> SaveMaster(int? id, SaveMasterClass request, CancellationToken ct)
    {
        if (!access.Current.HasAll) return Forbid();
        var grade = TeacherGradeLevels.Canonical(request.GradeLevel);
        if (string.IsNullOrWhiteSpace(request.Name) || grade is null ||
            request.CourseIds is null || request.CourseIds.Count is < 1 or > 500 || request.CourseIds.Any(value => value <= 0))
            return BadRequest(new { Message = "Enter a name, grade and at least one Canvas course." });
        var ids = request.CourseIds.Distinct().ToList();
        var courses = await db.CanvasCourses.WhereMatchesAnyValue(course => course.CanvasCourseId, ids).ToListAsync(ct);
        if (courses.Count != ids.Count || courses.Any(course => course.CanvasGradeLevel is { Length: > 0 } && course.CanvasGradeLevel != grade))
            return BadRequest(new { Message = "All courses must exist and belong to the selected grade." });
        var master = id is null ? new MasterClass() : await db.MasterClasses.Include(master => master.Courses).SingleOrDefaultAsync(master => master.Id == id, ct);
        if (master is null) return NotFound();
        master.Name = request.Name.Trim(); master.GradeLevel = grade;
        foreach (var removed in master.Courses.Where(course => !ids.Contains(course.CanvasCourseId)).ToList())
            db.MasterClassCourses.Remove(removed);
        var existing = master.Courses.Select(course => course.CanvasCourseId).ToHashSet();
        foreach (var courseId in ids.Where(value => !existing.Contains(value)))
            master.Courses.Add(new MasterClassCourse { CanvasCourseId = courseId });
        if (id is null) db.MasterClasses.Add(master);
        await db.SaveChangesAsync(ct);
        var build = await db.CanvasDashboardAggregateBuilds.MaxAsync(b => (int?)b.Id, ct);
        cache?.Remove($"gradebook-options:{build}:{access.Current.UserId}:{access.Current.CacheKey}");
        return Ok(new MasterClassResult(master.Id, master.Name, master.GradeLevel, ids));
    }
}

public sealed record SubjectGradebookQuery
{
    public string AcademicYear { get; init; } = "";
    public string Term { get; init; } = "all";
    public long? CourseId { get; init; }
    public int? MasterClassId { get; init; }
    public long? SubjectId { get; init; }
    public long[] SubjectIds { get; init; } = [];
    public bool AllSubjects { get; init; }
    public int? SnapshotId { get; init; }
    [MaxLength(64)] public string? ReportVersion { get; init; }
    internal long[] SelectedSubjects => SubjectId.HasValue ? [SubjectId.Value] : SubjectIds;
    internal bool ValidSubjects => SubjectIds.Length <= 1000 && SelectedSubjects.All(id => id > 0) &&
        !(SubjectId.HasValue && SubjectIds.Length > 0) && !(AllSubjects && SelectedSubjects.Length > 0);
    [MaxLength(100)] public string? AssignmentSearch { get; init; }
    public long? AssignmentId { get; init; }
    public string? Grade { get; init; }
    public string? Homeroom { get; init; }
    public string AssessmentCategory { get; init; } = "all";
    public string Status { get; init; } = "all";
    public int? Month { get; init; }
    public string? WeekStart { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 20;
}
public sealed record SubjectGradebookSummary(int Total, int Submitted, int Missing, int Late, int Excused);
public sealed record SubjectGradebookRow(string Id, int StudentId, string StudentCode, string Name, string? Grade,
    string? Homeroom, string CourseId, string CourseName, string AssignmentId, string Assignment, string? AssignmentGroup,
    DateTime? DueAt, DateTime? SubmittedAt, double? Score, double? PointsPossible, string? Letter, string? WorkflowState,
    bool Missing, bool Late, bool Excused);
public sealed record SubjectGradebookPage(List<SubjectGradebookRow> Items, SubjectGradebookSummary Summary,
    int TotalCount, int Page, int PageSize, int SnapshotId);
public sealed record SaveMasterClass
{
    [Required, MaxLength(255)] public string Name { get; init; } = "";
    public string GradeLevel { get; init; } = "";
    public List<long> CourseIds { get; init; } = [];
}
public sealed record MasterClassResult(int Id, string Name, string Grade, List<long> CourseIds);
