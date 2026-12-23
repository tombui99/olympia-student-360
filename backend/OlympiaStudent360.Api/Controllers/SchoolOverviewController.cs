using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Core.Services;
using OlympiaStudent360.Api.Data;
using OlympiaStudent360.Api.SisSync;

namespace OlympiaStudent360.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin,SchoolAdministration")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/reports/school-overview")]
public sealed class SchoolOverviewController(AppDbContext db, IMemoryCache? cache = null) : ControllerBase
{
    private const string Unassigned = "—";
    private const decimal PrimaryBenchmark = 50;
    private const int OperationsBreakdownLimit = 5;
    private IMemoryCache? SchoolWideCache => db.RestrictAcademicSubjects ? null : cache;

    [HttpGet]
    public async Task<ActionResult<SchoolOverview>> Summary(string? year = null, string term = "all", string view = "school",
        CancellationToken ct = default, bool includeOperations = true)
    {
        if (!ValidPeriod(year, term) || view is not ("school" or "bod")) return BadRequest();
        var board = view == "bod";
        var currentYear = DashboardPeriodNormalizer.AcademicYear(DateTime.UtcNow);
        var (years, sisYears) = await ReadPeriods(currentYear, ct);
        year = year is null ? currentYear : DashboardPeriodNormalizer.AcademicYear(year);
        if (!years.Contains(year)) years = [year, .. years];

        var data = await Load(year, term, ct, sisYears);
        var grades = data.Academics.Select(row => row.Grade).Concat(data.Safety.Keys)
            .Concat(data.IsCurrent ? data.Roster.Values.Select(row => row.Grade) : [])
            .Distinct().OrderBy(GradeOrder).ThenBy(value => value);
        var gradeRows = board ? [] : grades.Select(grade => new SchoolOverviewGrade(grade, Measures(data, grade))).ToArray();

        var subjects = board ? [] : data.Academics.Where(row => row.SubjectKey is not null)
            .GroupBy(row => new { row.Grade, row.SubjectKey, row.Source })
            .OrderBy(group => GradeOrder(group.Key.Grade)).ThenBy(group => group.Key.Grade)
            .ThenBy(group => group.First().Subject).ThenBy(group => group.Key.Source)
            .Select(group => new SchoolOverviewSubject(group.Key.Grade, group.Key.SubjectKey!,
                group.First().Subject!, group.Key.Source, Attainment(group).FirstOrDefault()?.Rate, OnTime(group))).ToArray();

        var levels = board ? SchoolLevels(data) : [];
        var operations = includeOperations ? await ReadOperations(year, term, board, ct) : null;
        return Ok(new SchoolOverview(year, term, years, data.CanvasBenchmark, PrimaryBenchmark, data.CanvasAsOf,
            await DashboardSyncFreshness.LatestSuccessfulSisAtUtcAsync(db, ct), data.RiskAsOf,
            Measures(data), gradeRows, subjects, levels, operations?.Clinic, operations?.Transport ?? new(null, null)));
    }

    private async Task<OverviewPeriods> ReadPeriods(string currentYear, CancellationToken ct)
    {
        var key = $"school-overview-periods:{currentYear}";
        if (SchoolWideCache?.TryGetValue<OverviewPeriods>(key, out var cached) == true && cached != null) return cached;

        var sisYears = await PrimaryYears(ct);
        var operationsYears = await db.ImportedReportAggregates.AsNoTracking()
            .Where(row => row.Source == "student-health-visits" || row.Source == "sis-bus-attendance" ||
                row.Source == "student-bus-attendance")
            .Select(row => row.EventDay.Month >= DashboardPeriodNormalizer.SchoolYearStartMonth
                ? row.EventDay.Year : row.EventDay.Year - 1)
            .Distinct().ToListAsync(ct);
        var years = (await db.AcademicPeriods.AsNoTracking().Select(row => row.AcademicYear).Distinct().ToListAsync(ct))
            .Concat(await db.CanvasDashboardMetricAggregates.AsNoTracking()
                .Where(row => row.MetricKey == CanvasDashboardAggregateService.FinalScoreAverage)
                .Select(row => row.AcademicYear).Distinct().ToListAsync(ct))
            .Concat(sisYears.Values).Concat(operationsYears.Select(year => $"{year:D4}-{year + 1:D4}"))
            .Append(currentYear).Select(DashboardPeriodNormalizer.AcademicYear)
            .Where(DashboardPeriodNormalizer.IsAcademicYear).Distinct().OrderDescending().ToArray();
        var result = new OverviewPeriods(years, sisYears);
        SchoolWideCache?.Set(key, result, AppMemoryCache.Entry(TimeSpan.FromSeconds(30)));
        return result;
    }

