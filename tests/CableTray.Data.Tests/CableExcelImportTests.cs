using CableTray.Data;
using CableTray.Data.Excel;
using CableTray.Domain;
using ClosedXML.Excel;

namespace CableTray.Data.Tests;

/// <summary>
/// Excel 导入校验。重点是「错误定位要准」：用户拿到提示必须能一步跳到出错单元格，
/// 因此每条断言都核对具体行号与列名，而不只是数量。
/// </summary>
public class CableExcelImportTests
{
    // ── 正常路径 ──────────────────────────────────────────────────

    [Fact]
    public void ExportThenImport_RoundTripsCleanly()
    {
        var source = SeedData.CreateBuiltinSpecs();
        var parsed = ImportFrom(wb => new CableExcelExporter().Build(source), source.Select(s => s.Model).ToList());

        Assert.Equal(source.Count, parsed.ValidRows.Count);
        // 库中已有的型号只给警告，不拦
        Assert.False(parsed.HasError);
        Assert.Equal(0, parsed.ErrorCount);
    }

    [Fact]
    public void ExportedTemplate_HasTwoSheetsSplitByKind()
    {
        var specs = SeedData.CreateBuiltinSpecs();
        using var wb = new CableExcelExporter().Build(specs);

        Assert.Equal(2, wb.Worksheets.Count);
        Assert.Equal("电缆", wb.Worksheet(1).Name);
        Assert.Equal("电线", wb.Worksheet(2).Name);

        var cableCount = specs.Count(s => s.Kind == CableKind.Cable);
        Assert.Equal(cableCount + 3, wb.Worksheet("电缆").LastRowUsed()!.RowNumber());
    }

    [Fact]
    public void EmptyKind_StillExportsHeaderOnlySheet()
    {
        var onlyCables = SeedData.CreateBuiltinSpecs().Where(s => s.Kind == CableKind.Cable).ToList();
        using var wb = new CableExcelExporter().Build(onlyCables);

        var wire = wb.Worksheet("电线");
        Assert.NotNull(wire);
        Assert.Equal("型号 *", wire.Cell(3, 1).GetText());
    }

    [Fact]
    public void HeaderCanBeMovedDownByTitleRows()
    {
        var parsed = ImportFrom(wb =>
        {
            var sheet = wb.Worksheets.Add("电缆");
            sheet.Cell(1, 1).SetValue("某某项目 电缆清册");
            sheet.Cell(4, 1).SetValue("型号");
            sheet.Cell(4, 2).SetValue("外径");
            sheet.Cell(5, 1).SetValue("YJV-4×50");
            sheet.Cell(5, 2).SetValue(32);
            return wb;
        });

        Assert.False(parsed.HasError);
        var row = Assert.Single(parsed.ValidRows);
        Assert.Equal("YJV-4×50", row.Model);
        Assert.Equal(32, row.OuterDiameter);
    }

    [Fact]
    public void ColumnOrderDoesNotMatterAndUnknownColumnsAreIgnored()
    {
        var parsed = ImportFrom(wb =>
        {
            var sheet = wb.Worksheets.Add("电线");
            // 故意把外径放在型号左边，并插入一列自定义字段
            sheet.Cell(1, 1).SetValue("外径(mm)");
            sheet.Cell(1, 2).SetValue("我的备注列");
            sheet.Cell(1, 3).SetValue("型号");
            sheet.Cell(2, 1).SetValue(3.8);
            sheet.Cell(2, 2).SetValue("随便写");
            sheet.Cell(2, 3).SetValue("BV-2.5");
            return wb;
        });

        Assert.False(parsed.HasError);
        var row = Assert.Single(parsed.ValidRows);
        Assert.Equal("BV-2.5", row.Model);
        Assert.Equal(3.8, row.OuterDiameter);
    }

    // ── 单元格级错误 ──────────────────────────────────────────────

