using CableTray.Calculation;
using CableTray.Domain;
using ClosedXML.Excel;
using SkiaSharp;

namespace CableTray.Reporting.Tests;

/// <summary>
/// 计算书导出。断言结构而不是逐格比对字号，避免改一点排版就把测试全冲掉。
/// </summary>
public sealed class CalcReportTests : IDisposable
{
    private readonly string _directory;

    public CalcReportTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"cabletray-report-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
    }

    private static readonly CableItem[] SampleItems =
    [
        new()
        {
            Model = "YJV-4×50", Kind = CableKind.Cable, CoreCount = 4, CrossSection = 50,
            OuterDiameter = 30.3, Quantity = 4, SortOrder = 0
        },
        new()
        {
            Model = "YJV-4×25", Kind = CableKind.Cable, CoreCount = 4, CrossSection = 25,
            OuterDiameter = 24.1, Quantity = 3, SortOrder = 1
        },
        new()
        {
            Model = "RVVP-4×1.5", Kind = CableKind.Cable, CoreCount = 4, CrossSection = 1.5,
            OuterDiameter = 9.7, Quantity = 4, SortOrder = 2
        }
    ];

    private static CalcReportInput BuildInput(string? recommendation = null)
    {
        var arrangement = new ArrangementInput(new TrayProfile(200, 70, 1.5), SampleItems);
        var solution = ArrangementSolver.SolveWithMetrics(arrangement, 0.40);

        return new CalcReportInput
        {
            Tray = arrangement.Tray,
            Items = SampleItems,
            Result = solution.Result,
            Metrics = solution.Metrics,
            Header = new ReportHeader
            {
                ProjectName = "1#变电所",
                PartName = "A 段线槽",
                Designer = "周",
                Date = new DateOnly(2026, 12, 4)
            },
            Recommendation = recommendation
        };
    }

    private static IXLCell FindCell(IXLWorksheet sheet, string text)
        => sheet.CellsUsed().First(c => c.GetString() == text);

    [Fact]
    public void Build_CreatesFourSheets()
    {
        using var workbook = new CalcReportWriter().Build(BuildInput());

        var names = workbook.Worksheets.Select(w => w.Name).ToArray();
        Assert.Equal(new[] { "计算书", "线缆清单", "排列明细", "分层统计" }, names);
    }

    [Fact]
    public void Summary_ShowsHeaderAndMetrics()
    {
        using var workbook = new CalcReportWriter().Build(BuildInput());
        var sheet = workbook.Worksheet("计算书");

        Assert.Equal("电缆槽满槽率计算书", sheet.Cell(1, 1).GetString());
        Assert.Equal("1#变电所", FindCell(sheet, "工程名称").CellRight(1).GetString());
        Assert.Equal("A 段线槽", FindCell(sheet, "部位 / 图号").CellRight(1).GetString());

        var area = FindCell(sheet, "实际满槽率").CellRight(1);
        Assert.Equal(BuildInput().Metrics.AreaPercent / 100.0, area.GetDouble(), 6);
    }

    [Fact]
    public void Summary_ColorsVerdictAndWritesConclusion()
    {
        using var workbook = new CalcReportWriter().Build(BuildInput());
        var sheet = workbook.Worksheet("计算书");

        var verdict = FindCell(sheet, "判定").CellRight(1);
        Assert.Equal("通过", verdict.GetString());
        Assert.True(verdict.Style.Font.FontColor == XLColor.FromHtml("#1F8A50"));

        // 结论段必须同时给出两个口径，不能只写判定
        Assert.Contains(sheet.CellsUsed(), c =>
            c.GetString().Contains("满槽率") && c.GetString().Contains("占用率"));
    }

    [Fact]
    public void Summary_IncludesRecommendationAndDisclaimer()
    {
        using var workbook = new CalcReportWriter().Build(BuildInput("建议改为 250×70"));
        var sheet = workbook.Worksheet("计算书");

        Assert.Contains(sheet.CellsUsed(), c => c.GetString().Contains("建议改为 250×70"));
        Assert.Contains(sheet.CellsUsed(), c => c.GetString().Contains("外径为厂家参考值"));
    }

    [Fact]
    public void Summary_EmbedsExactlyOnePicture()
    {
        using var workbook = new CalcReportWriter().Build(BuildInput());
        var sheet = workbook.Worksheet("计算书");

        Assert.Single(sheet.Pictures);
    }

    [Fact]
    public void Items_ListTotalsMatchInput()
    {
        using var workbook = new CalcReportWriter().Build(BuildInput());
        var sheet = workbook.Worksheet("线缆清单");

        Assert.Equal("型号", sheet.Cell(3, 2).GetString());
        Assert.Equal("芯数", sheet.Cell(3, 4).GetString());
        Assert.Equal("线径 (mm²)", sheet.Cell(3, 5).GetString());

        var totalRow = FindCell(sheet, "合计").Address.RowNumber;
        Assert.Equal(4 + SampleItems.Length, totalRow);

        Assert.Equal(SampleItems.Sum(i => i.Quantity), (int)sheet.Cell(totalRow, 7).GetDouble());
        Assert.Equal(SampleItems.Length, totalRow - 4);
    }

    [Fact]
    public void Placements_ListEveryCable()
    {
        using var workbook = new CalcReportWriter().Build(BuildInput());
        var sheet = workbook.Worksheet("排列明细");
        var input = BuildInput();

        int lastRow = sheet.LastRowUsed()!.RowNumber();
        Assert.Equal(input.Result.CableCount, lastRow - 3);

        // 坐标原点在内腔左下角，最低一根的底边应贴着 0
        double lowestBottom = Enumerable.Range(4, input.Result.CableCount)
            .Select(r => sheet.Cell(r, 9).GetDouble())
            .Min();
        Assert.Equal(0, lowestBottom, 3);
    }

    [Fact]
    public void Layers_MatchMetrics()
    {
        using var workbook = new CalcReportWriter().Build(BuildInput());
        var sheet = workbook.Worksheet("分层统计");
        var input = BuildInput();

        int lastRow = sheet.LastRowUsed()!.RowNumber();
        Assert.Equal(input.Metrics.Layers.Count, lastRow - 3);
    }

    [Fact]
    public void Write_ProducesReopenableFile()
    {
        string path = Path.Combine(_directory, "report.xlsx");
        new CalcReportWriter().Write(path, BuildInput());

        Assert.True(File.Exists(path));

        using var reopened = new XLWorkbook(path);
        Assert.Equal(4, reopened.Worksheets.Count);
        Assert.Equal("电缆槽满槽率计算书", reopened.Worksheet("计算书").Cell(1, 1).GetString());
    }

    [Fact]
    public void Png_HasValidSignatureAndRequestedSize()
    {
        var input = BuildInput();
        byte[] png = new LayoutImageWriter().RenderPng(input.Tray, input.Result, input.Metrics, 600, 360, scale: 1);

        Assert.True(png.Length > 1024);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);

        using var bitmap = SKBitmap.Decode(png);
        Assert.NotNull(bitmap);
        Assert.Equal(600, bitmap.Width);
        Assert.Equal(360, bitmap.Height);
    }

    [Fact]
    public void Png_SuperSamplingDoublesPixels()
    {
        var input = BuildInput();
        byte[] png = new LayoutImageWriter().RenderPng(input.Tray, input.Result, input.Metrics, 400, 240, scale: 2);

        using var bitmap = SKBitmap.Decode(png);
        Assert.Equal(800, bitmap!.Width);
        Assert.Equal(480, bitmap.Height);
    }
}
