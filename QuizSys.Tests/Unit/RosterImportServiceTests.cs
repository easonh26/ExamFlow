using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

using ClosedXML.Excel;

namespace QuizSys.Tests.Unit;

using QuizSys.Core.Services;

public sealed class RosterImportServiceTests
{
    [Fact]
    public void Csv_ParsesBomTrimmedCellsBlankRowsAndRepeatedHeader()
    {
        using var temp = new Support.TempDirectory();
        var path = temp.CreateFile("roster.csv", new byte[] { 0xEF, 0xBB, 0xBF }
            .Concat(Encoding.UTF8.GetBytes("學號,姓名,助教\r\n112001,王小明,王助教\r\n\r\n學號,姓名,助教\r\n112002,陳小華,李助教\r\n"))
            .ToArray());
        var service = new RosterImportService();

        var workbook = service.ReadFile(path);
        var table = service.CreateTable(workbook);

        Assert.Equal(["學號", "姓名", "助教"], table.Headers);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal(2, table.Rows[0].RowNumber);
        Assert.Equal(["112001", "王小明", "王助教"], table.Rows[0].Cells);
        Assert.Equal("112002", table.Rows[1].Cells[0]);
    }

    [Fact]
    public void Csv_ParsesQuotedCommasQuotesAndNewlines()
    {
        using var temp = new Support.TempDirectory();
        var csv = "學號,姓名,備註,助教\n112001,\"王\"\"小明\",\"a,b\",王助教\n112002,陳小華,\"line1\nline2\",李助教\n";
        var path = temp.CreateFile("quoted.csv", csv);
        var service = new RosterImportService();

        var table = service.CreateTable(service.ReadFile(path));

        Assert.Equal("王\"小明", table.Rows[0].Cells[1]);
        Assert.Equal("a,b", table.Rows[0].Cells[2]);
        Assert.Equal("line1\nline2", table.Rows[1].Cells[2]);
        Assert.Equal(2, table.Rows.Count);
    }

    [Fact]
    public void Csv_AutoDetectsBig5AndHonorsExplicitEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var temp = new Support.TempDirectory();
        var text = "學號,姓名,助教\n112001,王小明,王助教\n";
        var path = temp.CreateFile("big5.csv", Encoding.GetEncoding(950).GetBytes(text));
        var service = new RosterImportService();

        var auto = service.CreateTable(service.ReadFile(path));
        var explicitBig5 = service.CreateTable(service.ReadFile(path, RosterCsvEncodings.Big5));

        Assert.Equal("112001", auto.Rows[0].Cells[0]);
        Assert.Equal("王小明", auto.Rows[0].Cells[1]);
        Assert.Equal("王小明", explicitBig5.Rows[0].Cells[1]);

