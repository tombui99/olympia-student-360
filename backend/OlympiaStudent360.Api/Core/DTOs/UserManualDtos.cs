using System.Text.Json;

namespace OlympiaStudent360.Api.Core.DTOs;

public sealed class UserManualDto
{
    public string Language { get; set; } = "";
    public int Revision { get; set; }
    public bool CanEdit { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
    public List<ManualChapterDto> Chapters { get; set; } = [];
}

public sealed class UpdateUserManualDto
{
    public int Revision { get; set; }
    public List<ManualChapterDto> Chapters { get; set; } = [];
}

public sealed class ManualChapterDto
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public RichTextDocumentDto Content { get; set; } = new();
}

// Only insert operations with plain text and allowlisted formatting are persisted.
// No HTML, images, scripts, or document-change operations are accepted.
public sealed class RichTextDocumentDto
{
    public List<RichTextOperationDto> Ops { get; set; } = [];
}

public sealed class RichTextOperationDto
{
    public string Insert { get; set; } = "";
    public Dictionary<string, JsonElement>? Attributes { get; set; }
}
