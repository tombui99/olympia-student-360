using OlympiaStudent360.Api.Core.DTOs;

namespace OlympiaStudent360.Api.Core.Services;

/// <summary>Presentation preferences only; these groups never participate in authorization.</summary>
public static class SubjectOrganizationRules
{
    public static string? Validate(SubjectOrganizationDto model, IReadOnlyCollection<string> available)
    {
        if (model.Revision < 0 || model.Groups is null || model.UngroupedSubjectKeys is null || model.Groups.Count > 100)
            return "Invalid subject organization.";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in model.Groups)
        {
            if (group is null || string.IsNullOrWhiteSpace(group.Id) || group.Id.Length > 80 ||
                !ids.Add(group.Id) || string.IsNullOrWhiteSpace(group.Name) || group.Name.Trim().Length > 100 ||
                !names.Add(group.Name.Trim()) || group.SubjectKeys is null)
                return "Each subject group needs a unique name and identifier (up to 100 characters for the name).";
            foreach (var key in group.SubjectKeys)
                if (key is null || !available.Contains(key) || !keys.Add(key))
                    return "Subjects must be valid and appear only once in the organization.";
        }
        foreach (var key in model.UngroupedSubjectKeys)
            if (key is null || !available.Contains(key) || !keys.Add(key))
                return "Subjects must be valid and appear only once in the organization.";
        return null;
    }

    // Keep newly synced subjects visible and remove retired identities without granting access.
    public static SubjectOrganizationDto Reconcile(SubjectOrganizationDto model, IReadOnlyCollection<string> available)
    {
        var remaining = available.ToHashSet(StringComparer.Ordinal);
        List<string> Take(IEnumerable<string> keys) => keys.Where(key => remaining.Remove(key)).ToList();
        return new SubjectOrganizationDto
        {
            Revision = model.Revision,
            Groups = model.Groups.Select(group => new SubjectOrganizationGroupDto
            {
                Id = group.Id, Name = group.Name.Trim(), SubjectKeys = Take(group.SubjectKeys)
            }).ToList(),
            UngroupedSubjectKeys = Take(model.UngroupedSubjectKeys).Concat(available.Where(remaining.Contains)).ToList()
        };
    }
}