        var utf8Path = temp.CreateFile("utf8.csv", Encoding.UTF8.GetBytes(text));
        var utf8 = service.CreateTable(service.ReadFile(utf8Path, RosterCsvEncodings.Utf8));
        Assert.Equal("王助教", utf8.Rows[0].Cells[2]);
    }

    [Fact]
    public void Csv_UnclosedQuote_IsRejected()
    {
        using var temp = new Support.TempDirectory();
        var path = temp.CreateFile("broken.csv", "學號,姓名\n112001,\"王小明\n");
        var service = new RosterImportService();

        var error = Assert.Throws<RosterImportException>(() => service.ReadFile(path));

        Assert.Contains("引號", error.Message);
    }

    [Fact]
    public void Xlsx_ReadsFirstSheetOnly_WithLeadingZerosAndFormulaCachedValue()
    {
        using var temp = new Support.TempDirectory();
        var path = System.IO.Path.Combine(temp.Path, "roster.xlsx");
        using (var workbook = new XLWorkbook())
        {
            var first = workbook.Worksheets.Add("名單");
            first.Cell(1, 1).Value = "期中考助教名單";
            first.Cell(2, 1).Value = "學號";
            first.Cell(2, 2).Value = "姓名";
            first.Cell(2, 3).Value = "座號";
            first.Cell(2, 4).Value = "助教";
            first.Cell(3, 1).Value = "00112";
            first.Cell(3, 2).Value = "王小明";
            first.Cell(3, 3).Value = 7;
            first.Cell(3, 4).Value = "王助教";
            first.Cell(4, 1).FormulaA1 = "1+1";
            first.Cell(4, 2).Value = "公式同學";
            first.Cell(4, 4).Value = "李助教";

            var second = workbook.Worksheets.Add("其他");
            second.Cell(1, 1).Value = "不應讀取";
            second.Cell(2, 1).Value = "x";
            workbook.SaveAs(path);
        }

        // Excel stores the last calculated value alongside the formula. Use a deliberately
        // different cached value to prove the importer reads it without re-evaluating 1+1.
        SetCachedFormulaValue(path, "A4", "999");

        var service = new RosterImportService();
        var workbookRows = service.ReadFile(path);

        Assert.Equal("名單", workbookRows.SheetName);
        Assert.Equal("期中考助教名單", workbookRows.Rows[0].Cells[0]);
        var table = service.CreateTable(workbookRows, headerRowIndex: 1);
        Assert.Equal(["學號", "姓名", "座號", "助教"], table.Headers);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("00112", table.Rows[0].Cells[0]);
        Assert.Equal("7", table.Rows[0].Cells[2]);
        Assert.Equal("999", table.Rows[1].Cells[0]);
        Assert.DoesNotContain("不應讀取", string.Join("|", table.Rows.SelectMany(row => row.Cells)));
    }

    [Fact]
    public void ReadFile_RejectsUnsupportedLegacyAndEmptyFiles()
    {
        using var temp = new Support.TempDirectory();
        var service = new RosterImportService();

        var legacy = temp.CreateFile("old.xls", "xls");
        Assert.Contains(".xls", Assert.Throws<RosterImportException>(() => service.ReadFile(legacy)).Message);

        var unknown = temp.CreateFile("data.txt", "x");
        Assert.Contains(".xlsx", Assert.Throws<RosterImportException>(() => service.ReadFile(unknown)).Message);

        var missing = System.IO.Path.Combine(temp.Path, "missing.csv");
        Assert.Contains("找不到", Assert.Throws<RosterImportException>(() => service.ReadFile(missing)).Message);

        var empty = temp.CreateFile("empty.csv", "\r\n\r\n");
        Assert.Contains("沒有資料", Assert.Throws<RosterImportException>(() => service.ReadFile(empty)).Message);

        var headerOnly = temp.CreateFile("header.csv", "學號,姓名,助教\r\n");
        var tableWorkbook = service.ReadFile(headerOnly);
        Assert.Contains("沒有學生資料列", Assert.Throws<RosterImportException>(() => service.CreateTable(tableWorkbook)).Message);
    }

    [Fact]
    public void Xlsx_CorruptFile_IsRejectedFriendly()
    {
        using var temp = new Support.TempDirectory();
        var path = temp.CreateFile("broken.xlsx", "not a zip archive");
        var service = new RosterImportService();

        var error = Assert.Throws<RosterImportException>(() => service.ReadFile(path));

        Assert.Contains("Excel", error.Message);
    }

    [Fact]
    public void SuggestColumns_RecognizesChineseAndEnglishHeaders()
    {
        var zh = RosterImportService.SuggestColumns(["學號", "姓名", "座號", "系級", "班級", "助教"]);
        Assert.Equal(0, zh["studentId"]);
        Assert.Equal(1, zh["name"]);
        Assert.Equal(2, zh["seatNo"]);
        Assert.Equal(3, zh["department"]);
        Assert.Equal(4, zh["className"]);
        Assert.Equal(5, zh["ta"]);

        var en = RosterImportService.SuggestColumns(["Student ID", "Name", "Email", "Seat No.", "Class", "Department / Year", "TA"]);
        Assert.Equal(0, en["studentId"]);
        Assert.Equal(1, en["name"]);
        Assert.Equal(3, en["seatNo"]);
        Assert.Equal(4, en["className"]);
        Assert.Equal(5, en["department"]);
        Assert.Equal(6, en["ta"]);
        Assert.False(en.ContainsKey("email"));
    }

    private static void SetCachedFormulaValue(string path, string cellReference, string value)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Update);
        var entry = archive.GetEntry("xl/worksheets/sheet1.xml")
            ?? throw new InvalidOperationException("sheet1.xml not found in test workbook.");
        XDocument document;
        using (var input = entry.Open())
        {
            document = XDocument.Load(input);
        }

        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cell = document.Descendants(ns + "c").Single(element => (string?)element.Attribute("r") == cellReference);
        cell.Elements(ns + "v").Remove();
        cell.Add(new XElement(ns + "v", value));
        using var output = entry.Open();
        output.SetLength(0);
        document.Save(output);
    }
}
