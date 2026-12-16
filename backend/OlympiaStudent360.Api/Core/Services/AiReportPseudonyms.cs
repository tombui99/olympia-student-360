using System.Collections.Frozen;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using OlympiaStudent360.Api.Core.DTOs;

namespace OlympiaStudent360.Api.Core.Services;

/// <summary>
/// Projects report data into the provider payload. The reverse lookup lives only
/// for this generation and is applied to the narrative before building the DOCX.
/// </summary>
internal sealed partial class AiReportPseudonyms
{
    private static readonly Lazy<FrozenSet<string>> PublicLabels = new(LoadPublicLabels);
    private static readonly FrozenSet<string> Units = new[]
    {
        "%", "/10", "points", "pts", "records", "students", "people", "courses", "assignments",
        "submissions", "visits", "trips", "items", "count"
    }.ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> YearLabels = new[]
    {
        "Academic year", "Năm học"
    }.ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> PeriodOptions = new[]
    {
        "Full year", "Semester 1", "Semester 2", "All terms", "All months", "All weeks",
        "Cả năm học", "Học kỳ 1", "Học kỳ 2", "Tất cả các tháng", "Tất cả tuần"
    }.ToFrozenSet(StringComparer.Ordinal);
    private static readonly string[] PublicLabelSuffixes =
        [" (%)", " (/10)", " · Current page only", " · Chỉ trang hiện tại"];

    private readonly string _namespace = $"R{RandomNumberGenerator.GetHexString(24)}";
    private readonly Dictionary<string, string> _references = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _originals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _chartIds = new(StringComparer.Ordinal);

    public string SerializeEvidence(string title, GenerateWorkspaceAiReportRequestDto request, bool isStandardReport)
    {
        return JsonSerializer.Serialize(new
        {
            reportTitle = isStandardReport ? Label(title) : Alias(title),
            filters = request.Filters.Select(filter => new
            {
                label = Label(filter.Label),
                value = FilterValue(filter.Label, filter.Value),
            }),
            charts = request.Charts.Select((chart, index) =>
            {
                var sectionId = $"section-{index + 1}";
                _chartIds.Add(sectionId, chart.ChartId);
                return new
                {
                    chartId = sectionId,
                    title = isStandardReport ? Label(chart.Title) : Alias(chart.Title),
                    chartType = Label(chart.ChartType),
                    source = isStandardReport && RowCoveragePattern().IsMatch(chart.Source) ? chart.Source : Label(chart.Source),
                    dimension = Label(chart.Dimension ?? ""),
                    series = chart.Series.Select(series => new
                    {
                        name = Label(series.Name),
                        unit = series.Unit is { } unit && Units.Contains(unit) ? unit : Alias(series.Unit),
                        points = series.Points.Select(point => new
                        {
                            label = isStandardReport ? Label(point.Label) : Alias(point.Label),
                            value = point.Value,
                            month = CalendarMonth(point.Month),
                        }),
                    }),
                };
            }),
        });
    }

    public WorkspaceAiNarrative Restore(WorkspaceAiNarrative narrative)
    {
        narrative.Title = RestoreText(narrative.Title);
        narrative.ExecutiveSummary = RestoreText(narrative.ExecutiveSummary);
        narrative.OverallRecommendations = narrative.OverallRecommendations.Select(RestoreText).ToList();
        narrative.Caveats = narrative.Caveats.Select(RestoreText).ToList();
        narrative.Sections = narrative.Sections.Where(section => _chartIds.ContainsKey(section.ChartId))
            .Select(section => new WorkspaceAiNarrativeSection
            {
                ChartId = _chartIds[section.ChartId],
                Heading = RestoreText(section.Heading),
                Analysis = RestoreText(section.Analysis),
                KeyFindings = section.KeyFindings.Select(RestoreText).ToList(),
                Recommendations = section.Recommendations.Select(RestoreText).ToList(),
            }).ToList();
        return narrative;
    }

    private string RestoreText(string text) => ReferencePattern().Replace(text, match =>
        _originals.TryGetValue(match.Value, out var original) ? original : match.Value);

    private string FilterValue(string label, string value)
    {
        if (YearLabels.Contains(label) && AcademicYearPattern().IsMatch(value) &&
            int.Parse(value.AsSpan(5, 4), CultureInfo.InvariantCulture) ==
            int.Parse(value.AsSpan(0, 4), CultureInfo.InvariantCulture) + 1)
        {
            return value;
        }

        // These options carry meaning only for the known reporting-period controls.
        if ((label is "Month" or "Tháng") && ReportMonthPattern().IsMatch(value))
        {
            return value;
        }

        var periodLabel = label is "Semester" or "Học kỳ" or "Reporting period" or "Giai đoạn báo cáo" or "Month" or "Tháng"
            or "Week (Monday–Sunday)" or "Tuần (Thứ Hai–Chủ Nhật)";
        return periodLabel && PeriodOptions.Contains(value) ? value : Alias(value);
    }

    private string Label(string value)
    {
        if (PublicLabels.Value.Contains(value)) return value;

        // The UI adds units to selected summary metrics. Only recognise the complete
        // name and one of these fixed suffixes, never an arbitrary mixed label.
        foreach (var suffix in PublicLabelSuffixes)
        {
            if (value.EndsWith(suffix, StringComparison.Ordinal) && PublicLabels.Value.Contains(value[..^suffix.Length]))
                return value;
        }
        return Alias(value);
    }

    private string Alias(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        if (_references.TryGetValue(value, out var reference)) return reference;

        reference = $"[[_{_namespace}_{_references.Count + 1}]]";
        _references.Add(value, reference);
        _originals.Add(reference, value);
        return reference;
    }

    private static string? CalendarMonth(string? value) =>
        value != null && CalendarMonthPattern().IsMatch(value) ? value : null;

    private static FrozenSet<string> LoadPublicLabels()
    {
        using var stream = typeof(AiReportPseudonyms).Assembly.GetManifestResourceStream(
            "OlympiaStudent360.Api.Assets.AiReportVocabulary.txt") ??
            throw new InvalidOperationException("The public AI report vocabulary is unavailable.");
        using var reader = new StreamReader(stream);
        var labels = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } label)
        {
            if (label.Length > 0 && label[0] != '#') labels.Add(label);
        }
        return labels.ToFrozenSet(StringComparer.Ordinal);
    }

    [GeneratedRegex(@"\[\[_R[0-9A-F]{24}_[0-9]+\]\]")]
    private static partial Regex ReferencePattern();

    [GeneratedRegex(@"\A20[0-9]{2}[-–]20[0-9]{2}\z")]
    private static partial Regex AcademicYearPattern();

    [GeneratedRegex(@"\A20[0-9]{2}-(?:0[1-9]|1[0-2])\z")]
    private static partial Regex CalendarMonthPattern();

    [GeneratedRegex(@"\A(?:0[1-9]|1[0-2])/20[0-9]{2}\z")]
    private static partial Regex ReportMonthPattern();

    [GeneratedRegex(@"\AFirst [1-9][0-9]{0,2} of [1-9][0-9]{0,6} rows\z")]
    private static partial Regex RowCoveragePattern();
}
