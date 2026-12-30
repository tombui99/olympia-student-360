using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace OlympiaStudent360.Api.Core.Services;

internal sealed record SemesterGradeRow(int StudentId, string StudentCode, string Name, string? Grade,
    string? Homeroom, string Subject, double?[] Hs2, double?[] Hs3, double? Average);

internal static class SemesterWorkbook
{
    public static MemoryStream Create(List<SemesterGradeRow> rows, int hs2, int hs3, int semester)
    {
        var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var book = document.AddWorkbookPart();
            book.Workbook = new Workbook();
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
                new Column { Min = 1, Max = 1, Width = 16, CustomWidth = true },
                new Column { Min = 2, Max = 2, Width = 32, CustomWidth = true },
                new Column { Min = 3, Max = 4, Width = 12, CustomWidth = true },
                new Column { Min = 5, Max = 5, Width = 36, CustomWidth = true },
                new Column { Min = 6, Max = (uint)(6 + hs2 + hs3), Width = 14, CustomWidth = true }));
            writer.WriteStartElement(new SheetData());
            writer.WriteStartElement(new Row());
            foreach (var label in new[] { "Mã HS", "Họ tên", "Khối", "Lớp", "Môn học" })
                writer.WriteElement(Label(label));
            for (var i = 1; i <= hs2; i++) writer.WriteElement(Label($"HS2 lần {i}"));
            for (var i = 1; i <= hs3; i++) writer.WriteElement(Label($"HS3 lần {i}"));
            writer.WriteElement(Label($"ĐTB HK{semester}"));
            writer.WriteEndElement();
            foreach (var row in rows)
            {
                writer.WriteStartElement(new Row());
                writer.WriteElement(Label(row.StudentCode));
                writer.WriteElement(Label(row.Name));
                writer.WriteElement(Label(row.Grade));
                writer.WriteElement(Label(row.Homeroom));
                writer.WriteElement(Label(row.Subject));
                for (var i = 0; i < hs2; i++) writer.WriteElement(Number(row.Hs2.ElementAtOrDefault(i)));
                for (var i = 0; i < hs3; i++) writer.WriteElement(Number(row.Hs3.ElementAtOrDefault(i)));
                writer.WriteElement(Number(row.Average));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteElement(new AutoFilter { Reference = $"A1:{ColumnName(6 + hs2 + hs3)}{rows.Count + 1}" });
            writer.WriteEndElement();
        }
        stream.Position = 0;
        return stream;
    }

    private static string ColumnName(int index)
    {
        var name = "";
        while (index > 0)
        {
            index--;
            name = (char)('A' + index % 26) + name;
            index /= 26;
        }
        return name;
    }

    private static Cell Label(string? value) => new()
    {
        DataType = CellValues.InlineString, InlineString = new InlineString(new Text(value ?? ""))
    };

    private static Cell Number(double? value) => value.HasValue
        ? new Cell { CellValue = new CellValue(value.Value.ToString(CultureInfo.InvariantCulture)) }
        : new Cell();
}
