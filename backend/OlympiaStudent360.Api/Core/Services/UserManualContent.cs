using System.Text.Json;
using OlympiaStudent360.Api.Core.DTOs;

namespace OlympiaStudent360.Api.Core.Services;

public static class UserManualContent
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public static bool IsLanguage(string language) => language is "en" or "vi";

    public static List<ManualChapterDto> Defaults(string language)
    {
        if (!IsLanguage(language)) throw new ArgumentException("Unsupported manual language.", nameof(language));
        using var stream = typeof(UserManualContent).Assembly.GetManifestResourceStream(
            $"OlympiaStudent360.Api.Assets.UserManual.{language}.json")
            ?? throw new InvalidOperationException("The initial user manual is missing.");
        return JsonSerializer.Deserialize<List<ManualChapterDto>>(stream, JsonOptions)!;
    }

    public static string? Validate(UpdateUserManualDto model)
    {
        if (model.Revision < 0 || model.Chapters is null || model.Chapters.Count is < 1 or > 64)
            return "The manual must contain between 1 and 64 topics.";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var length = 0;
        foreach (var chapter in model.Chapters)
        {
            if (chapter is null || string.IsNullOrWhiteSpace(chapter.Id) || chapter.Id.Length > 80 ||
                chapter.Id.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_') ||
                !ids.Add(chapter.Id) || string.IsNullOrWhiteSpace(chapter.Title) || chapter.Title.Trim().Length > 160)
                return "Every topic needs a unique identifier and a title of 1–160 characters.";
            if (chapter.Content?.Ops is null || chapter.Content.Ops.Count is < 1 or > 5000)
                return "Every topic needs rich text content.";
            var hasText = false;
            foreach (var op in chapter.Content.Ops)
            {
                if (op is null || string.IsNullOrEmpty(op.Insert)) return "Invalid rich text operation.";
                length += op.Insert.Length;
                hasText |= !string.IsNullOrWhiteSpace(op.Insert);
                if (length > 200_000) return "The manual is too long (maximum 200,000 characters).";
                if (op.Attributes is not null && op.Attributes.Any(attribute => !ValidAttribute(attribute.Key, attribute.Value)))
                    return "Unsupported rich text formatting or unsafe link.";
            }
            if (!hasText || !chapter.Content.Ops[^1].Insert.EndsWith('\n'))
                return "Every topic needs text ending with a paragraph break.";
        }
        return null;
    }

    private static bool ValidAttribute(string key, JsonElement value) => key switch
    {
        "bold" or "italic" or "underline" or "strike" or "blockquote" => value.ValueKind == JsonValueKind.True,
        "header" => value.TryGetInt32Safely(out var header) && header is >= 1 and <= 3,
        "indent" => value.TryGetInt32Safely(out var indent) && indent is >= 1 and <= 8,
        "list" => value.ValueKind == JsonValueKind.String && value.GetString() is "ordered" or "bullet",
        "align" => value.ValueKind == JsonValueKind.String && value.GetString() is "center" or "right" or "justify",
        "link" => value.ValueKind == JsonValueKind.String && SafeLink(value.GetString()!),
        _ => false
    };

    private static bool TryGetInt32Safely(this JsonElement value, out int number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number);
    }

    public static bool SafeLink(string link)
    {
        if (link.Length is < 1 or > 2000 || link.Any(character => char.IsControl(character) || character == '\\')) return false;
        if (link.StartsWith('/') && !link.StartsWith("//")) return true;
        return Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" or "mailto";
    }
}
