using System.Security.Claims;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Entities;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Core.Services;

public static class TeacherAccessScopes
{
    public const string All = "All";
    public const string Health = "Health";
    public const string Bus = "Bus";
    public const string Meals = "Meals";
    public const string Behaviour = "Behaviour";
    public const string MentalHealth = "MentalHealth";
    public const string DataTypes = "DataTypes";
    public const string Academic = "Academic";
    public const string Class = "Class";
    public const string SchoolLevel = "SchoolLevel";
    public const string Grade = "Grade";
    public const string DepartmentHead = "DepartmentHead";
    public const string DepartmentDeputy = "DepartmentDeputy";
    public const string UCC = "UCC";

    public static readonly string[] Values = [All, Health, Bus, Meals, Academic, Class, SchoolLevel, Grade, DepartmentHead, DepartmentDeputy, UCC, Behaviour, MentalHealth, DataTypes];

    public static bool IsValid(string value) =>
        Values.Contains(value, StringComparer.OrdinalIgnoreCase);

    public static string? Canonical(string? value) => Values.FirstOrDefault(scope =>
        string.Equals(scope, value?.Trim(), StringComparison.OrdinalIgnoreCase));
}

public static class TeacherSchoolLevels
{
    public const string Primary = "Primary";
    public const string LowerSecondary = "LowerSecondary";
    public const string UpperSecondary = "UpperSecondary";

    public static readonly string[] Values = [Primary, LowerSecondary, UpperSecondary];

