using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OlympiaStudent360.Api.Data;
using OlympiaStudent360.Api.SisSync;

namespace OlympiaStudent360.Api.Core.Services;

/// <summary>SIS owns the selectable subject identities. Canvas access is resolved per course.</summary>
public static class SisSubjectAccessCatalog
{
    public sealed record Subject(string Id, string Name, string? CanonicalCode);

    public static async Task<List<Subject>> LoadAsync(AppDbContext db, TranscriptSubjectResolver resolver)
    {
        var source = db.SisWarehouseRecords.IgnoreQueryFilters().AsNoTracking()
            .Where(row => (row.Endpoint == "gradebooks" || row.Endpoint == "courses") && !row.IsDeleted && row.SubjectId != null);
        var sampleIds = source.GroupBy(row => row.SubjectId).Select(group => group.Max(row => row.Id));
        var samples = await source.Where(row => sampleIds.Contains(row.Id))
            .Select(row => new { row.SubjectId, row.PayloadJson }).ToListAsync();
        return samples.Select(row =>
        {
            using var doc = JsonDocument.Parse(row.PayloadJson);
            var subject = SisJson.Child(doc.RootElement, "subject");
            var name = SisJson.Text(subject, "name", 255) ?? SisJson.Text(subject, "code") ?? row.SubjectId!;
            var resolved = resolver.Resolve(0, null, null, name);
            return new Subject(row.SubjectId!, name,
                resolved.Code.StartsWith("canvas-course-", StringComparison.Ordinal) ? null : resolved.Code);
        }).OrderBy(subject => subject.Name).ToList();
    }

    public static async Task<List<long>> CanvasCourseIdsAsync(AppDbContext db, TranscriptSubjectResolver resolver,
        IReadOnlyCollection<string> subjectKeys)
    {
        if (subjectKeys.Count == 0) return [];
        var codes = (await LoadAsync(db, resolver))
            .Where(subject => subjectKeys.Contains("sis:" + subject.Id) && subject.CanonicalCode != null)
            .Select(subject => subject.CanonicalCode!).ToHashSet(StringComparer.Ordinal);
        if (codes.Count == 0) return [];
        var courses = await db.CanvasCourses.IgnoreQueryFilters().AsNoTracking()
            .Select(course => new { course.CanvasCourseId, course.SisCourseId, course.CourseCode, course.Name }).ToListAsync();
        return courses.Where(course => codes.Contains(resolver.Resolve(course.CanvasCourseId,
                course.SisCourseId, course.CourseCode, course.Name).Code))
            .Select(course => course.CanvasCourseId).Order().ToList();
    }
}
