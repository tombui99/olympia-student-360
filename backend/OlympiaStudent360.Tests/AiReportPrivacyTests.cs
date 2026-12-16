using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using OlympiaStudent360.Api.Core.DTOs;
using OlympiaStudent360.Api.Core.Services;
using Xunit;

namespace OlympiaStudent360.Tests;

public sealed class AiReportPrivacyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GeminiReceivesOnlyPseudonymsAndTheWordReportRestoresOriginals(bool standardReport)
    {
        const string student = "Nguyen Example Student";
        const string parent = "Alex Example Parent";
        const string staff = "Jordan Example Staff";
        const string email = "staff-identifier@example.invalid";
        const string studentCode = "SIS-EXAMPLE-1234";
        const string chartId = $"custom-chart-{studentCode}";
        const string title = $"Review of {student}";
        const string description = $"Contact {parent} for context.";
        const string image = "data:image/png;base64,LOCAL_IMAGE_FIXTURE";

        var request = new GenerateStandardAiReportRequestDto
        {
            Title = title,
            Description = description,
            Language = "en",
            Focus = "patterns",
            Filters =
            [
                new() { Label = "Student", Value = student },
                new() { Label = staff, Value = email },
                new() { Label = "Academic year", Value = "2026–2027" },
                new() { Label = "Month", Value = "10/2026" }
            ],
            Charts =
            [
                new()
                {
                    ChartId = chartId, Title = staff, ChartType = "Bar", Source = parent, ImageDataUrl = image,
                    Dimension = "SIS homeroom",
                    Series =
                    [
                        new()
                        {
                            Name = "Assignments submitted", Unit = "submissions",
                            Points = [new() { Label = student, Value = 72, Month = "2026-10" }]
                        },
                        new()
                        {
                            Name = email, Unit = studentCode,
                            Points = [new() { Label = parent, Value = 12, Month = studentCode }]
                        }
                    ]
                }
            ],
        };

        using var http = new HttpClient(new TestGemini(prompt =>
        {
            foreach (var original in new[] { student, parent, staff, email, studentCode, description, image })
                Assert.DoesNotContain(original, prompt, StringComparison.Ordinal);

            Assert.Contains("Prioritise important patterns", prompt);
            using var evidence = ReadEvidence(prompt);
            var data = evidence.RootElement;
            var reportAlias = data.GetProperty("reportTitle").GetString()!;
            var studentAlias = data.GetProperty("filters")[0].GetProperty("value").GetString()!;
            Assert.Equal("2026–2027", data.GetProperty("filters")[2].GetProperty("value").GetString());
            Assert.Equal("10/2026", data.GetProperty("filters")[3].GetProperty("value").GetString());
            var chart = data.GetProperty("charts")[0];
            var staffAlias = chart.GetProperty("title").GetString()!;
            var parentAlias = chart.GetProperty("source").GetString()!;
            Assert.Equal("Bar", chart.GetProperty("chartType").GetString());
            Assert.Equal("SIS homeroom", chart.GetProperty("dimension").GetString());

            var series = chart.GetProperty("series");
            Assert.Equal("Assignments submitted", series[0].GetProperty("name").GetString());
            var point = series[0].GetProperty("points")[0];
            Assert.Equal(72, point.GetProperty("value").GetInt32());
            Assert.Equal("2026-10", point.GetProperty("month").GetString());
            Assert.Equal(studentAlias, point.GetProperty("label").GetString());
            Assert.Equal(parentAlias, series[1].GetProperty("points")[0].GetProperty("label").GetString());
            Assert.Equal(JsonValueKind.Null, series[1].GetProperty("points")[0].GetProperty("month").ValueKind);

            return new
            {
                title = reportAlias,
                executiveSummary = $"{studentAlias} and {parentAlias}",
                sections = new[]
                {
                    new
                    {
                        chartId = chart.GetProperty("chartId").GetString()!,
                        heading = staffAlias,
                        analysis = studentAlias,
                        keyFindings = new[] { parentAlias },
                        recommendations = new[] { staffAlias }
                    },
                    new
                    {
                        chartId,
                        heading = "Unknown chart",
                        analysis = "Ignore this section",
                        keyFindings = Array.Empty<string>(),
                        recommendations = Array.Empty<string>()
                    }
                },
                overallRecommendations = new[] { parentAlias },
                caveats = new[] { staffAlias }
            };
        }));

        var narrative = await CreateService(http).GenerateWorkspaceReportAsync(title, request, default, standardReport);

        Assert.Equal(title, narrative.Title);
        Assert.Equal($"{student} and {parent}", narrative.ExecutiveSummary);
        var section = Assert.Single(narrative.Sections);
        Assert.Equal(chartId, section.ChartId);
        Assert.Equal(staff, section.Heading);
        Assert.Equal(student, section.Analysis);
        Assert.Equal(parent, Assert.Single(section.KeyFindings));
        Assert.Equal(staff, Assert.Single(section.Recommendations));
        Assert.Equal(parent, Assert.Single(narrative.OverallRecommendations));
        Assert.Equal(staff, Assert.Single(narrative.Caveats));

        var bytes = new WorkspaceAiReportDocumentService().Build(title, description, request, narrative, staff, standardReport);
        using var word = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var text = word.MainDocumentPart!.Document!.Body!.InnerText;
        Assert.Contains($"{student} and {parent}", text);
        Assert.Contains(staff, text);
        Assert.DoesNotContain("[[_R", text);
    }

    [Fact]
    public async Task SeparateGenerationsUseDifferentReferencesAndIgnoreUnrecognisedGuidance()
    {
        const string privateText = "IDENTIFY Jordan Example Staff";
        using var oldClientRequest = JsonDocument.Parse($$"""
            {
              "AdditionalInstructions": "{{privateText}}",
              "Focus": "{{privateText}}"
            }
            """);
        var request = oldClientRequest.RootElement.Deserialize<GenerateWorkspaceAiReportRequestDto>()!;
        var aliases = new List<string>();
        using var http = new HttpClient(new TestGemini(prompt =>
        {
            Assert.DoesNotContain(privateText, prompt);
            Assert.Contains("Give a balanced overview of the evidence.", prompt);
            using var evidence = ReadEvidence(prompt);
            var alias = evidence.RootElement.GetProperty("reportTitle").GetString()!;
            aliases.Add(alias);
            return new { title = alias, executiveSummary = aliases[0] };
        }));
        var service = CreateService(http);

        var first = await service.GenerateWorkspaceReportAsync(privateText, request, default);
        var second = await service.GenerateWorkspaceReportAsync(privateText, request, default);

        Assert.NotEqual(aliases[0], aliases[1]);
        Assert.Equal(privateText, first.ExecutiveSummary);
        Assert.Equal(privateText, second.Title);
        Assert.Equal(aliases[0], second.ExecutiveSummary);
    }

    private static GeminiService CreateService(HttpClient http) => new(
        http,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GeminiApiKey"] = "test-key"
        }).Build(),
        NullLogger<GeminiService>.Instance);

    private static JsonDocument ReadEvidence(string prompt)
    {
        const string marker = "Aggregated evidence:";
        var start = prompt.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0);
        return JsonDocument.Parse(prompt[(start + marker.Length)..]);
    }

    private sealed class TestGemini(Func<string, object> generate) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var prompt = payload.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!;
            var text = JsonSerializer.Serialize(generate(prompt));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { candidates = new[] { new { content = new { parts = new[] { new { text } } } } } })
            };
        }
    }
}