    [HttpGet("operations")]
    public async Task<ActionResult<SchoolOverviewOperations>> Operations(string? year = null, string term = "all",
        string view = "school", CancellationToken ct = default)
    {
        if (!ValidPeriod(year, term) || view is not ("school" or "bod")) return BadRequest();
        year = year is null ? DashboardPeriodNormalizer.AcademicYear(DateTime.UtcNow) : DashboardPeriodNormalizer.AcademicYear(year);
        return Ok(await ReadOperations(year, term, view == "bod", ct));
    }

    private async Task<SchoolOverviewOperations> ReadOperations(string year, string term, bool board, CancellationToken ct)
    {
        var schema = await db.ImportedReportBuilds.AsNoTracking().MaxAsync(row => (int?)row.SchemaVersion, ct);
        if (schema == null) return new(null, new(null, null));
        var (start, end) = DashboardPeriodNormalizer.PeriodRange(year, term);
        var clinic = await ReadClinic(start, end, board, ct);
        var transport = await ReadTransport(start, end, board, schema.Value, ct);
        return new(clinic, transport);
    }

    private async Task<SchoolOverviewClinic> ReadClinic(DateTime start, DateTime end, bool board, CancellationToken ct)
    {
        var visits = OperationsFacts("student-health-visits", start, end);
        var groups = await visits.GroupBy(row => new { Grade = board ? null : row.Grade, row.Category })
            .Select(group => new
            {
                group.Key.Grade, group.Key.Category, Visits = group.Sum(row => row.RecordCount)
            }).ToListAsync(ct);
        var classified = groups.Select(row => new
        {
            Grade = Label(row.Grade), row.Visits,
            Injuries = row.Category?.StartsWith("Chấn thương", StringComparison.OrdinalIgnoreCase) == true ? row.Visits : 0
        }).ToArray();
        var byGrade = board ? [] : classified.GroupBy(row => row.Grade)
            .Select(group => new SchoolOverviewClinicGrade(group.Key,
                group.Sum(row => row.Visits), group.Sum(row => row.Injuries)))
            .OrderByDescending(row => row.Visits).ThenBy(row => GradeOrder(row.Grade)).ThenBy(row => row.Grade)
            .Take(OperationsBreakdownLimit).ToArray();
        var students = await visits.Select(row => row.StudentKey).Distinct().CountAsync(ct);
        return new SchoolOverviewClinic(classified.Sum(row => row.Visits), students,
            classified.Sum(row => row.Injuries), byGrade);
    }

    private async Task<SchoolOverviewTransport> ReadTransport(DateTime start, DateTime end, bool board,
        int importedSchema, CancellationToken ct)
    {
        var exceptions = await OperationsFacts("student-bus-attendance", start, end)
            .SumAsync(row => (int?)row.RecordCount, ct) ?? 0;
        var tripsReady = importedSchema >= ReportRefreshPlan.ImportedSchemaVersion &&
            await SisBusAttendanceController.SourceAvailableAsync(db, ct);
        var trips = tripsReady ? await SisBusAttendanceController.SummarizeAsync(
            OperationsFacts("sis-bus-attendance", start, end), "route", board ? 0 : OperationsBreakdownLimit, ct) : null;
        return new SchoolOverviewTransport(trips, exceptions);
    }

    private IQueryable<ImportedReportAggregate> OperationsFacts(string source, DateTime start, DateTime end) =>
        db.ImportedReportAggregates.AsNoTracking()
            .Where(row => row.Source == source && row.EventDay >= start && row.EventDay < end);

