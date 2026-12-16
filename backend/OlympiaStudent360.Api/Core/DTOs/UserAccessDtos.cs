using System.ComponentModel.DataAnnotations;

namespace OlympiaStudent360.Api.Core.DTOs;

public class UserAccessCapabilitiesDto
{
    public bool CanAccessCareerGuidance { get; set; }
    public bool RestrictsSubjects { get; set; }
    public List<string> SubjectKeys { get; set; } = [];
    public bool IsTeacher { get; set; }
    public bool HasAll { get; set; }
    public bool RestrictsClasses { get; set; }
    public bool RestrictsStudents { get; set; }
    public List<string> Scopes { get; set; } = [];
    public List<string> Homerooms { get; set; } = [];
    public List<string> SchoolLevels { get; set; } = [];
    public List<string> GradeLevels { get; set; } = [];
    public bool CanAccessBehaviour { get; set; }
    public bool CanAccessMentalHealth { get; set; }
    public bool CanAccessHealth { get; set; }
    public bool CanAccessBus { get; set; }
    public bool CanAccessMeals { get; set; }
    public bool CanAccessAcademic { get; set; }
    public bool CanAccessWorkspace { get; set; }
    public bool CanAccessAtRisk { get; set; }
    public bool CanAccessCommendations { get; set; }
    public bool CanAccessSupport { get; set; }
    public bool CanAccessForms { get; set; }
    public bool CanManageForms { get; set; }
}

public class TeacherAccessUserDto
{
    public List<string> SubjectKeys { get; set; } = [];
    public string UserId { get; set; } = default!;
    public string Username { get; set; } = default!;
    public string? Email { get; set; }
    public string FullName { get; set; } = default!;
    public List<string> Scopes { get; set; } = [];
    public List<string> Homerooms { get; set; } = [];
    public List<string> SchoolLevels { get; set; } = [];
    public List<string> GradeLevels { get; set; } = [];
}

public class UserAccessManagementDto
{
    public SubjectOrganizationDto SubjectOrganization { get; set; } = new();
    public List<SubjectAccessOption> AvailableSubjects { get; set; } = [];
    public List<TeacherAccessUserDto> Users { get; set; } = [];
    public List<string> AvailableScopes { get; set; } = [];
    public List<string> AvailableHomerooms { get; set; } = [];
    public List<string> AvailableSchoolLevels { get; set; } = [];
    public List<string> AvailableGradeLevels { get; set; } = [];
}

public class UpdateTeacherAccessDto
{
    public List<string> SubjectKeys { get; set; } = [];
    [Required]
    public List<string> Scopes { get; set; } = [];
    public List<string> Homerooms { get; set; } = [];
    public List<string> SchoolLevels { get; set; } = [];
    public List<string> GradeLevels { get; set; } = [];
}

public sealed record SubjectAccessOption(string Key, string Name);

public sealed class SubjectOrganizationDto
{
    public int Revision { get; set; }
    public List<SubjectOrganizationGroupDto> Groups { get; set; } = [];
    public List<string> UngroupedSubjectKeys { get; set; } = [];
}

public sealed class SubjectOrganizationGroupDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> SubjectKeys { get; set; } = [];
}
