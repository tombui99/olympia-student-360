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
        var key = $"gradebook-options:{viewer.UserId}:{viewer.CacheKey}";
        if (cache != null && cache.TryGetValue<object>(key, out var cached)) return Ok(cached);

        var students = access.ApplyStudentScope(db.StudentProfiles.AsNoTracking());
        var enrollments = db.CanvasEnrollments.AsNoTracking().Where(e => e.StudentProfileId != null);
        if (viewer.RestrictsStudents)
            enrollments = enrollments.Where(e => students.Any(student => student.Id == e.StudentProfileId));
        var visibleIds = enrollments.Select(e => e.CanvasCourseId).Distinct();
        var courses = await db.CanvasCourses.AsNoTracking().Where(c => visibleIds.Contains(c.CanvasCourseId))
            .OrderBy(c => c.Name).Select(c => new { Id = c.CanvasCourseId, c.Name,
                Grade = c.CanvasGradeLevel, c.EnrollmentTermName, c.CanvasAccountId }).ToListAsync(ct);
        var masters = await db.MasterClasses.AsNoTracking()
            .Select(master => new { master.Id, master.Name, Grade = master.GradeLevel,
                CourseIds = master.Courses.Where(c => visibleIds.Contains(c.CanvasCourseId))
                    .Select(c => c.CanvasCourseId).ToList() }).ToListAsync(ct);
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
        cache?.Set(key, result, AppMemoryCache.Entry(TimeSpan.FromSeconds(30), size: 2));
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
            db.CanvasEnrollments.Any(enrollment => enrollment.CanvasCourseId == assignment.CanvasCourseId &&
                enrollment.StudentProfileId != null && students.Any(student => student.Id == enrollment.StudentProfileId)));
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
        var query = access.ApplyStudentScope(db.CanvasSubmissions.AsNoTracking(), row => row.Student)
            .Where(row => row.StudentProfileId != null && row.Assignment != null && row.Assignment.Published);
        if (request.CourseId != null) query = query.Where(row => row.CanvasCourseId == request.CourseId);
        if (request.MasterClassId != null) query = query.Where(row => db.MasterClassCourses.Any(course =>
            course.MasterClassId == request.MasterClassId && course.CanvasCourseId == row.CanvasCourseId));
        if (request.SelectedSubjects.Length > 0)
        {
            var ids = await CanvasReportFilters.AccountAndDescendantIds(db, request.SelectedSubjects, ct);
            query = query.Where(row => row.Assignment!.Course!.CanvasAccountId != null)
                .WhereMatchesAnyValue(row => row.Assignment!.Course!.CanvasAccountId!.Value, ids);
        }
        if (request.Grade is { Length: > 0 }) query = query.Where(row =>
            (row.Student!.GradeLevel ?? row.Student.CanvasGradeLevel ?? row.Assignment!.Course!.CanvasGradeLevel) == request.Grade);
        if (request.Homeroom is { Length: > 0 }) query = query.Where(row => row.Student!.Homeroom == request.Homeroom);
        if (request.AssignmentId != null) query = query.Where(row => row.CanvasAssignmentId == request.AssignmentId);
        else if (!string.IsNullOrWhiteSpace(request.AssignmentSearch))
        {
            var search = request.AssignmentSearch.Trim();
            query = query.Where(row => row.Assignment!.Name != null && row.Assignment.Name.Contains(search));
        }
        if (category != "all")
        {
            var names = await query.Select(row => row.Assignment!.AssignmentGroupName).Distinct().ToListAsync(ct);
            query = query.WhereMatchesAny(row => row.Assignment!.AssignmentGroupName,
                names.Where(name => CanvasReportFilters.MatchesCategory(name, category)).OfType<string>().ToList());
        }
        var period = await new CanvasReportingPeriodService(db).ResolveAsync(request.AcademicYear, request.Term);
        var aliases = (await db.CanvasCourses.Select(course => course.EnrollmentTermName).Distinct().ToListAsync(ct))
            .OfType<string>().Where(label => DashboardPeriodNormalizer.AcademicYear(label) == request.AcademicYear).ToList();
        var (yearStart, yearEnd) = DashboardPeriodNormalizer.AcademicYearRange(request.AcademicYear);
        query = query.WhereMatchesAny(row => row.Assignment!.Course!.EnrollmentTermName, aliases,
            row => (row.CachedDueDate ?? row.Assignment!.DueAt) >= yearStart &&
                (row.CachedDueDate ?? row.Assignment!.DueAt) < yearEnd);
        query = query.Where(row => (row.CachedDueDate ?? row.Assignment!.DueAt) == null ||
            (row.CachedDueDate ?? row.Assignment!.DueAt) >= yearStart &&
            (row.CachedDueDate ?? row.Assignment!.DueAt) < yearEnd);
        // A work item's due date (including Canvas's student override) owns its reporting period.
        // Undated work stays available only without a week/month/semester selection.
        var range = ReportDateFilter.Range(request.AcademicYear, request.Month, request.WeekStart);
        if (range != null || request.Term != "all")
        {
            var start = range?.Start > period.Start ? range.Start : period.Start;
            var end = range?.End < period.End ? range.End : period.End;
            query = query.Where(row => (row.CachedDueDate ?? row.Assignment!.DueAt) >= start &&
                (row.CachedDueDate ?? row.Assignment!.DueAt) < end);
        }
        query = request.Status switch
        {
            "excused" => query.Where(row => row.Excused == true),
            "missing" => query.Where(row => row.Excused != true && row.Missing),
            "late" => query.Where(row => row.Excused != true && row.Late),
            "submitted" => query.Where(row => row.Excused != true && (row.SubmittedAt != null ||
                row.WorkflowState == "submitted" || row.WorkflowState == "graded" || row.WorkflowState == "pending_review")),
            "unsubmitted" => query.Where(row => row.Excused != true && !row.Missing && row.SubmittedAt == null &&
                row.WorkflowState != "submitted" && row.WorkflowState != "graded" && row.WorkflowState != "pending_review"),
            _ => query
        };
        var summary = await query.GroupBy(_ => 1).Select(group => new SubjectGradebookSummary(group.Count(),
            group.Count(row => row.Excused != true && (row.SubmittedAt != null || row.WorkflowState == "submitted" || row.WorkflowState == "graded" || row.WorkflowState == "pending_review")),
            group.Count(row => row.Excused != true && row.Missing), group.Count(row => row.Excused != true && row.Late),
            group.Count(row => row.Excused == true))).SingleOrDefaultAsync(ct) ?? new(0, 0, 0, 0, 0);
        var total = summary.Total;
        var page = Math.Min(request.Page, Math.Max(1, (int)Math.Ceiling(total / (double)request.PageSize)));
        var rows = await query.OrderBy(row => row.Student!.Homeroom).ThenBy(row => row.Student!.FullName)
            .ThenBy(row => row.CanvasCourseId).ThenBy(row => row.CanvasAssignmentId).ThenBy(row => row.Id)
            .Skip((page - 1) * request.PageSize).Take(request.PageSize).Select(row => new SubjectGradebookRow(
                row.CanvasSubmissionId.ToString(), row.StudentProfileId!.Value, row.Student!.SISStudentCode ?? row.Student.SISUserId,
                row.Student.FullName, row.Student.GradeLevel ?? row.Student.CanvasGradeLevel, row.Student.Homeroom,
                row.CanvasCourseId.ToString(), row.Assignment!.Course!.Name ?? "", row.CanvasAssignmentId.ToString(),
                row.Assignment.Name ?? "", row.Assignment.AssignmentGroupName, row.CachedDueDate ?? row.Assignment.DueAt,
                row.SubmittedAt, row.Excused != true && row.WorkflowState == "graded" ? row.Score : null,
                row.Assignment.PointsPossible, row.Grade, row.WorkflowState, row.Missing, row.Late, row.Excused == true)).ToListAsync(ct);
        return Ok(new SubjectGradebookPage(rows, summary, total, page, request.PageSize));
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
        cache?.Remove($"gradebook-options:{access.Current.UserId}:{access.Current.CacheKey}");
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
    int TotalCount, int Page, int PageSize);
public sealed record SaveMasterClass
{
    [Required, MaxLength(255)] public string Name { get; init; } = "";
    public string GradeLevel { get; init; } = "";
    public List<long> CourseIds { get; init; } = [];
}
public sealed record MasterClassResult(int Id, string Name, string Grade, List<long> CourseIds);