    [HttpGet("detail")]
    public async Task<ActionResult<SchoolOverviewDetail>> Detail(string year, string term, string grade,
        string? subject = null, CancellationToken ct = default, int studentPage = 1, int studentPageSize = 20)
    {
        if (!ValidPeriod(year, term) || string.IsNullOrWhiteSpace(grade) || grade.Length > 50 || subject?.Length > 160 ||
            studentPage < 1 || studentPageSize is < 1 or > 100)
            return BadRequest();

        var data = await Load(DashboardPeriodNormalizer.AcademicYear(year), term, ct);
        var academics = data.Academics.Where(row => row.Grade == grade && (subject == null || row.SubjectKey == subject))
            .ToArray();
        var roster = data.Roster.Values.Where(row => row.Grade == grade).ToArray();
        var homerooms = academics.Select(row => row.Homeroom)
            .Concat(subject == null && data.IsCurrent ? roster.Select(row => row.Homeroom) : [])
            .Distinct().Order().Select(homeroom =>
            {
                var members = roster.Where(row => row.Homeroom == homeroom).ToArray();
                var group = academics.Where(row => row.Homeroom == homeroom).ToArray();
                var showRoster = subject == null && data.IsCurrent;
                var flagged = showRoster && data.RiskAsOf != null
                    ? members.Where(row => data.Flags.ContainsKey(row.Id)).ToArray() : null;
                return new SchoolOverviewHomeroom(homeroom, showRoster ? members.Length : null,
                    Attainment(group), OnTime(group), flagged?.Length,
                    flagged?.Count(row => data.WithSupport.Contains(row.Id)));
            }).ToArray();

        var ids = subject == null && data.RiskAsOf != null
            ? roster.Where(row => data.Flags.ContainsKey(row.Id)).Select(row => row.Id).ToArray()
            : [];
        studentPage = Math.Min(studentPage, Math.Max(1, (ids.Length + studentPageSize - 1) / studentPageSize));
        var students = Array.Empty<SchoolOverviewStudent>();
        if (ids.Length > 0)
        {
            var names = await db.StudentProfiles.AsNoTracking().WhereMatchesAnyValue(row => row.Id, ids)
                .OrderBy(row => row.FullName).ThenBy(row => row.Id)
                .Skip((studentPage - 1) * studentPageSize).Take(studentPageSize)
                .Select(row => new { row.Id, row.FullName }).ToListAsync(ct);
            students = names.Select(row => new SchoolOverviewStudent(row.Id, row.FullName,
                data.Roster[row.Id].Homeroom, data.Flags[row.Id], data.WithSupport.Contains(row.Id))).ToArray();
        }
        return Ok(new SchoolOverviewDetail(homerooms, students, ids.Length, studentPage, studentPageSize));
    }