    public static string? Canonical(string? value) => Values.FirstOrDefault(level =>
        string.Equals(level, value?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<string> Grades(string schoolLevel) => schoolLevel switch
    {
        Primary => ["1", "2", "3", "4"],
        LowerSecondary => ["5", "6", "7", "8"],
        UpperSecondary => ["9", "10", "11", "12"],
        _ => []
    };

    public static bool IncludesGrade(string schoolLevel, string? grade) =>
        !string.IsNullOrWhiteSpace(grade) && Grades(schoolLevel).Contains(grade.Trim());
}

public static class TeacherGradeLevels
{
    public static readonly string[] Values = Enumerable.Range(1, 12)
        .Select(grade => grade.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    public static string? Canonical(string? value) => Values.FirstOrDefault(grade => grade == value?.Trim());
}

public sealed record UserAccessSnapshot(
    string? UserId,
    string Role,
    IReadOnlySet<string> Scopes,
    IReadOnlyList<string> Homerooms,
    IReadOnlyList<string> SchoolLevels)
{
    public IReadOnlyList<string> GradeLevels { get; init; } = [];
    public IReadOnlyList<string> SubjectKeys { get; init; } = [];
    public IReadOnlyList<long> CanvasCourseIds { get; init; } = [];
    public bool RestrictsSubjects => IsTeacher && !HasAll &&
        (Scopes.Contains(TeacherAccessScopes.DepartmentHead) || Scopes.Contains(TeacherAccessScopes.DepartmentDeputy));
    public bool IsDepartmentDeputy => RestrictsSubjects && Scopes.Contains(TeacherAccessScopes.DepartmentDeputy);
    public bool CanAccessCareerGuidance => HasAll || Scopes.Contains(TeacherAccessScopes.UCC);

    public bool IsTeacher => string.Equals(Role, "Teacher", StringComparison.OrdinalIgnoreCase);
    public bool HasAll => !IsTeacher || Scopes.Contains(TeacherAccessScopes.All);
    public bool CanAccessHealth => HasAll || Scopes.Contains(TeacherAccessScopes.Health);
    public bool CanAccessBus => HasAll || Scopes.Contains(TeacherAccessScopes.Bus);
    public bool CanAccessMeals => HasAll || Scopes.Contains(TeacherAccessScopes.Meals);
    private bool UsesDataTypes => Scopes.Contains(TeacherAccessScopes.DataTypes);
    public bool CanAccessBehaviour => HasAll || Scopes.Contains(TeacherAccessScopes.Behaviour) ||
        !UsesDataTypes && CanAccessAcademic;
    public bool CanAccessMentalHealth => HasAll || Scopes.Contains(TeacherAccessScopes.MentalHealth) ||
        !UsesDataTypes && CanAccessHealth;
    public bool CanAccessAcademic => HasAll || Scopes.Contains(TeacherAccessScopes.Academic) ||
        RestrictsSubjects || !UsesDataTypes &&
        (Scopes.Contains(TeacherAccessScopes.Class) || Scopes.Contains(TeacherAccessScopes.SchoolLevel) ||
         Scopes.Contains(TeacherAccessScopes.Grade));
    public bool CanAccessTranscripts => CanAccessAcademic && !RestrictsSubjects;
    public bool CanAccessWorkspace => CanAccessAcademic && CanAccessBehaviour && !RestrictsSubjects;
    public bool CanAccessAtRisk => CanAccessAcademic && CanAccessBehaviour && !RestrictsSubjects;
    public bool CanAccessCommendations => CanAccessAtRisk;
    public bool CanAccessSupport => CanAccessAcademic || CanAccessBehaviour || CanAccessMentalHealth;
    public bool CanAccessForms => CanAccessAcademic || CanAccessHealth || CanAccessBus;
    public bool CanManageForms => HasAll || Scopes.Contains(TeacherAccessScopes.Academic) ||
        Scopes.Contains(TeacherAccessScopes.Health) || Scopes.Contains(TeacherAccessScopes.Bus);
    public bool RestrictsClasses => IsTeacher && !HasAll && Scopes.Contains(TeacherAccessScopes.Class);
    public bool RestrictsStudents => IsTeacher && !HasAll &&
        (IsDepartmentDeputy || Scopes.Count == 0 || Scopes.Contains(TeacherAccessScopes.Class) ||
         Scopes.Contains(TeacherAccessScopes.SchoolLevel) || Scopes.Contains(TeacherAccessScopes.Grade));
    public string CacheKey => !IsTeacher
        ? $"role:{Role.ToLowerInvariant()}"
        : $"teacher:{string.Join(',', Scopes.Order())}:{string.Join(',', Homerooms.Order())}:" +
          string.Join(',', SchoolLevels.Order()) + $":{string.Join(',', GradeLevels.Order())}:" +
          string.Join(',', SubjectKeys.Order()) + $":{string.Join(',', CanvasCourseIds.Order())}";

    public bool CanAccessStudent(string? homeroom, string? gradeLevel, string? canvasGradeLevel)
    {
        if (!RestrictsStudents) return true;
        if (IsDepartmentDeputy)
        {
            var deputyGrade = (!string.IsNullOrWhiteSpace(gradeLevel) ? gradeLevel : canvasGradeLevel)?.Trim();
            return SchoolLevels.Any(level => TeacherSchoolLevels.IncludesGrade(level, deputyGrade));
        }
        if (RestrictsClasses && !string.IsNullOrWhiteSpace(homeroom) &&
            Homerooms.Contains(homeroom, StringComparer.OrdinalIgnoreCase)) return true;
        var grade = (!string.IsNullOrWhiteSpace(gradeLevel) ? gradeLevel : canvasGradeLevel)?.Trim();
        return (Scopes.Contains(TeacherAccessScopes.Grade) && GradeLevels.Contains(grade)) ||
            (Scopes.Contains(TeacherAccessScopes.SchoolLevel) &&
             SchoolLevels.Any(level => TeacherSchoolLevels.IncludesGrade(level, grade)));
    }

    public bool CanAccessModule(string moduleId) => moduleId switch
    {
        "student-health-visits" => CanAccessHealth,
        "student-mental-health" => CanAccessMentalHealth,
        "student-bus-attendance" => CanAccessBus,
        "student-behaviours" => CanAccessBehaviour,
        "student-projects" => CanAccessAcademic,
        _ => HasAll
    };

    public bool CanAccessMetric(string metricId, string? source = null, string? category = null)
    {
        if (HasAll) return true;
        var classification = $"{metricId} {source} {category}";
        if (classification.Contains("mental-health", StringComparison.OrdinalIgnoreCase) ||
            classification.Contains("mental health", StringComparison.OrdinalIgnoreCase) ||
            classification.Contains("wellbeing", StringComparison.OrdinalIgnoreCase) ||
            classification.Contains("well-being", StringComparison.OrdinalIgnoreCase))
            return CanAccessMentalHealth;
        if (classification.Contains("behaviour", StringComparison.OrdinalIgnoreCase))
            return CanAccessBehaviour;
        if (metricId == "health-visit-records" ||
            classification.Contains("health", StringComparison.OrdinalIgnoreCase) ||
            classification.Contains("medical", StringComparison.OrdinalIgnoreCase) ||
            classification.Contains("clinic", StringComparison.OrdinalIgnoreCase))
            return CanAccessHealth;
        if (metricId.StartsWith("bus-", StringComparison.Ordinal) ||
            classification.Contains("bus", StringComparison.OrdinalIgnoreCase) ||
            classification.Contains("transport", StringComparison.OrdinalIgnoreCase))
            return CanAccessBus;
        return CanAccessAcademic;
    }
}

public sealed class UserAccessService(AppDbContext context, IHttpContextAccessor httpContextAccessor,
    TranscriptSubjectResolver? subjectResolver = null)
{
    public const string HttpContextItemKey = "olympia-user-access";

    public UserAccessSnapshot Current
    {
        get
        {
            var snapshot = httpContextAccessor.HttpContext?.Items[HttpContextItemKey] as UserAccessSnapshot
                ?? new UserAccessSnapshot(null, "Teacher",
                    new HashSet<string>([TeacherAccessScopes.All], StringComparer.OrdinalIgnoreCase), [], []);
            context.RestrictAcademicSubjects = snapshot.RestrictsSubjects;
            context.RestrictAcademicSchoolLevels = snapshot.IsDepartmentDeputy;
            context.AllowedAcademicGrades = "," + string.Join(',', snapshot.SchoolLevels.SelectMany(TeacherSchoolLevels.Grades).Distinct()) + ",";
            context.AllowedCanvasCourses = "," + string.Join(',', snapshot.CanvasCourseIds) + ",";
            context.AllowedSisSubjects = "," + string.Join(',', snapshot.SubjectKeys
                .Where(key => key.StartsWith("sis:", StringComparison.Ordinal)).Select(key => key[4..])) + ",";
            return snapshot;
        }
    }

    public async Task<UserAccessSnapshot> LoadAsync(ClaimsPrincipal principal)
    {
        var role = principal.FindAll(ClaimTypes.Role).Select(claim => claim.Value).FirstOrDefault()
            ?? principal.FindFirst("role")?.Value
            ?? "Teacher";
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return await LoadAsync(userId, role);
    }

    public async Task<UserAccessSnapshot> LoadAsync(string? userId, string role)
    {
        if (!string.Equals(role, "Teacher", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(userId))
        {
            return new UserAccessSnapshot(userId, role,
                new HashSet<string>([TeacherAccessScopes.All], StringComparer.OrdinalIgnoreCase), [], []);
        }

        var scopes = await context.TeacherAccessGrants.AsNoTracking()
            .Where(item => item.UserId == userId)
            .Select(item => item.Scope)
            .ToListAsync();
        if (scopes.Count == 0) scopes.Add(TeacherAccessScopes.All);
        var canonicalScopes = scopes.Select(TeacherAccessScopes.Canonical).OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var homerooms = await context.TeacherClassAccesses.AsNoTracking()
            .Where(item => item.UserId == userId)
            .Select(item => item.Homeroom)
            .OrderBy(item => item)
            .ToListAsync();
        var schoolLevels = await context.TeacherSchoolLevelAccesses.AsNoTracking()
            .Where(item => item.UserId == userId)
            .Select(item => item.SchoolLevel)
            .OrderBy(item => item)
            .ToListAsync();
        var gradeLevels = await context.TeacherGradeAccesses.AsNoTracking()
            .Where(item => item.UserId == userId)
            .Select(item => item.GradeLevel)
            .ToListAsync();
        var subjectKeys = await context.TeacherSubjectAccesses.AsNoTracking()
            .Where(item => item.UserId == userId).Select(item => item.SubjectKey).ToListAsync();
        var department = canonicalScopes.Contains(TeacherAccessScopes.DepartmentHead) || canonicalScopes.Contains(TeacherAccessScopes.DepartmentDeputy);
        var resolver = subjectResolver ?? new TranscriptSubjectResolver(
            Microsoft.Extensions.Options.Options.Create(new TranscriptSubjectOptions()));
        var courseIds = department ? await SisSubjectAccessCatalog.CanvasCourseIdsAsync(context, resolver, subjectKeys) : [];
        return new UserAccessSnapshot(userId, role, canonicalScopes, homerooms, schoolLevels)
        {
            GradeLevels = NormalizeGradeLevels(gradeLevels), SubjectKeys = subjectKeys,
            CanvasCourseIds = courseIds
        };
    }

    public IQueryable<StudentProfile> ApplyStudentScope(IQueryable<StudentProfile> query)
    {
        var access = Current;
        if (!access.RestrictsStudents) return query;
        var parameter = Expression.Parameter(typeof(StudentProfile), "student");
        return query.Where(Expression.Lambda<Func<StudentProfile, bool>>(
            StudentMatch(parameter, access), parameter));
    }

    public IQueryable<T> ApplyStudentScope<T>(
        IQueryable<T> query,
        System.Linq.Expressions.Expression<Func<T, StudentProfile?>> studentSelector)
    {
        var access = Current;
        if (!access.RestrictsStudents) return query;
        var parameter = studentSelector.Parameters[0];
        var student = studentSelector.Body;
        var notNull = Expression.NotEqual(student, Expression.Constant(null, typeof(StudentProfile)));
        return query.Where(Expression.Lambda<Func<T, bool>>(
            Expression.AndAlso(notNull, StudentMatch(student, access)), parameter));
    }

    public IQueryable<T> ApplyStudentOrHomeroomScope<T>(
        IQueryable<T> query,
        Expression<Func<T, StudentProfile?>> studentSelector,
        Expression<Func<T, string?>> fallbackHomeroomSelector)
    {
        var access = Current;
        if (!access.RestrictsStudents) return query;
        var parameter = studentSelector.Parameters[0];
        var student = studentSelector.Body;
        var fallbackHomeroom = new ParameterReplaceVisitor(
            fallbackHomeroomSelector.Parameters[0], parameter).Visit(fallbackHomeroomSelector.Body)!;
        var notNull = Expression.NotEqual(student, Expression.Constant(null, typeof(StudentProfile)));
        Expression match = Expression.AndAlso(notNull, StudentMatch(student, access));
        if (access.RestrictsClasses && !access.IsDepartmentDeputy)
        {
            match = Expression.OrElse(match,
                HomeroomMatch(fallbackHomeroom, access.Homerooms));
        }
        return query.Where(Expression.Lambda<Func<T, bool>>(match, parameter));
    }

    private static Expression StudentMatch(Expression student, UserAccessSnapshot access)
    {
        if (access.IsDepartmentDeputy)
        {
            var sisGrade = Expression.Property(student, nameof(StudentProfile.GradeLevel));
            var canvasGrade = Expression.Property(student, nameof(StudentProfile.CanvasGradeLevel));
            var effective = Expression.Condition(
                Expression.AndAlso(Expression.NotEqual(sisGrade, Expression.Constant(null, typeof(string))),
                    Expression.NotEqual(sisGrade, Expression.Constant(""))), sisGrade, canvasGrade);
            return GradeMatch(effective, access.SchoolLevels.SelectMany(TeacherSchoolLevels.Grades));
        }
        Expression? match = null;
        if (access.RestrictsClasses)
        {
            match = HomeroomMatch(Expression.Property(student, nameof(StudentProfile.Homeroom)), access.Homerooms);
        }
        if (access.Scopes.Contains(TeacherAccessScopes.SchoolLevel) || access.Scopes.Contains(TeacherAccessScopes.Grade))
        {
            var gradeLevel = Expression.Property(student, nameof(StudentProfile.GradeLevel));
            var canvasGradeLevel = Expression.Property(student, nameof(StudentProfile.CanvasGradeLevel));
            var trim = typeof(string).GetMethod(nameof(string.Trim), Type.EmptyTypes)!;
            var empty = Expression.Constant("", typeof(string));
            var officialGrade = Expression.Call(Expression.Coalesce(gradeLevel, empty), trim);
            var fallbackGrade = Expression.Call(Expression.Coalesce(canvasGradeLevel, empty), trim);
            var effectiveGrade = Expression.Condition(Expression.NotEqual(officialGrade, empty), officialGrade, fallbackGrade);
            var grades = (access.Scopes.Contains(TeacherAccessScopes.SchoolLevel)
                ? access.SchoolLevels.SelectMany(TeacherSchoolLevels.Grades) : [])
                .Concat(access.Scopes.Contains(TeacherAccessScopes.Grade) ? access.GradeLevels : []);
            var gradeMatch = GradeMatch(effectiveGrade, grades);
            match = match == null ? gradeMatch : Expression.OrElse(match, gradeMatch);
        }
        return match ?? Expression.Constant(false);
    }

    private static Expression HomeroomMatch(
        Expression homeroom,
        IReadOnlyList<string> allowedHomerooms)
    {
        // MySQL's EF provider cannot reliably type-map captured primitive collections. Build a
        // normal SQL equality disjunction (Homeroom = '10A' OR Homeroom = '10B') instead of IN
        // over a runtime array. A teacher with no assigned classes safely matches no students.
        Expression? match = null;
        foreach (var allowedHomeroom in allowedHomerooms)
        {
            var equals = Expression.Equal(
                homeroom,
                Expression.Constant(allowedHomeroom, typeof(string)));
            match = match == null
                ? equals
                : Expression.OrElse(match, equals);
        }
        return match ?? Expression.Constant(false);
    }

    private static Expression GradeMatch(Expression effectiveGrade, IEnumerable<string> allowedGrades)
    {
        Expression? match = null;
        var grades = allowedGrades.Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var grade in grades)
        {
            var equals = Expression.Equal(effectiveGrade, Expression.Constant(grade, typeof(string)));
            match = match == null ? equals : Expression.OrElse(match, equals);
        }
        return match ?? Expression.Constant(false);
    }

    public static List<string> NormalizeScopes(IEnumerable<string>? scopes)
    {
        var normalized = (scopes ?? []).Select(TeacherAccessScopes.Canonical).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return normalized.Contains(TeacherAccessScopes.All, StringComparer.OrdinalIgnoreCase)
            ? [TeacherAccessScopes.All]
            : normalized;
    }

    public static List<string> NormalizeHomerooms(IEnumerable<string>? homerooms) =>
        (homerooms ?? []).Select(item => item.Trim()).Where(item => item.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();

    public static List<string> NormalizeSchoolLevels(IEnumerable<string>? schoolLevels) =>
        (schoolLevels ?? []).Select(TeacherSchoolLevels.Canonical).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();

    public static List<string> NormalizeGradeLevels(IEnumerable<string>? gradeLevels) =>
        (gradeLevels ?? []).Select(TeacherGradeLevels.Canonical).OfType<string>()
            .Distinct().OrderBy(grade => int.Parse(grade, System.Globalization.CultureInfo.InvariantCulture)).ToList();

    public static string? ValidateRequestedScopes(IEnumerable<string>? scopes)
    {
        if ((scopes ?? []).Any(scope => TeacherAccessScopes.Canonical(scope) == null))
            return "One or more selected access scopes are invalid.";
        var selected = NormalizeScopes(scopes);
        if (!selected.Contains(TeacherAccessScopes.DataTypes)) return null;
        if (selected.Count(scope => scope is TeacherAccessScopes.Class or TeacherAccessScopes.Grade or TeacherAccessScopes.SchoolLevel) > 1 ||
            selected.Contains(TeacherAccessScopes.DepartmentDeputy) &&
            selected.Any(scope => scope is TeacherAccessScopes.Class or TeacherAccessScopes.Grade))
            return "Choose only one student population type.";
        if (!selected.Any(scope => scope is TeacherAccessScopes.Academic or TeacherAccessScopes.Behaviour or
            TeacherAccessScopes.Bus or TeacherAccessScopes.UCC or TeacherAccessScopes.MentalHealth or
            TeacherAccessScopes.Health or TeacherAccessScopes.Meals or TeacherAccessScopes.DepartmentHead or TeacherAccessScopes.DepartmentDeputy))
            return "Choose at least one data type.";
        return null;
    }

    public static string? ValidateRequestedGrades(IEnumerable<string>? grades) =>
        (grades ?? []).Any(grade => TeacherGradeLevels.Canonical(grade) == null)
            ? "Grades must be between 1 and 12." : null;

    private sealed class ParameterReplaceVisitor(ParameterExpression source, ParameterExpression target)
        : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == source ? target : base.VisitParameter(node);
    }
}

public sealed class UserAccessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, UserAccessService accessService)
    {
        if (context.Request.Path.StartsWithSegments("/api") &&
            context.User.Identity?.IsAuthenticated == true)
        {
            var access = await accessService.LoadAsync(context.User);
            context.Items[UserAccessService.HttpContextItemKey] = access;
            _ = accessService.Current;
            if (access.IsTeacher && !CanAccessPath(context.Request.Path, access))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    code = "access_scope_updated",
                    message = "Your data access does not include this area. Your access may have been updated."
                });
                return;
            }
        }

        await next(context);
    }

    private static bool CanAccessPath(PathString requestPath, UserAccessSnapshot access)
    {
        var path = requestPath.Value?.ToLowerInvariant() ?? "";
        if (!path.StartsWith("/api/")) return true;

        if (path.StartsWith("/api/transcripts/sis")) return access.CanAccessAcademic;
        if (path.StartsWith("/api/transcripts") || path.StartsWith("/api/dashboard/canvas-explore"))
            return access.CanAccessTranscripts;
        if (path.StartsWith("/api/reports/health-visits")) return access.CanAccessHealth;
        if (path.StartsWith("/api/reports/student-meals")) return access.CanAccessMeals;
        if (path.StartsWith("/api/reports/behaviours")) return access.CanAccessBehaviour;
        if (path.StartsWith("/api/reports/subject-support")) return access.CanAccessAcademic;
        if (path.StartsWith("/api/reports/custom") || path.StartsWith("/api/workspace-ai-reports") ||
            path.StartsWith("/api/users/directory")) return access.CanAccessWorkspace;
        if (path.StartsWith("/api/dashboard/metrics") || path.StartsWith("/api/dashboard/metric-drilldown"))
            return access.CanAccessWorkspace;
        if (path.StartsWith("/api/customforms") || path.StartsWith("/api/custom-forms"))
            return access.CanAccessForms;
        if (path.StartsWith("/api/career-guidance")) return access.CanAccessCareerGuidance;
        if (path.StartsWith("/api/support-actions")) return access.CanAccessSupport;
        if (path.StartsWith("/api/students/at-risk") || path.StartsWith("/api/students/commendations") ||
            path.StartsWith("/api/students/classification-settings")) return access.CanAccessAtRisk;
        if (path.StartsWith("/api/students/") && path.Contains("/canvas/")) return access.CanAccessAcademic;
        if (path.StartsWith("/api/students/") && path.EndsWith("/behaviours")) return access.CanAccessBehaviour;
        if (path.StartsWith("/api/students/") && (path.EndsWith("/projects") || path.Contains("/parents/"))) return access.CanAccessAcademic;
        if (path.StartsWith("/api/students/") && path.EndsWith("/mental-health")) return access.CanAccessMentalHealth;
        if (path.StartsWith("/api/students/") && path.EndsWith("/health-visits")) return access.CanAccessHealth;
        if (path.StartsWith("/api/students/") && path.EndsWith("/bus-attendance")) return access.CanAccessBus;

        var moduleId = ModuleFromPath(path, "/api/module-records/") ??
            ModuleFromPath(path, "/api/imports/modules/") ??
            ModuleFromPath(path, "/api/imports/");
        return moduleId == null || access.CanAccessModule(moduleId);
    }

    private static string? ModuleFromPath(string path, string prefix)
    {
        if (!path.StartsWith(prefix)) return null;
        return path[prefix.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
    }
}
