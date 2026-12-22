using System.Globalization;
using System.Text;

using ClosedXML.Excel;

namespace QuizSys.Core.Services;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public sealed class RosterImportException : Exception
{
    public RosterImportException(string message) : base(message)
    {
    }

    public RosterImportException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public static class RosterCsvEncodings
{
    public const string Auto = "auto";
    public const string Utf8 = "utf-8";
    public const string Big5 = "big5";
}

public sealed class RosterImportService
{
    public const int MaxFileBytes = 10 * 1024 * 1024;
    public const int MaxRows = 50_000;
    public const int MaxColumns = 100;

    private static readonly object EncodingProviderLock = new();
    private static bool _encodingProviderRegistered;

    public RosterWorkbook ReadFile(string path, string csvEncoding = RosterCsvEncodings.Auto)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new RosterImportException("請選擇學生名單檔案。");
        }

        if (!File.Exists(path))
        {
            throw new RosterImportException("找不到名單檔案。");
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        var info = new FileInfo(path);
        if (info.Length > MaxFileBytes)
        {
            throw new RosterImportException($"名單檔案超過 {MaxFileBytes / 1024 / 1024} MB 上限。");
        }

        return extension switch
        {
            ".xlsx" => ReadXlsx(path),
            ".csv" => ReadCsv(path, csvEncoding),
            ".xls" => throw new RosterImportException("不支援舊版 .xls，請在 Excel 另存為 .xlsx 或 CSV 後再匯入。"),
            _ => throw new RosterImportException("僅支援 .xlsx 或 .csv 名單檔案。")
        };
    }

    public RosterTable CreateTable(RosterWorkbook workbook, int headerRowIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        if (workbook.Rows.Count == 0)
        {
            throw new RosterImportException("名單檔案中沒有資料。");
        }

        if (headerRowIndex < 0 || headerRowIndex >= workbook.Rows.Count)
        {
            throw new RosterImportException("無法取得指定的標題列。");
        }

        var headerRow = workbook.Rows[headerRowIndex];
        var headers = headerRow.Cells.Select(cell => cell.Trim()).ToList();
        if (headers.All(string.IsNullOrWhiteSpace))
        {
            throw new RosterImportException("標題列是空的，請選擇正確的標題列。");
        }

        if (headers.Count > MaxColumns)
        {
            throw new RosterImportException($"名單欄位超過 {MaxColumns} 欄上限。");
        }

        var dataRows = new List<RosterRow>();
        for (var index = headerRowIndex + 1; index < workbook.Rows.Count; index++)
        {
            var row = workbook.Rows[index];
            if (row.Cells.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            if (IsRepeatedHeader(row.Cells, headers))
            {
                continue;
            }

            dataRows.Add(new RosterRow
            {
                RowNumber = row.RowNumber,
                Cells = row.Cells.Select(cell => cell.Trim()).ToList()
            });
        }

        if (dataRows.Count == 0)
        {
            throw new RosterImportException("名單中沒有學生資料列。");
        }

        if (dataRows.Count > MaxRows)
        {
            throw new RosterImportException($"名單資料列超過 {MaxRows} 列上限。");
        }

        return new RosterTable
        {
            SourcePath = workbook.SourcePath,
            SheetName = workbook.SheetName,
            Headers = headers,
            Rows = dataRows
        };
    }

    /// <summary>
    /// Suggests columns from common Chinese/English headers. The UI treats these only as
    /// suggestions; the teacher confirms every mapping and the match key.
    /// </summary>
    public static IReadOnlyDictionary<string, int> SuggestColumns(IReadOnlyList<string> headers)
    {
        var aliases = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [StudentFieldKeys.StudentId] = ["學號", "學生學號", "studentid", "studentnumber", "id", "idnumber"],
            [StudentFieldKeys.Name] = ["姓名", "學生姓名", "名字", "name", "studentname", "fullname"],
            [StudentFieldKeys.ClassName] = ["班級", "班", "class", "classname"],
            [StudentFieldKeys.Department] = ["系級", "系所", "學系", "科系", "系別", "department", "dept", "departmentyear", "major"],
            [StudentFieldKeys.SeatNo] = ["座號", "座位", "座位號", "seat", "seatno", "seatnumber"],
            ["ta"] = ["助教", "負責助教", "批改助教", "助教姓名", "ta", "ta name", "grader", "teachingassistant", "assistant"]
        };

        var normalizedHeaders = headers
            .Select(header => NormalizeHeader(header))
            .ToList();
        var usedColumns = new HashSet<int>();
        var result = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (key, names) in aliases)
        {
            var normalizedAliases = names.Select(NormalizeHeader).ToHashSet(StringComparer.Ordinal);
            for (var column = 0; column < headers.Count; column++)
            {
                if (usedColumns.Contains(column))
                {
                    continue;
                }

                if (normalizedAliases.Contains(normalizedHeaders[column]))
                {
                    result[key] = column;
                    usedColumns.Add(column);
                    break;
                }
            }
        }