    private async Task<OverviewData> Load(string year, string term, CancellationToken ct,
        Dictionary<string, string>? sisYears = null)
    {
        // Reuse the school-wide period snapshot briefly for drill-downs and student paging.
        var key = $"school-overview:{year}:{term}";
        if (SchoolWideCache?.TryGetValue<OverviewData>(key, out var cached) == true && cached != null) return cached;

        var now = DateTime.UtcNow;
        var current = year == DashboardPeriodNormalizer.AcademicYear(now);
        var (start, end) = DashboardPeriodNormalizer.PeriodRange(year, term);
        var profiles = db.StudentProfiles.AsNoTracking().CurrentRoster(db);
        var roster = await profiles.Select(row => new
            { row.Id, Grade = row.GradeLevel ?? row.CanvasGradeLevel, row.Homeroom })
            .ToDictionaryAsync(row => row.Id, row => new RosterMember(row.Id, Label(row.Grade), Label(row.Homeroom)), ct);

        var threshold = await db.StudentClassificationSettings.AsNoTracking().OrderBy(row => row.Id)
            .Select(row => (decimal?)row.HighRiskCanvasAverageBelow).FirstOrDefaultAsync(ct)
            ?? new StudentClassificationSettingsDto().HighRiskCanvasAverageBelow;
        var canvasAsOf = await CanvasDashboardAggregateService.HasReadableSnapshotAsync(db, ct)
            ? Utc(await db.CanvasDashboardAggregateBuilds.AsNoTracking().MaxAsync(row => (DateTime?)row.CompletedAtUtc, ct))
            : null;

        var academic = await ReadPrimary(year, term, sisYears ?? await PrimaryYears(ct), ct);
        if (canvasAsOf != null)
            academic.AddRange(await ReadCanvas(year, term, threshold, roster, current, ct));

        var importedReady = await db.ImportedReportBuilds.AsNoTracking().AnyAsync(ct);
        var behaviourTypes = importedReady ? await db.ImportedReportAggregates.AsNoTracking()
            .Where(row => row.Source == "student-behaviours" && row.Category == "Concerning" &&
                row.EventDay >= start && row.EventDay < end)
            .GroupBy(row => new { row.Grade, row.Type })
            .Select(group => new { group.Key.Grade, group.Key.Type, Count = group.Sum(row => row.RecordCount) })
            .ToListAsync(ct) : [];
        var safety = behaviourTypes.Where(row => row.Type?.StartsWith("An toàn_", StringComparison.OrdinalIgnoreCase) == true)
            .GroupBy(row => Label(row.Grade)).ToDictionary(group => group.Key, group => group.Sum(row => row.Count));
        var flags = new Dictionary<int, string>();
        var withSupport = new HashSet<int>();
        DateTime? riskAsOf = null;
        if (current && importedReady)
        {
            var snapshots = db.StudentRiskSnapshots.AsNoTracking().Where(row =>
                row.AcademicYear == year && row.Term == term && profiles.Any(student => student.Id == row.StudentProfileId));
            riskAsOf = Utc(await snapshots.MaxAsync(row => (DateTime?)row.AsOfUtc, ct));
            flags = await snapshots.Where(row => row.RiskLevelWithBus == "High" || row.RiskLevelWithBus == "Medium")
                .ToDictionaryAsync(row => row.StudentProfileId, row => row.RiskLevelWithBus, ct);

            withSupport = (await db.StudentSupportActions.AsNoTracking()
                .Where(row => row.AcademicYear == year && row.ActionDate <= now &&
                    (row.Status == "Planned" || row.Status == "InProgress" || row.Status == "FollowUpRequired"))
                .Where(row => term == "all" || row.Term == term ||
                    (row.Term == null && row.ActionDate >= start && row.ActionDate < end))
                .WhereMatchesAnyValue(row => row.StudentProfileId, flags.Keys.ToArray())
                .Select(row => row.StudentProfileId).Distinct().ToListAsync(ct)).ToHashSet();
        }

        var cohorts = academic.GroupBy(row => new { row.Grade, row.Homeroom, row.SubjectKey, row.Subject, row.Source })
            .Select(group => new AcademicCohort(group.Key.Grade, group.Key.Homeroom, group.Key.SubjectKey,
                group.Key.Subject, group.Key.Source, group.Count(row => row.Meets == true),
                group.Count(row => row.Meets.HasValue), group.Sum(row => row.OnTime), group.Sum(row => row.Submitted)))
            .ToArray();
        var result = new OverviewData(current, roster, cohorts, threshold, canvasAsOf, riskAsOf, importedReady,
            safety, flags, withSupport);
        SchoolWideCache?.Set(key, result, AppMemoryCache.Entry(TimeSpan.FromSeconds(30), size: 12));
        return result;
    }

