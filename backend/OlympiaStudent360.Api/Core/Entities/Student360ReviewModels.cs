namespace OlympiaStudent360.Api.Core.Entities;

/// <summary>One shared, versioned arrangement of subjects for access administrators.</summary>
public sealed class SubjectAccessOrganization
{
    public int Id { get; set; }
    public int Revision { get; set; }
    public string LayoutJson { get; set; } = "{}";
}

/// <summary>Explicit source subject identities assigned by an access administrator.</summary>
public sealed class TeacherSubjectAccess : BaseEntity
{
    public string UserId { get; set; } = default!;
    public ApplicationUser User { get; set; } = default!;
    public string SubjectKey { get; set; } = default!;
}

/// <summary>Student 360 grouping; original Canvas courses remain unchanged.</summary>
public sealed class MasterClass : BaseEntity
{
    public string Name { get; set; } = default!;
    public string GradeLevel { get; set; } = default!;
    public ICollection<MasterClassCourse> Courses { get; set; } = [];
}

public sealed class MasterClassCourse
{
    public int MasterClassId { get; set; }
    public MasterClass MasterClass { get; set; } = default!;
    public long CanvasCourseId { get; set; }
    public CanvasCourse Course { get; set; } = default!;
}

/// <summary>Staff-entered survey results, separate from SIS-owned clinic visits.</summary>
public sealed class StudentHealthSurvey : BaseEntity
{
    public int StudentProfileId { get; set; }
    public StudentProfile Student { get; set; } = default!;
    public DateTime SurveyDate { get; set; }
    public string Title { get; set; } = default!;
    public string Results { get; set; } = default!;
    public string? Recommendations { get; set; }
    public string RecordedByUserId { get; set; } = default!;
    public string RecordedByName { get; set; } = default!;
}