    [Fact]
    public void NonNumericDiameter_IsReportedWithRowAndColumn()
    {
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "外径"],
            ["YJV-4×50", "约32"]));

        var issue = Assert.Single(parsed.Issues, i => i.IsError);
        Assert.Equal("电缆", issue.Sheet);
        Assert.Equal(2, issue.Row);              // 与 Excel 行号一致
        Assert.Equal("外径(mm)", issue.Column);
        Assert.Equal("约32", issue.Value);
        Assert.Contains("无法识别为数字", issue.Message);
        Assert.Empty(parsed.ValidRows);
    }

    [Fact]
    public void MissingDiameter_IsReportedAsRequired()
    {
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "外径"],
            ["YJV-4×50", ""]));

        var issue = Assert.Single(parsed.Issues, i => i.IsError);
        Assert.Equal(2, issue.Row);
        Assert.Contains("必填", issue.Message);
    }

    [Theory]
    [InlineData(0, "超出允许范围")]
    [InlineData(-3, "超出允许范围")]
    [InlineData(500, "超出允许范围")]
    public void DiameterOutOfRange_IsRejected(double diameter, string expected)
    {
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "外径"],
            ["YJV-4×50", diameter]));

        var issue = Assert.Single(parsed.Issues, i => i.IsError);
        Assert.Contains(expected, issue.Message);
    }

    [Fact]
    public void DuplicateModelInSheet_PointsAtFirstOccurrence()
    {
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "外径"],
            ["YJV-4×50", 32],
            ["YJV-4×25", 25.5],
            ["yjv-4×50", 32]));      // 忽略大小写也算重

        var issue = Assert.Single(parsed.Issues, i => i.IsError);
        Assert.Equal(4, issue.Row);
        Assert.Contains("与第 2 行", issue.Message);
        Assert.Equal(2, parsed.ValidRows.Count);
    }

    [Fact]
    public void ModelInWrongSheet_IsRejectedWithHint()
    {
        // 电线表里放了电力电缆
        var parsed = ImportFrom(wb => Sheet(wb, "电线",
            ["型号", "外径"],
            ["YJV-4×50", 32]));

        var issue = Assert.Single(parsed.Issues, i => i.IsError);
        Assert.Contains("属于「电缆」", issue.Message);
        Assert.Contains("不应放在「电线」表中", issue.Message);
        Assert.Empty(parsed.ValidRows);
    }

    [Fact]
    public void UnknownModel_OnlyWarns()
    {
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "外径"],
            ["特殊定制 X1", 18]));

        Assert.False(parsed.HasError);
        Assert.Single(parsed.ValidRows);
        var warning = Assert.Single(parsed.Issues);
        Assert.False(warning.IsError);
        Assert.Contains("无法按命名规则识别", warning.Message);
    }

    [Fact]
    public void KnownModel_ProducesWarningNotError()
    {
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "外径"],
            ["YJV-4×50", 32]), known: ["YJV-4×50"]);

        Assert.False(parsed.HasError);
        var issue = Assert.Single(parsed.Issues);
        Assert.Contains("库中已存在", issue.Message);
    }

    [Theory]
    [InlineData(4.5, "必须是整数")]
    [InlineData(0, "超出允许范围")]
    [InlineData(99, "超出允许范围")]
    public void InvalidCoreCount_IsRejected(double count, string expected)
    {
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "外径", "芯数"],
            ["YJV-4×50", 32, count]));

        var issue = Assert.Single(parsed.Issues, i => i.IsError);
        Assert.Contains(expected, issue.Message);
    }

    [Fact]
    public void LongVoltageLevel_IsRejected()
    {
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "外径", "电压等级"],
            ["YJV-4×50", 32, new string('x', 50)]));

        var issue = Assert.Single(parsed.Issues, i => i.IsError);
        Assert.Contains("超过 40 字符", issue.Message);
    }

    [Fact]
    public void MultipleErrorsInOneRow_AreAllReported()
    {
        // 型号缺类型信息 + 外径非法 + 芯数非法：一次改完，省得来回试
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "外径", "芯数"],
            ["YJV-4×50", "abc", 8.5]));

        Assert.Equal(2, parsed.Issues.Count(i => i.IsError));
        Assert.Contains(parsed.Issues, i => i.Column == "外径(mm)");
        Assert.Contains(parsed.Issues, i => i.Column == "芯数");
    }

    // ── 表级错误 ──────────────────────────────────────────────────

    [Fact]
    public void MissingRequiredColumn_SkipsSheetWithClearMessage()
    {
        var parsed = ImportFrom(wb => Sheet(wb, "电缆",
            ["型号", "厂家"],
            ["YJV-4×50", "某厂"]));

        var issue = Assert.Single(parsed.Issues);
        Assert.Equal(0, issue.Row);                 // 0 表示表级问题
        Assert.Contains("缺少必需列", issue.Message);
        Assert.Contains("外径", issue.Message);
        Assert.Equal(0, parsed.ScannedRows);
    }

    [Fact]
    public void MissingSheets_ReportsAvailableNames()
    {
        var parsed = ImportFrom(wb =>
        {
            wb.Worksheets.Add("Sheet1").Cell(1, 1).SetValue("型号");
            return wb;
        });

        var issue = Assert.Single(parsed.Issues);
        Assert.Contains("未找到", issue.Message);
        Assert.Contains("Sheet1", issue.Message);
    }

    [Fact]
    public void BlankRows_AreSkippedNotCounted()
    {
        var parsed = ImportFrom(wb =>
        {
            var sheet = wb.Worksheets.Add("电缆");
            sheet.Cell(1, 1).SetValue("型号");
            sheet.Cell(1, 2).SetValue("外径");
            sheet.Cell(2, 1).SetValue("YJV-4×50");
            sheet.Cell(2, 2).SetValue(32);
            // 第 3、4 行留空
            sheet.Cell(5, 1).SetValue("YJV-4×25");
            sheet.Cell(5, 2).SetValue(25.5);
            return wb;
        });

        Assert.Equal(2, parsed.ScannedRows);
        Assert.Equal(2, parsed.ValidRows.Count);
        Assert.Empty(parsed.Issues);
    }

    [Fact]
    public void CorruptFile_ReturnsReadableError()
    {
        using var stream = new MemoryStream("这不是一个 xlsx 文件"u8.ToArray());
        var parsed = new CableExcelImporter().Read(stream);

        var issue = Assert.Single(parsed.Issues);
        Assert.Contains("无法读取", issue.Message);
    }

    // ── 辅助 ──────────────────────────────────────────────────────

    /// <summary>在内存中拼一个 xlsx 并解析，避免测试依赖临时文件。</summary>
    private static ImportParseResult ImportFrom(
        Func<XLWorkbook, XLWorkbook> build,
        IReadOnlyCollection<string>? known = null)
    {
        using var wb = build(new XLWorkbook());
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return new CableExcelImporter().Read(ms, known);
    }

    /// <summary>第 1 行表头、其后每行一条数据。</summary>
    private static XLWorkbook Sheet(XLWorkbook wb, string name, string[] headers, params object[][] rows)
    {
        var sheet = wb.Worksheets.Add(name);
        for (int i = 0; i < headers.Length; i++)
            sheet.Cell(1, i + 1).SetValue(headers[i]);

        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < rows[r].Length; c++)
            {
                var value = rows[r][c];
                if (value is null || (value is string s && s.Length == 0)) continue;
                sheet.Cell(r + 2, c + 1).Value = ClosedXML.Excel.XLCellValue.FromObject(value);
            }
        }

        return wb;
    }
}