    private async Task<List<AcademicResult>> ReadCanvas(string year, string term, decimal threshold,
        Dictionary<int, RosterMember> roster, bool current, CancellationToken ct)
    {
        // Reduce the published facts to one row per student/course before grouping the cohorts.
        var rows = await db.CanvasLeadershipReportAggregates.AsNoTracking()
            .Where(row => row.AcademicYear == year && (term == "all" || row.Term == term))
            .GroupBy(row => new { row.StudentProfileId, row.CanvasCourseId, row.Course.CanvasAccountId,
                row.Course.CanvasGradeLevel, Grade = row.Student.GradeLevel ?? row.Student.CanvasGradeLevel })
            .Select(group => new
            {
                group.Key, Submitted = group.Sum(row => row.Submitted), Late = group.Sum(row => row.Late),
                Total = group.Sum(row => row.IsFinalCourseScore ? row.ScoreSum : 0),
                Scores = group.Sum(row => row.IsFinalCourseScore ? row.ScoreCount : 0)
            }).ToListAsync(ct);

        var options = await CanvasReportFilters.VisibleSubaccounts(db,
            rows.Select(row => row.Key.CanvasCourseId).Distinct().ToArray(), ct);
        var subjects = options.SelectMany(option => option.AccountIds.Select(id => (id, option)))
            .ToDictionary(pair => pair.id, pair => pair.option);

        return rows.Select(row =>
        {
            roster.TryGetValue(row.Key.StudentProfileId, out var student);
            var grade = current ? student?.Grade ?? Label(row.Key.Grade ?? row.Key.CanvasGradeLevel)
                : Label(row.Key.CanvasGradeLevel ?? row.Key.Grade);
            var subject = row.Key.CanvasAccountId is long id ? subjects.GetValueOrDefault(id) : null;
            // Grades 1–4 use SchoolOnline for attainment. Canvas assignment engagement is still valid.
            bool? meets = row.Scores == 0 || IsPrimary(grade) ? null
                : Math.Round(row.Total / row.Scores, 1) >= (double)threshold;
            return new AcademicResult(grade, current ? student?.Homeroom ?? Unassigned : Unassigned,
                subject is null ? null : $"canvas:{subject.Id}", subject?.Name, "canvas",
                meets, Math.Clamp(row.Submitted - row.Late, 0, row.Submitted), row.Submitted);
        }).ToList();
    }

    private static IQueryable<SisWarehouseRecord> PrimaryMarks(IQueryable<SisWarehouseRecord> source) => source.AsNoTracking()
        .Where(row => row.Endpoint == SisEndpoints.Gradebooks && !row.IsDeleted && row.SchoolYearId != null &&
            (row.RecordType == "1" || row.RecordType == "2" || row.RecordType == "3" || row.RecordType == "4"));

    private async Task<Dictionary<string, string>> PrimaryYears(CancellationToken ct)
    {
        var samples = PrimaryMarks(db.SisWarehouseRecords).GroupBy(row => row.SchoolYearId)
            .Select(group => group.Min(row => row.Id));
        var years = await db.SisWarehouseRecords.AsNoTracking().Where(row => samples.Contains(row.Id))
            .Select(row => new { YearId = row.SchoolYearId!, row.PayloadJson }).ToListAsync(ct);
        return years.ToDictionary(row => row.YearId, row =>
        {
            using var document = JsonDocument.Parse(row.PayloadJson);
            return DashboardPeriodNormalizer.AcademicYear(SisGradebookCell.SchoolYearName(document.RootElement));
        });
    }

