namespace CableTray.Data.Excel;

using System.Globalization;
using CableTray.Domain;
using ClosedXML.Excel;

/// <summary>
/// 库导入器。只负责「读 + 校验」，不碰数据库：解析结果交给调用方决定是整体拒绝、
/// 跳过错误行，还是直接写库。这样校验逻辑可以脱离数据库单独测试。
/// </summary>
public sealed class CableExcelImporter
{
    /// <summary>表头行最多往下找这么多行，容忍用户在表格顶部加了标题或说明。</summary>
    private const int HeaderSearchDepth = 15;

    private static readonly CableColumnSpec ModelSpec = CableExcelSchema.Get(CableColumn.Model);

    /// <summary>
    /// 解析工作簿文件。
    /// </summary>
    /// <param name="path">.xlsx 路径。</param>
    /// <param name="knownModels">库中已有的型号，用于提示「已存在」。可空。</param>
    public ImportParseResult Read(string path, IReadOnlyCollection<string>? knownModels = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return Failure($"文件不存在：{path}");

        try
        {
            // 共享读写打开，避免用户正开着 Excel 时导入失败
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return Read(stream, knownModels);
        }
        catch (Exception ex)
        {
            return Failure($"无法读取 Excel 文件：{ex.Message}");
        }
    }

    /// <summary>解析流。内部先拷进内存，调用方可以立刻关闭源流。</summary>
    public ImportParseResult Read(Stream stream, IReadOnlyCollection<string>? knownModels = null)
    {
        try
        {
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            buffer.Position = 0;

            using var workbook = new XLWorkbook(buffer);
            return Parse(workbook, knownModels);
        }
        catch (Exception ex)
        {
            return Failure($"无法读取 Excel 文件：{ex.Message}");
        }
    }

    private static ImportParseResult Failure(string message)
        => new(Array.Empty<CableSpec>(), [TableIssue("—", message)], 0);

    private static ImportParseResult Parse(XLWorkbook workbook, IReadOnlyCollection<string>? knownModels)
    {
        var issues = new List<ImportIssue>();
        var valid = new List<CableSpec>();

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (knownModels is not null)
        {
            foreach (string m in knownModels)
                if (!string.IsNullOrWhiteSpace(m)) known.Add(m.Trim());
        }

        var cableSheet = FindSheet(workbook, CableKind.Cable);
        var wireSheet = FindSheet(workbook, CableKind.Wire);

        if (cableSheet is null && wireSheet is null)
        {
            issues.Add(TableIssue("—",
                $"未找到「{CableExcelSchema.CableSheet}」或「{CableExcelSchema.WireSheet}」工作表。" +
                $"当前工作表：{string.Join("、", workbook.Worksheets.Select(w => w.Name))}。建议先用「导出」生成模板。"));
            return new ImportParseResult(valid, issues, 0);
        }

        int scanned = 0;
        foreach (var (sheet, kind) in new[] { (cableSheet, CableKind.Cable), (wireSheet, CableKind.Wire) })
        {
            if (sheet is null) continue;
            scanned += ReadSheet(sheet, kind, known, valid, issues);
        }

        if (scanned == 0 && issues.All(i => !i.IsError))
            issues.Add(TableIssue("—", "工作表中没有任何数据行。"));

        return new ImportParseResult(valid, issues, scanned);
    }

    // ── 单表读取 ──────────────────────────────────────────────────

