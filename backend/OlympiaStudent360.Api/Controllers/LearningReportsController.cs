using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Controllers;

/// <summary>
/// Configurable, governed reports over ETL-materialized Canvas facts. Report requests never read
/// CanvasSubmissions or CanvasCourseScores; thresholds are applied to persisted sufficient statistics.
/// </summary>
[Route("api/learning-reports")]
[ApiController]
[Authorize]
public sealed class LearningReportsController(AppDbContext db, UserAccessService access) : ControllerBase
{
    private static readonly HashSet<string> ReportKeys =
    [
        "missing-frequency", "homework-achievement", "reading-completion", "grading-coverage", "class-assessment"
    ];

    private const int MaximumPageSize = 1000;

    [HttpGet("options")]
    public async Task<ActionResult<LearningReportOptions>> Options(CancellationToken cancellationToken)
    {
        if (!access.Current.CanAccessAcademic) return Forbid();
        var visibleFacts = access.ApplyStudentScope(
            db.CanvasDashboardMetricAggregates.AsNoTracking(), item => item.Student);
        var courseIds = await visibleFacts.Select(item => item.CanvasCourseId)
            .Distinct().ToListAsync(cancellationToken);
        var courses = await db.CanvasCourses.AsNoTracking()
            .Where(item => courseIds.Contains(item.CanvasCourseId))
            .OrderBy(item => item.Name)
            .Select(item => new { item.CanvasCourseId, item.Name, item.CanvasAccountId })
            .ToListAsync(cancellationToken);
        var parents = await db.CanvasAccounts.AsNoTracking().ToDictionaryAsync(
            item => item.CanvasAccountId, item => item.ParentAccountId, cancellationToken);
        List<long> Ancestry(long? id)
        {
            var visited = new HashSet<long>();
            while (id is { } accountId && visited.Add(accountId))
                id = parents.GetValueOrDefault(accountId);
            return visited.ToList();
        }
        var assignmentGroups = await db.CanvasAssignments.AsNoTracking()
            .Where(item => courseIds.Contains(item.CanvasCourseId) &&
                item.AssignmentGroupName != null && item.AssignmentGroupName != "")
            .Select(item => new { item.CanvasCourseId, Name = item.AssignmentGroupName! })
            .Distinct().ToListAsync(cancellationToken);
        var groupsByCourse = assignmentGroups.ToLookup(group => group.CanvasCourseId, group => group.Name);
        var groups = assignmentGroups.Select(group => group.Name).Distinct().Order().ToList();
        var courseOptions = courses.Select(course => new LearningCourseOption(course.CanvasCourseId,
            course.Name ?? course.CanvasCourseId.ToString(), Ancestry(course.CanvasAccountId),
            groupsByCourse[course.CanvasCourseId].Order().ToList())).ToList();
        var subaccounts = await CanvasReportFilters.VisibleSubaccounts(db, courseIds, cancellationToken);
        var categories = groups.ToDictionary(group => group,
            group => CanvasReportFilters.AvailableCategoriesForGroups([group]));
        return Ok(new LearningReportOptions(courseOptions, groups, subaccounts,
            CanvasReportFilters.AvailableCategoriesForGroups(groups), categories));
    }