    private async Task<List<AcademicResult>> ReadPrimary(string year, string term, Dictionary<string, string> sisYears,
        CancellationToken ct)
    {
        var ids = sisYears.Where(pair => pair.Value == year).Select(pair => pair.Key).ToArray();
        if (ids.Length == 0) return [];
        // The warehouse keeps all assessment cells as JSON. Only published final stages
        // contribute here, so filter those in MySQL before transferring their documents.
        var finalMarks = db.SisWarehouseRecords.FromSql($"""
            SELECT * FROM `SisWarehouseRecords`
            WHERE CAST(TRIM(JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.stage'))) AS BINARY) IN ('FINAL', 'FULL')
              AND (CAST(TRIM(JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.semester'))) AS BINARY) = 'SEMESTER_1' AND {term} <> 'hk2'
                OR CAST(TRIM(JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.semester'))) AS BINARY) = 'SEMESTER_2' AND {term} <> 'hk1'
                OR CAST(TRIM(JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.semester'))) AS BINARY) = 'FULL_YEAR' AND {term} = 'all')
            """);
        var documents = PrimaryMarks(finalMarks).WhereMatchesAny(row => row.SchoolYearId, ids)
            .Select(row => new { row.RecordType, row.PayloadJson, row.StudentUserId });
        var marks = new List<(string Student, int Period, AcademicResult Result)>();
        await foreach (var row in documents.AsAsyncEnumerable().WithCancellation(ct))
        {
            if (string.IsNullOrWhiteSpace(row.StudentUserId)) continue;
            using var document = JsonDocument.Parse(row.PayloadJson);
            var mark = SisGradebookCell.Read(document.RootElement, row.RecordType!);
            if (mark.Stage is not ("FINAL" or "FULL")) continue;
            var period = mark.Semester switch
            {
                "FULL_YEAR" when term == "all" => 3,
                "SEMESTER_2" when term != "hk1" => 2,
                "SEMESTER_1" when term != "hk2" => 1,
                _ => 0
            };
            if (period == 0) continue;
            bool? meets = mark.Letter?.Trim().ToUpperInvariant() switch
            {
                "T" or "H" or "HOÀN THÀNH TỐT" or "HOÀN THÀNH" => true,
                "C" or "CHT" or "CHƯA HOÀN THÀNH" => false,
                _ => mark.Score is decimal score && mark.MaxScore is > 0
                    ? score / mark.MaxScore.Value * 100 >= PrimaryBenchmark : null
            };
            if (meets.HasValue)
                marks.Add((row.StudentUserId, period, new AcademicResult(mark.GradeLevel, Label(mark.Homeroom),
                    $"sis:{mark.SubjectId}", mark.Subject, "sis", meets, 0, 0)));
        }
        return marks.GroupBy(mark => (mark.Student, mark.Result.Grade, mark.Result.SubjectKey))
            .SelectMany(group =>
            {
                var latestPeriod = group.Max(mark => mark.Period);
                return group.Where(mark => mark.Period == latestPeriod).Select(mark => mark.Result);
            }).ToList();
    }

    private static SchoolOverviewMeasures Measures(OverviewData data, string? grade = null)
    {
        var roster = data.Roster.Values.Where(row => grade == null || row.Grade == grade).ToArray();
        var academic = data.Academics.Where(row => grade == null || row.Grade == grade).ToArray();
        var flagged = data.RiskAsOf == null ? null : roster.Where(row => data.Flags.ContainsKey(row.Id)).ToArray();
        return new SchoolOverviewMeasures(grade == null || data.IsCurrent ? roster.Length : null, Attainment(academic),
            OnTime(academic), flagged?.Length, flagged == null ? null
                : new SchoolOverviewRate(flagged.Count(row => data.WithSupport.Contains(row.Id)), flagged.Length),
            !data.ImportedReady ? null : grade == null ? data.Safety.Values.Sum() : data.Safety.GetValueOrDefault(grade));
    }

    private static SchoolOverviewLevel[] SchoolLevels(OverviewData data)
    {
        var byLevel = data.Academics.ToLookup(row => SchoolLevel(row.Grade));
        var enrolled = data.Roster.Values.ToLookup(row => SchoolLevel(row.Grade));
        return new[] { "primary", "middle", "high", "other" }
            .Where(level => byLevel.Contains(level) || (data.IsCurrent && enrolled.Contains(level)))
            .Select(level => new SchoolOverviewLevel(level, data.IsCurrent ? enrolled[level].Count() : null,
                Attainment(byLevel[level]), OnTime(byLevel[level]))).ToArray();
    }

    private static SchoolOverviewAttainment[] Attainment(IEnumerable<AcademicCohort> rows) => rows
        .Where(row => row.Scored > 0).GroupBy(row => new
        {
            row.Source,
            Level = SchoolLevel(row.Grade)
        }).Select(group => new SchoolOverviewAttainment(group.Key.Source, group.Key.Level,
            new SchoolOverviewRate(group.Sum(row => row.Met), group.Sum(row => row.Scored))))
        .OrderBy(row => row.Source == "sis" ? 0 : 1)
        .ThenBy(row => row.Level switch { "primary" => 0, "middle" => 1, "high" => 2, _ => 3 }).ToArray();

    private static SchoolOverviewRate? OnTime(IEnumerable<AcademicCohort> rows)
    {
        var submitted = rows.Sum(row => row.Submitted);
        return submitted == 0 ? null : new SchoolOverviewRate(rows.Sum(row => row.OnTime), submitted);
    }

