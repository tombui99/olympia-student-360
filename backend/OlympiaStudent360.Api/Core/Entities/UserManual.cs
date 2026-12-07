namespace OlympiaStudent360.Api.Core.Entities;

/// <summary>School-authored guidance, independent of imported student data.</summary>
public sealed class UserManual
{
    public string Language { get; set; } = "";
    public int Revision { get; set; }
    public string ChaptersJson { get; set; } = "[]";
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
}
