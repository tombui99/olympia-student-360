using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Core.Entities;

namespace OlympiaStudent360.Api.Data;

public partial class AppDbContext
{
    // Context properties become SQL parameters, so model caching cannot share a viewer's grants.
    public bool RestrictAcademicSubjects { get; set; }
    public string AllowedCanvasCourses { get; set; } = ",";
    public string AllowedSisSubjects { get; set; } = ",";
    public bool RestrictAcademicSchoolLevels { get; set; }
    public string AllowedAcademicGrades { get; set; } = ",";

    public DbSet<TeacherSubjectAccess> TeacherSubjectAccesses { get; set; }
    public DbSet<SubjectAccessOrganization> SubjectAccessOrganizations { get; set; }
    public DbSet<MasterClass> MasterClasses { get; set; }
    public DbSet<MasterClassCourse> MasterClassCourses { get; set; }
    public DbSet<StudentHealthSurvey> StudentHealthSurveys { get; set; }

    private void ConfigureStudent360Review(ModelBuilder model)
    {
        model.Entity<SubjectAccessOrganization>(row =>
        {
            row.Property(x => x.Id).ValueGeneratedNever();
            row.Property(x => x.Revision).IsConcurrencyToken();
            row.Property(x => x.LayoutJson).HasColumnType("longtext");
            row.HasData(new SubjectAccessOrganization { Id = 1 });
        });
        model.Entity<TeacherSubjectAccess>(row =>
        {
            row.Property(x => x.UserId).HasMaxLength(255);
            row.Property(x => x.SubjectKey).HasMaxLength(120);
            row.HasIndex(x => new { x.UserId, x.SubjectKey }).IsUnique();
            row.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<MasterClass>(row =>
        {
            row.Property(x => x.Name).HasMaxLength(255);
            row.Property(x => x.GradeLevel).HasMaxLength(2);
        });
        model.Entity<MasterClassCourse>(row =>
        {
            row.HasKey(x => new { x.MasterClassId, x.CanvasCourseId });
            row.HasOne(x => x.MasterClass).WithMany(x => x.Courses).HasForeignKey(x => x.MasterClassId);
            row.HasOne(x => x.Course).WithMany().HasForeignKey(x => x.CanvasCourseId)
                .HasPrincipalKey(x => x.CanvasCourseId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<StudentHealthSurvey>(row =>
        {
            row.Property(x => x.Title).HasMaxLength(255);
            row.Property(x => x.Results).HasMaxLength(10000);
            row.Property(x => x.Recommendations).HasMaxLength(5000);
            row.Property(x => x.RecordedByUserId).HasMaxLength(255);
            row.Property(x => x.RecordedByName).HasMaxLength(255);
            row.HasIndex(x => new { x.StudentProfileId, x.SurveyDate });
            row.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentProfileId);
        });
        model.Entity<SisWarehouseRecord>().Property(x => x.SubjectId).HasMaxLength(100);
        model.Entity<SisWarehouseRecord>().HasIndex(x => new { x.Endpoint, x.SubjectId });

        model.Entity<StudentProfile>().HasQueryFilter(x => !RestrictAcademicSchoolLevels ||
            AllowedAcademicGrades.Contains("," + (x.GradeLevel != null && x.GradeLevel.Trim() != "" ? x.GradeLevel.Trim() : x.CanvasGradeLevel) + ","));
        model.Entity<CanvasCourse>().HasQueryFilter(x => (!RestrictAcademicSubjects ||
            AllowedCanvasCourses.Contains("," + x.CanvasCourseId.ToString() + ",")) &&
            (!RestrictAcademicSchoolLevels || x.CanvasGradeLevel != null && AllowedAcademicGrades.Contains("," + x.CanvasGradeLevel + ",")));
        model.Entity<CanvasAssignment>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<CanvasCourseSection>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<CanvasEnrollment>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<CanvasSubmission>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<CanvasCourseScore>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            CanvasEnrollments.Any(enrollment => enrollment.CanvasEnrollmentId == x.CanvasEnrollmentId));
        model.Entity<CanvasDashboardMetricAggregate>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<CanvasGradebookDetail>().HasQueryFilter(x => !(RestrictAcademicSubjects || RestrictAcademicSchoolLevels) ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<CanvasGradebookTotal>().HasQueryFilter(x => !(RestrictAcademicSubjects || RestrictAcademicSchoolLevels) ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<CanvasSemesterGrade>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<CanvasLeadershipReportAggregate>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<MasterClassCourse>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            CanvasCourses.Any(course => course.CanvasCourseId == x.CanvasCourseId));
        model.Entity<SisWarehouseRecord>().HasQueryFilter(x => !RestrictAcademicSubjects ||
            x.Endpoint != "gradebooks" || x.SubjectId != null && AllowedSisSubjects.Contains("," + x.SubjectId + ",") &&
            (!RestrictAcademicSchoolLevels || x.RecordType != null && AllowedAcademicGrades.Contains("," + x.RecordType + ",")));
        // Overall risk values include other subjects and cannot describe a department's results.
        model.Entity<StudentRiskSnapshot>().HasQueryFilter(x => !RestrictAcademicSubjects);
    }
}