    private static bool ValidPeriod(string? year, string term) =>
        (year == null || DashboardPeriodNormalizer.IsAcademicYear(year)) && term is "all" or "hk1" or "hk2";
    private static string Label(string? value) => string.IsNullOrWhiteSpace(value) ? Unassigned : value.Trim();
    private static int GradeOrder(string grade) => int.TryParse(grade, out var number) ? number : int.MaxValue;
    private static bool IsPrimary(string grade) => TeacherSchoolLevels.IncludesGrade(TeacherSchoolLevels.Primary, grade);
    private static string SchoolLevel(string grade) =>
        IsPrimary(grade) ? "primary"
        : TeacherSchoolLevels.IncludesGrade(TeacherSchoolLevels.LowerSecondary, grade) ? "middle"
        : TeacherSchoolLevels.IncludesGrade(TeacherSchoolLevels.UpperSecondary, grade) ? "high" : "other";
    private static DateTime? Utc(DateTime? value) => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null;

    private sealed record RosterMember(int Id, string Grade, string Homeroom);
    private sealed record AcademicResult(string Grade, string Homeroom, string? SubjectKey, string? Subject,
        string Source, bool? Meets, int OnTime, int Submitted);
    private sealed record AcademicCohort(string Grade, string Homeroom, string? SubjectKey, string? Subject,
        string Source, int Met, int Scored, int OnTime, int Submitted);
    private sealed record OverviewPeriods(string[] Years, Dictionary<string, string> SisYears);
    private sealed record OverviewData(bool IsCurrent, Dictionary<int, RosterMember> Roster, AcademicCohort[] Academics,
        decimal CanvasBenchmark, DateTime? CanvasAsOf, DateTime? RiskAsOf, bool ImportedReady,
        Dictionary<string, int> Safety, Dictionary<int, string> Flags, HashSet<int> WithSupport);
}

public sealed record SchoolOverviewRate(int Numerator, int Denominator);
public sealed record SchoolOverviewAttainment(string Source, string Level, SchoolOverviewRate Rate);
public sealed record SchoolOverviewMeasures(int? Enrolled, SchoolOverviewAttainment[] Attainment, SchoolOverviewRate? OnTime,
    int? Flagged, SchoolOverviewRate? Support, int? Safety);
public sealed record SchoolOverviewGrade(string Grade, SchoolOverviewMeasures Measures);
public sealed record SchoolOverviewSubject(string Grade, string Key, string Name, string Source,
    SchoolOverviewRate? Attainment, SchoolOverviewRate? OnTime);
public sealed record SchoolOverviewLevel(string Level, int? Enrolled, SchoolOverviewAttainment[] Attainment, SchoolOverviewRate? OnTime);
public sealed record SchoolOverviewClinicGrade(string Grade, int Visits, int Injuries);
public sealed record SchoolOverviewClinic(int Visits, int Students, int Injuries, SchoolOverviewClinicGrade[] ByGrade);
public sealed record SchoolOverviewTransport(SisBusSummary? Trips, int? Exceptions);
public sealed record SchoolOverviewOperations(SchoolOverviewClinic? Clinic, SchoolOverviewTransport Transport);
public sealed record SchoolOverview(string Year, string Term, string[] Years, decimal CanvasBenchmark, decimal PrimaryBenchmark,
    DateTime? CanvasAsOf, DateTime? SisAsOf, DateTime? RiskAsOf, SchoolOverviewMeasures Headlines,
    SchoolOverviewGrade[] Grades, SchoolOverviewSubject[] Subjects, SchoolOverviewLevel[] Levels,
    SchoolOverviewClinic? Clinic, SchoolOverviewTransport Transport);
public sealed record SchoolOverviewHomeroom(string Homeroom, int? Enrolled, SchoolOverviewAttainment[] Attainment,
    SchoolOverviewRate? OnTime, int? Flagged, int? WithSupport);
public sealed record SchoolOverviewStudent(int Id, string Name, string Homeroom, string Risk, bool WithSupport);
public sealed record SchoolOverviewDetail(SchoolOverviewHomeroom[] Homerooms, SchoolOverviewStudent[] Students,
    int StudentTotal, int StudentPage, int StudentPageSize);