    private static int ReadSheet(
        IXLWorksheet sheet,
        CableKind kind,
        HashSet<string> knownModels,
        List<CableSpec> valid,
        List<ImportIssue> issues)
    {
        string sheetName = sheet.Name;

        int headerRow = FindHeaderRow(sheet);
        if (headerRow == 0)
        {
            issues.Add(TableIssue(sheetName, "未找到表头行（表头需包含「型号」列）。"));
            return 0;
        }

        var columns = MapColumns(sheet, headerRow);

        // 必需列缺失：整表无法继续，直接返回，避免刷出上百条「型号为空」
        var missing = CableExcelSchema.Columns
            .Where(c => c.Required && !columns.ContainsKey(c.Column))
            .Select(c => c.Header)
            .ToList();

        if (missing.Count > 0)
        {
            issues.Add(TableIssue(sheetName,
                $"缺少必需列：{string.Join("、", missing)}。该表已跳过，请对照导出的模板补齐表头。"));
            return 0;
        }

        int lastRow = sheet.LastRowUsed()?.RowNumber() ?? headerRow;
        int scanned = 0;

        // 表内重号检测：型号（忽略大小写）→ 首次出现的行号
        var seenInSheet = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int row = headerRow + 1; row <= lastRow; row++)
        {
            var model = ReadText(sheet, row, columns, CableColumn.Model);
            var diameterText = ReadText(sheet, row, columns, CableColumn.OuterDiameter);

            // 整行空白：跳过，不算数据行
            if (model.Length == 0 && diameterText.Length == 0 && IsRowEmpty(sheet, row, columns))
                continue;

            scanned++;
            var rowIssues = new List<ImportIssue>();

            string? validModel = ValidateModel(row, sheetName, kind, model, seenInSheet, knownModels, rowIssues);

            double? diameter = ValidateNumber(sheet, row, sheetName, columns, CableColumn.OuterDiameter,
                CableExcelSchema.MinDiameter, CableExcelSchema.MaxDiameter, required: true, rowIssues);

            double? crossSection = ValidateNumber(sheet, row, sheetName, columns, CableColumn.CrossSection,
                0.01, CableExcelSchema.MaxCrossSection, required: false, rowIssues);

            int? coreCount = ValidateCoreCount(sheet, row, sheetName, columns, rowIssues);

            string voltage = ReadText(sheet, row, columns, CableColumn.VoltageLevel);
            string manufacturer = ReadText(sheet, row, columns, CableColumn.Manufacturer);
            string remark = ReadText(sheet, row, columns, CableColumn.Remark);

            ValidateLength(sheetName, row, "电压等级", voltage, 40, rowIssues);
            ValidateLength(sheetName, row, "厂家", manufacturer, 80, rowIssues);
            ValidateLength(sheetName, row, "备注", remark, 400, rowIssues);

            if (rowIssues.Any(i => i.IsError))
            {
                issues.AddRange(rowIssues);
                continue;
            }

            valid.Add(new CableSpec
            {
                Model = validModel!,
                Kind = kind,
                OuterDiameter = diameter!.Value,
                CrossSection = crossSection,
                CoreCount = coreCount,
                VoltageLevel = Nullify(voltage),
                Manufacturer = Nullify(manufacturer),
                Remark = Nullify(remark),
                Source = CableSource.Import
            });

            issues.AddRange(rowIssues);   // 只剩警告
        }