    [HttpGet("assignments")]
    public async Task<ActionResult<List<LearningAssignmentOption>>> Assignments(
        [FromQuery] long[] courseIds, [FromQuery] string? search, [FromQuery] string[] groups,
        [FromQuery] long[] selectedIds, CancellationToken cancellationToken)
    {
        if (!access.Current.CanAccessAcademic) return Forbid();
        if (courseIds.Length is 0 or > 100 || courseIds.Any(id => id <= 0) ||
            groups.Length > 500 || selectedIds.Length > 200) return BadRequest();
        var visible = access.ApplyStudentScope(
            db.CanvasDashboardMetricAggregates.AsNoTracking(), item => item.Student);
        var query = db.CanvasAssignments.AsNoTracking()
            .WhereMatchesAnyValue(item => item.CanvasCourseId, courseIds)
            .Where(item => visible.Any(fact => fact.CanvasAssignmentId == item.CanvasAssignmentId));
        if (groups.Length > 0)
            query = query.WhereMatchesAny(item => item.AssignmentGroupName, groups);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim()[..Math.Min(search.Trim().Length, 80)];
            query = query.Where(item => selectedIds.Contains(item.CanvasAssignmentId) ||
                item.Name != null && item.Name.Contains(term));
        }
        return Ok(await query.OrderByDescending(item => selectedIds.Contains(item.CanvasAssignmentId))
            .ThenBy(item => item.Name).ThenBy(item => item.CanvasAssignmentId).Take(1000)
            .Select(item => new LearningAssignmentOption(item.CanvasAssignmentId,
                item.CanvasCourseId, item.Name ?? item.CanvasAssignmentId.ToString()))
            .ToListAsync(cancellationToken));
    }

    [HttpPost("run")]
    public async Task<ActionResult<LearningReportResult>> Run(
        LearningReportQuery request, CancellationToken cancellationToken)
    {
        if (!access.Current.CanAccessAcademic) return Forbid();
        var error = Validate(request);
        if (error is not null) return BadRequest(error);
        var pageSize = Math.Clamp(request.PageSize, 1, request.Export ? MaximumPageSize : 100);

        // No raw warehouse fallback: an empty ETL aggregate produces an explicit unavailable result.
        if (!await CanvasDashboardAggregateService.HasReadableSnapshotAsync(
                db, cancellationToken, requireActivityDates: request.WeekStart is not null))
            return Ok(new LearningReportResult([], 0, false, "aggregate_unavailable", request.Page, pageSize));

        var year = DashboardPeriodNormalizer.AcademicYear(request.AcademicYear!);
        var facts = access.ApplyStudentScope(
                db.CanvasDashboardMetricAggregates.AsNoTracking(), item => item.Student)
            .Where(item => item.AcademicYear == year);
        if (!string.IsNullOrWhiteSpace(request.Term) && request.Term != "all")
        {
            var term = DashboardPeriodNormalizer.Term(request.Term);
            facts = facts.Where(item => item.Term == term);
        }
        facts = CanvasActivityPeriodFilter.Apply(facts, request.Month, request.WeekStart);
        if (request.CourseIds.Count > 0)
            facts = facts.WhereMatchesAnyValue(item => item.CanvasCourseId, request.CourseIds);
        if (request.SubaccountIds.Count > 0)
        {
            var accountIds = await CanvasReportFilters.AccountAndDescendantIds(
                db, request.SubaccountIds, cancellationToken);
            facts = facts.Where(item => item.Course.CanvasAccountId != null)
                .WhereMatchesAnyValue(item => item.Course.CanvasAccountId!.Value, accountIds);
        }
        var category = CanvasReportFilters.CanonicalCategory(request.AssessmentCategory)!;
        if (category != "all")
        {
            var availableNames = await facts.Where(item => item.Assignment != null &&
                    item.Assignment.AssignmentGroupName != null)
                .Select(item => item.Assignment!.AssignmentGroupName!)
                .Distinct().ToListAsync(cancellationToken);
            var categoryNames = availableNames
                .Where(name => CanvasReportFilters.MatchesCategory(name, category)).ToList();
            facts = facts.Where(item => item.Assignment != null)
                .WhereMatchesAny(item => item.Assignment!.AssignmentGroupName, categoryNames);
        }
        if (request.AssignmentGroupNames.Count > 0)
            facts = facts.Where(item => item.Assignment != null)
                .WhereMatchesAny(item => item.Assignment!.AssignmentGroupName, request.AssignmentGroupNames);

        if (request.AssignmentIds.Count > 0)
            facts = facts.Where(item => item.CanvasAssignmentId != null)
                .WhereMatchesAnyValue(item => item.CanvasAssignmentId!.Value, request.AssignmentIds);
        if ((request.ReportKey == "reading-completion" || request.ReportKey == "class-assessment" && category == "all") && request.AssignmentIds.Count == 0)
            return Ok(new LearningReportResult([], 0, true, "select_assignments", request.Page, pageSize));

        if (request.ReportKey == "grading-coverage")
            return Ok(await GradingCoverage(facts, request, pageSize, cancellationToken));

        if (request.ReportKey == "class-assessment")
            return Ok(await ClassAssessment(facts, request, pageSize, cancellationToken));

        var byCourse = request.ReportKey == "missing-frequency";
        List<HomeworkSummarySubject>? summarySubjects = null;
        List<HomeworkSummaryClass>? classSummary = null;
        if (request.ReportKey == "homework-achievement")
        {
            if (!request.Export)
                (summarySubjects, classSummary) = await HomeworkClassSummary.BuildAsync(db, access, facts, request, cancellationToken);
            if (request.DetailSubjectId is { } subjectId)
            {
                var accountIds = await CanvasReportFilters.AccountAndDescendantIds(db, [subjectId], cancellationToken);
                facts = facts.Where(item => item.Course.CanvasAccountId != null)
                    .WhereMatchesAnyValue(item => item.Course.CanvasAccountId!.Value, accountIds);
            }
            if (request.Grade != null) facts = facts.Where(item => (item.Student.GradeLevel ?? item.Student.CanvasGradeLevel) == request.Grade);
            if (request.Homeroom != null) facts = facts.Where(item => item.Student.Homeroom == request.Homeroom);
        }

        var keys = request.ReportKey switch
        {
            "missing-frequency" => new[] { CanvasDashboardAggregateService.AssignmentsSubmitted,
                CanvasDashboardAggregateService.AssignmentsMissing },
            "homework-achievement" => new[] { CanvasDashboardAggregateService.SubmissionScoreAverage },
            _ => new[] { CanvasDashboardAggregateService.AssignmentsSubmitted,
                CanvasDashboardAggregateService.AssignmentsMissing }
        };
        var grouped = facts.WhereMatchesAny(item => item.MetricKey, keys)
            .GroupBy(item => new
            {
                item.StudentProfileId, item.Student.FullName,
                item.Student.SISUserId, item.Student.Homeroom,
                Grade = item.Student.GradeLevel ?? item.Student.CanvasGradeLevel,
                CourseId = byCourse ? (long?)item.CanvasCourseId : null,
                Course = byCourse ? item.Course.Name : null
            })
            .Select(group => new
            {
                StudentId = group.Key.StudentProfileId,
                Name = group.Key.FullName,
                SisUserId = group.Key.SISUserId,
                group.Key.Homeroom,
                group.Key.Grade,
                group.Key.CourseId,
                group.Key.Course,
                Submitted = group.Sum(item => item.MetricKey == CanvasDashboardAggregateService.AssignmentsSubmitted
                    ? item.ValueSum : 0),
                Missing = group.Sum(item => item.MetricKey == CanvasDashboardAggregateService.AssignmentsMissing
                    ? item.ValueSum : 0),
                ScoreSum = group.Sum(item => item.MetricKey == CanvasDashboardAggregateService.SubmissionScoreAverage
                    ? item.ValueSum : 0),
                ScoreCount = group.Sum(item => item.MetricKey == CanvasDashboardAggregateService.SubmissionScoreAverage
                    ? item.SampleCount : 0)
            });
        grouped = request.ReportKey switch
        {
            "missing-frequency" => grouped.Where(item => item.Submitted + item.Missing > 0 &&
                item.Missing <= request.MaxMissing),
            "homework-achievement" => grouped.Where(item => item.ScoreCount > 0 &&
                item.ScoreSum >= request.MinScore * item.ScoreCount),
            _ => grouped.Where(item => item.Submitted + item.Missing > 0 &&
                item.Submitted * 100 >= request.MinCompletion * (item.Submitted + item.Missing))
        };
        List<MissingClassCount>? missingSummary = null;
        if (byCourse && !request.Export)
        {
            var counts = new Dictionary<(long? Id, string? Course, string? Grade, string? Homeroom), int>();
            var qualifying = grouped.Select(item => new { item.CourseId, item.Course, item.Grade, item.Homeroom });
            await foreach (var row in qualifying.AsAsyncEnumerable().WithCancellation(cancellationToken))
            {
                var key = (row.CourseId, row.Course, row.Grade, row.Homeroom);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
            missingSummary = counts.Select(item =>
                    new MissingClassCount(item.Key.Course, item.Key.Grade, item.Key.Homeroom, item.Value))
                .OrderBy(item => item.Grade).ThenBy(item => item.Homeroom).ThenBy(item => item.Course).ToList();
        }
        var total = await grouped.CountAsync(cancellationToken);
        var pageNumber = Math.Min(request.Page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var page = await grouped.OrderBy(item => item.Grade).ThenBy(item => item.Homeroom)
            .ThenBy(item => item.CourseId).ThenBy(item => item.Name).ThenBy(item => item.StudentId)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var rows = page.Select(item =>
        {
            var score = item.ScoreCount > 0 ? item.ScoreSum / item.ScoreCount : (double?)null;
            var expected = item.Submitted + item.Missing;
            var completion = expected > 0 ? item.Submitted / expected * 100 : (double?)null;
            return new LearningReportRow(item.StudentId, item.SisUserId, item.Name,
                item.Grade, item.Homeroom, (int)item.Missing, (int)item.Submitted,
                0, Round(score), Round(completion), "review", item.Course);
        }).ToList();
        return Ok(new LearningReportResult(rows, total, true, null, pageNumber, pageSize, summarySubjects, classSummary, missingSummary));
    }

    private static async Task<LearningReportResult> GradingCoverage(
        IQueryable<CanvasDashboardMetricAggregate> facts, LearningReportQuery request,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var grouped = facts.Where(item =>
                item.MetricKey == CanvasDashboardAggregateService.AssignmentsSubmitted ||
                item.MetricKey == CanvasDashboardAggregateService.AssignmentsGraded ||
                item.MetricKey == CanvasDashboardAggregateService.SubmittedAssignmentsGraded)
            .GroupBy(item => new { item.CanvasCourseId, item.Course.Name })
            .Select(group => new
            {
                group.Key.CanvasCourseId,
                group.Key.Name,
                Submitted = group.Sum(item => item.MetricKey == CanvasDashboardAggregateService.AssignmentsSubmitted
                    ? item.ValueSum : 0),
                Graded = group.Sum(item => item.MetricKey == CanvasDashboardAggregateService.SubmittedAssignmentsGraded
                    ? item.ValueSum : 0),
                AllGraded = group.Sum(item => item.MetricKey == CanvasDashboardAggregateService.AssignmentsGraded
                    ? item.ValueSum : 0)
            });
        var total = await grouped.CountAsync(cancellationToken);
        var pageNumber = Math.Min(request.Page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var page = await grouped.OrderBy(item => item.Name).ThenBy(item => item.CanvasCourseId)
            .Skip((pageNumber - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        var rows = page.Select(item =>
        {
            var rate = item.Submitted > 0 ? item.Graded / item.Submitted * 100 : (double?)null;
            return new LearningReportRow(null, null, item.Name ?? item.CanvasCourseId.ToString(), null, null, 0,
                (int)item.Submitted, (int)item.Graded, null, Round(rate),
                rate >= request.MinCompletion ? "green" : "review", OfflineGraded: (int)Math.Max(0, item.AllGraded - item.Graded));
        }).ToList();
        return new LearningReportResult(rows, total, true, null, pageNumber, pageSize);
    }

    private static async Task<LearningReportResult> ClassAssessment(
        IQueryable<CanvasDashboardMetricAggregate> facts, LearningReportQuery request, int pageSize, CancellationToken ct)
    {
        var groups = facts.Where(item => item.MetricKey == CanvasDashboardAggregateService.SubmissionScoreAverage &&
                item.Student.Homeroom != null)
            .GroupBy(item => new
            {
                item.Student.Homeroom, Grade = item.Student.GradeLevel ?? item.Student.CanvasGradeLevel,
                item.CanvasCourseId, item.Course.Name
            })
            .Select(group => new
            {
                group.Key.Homeroom, group.Key.Grade, group.Key.CanvasCourseId, group.Key.Name,
                ScoreSum = group.Sum(item => item.ValueSum), Samples = group.Sum(item => item.SampleCount),
                Students = group.Select(item => item.StudentProfileId).Distinct().Count()
            })
            .Where(row => row.Samples > 0);
        var total = await groups.CountAsync(ct);
        var page = Math.Min(request.Page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var result = await groups.OrderBy(row => row.Grade).ThenBy(row => row.Homeroom)
            .ThenBy(row => row.CanvasCourseId).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new LearningReportResult(result.Select(row =>
        {
            var score = row.ScoreSum / row.Samples;
            return new LearningReportRow(null, null, row.Name ?? row.CanvasCourseId.ToString(), row.Grade,
                row.Homeroom, 0, 0, 0, Round(score), null,
                score >= request.MinScore ? "green" : score >= request.MinCompletion ? "amber" : "red",
                ScoredStudents: row.Students);
        }).ToList(), total, true, null, page, pageSize);
    }

    private static double? Round(double? value) => value.HasValue ? Math.Round(value.Value, 1) : null;

    private static string? Validate(LearningReportQuery query)
    {
        if (!ReportKeys.Contains(query.ReportKey)) return "Unknown report type.";
        if (string.IsNullOrWhiteSpace(query.AcademicYear) ||
            !DashboardPeriodNormalizer.IsAcademicYear(
                DashboardPeriodNormalizer.AcademicYear(query.AcademicYear)))
            return "Select a valid academic year.";
        if (!string.IsNullOrWhiteSpace(query.Term) && query.Term != "all" &&
            DashboardPeriodNormalizer.Term(query.Term) is not ("hk1" or "hk2"))
            return "Select a valid reporting term.";
        var activityError = CanvasActivityPeriodFilter.Validate(query.AcademicYear, query.Month, query.WeekStart);
        if (activityError is not null) return activityError;
        if (query.CourseIds is null || query.AssignmentIds is null ||
            query.AssignmentGroupNames is null || query.SubaccountIds is null)
            return "Invalid course or assignment selections.";
        if (query.CourseIds.Count > 100 || query.AssignmentIds.Count > 200 ||
            query.AssignmentGroupNames.Count > 100 || query.SubaccountIds.Count > 50 ||
            query.CourseIds.Any(id => id <= 0) || query.AssignmentIds.Any(id => id <= 0) ||
            query.SubaccountIds.Any(id => id <= 0))
            return "Too many or invalid course or assignment selections.";
        if (query.AssignmentGroupNames.Any(name => string.IsNullOrWhiteSpace(name) || name.Length > 255))
            return "Invalid assignment group selection.";
        if (CanvasReportFilters.CanonicalCategory(query.AssessmentCategory) is null)
            return "Unknown assessment category.";
        if (query.DetailSubjectId is <= 0 || query.Grade != null && TeacherGradeLevels.Canonical(query.Grade) == null || query.Homeroom?.Length > 100)
            return "Invalid class or subject selection.";
        if (query.ReportKey == "class-assessment" && query.MinCompletion > query.MinScore)
            return "The amber threshold must be at most the green threshold.";
        if (query.MaxMissing is < 0 or > 1000 || query.MinScore is < 0 or > 100 ||
            query.MinCompletion is < 0 or > 100)
            return "Invalid report thresholds.";
        var maximumPageSize = query.Export ? MaximumPageSize : 100;
        if (query.Page is < 1 or > 100000 || query.PageSize is < 1 || query.PageSize > maximumPageSize)
            return "Invalid report page.";
        return null;
    }
}

public sealed record LearningReportQuery
{
    public string ReportKey { get; init; } = "missing-frequency";
    public string? AcademicYear { get; init; }
    public string? Term { get; init; } = "all";
    public int? Month { get; init; }
    public string? WeekStart { get; init; }
    public List<long> CourseIds { get; init; } = [];
    public List<long> SubaccountIds { get; init; } = [];
    public string AssessmentCategory { get; init; } = "all";
    public List<long> AssignmentIds { get; init; } = [];
    public List<string> AssignmentGroupNames { get; init; } = [];
    public int MaxMissing { get; init; } = 2;
    public double MinScore { get; init; } = 80;
    public double MinCompletion { get; init; } = 90;
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 15;
    public bool Export { get; init; }
    public long? DetailSubjectId { get; init; }
    public string? Grade { get; init; }
    public string? Homeroom { get; init; }
}

public sealed record LearningCourseOption(long Id, string Name, List<long> AccountIds, List<string> Groups);
public sealed record LearningAssignmentOption(long Id, long CourseId, string Name);
public sealed record LearningReportOptions(List<LearningCourseOption> Courses,
    List<string> AssignmentGroups, List<CanvasReportSubaccountOption> Subaccounts,
    List<string> AssessmentCategories, Dictionary<string, List<string>> GroupCategories);
public sealed record LearningReportRow(int? StudentId, string? SisUserId, string Name,
    string? Grade, string? Homeroom, int Missing, int Submitted, int Graded,
    double? Score, double? Rate, string Status, string? Course = null, int OfflineGraded = 0, int ScoredStudents = 0);
public sealed record MissingClassCount(string? Course, string? Grade, string? Homeroom, int Students);
public sealed record LearningReportResult(List<LearningReportRow> Rows, int TotalCount,
    bool AggregateAvailable, string? Notice, int Page, int PageSize,
    List<HomeworkSummarySubject>? SummarySubjects = null, List<HomeworkSummaryClass>? ClassSummary = null, List<MissingClassCount>? MissingSummary = null);
