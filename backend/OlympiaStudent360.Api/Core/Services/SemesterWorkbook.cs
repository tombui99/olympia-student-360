using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace OlympiaStudent360.Api.Core.Services;

internal sealed record SemesterGradeRow(int StudentId, string StudentCode, string SisId, string Name, string? Grade,
    string? Homeroom, string Subject, string CanvasCourseCode, Dictionary<string, double?> Coursework, double? Hs2, double? Hs3, double? Average);

internal static class SemesterWorkbook
{
    internal static string[] CourseworkColumns(List<SemesterGradeRow> rows) =>
        CanvasReportFilters.AssessmentCategories.Where(name => name.StartsWith("HS1.", StringComparison.Ordinal) ||
            name == "HS1" && rows.Any(r => r.Coursework.ContainsKey(name))).ToArray();

    public static MemoryStream Create(List<SemesterGradeRow> rows, int semester)
    {
        var columns = CourseworkColumns(rows);
        var last = 10 + columns.Length;
        var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var book = document.AddWorkbookPart();
            book.Workbook = new Workbook();
            var styles = book.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = new Stylesheet(
                new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "0.0" }),
                new Fonts(new Font()),
                new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }),
                    new Fill(new PatternFill { PatternType = PatternValues.Gray125 })),
                new Borders(new Border()),
                new CellStyleFormats(new CellFormat()),
                new CellFormats(new CellFormat(), new CellFormat { NumberFormatId = 164, ApplyNumberFormat = true }));
            var sheet = book.AddNewPart<WorksheetPart>();
            book.Workbook.AppendChild(new Sheets()).Append(new Sheet
            {
                Id = book.GetIdOfPart(sheet), SheetId = 1, Name = $"Học kỳ {semester}"
            });
            using var writer = OpenXmlWriter.Create(sheet);
            writer.WriteStartElement(new Worksheet());
            writer.WriteElement(new SheetViews(new SheetView(new Pane
            {
                VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen
            }) { WorkbookViewId = 0 }));
            writer.WriteElement(new Columns(
                new Column { Min = 1, Max = 2, Width = 20, CustomWidth = true },
                new Column { Min = 3, Max = 3, Width = 32, CustomWidth = true },
                new Column { Min = 4, Max = 5, Width = 12, CustomWidth = true },
                new Column { Min = 6, Max = 7, Width = 36, CustomWidth = true },
                new Column { Min = 8, Max = (uint)last, Width = 16, CustomWidth = true }));
            writer.WriteStartElement(new SheetData());
            writer.WriteStartElement(new Row());
            foreach (var label in new[] { "Mã HS", "SIS_ID Học sinh", "Họ tên", "Khối", "Lớp", "Môn học",
                "Mã lớp Canvas" }.Concat(columns).Concat(new[] { "HS2 (GHK)", "HS3 (CHK)" }))
                writer.WriteElement(Label(label));
            writer.WriteElement(Label($"ĐTB HK{semester}"));
            writer.WriteEndElement();
            foreach (var row in rows)
            {
                writer.WriteStartElement(new Row());
                writer.WriteElement(Label(row.StudentCode));
                writer.WriteElement(Label(row.SisId));
                writer.WriteElement(Label(row.Name));
                writer.WriteElement(Label(row.Grade));
                writer.WriteElement(Label(row.Homeroom));
                writer.WriteElement(Label(row.Subject));
                writer.WriteElement(Label(row.CanvasCourseCode));
                foreach (var column in columns)
                    writer.WriteElement(Number(row.Coursework.GetValueOrDefault(column)));
                writer.WriteElement(Number(row.Hs2));
                writer.WriteElement(Number(row.Hs3));
                writer.WriteElement(Number(row.Average));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteElement(new AutoFilter { Reference = $"A1:{(char)('A' + last - 1)}{rows.Count + 1}" });
            writer.WriteEndElement();
        }
        stream.Position = 0;
        return stream;
    }

    private static Cell Label(string? value) => new()
    {
        DataType = CellValues.InlineString, InlineString = new InlineString(new Text(value ?? ""))
    };

    private static Cell Number(double? value) => value.HasValue
        ? new Cell { StyleIndex = 1, CellValue = new CellValue(value.Value.ToString("0.0", CultureInfo.InvariantCulture)) }
        : new Cell();
}