        return scanned;
    }

    // ── 单元格校验 ────────────────────────────────────────────────

    private static string? ValidateModel(
        int row,
        string sheetName,
        CableKind kind,
        string raw,
        Dictionary<string, int> seenInSheet,
        HashSet<string> knownModels,
        List<ImportIssue> issues)
    {
        if (raw.Length == 0)
        {
            issues.Add(new ImportIssue(sheetName, row, "型号", null, "型号为必填项，不能为空"));
            return null;
        }

        if (raw.Length > CableExcelSchema.MaxModelLength)
        {
            issues.Add(new ImportIssue(sheetName, row, "型号", raw,
                $"型号长度 {raw.Length} 超过 {CableExcelSchema.MaxModelLength} 字符上限"));
            return null;
        }

        if (seenInSheet.TryGetValue(raw, out int firstRow))
        {
            issues.Add(new ImportIssue(sheetName, row, "型号", raw,
                $"与第 {firstRow} 行的型号重复（型号在本表内必须唯一）"));
            return null;
        }

        seenInSheet[raw] = row;

        // 类型与所在表是否一致：分表是本工具的硬约定，放错表会直接导致清单选错候选
        if (CableModelClassifier.TryClassifyKind(raw, out var actual))
        {
            if (actual != kind)
            {
                issues.Add(new ImportIssue(sheetName, row, "型号", raw,
                    $"该型号按命名规则属于「{CableExcelSchema.SheetName(actual)}」，不应放在「{sheetName}」表中。" +
                    $"请移到对应工作表，或改用正确的型号。"));
                return null;
            }
        }
        else
        {
            issues.Add(new ImportIssue(sheetName, row, "型号", raw,
                $"无法按命名规则识别类型，已按「{sheetName}」表归类。若不是笔误可忽略此提示",
                IssueLevel.Warning));
        }

        if (knownModels.Contains(raw))
        {
            issues.Add(new ImportIssue(sheetName, row, "型号", raw,
                "库中已存在该型号，导入时将按「覆盖已有」的设置更新或跳过",
                IssueLevel.Warning));
        }

        return raw;
    }

    private static double? ValidateNumber(
        IXLWorksheet sheet,
        int row,
        string sheetName,
        Dictionary<CableColumn, int> columns,
        CableColumn column,
        double min,
        double max,
        bool required,
        List<ImportIssue> issues)
    {
        var spec = CableExcelSchema.Get(column);
        var (isBlank, value, raw) = ReadNumber(sheet, row, columns, column);

        if (isBlank)
        {
            if (required)
                issues.Add(new ImportIssue(sheetName, row, spec.Header, null,
                    $"{spec.Header}为必填项，不能为空"));
            return null;
        }

        if (double.IsNaN(value))
        {
            issues.Add(new ImportIssue(sheetName, row, spec.Header, raw,
                $"「{raw}」无法识别为数字，请改为纯数字（如 25.5），不要带单位或文字"));
            return null;
        }

        if (value < min || value > max)
        {
            issues.Add(new ImportIssue(sheetName, row, spec.Header, raw,
                $"{value:0.###} 超出允许范围（{min:0.###} ~ {max:0.###}），请核对单位是否为毫米"));
            return null;
        }

        return value;
    }

    private static int? ValidateCoreCount(
        IXLWorksheet sheet,
        int row,
        string sheetName,
        Dictionary<CableColumn, int> columns,
        List<ImportIssue> issues)
    {
        var spec = CableExcelSchema.Get(CableColumn.CoreCount);
        var (isBlank, value, raw) = ReadNumber(sheet, row, columns, CableColumn.CoreCount);

        if (isBlank) return null;

        if (double.IsNaN(value))
        {
            issues.Add(new ImportIssue(sheetName, row, spec.Header, raw,
                $"「{raw}」无法识别为数字，芯数应为 {CableExcelSchema.MinCoreCount} ~ {CableExcelSchema.MaxCoreCount} 的整数"));
            return null;
        }

        if (Math.Abs(value - Math.Round(value)) > 1e-9)
        {
            issues.Add(new ImportIssue(sheetName, row, spec.Header, raw,
                $"芯数必须是整数（当前 {value:0.##}）"));
            return null;
        }

        int count = (int)Math.Round(value);
        if (count < CableExcelSchema.MinCoreCount || count > CableExcelSchema.MaxCoreCount)
        {
            issues.Add(new ImportIssue(sheetName, row, spec.Header, raw,
                $"芯数 {count} 超出允许范围（{CableExcelSchema.MinCoreCount} ~ {CableExcelSchema.MaxCoreCount}）"));
            return null;
        }

        return count;
    }

    private static void ValidateLength(string sheetName, int row, string column, string value, int max, List<ImportIssue> issues)
    {
        if (value.Length > max)
        {
            issues.Add(new ImportIssue(sheetName, row, column, Truncate(value),
                $"长度 {value.Length} 超过 {max} 字符上限，会被截断"));
        }
    }

    // ── 读取辅助 ──────────────────────────────────────────────────

    private static IXLWorksheet? FindSheet(XLWorkbook workbook, CableKind kind)
    {
        string key = kind == CableKind.Wire
            ? CableExcelSchema.WireSheet
            : CableExcelSchema.CableSheet;

        // 先精确同名，再退到包含判断，容忍「电缆表」「电缆清单」这类命名
        return workbook.Worksheets.FirstOrDefault(w => string.Equals(w.Name.Trim(), key, StringComparison.OrdinalIgnoreCase))
               ?? workbook.Worksheets.FirstOrDefault(w =>
               {
                   string name = w.Name;
                   return name.Contains(key, StringComparison.OrdinalIgnoreCase) ||
                          (kind == CableKind.Wire
                              ? name.Contains("wire", StringComparison.OrdinalIgnoreCase)
                              : name.Contains("cable", StringComparison.OrdinalIgnoreCase));
               });
    }

    private static int FindHeaderRow(IXLWorksheet sheet)
    {
        int lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;
        int limit = Math.Min(HeaderSearchDepth, lastRow);

        for (int row = 1; row <= limit; row++)
        {
            int lastCol = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 40);
            for (int col = 1; col <= lastCol; col++)
            {
                // 不限制单元格类型：用户可能把表头做成富文本或公式，取文本即可
                if (CableExcelSchema.Matches(ModelSpec, ReadText(sheet.Cell(row, col)))) return row;
            }
        }

        return 0;
    }

    private static Dictionary<CableColumn, int> MapColumns(IXLWorksheet sheet, int headerRow)
    {
        var map = new Dictionary<CableColumn, int>();
        int lastCol = Math.Min(sheet.LastColumnUsed()?.ColumnNumber() ?? 0, 40);

        for (int col = 1; col <= lastCol; col++)
        {
            string header = ReadText(sheet.Cell(headerRow, col));
            if (header.Length == 0) continue;

            foreach (var spec in CableExcelSchema.Columns)
            {
                if (map.ContainsKey(spec.Column)) continue;
                if (CableExcelSchema.Matches(spec, header)) map[spec.Column] = col;
            }
        }

        return map;
    }

    private static bool IsRowEmpty(IXLWorksheet sheet, int row, Dictionary<CableColumn, int> columns)
        => columns.Values.All(col => ReadText(sheet.Cell(row, col)).Length == 0);

    private static string ReadText(IXLWorksheet sheet, int row, Dictionary<CableColumn, int> columns, CableColumn column)
        => columns.TryGetValue(column, out int col) ? ReadText(sheet.Cell(row, col)) : string.Empty;

    private static string ReadText(IXLCell cell) => cell.DataType switch
    {
        XLDataType.Blank => string.Empty,
        XLDataType.Text => cell.GetText().Trim(),
        _ => cell.GetFormattedString().Trim()
    };

    /// <summary>
    /// 读取数字，三态返回：空白 / 合法 / 非法（<see cref="double.NaN"/>）。
    /// 分开表达是因为「没填」和「填错了」要给完全不同的提示。
    /// </summary>
    private static (bool IsBlank, double Value, string Raw) ReadNumber(
        IXLWorksheet sheet, int row, Dictionary<CableColumn, int> columns, CableColumn column)
    {
        if (!columns.TryGetValue(column, out int col)) return (true, 0, string.Empty);

        var cell = sheet.Cell(row, col);
        if (cell.DataType == XLDataType.Number)
            return (false, cell.GetDouble(), cell.GetDouble().ToString(CultureInfo.InvariantCulture));

        string raw = ReadText(cell);
        if (raw.Length == 0) return (true, 0, string.Empty);

        // 容忍千分位与全角逗号，其余交给解析器
        string cleaned = raw.Replace(",", string.Empty).Replace("，", string.Empty).Trim();

        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? (false, value, raw)
            : (false, double.NaN, raw);
    }

    private static ImportIssue TableIssue(string sheet, string message)
        => new(sheet, 0, "—", null, message);

    private static string Truncate(string value) => value.Length <= 40 ? value : value[..40] + "…";

    private static string? Nullify(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