        return result;
    }

    private static RosterWorkbook ReadXlsx(string path)
    {
        try
        {
            using var workbook = new XLWorkbook(path);
            var worksheet = workbook.Worksheets.FirstOrDefault()
                ?? throw new RosterImportException("Excel 檔案中沒有工作表。");
            var range = worksheet.RangeUsed();
            if (range is null)
            {
                throw new RosterImportException("第一張工作表沒有資料。");
            }

            var firstRow = range.RangeAddress.FirstAddress.RowNumber;
            var lastRow = range.RangeAddress.LastAddress.RowNumber;
            var firstColumn = range.RangeAddress.FirstAddress.ColumnNumber;
            var lastColumn = range.RangeAddress.LastAddress.ColumnNumber;

            if (lastColumn - firstColumn + 1 > MaxColumns)
            {
                throw new RosterImportException($"名單欄位超過 {MaxColumns} 欄上限。");
            }

            var rows = new List<RosterRow>();
            for (var rowNumber = firstRow; rowNumber <= lastRow; rowNumber++)
            {
                var cells = new List<string>(lastColumn - firstColumn + 1);
                for (var columnNumber = firstColumn; columnNumber <= lastColumn; columnNumber++)
                {
                    cells.Add(ReadCellText(worksheet.Cell(rowNumber, columnNumber)));
                }

                if (cells.Any(cell => !string.IsNullOrWhiteSpace(cell)))
                {
                    rows.Add(new RosterRow { RowNumber = rowNumber, Cells = cells });
                    if (rows.Count > MaxRows + 1)
                    {
                        throw new RosterImportException($"名單資料列超過 {MaxRows} 列上限。");
                    }
                }
            }

            if (rows.Count == 0)
            {
                throw new RosterImportException("第一張工作表沒有資料。");
            }

            return new RosterWorkbook
            {
                SourcePath = path,
                SourceFormat = "xlsx",
                SheetName = worksheet.Name,
                Rows = rows
            };
        }
        catch (RosterImportException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new RosterImportException("無法讀取 Excel 檔案，請確認檔案未加密、未損壞，且格式為 .xlsx。", ex);
        }
    }

    private static string ReadCellText(IXLCell cell)
    {
        try
        {
            var hasFormula = !string.IsNullOrEmpty(cell.FormulaA1);
            var text = hasFormula
                ? cell.CachedValue.ToString(CultureInfo.InvariantCulture)
                : cell.GetFormattedString(CultureInfo.InvariantCulture);
            return (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        }
        catch
        {
            try
            {
                return (cell.CachedValue.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Trim();
            }
            catch
            {
                return string.Empty;
            }
        }
    }

    private static RosterWorkbook ReadCsv(string path, string csvEncoding)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex)
        {
            throw new RosterImportException("無法讀取名單檔案。", ex);
        }

        var text = DecodeCsv(bytes, csvEncoding);
        var rows = ParseCsvRows(text);
        if (rows.Count == 0)
        {
            throw new RosterImportException("名單檔案中沒有資料。");
        }

        return new RosterWorkbook
        {
            SourcePath = path,
            SourceFormat = "csv",
            SheetName = string.Empty,
            Rows = rows
        };
    }

    private static string DecodeCsv(byte[] bytes, string csvEncoding)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        var choice = (csvEncoding ?? RosterCsvEncodings.Auto).Trim().ToLowerInvariant();
        if (choice == RosterCsvEncodings.Utf8)
        {
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException ex)
            {
                throw new RosterImportException("CSV 不是有效的 UTF-8 編碼，請改用 Big5 或「自動」。", ex);
            }
        }

        if (choice == RosterCsvEncodings.Big5)
        {
            return GetBig5().GetString(bytes);
        }

        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return GetBig5().GetString(bytes);
        }
    }

    private static Encoding GetBig5()
    {
        EnsureEncodingProvider();
        return Encoding.GetEncoding(950);
    }

    private static void EnsureEncodingProvider()
    {
        if (_encodingProviderRegistered)
        {
            return;
        }

        lock (EncodingProviderLock)
        {
            if (!_encodingProviderRegistered)
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                _encodingProviderRegistered = true;
            }
        }
    }

    private static List<RosterRow> ParseCsvRows(string text)
    {
        var rows = new List<RosterRow>();
        var index = 0;
        var recordNumber = 0;

        while (index < text.Length)
        {
            var cells = new List<string>();
            var field = new StringBuilder();
            var inQuotes = false;
            var fieldStarted = false;

            while (index < text.Length)
            {
                var ch = text[index];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (index + 1 < text.Length && text[index + 1] == '"')
                        {
                            field.Append('"');
                            index += 2;
                        }
                        else
                        {
                            inQuotes = false;
                            index++;
                        }
                    }
                    else
                    {
                        field.Append(ch);
                        index++;
                    }

                    continue;
                }

                if (ch == '"' && !fieldStarted && string.IsNullOrWhiteSpace(field.ToString()))
                {
                    field.Clear();
                    inQuotes = true;
                    fieldStarted = true;
                    index++;
                }
                else if (ch == ',')
                {
                    cells.Add(field.ToString().Trim());
                    field.Clear();
                    fieldStarted = false;
                    index++;
                }
                else if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                    {
                        index += 2;
                    }
                    else
                    {
                        index++;
                    }

                    break;
                }
                else
                {
                    if (!char.IsWhiteSpace(ch))
                    {
                        fieldStarted = true;
                    }

                    field.Append(ch);
                    index++;
                }
            }

            if (inQuotes)
            {
                throw new RosterImportException("CSV 格式錯誤：有欄位的引號沒有關閉。");
            }

            cells.Add(field.ToString().Trim());
            recordNumber++;

            if (cells.Count > MaxColumns)
            {
                throw new RosterImportException($"名單欄位超過 {MaxColumns} 欄上限。");
            }

            if (cells.Any(cell => !string.IsNullOrWhiteSpace(cell)))
            {
                rows.Add(new RosterRow { RowNumber = recordNumber, Cells = cells });
                if (rows.Count > MaxRows + 1)
                {
                    throw new RosterImportException($"名單資料列超過 {MaxRows} 列上限。");
                }
            }
        }

        return rows;
    }

    private static bool IsRepeatedHeader(IReadOnlyList<string> cells, IReadOnlyList<string> headers)
    {
        if (cells.Count < headers.Count)
        {
            return false;
        }

        for (var index = 0; index < headers.Count; index++)
        {
            if (!string.Equals(cells[index].Trim(), headers[index].Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizeHeader(string? header)
    {
        var normalized = StudentFieldPolicy.NormalizeText(header);
        var builder = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (char.IsWhiteSpace(ch) || ch is '_' or '-' or '/' or '(' or ')' or '（' or '）' or '.' or '：' or ':')
            {
                continue;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }
}
