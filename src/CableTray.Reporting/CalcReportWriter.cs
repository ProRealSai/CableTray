namespace CableTray.Reporting;

using CableTray.Domain;
using ClosedXML.Excel;
using ClosedXML.Excel.Drawings;

/// <summary>
/// 计算书导出器。一个工作簿四张表：
/// 「计算书」封面与结论（含排列剖面图）、「线缆清单」、「排列明细」、「分层统计」。
/// 用 ClosedXML 生成，不依赖本机安装 Office。
/// </summary>
public sealed class CalcReportWriter
{
    private const string FontName = "微软雅黑";

    private static readonly XLColor Ink = XLColor.FromHtml("#1F2329");
    private static readonly XLColor Sub = XLColor.FromHtml("#6B7280");
    private static readonly XLColor Line = XLColor.FromHtml("#D1D5DB");
    private static readonly XLColor HairLine = XLColor.FromHtml("#E5E7EB");
    private static readonly XLColor BandFill = XLColor.FromHtml("#F3F4F6");
    private static readonly XLColor HeadFill = XLColor.FromHtml("#EFF2F6");
    private static readonly XLColor PassInk = XLColor.FromHtml("#1F8A50");
    private static readonly XLColor FailInk = XLColor.FromHtml("#C02A2A");

    /// <summary>导出到文件。目标被 Excel 占用时抛 IOException，由界面提示先关闭。</summary>
    public void Write(string path, CalcReportInput input)
    {
        using var workbook = Build(input);
        workbook.SaveAs(path);
    }

    /// <summary>生成工作簿对象，测试与预览用（不落盘）。</summary>
    public XLWorkbook Build(CalcReportInput input)
    {
        var workbook = new XLWorkbook();
        workbook.Style.Font.FontName = FontName;
        workbook.Style.Font.FontSize = 10;

        WriteSummarySheet(workbook.Worksheets.Add("计算书"), input);
        WriteItemSheet(workbook.Worksheets.Add("线缆清单"), input);
        WritePlacementSheet(workbook.Worksheets.Add("排列明细"), input);
        WriteLayerSheet(workbook.Worksheets.Add("分层统计"), input);

        return workbook;
    }

    // ── 表一：计算书 ──────────────────────────────────────────────

    private static void WriteSummarySheet(IXLWorksheet ws, CalcReportInput input)
    {
        var tray = input.Tray;
        var metrics = input.Metrics;
        var result = input.Result;
        var header = input.Header;

        ws.ShowGridLines = false;

        double[] widths = [15, 15, 15, 15, 13, 17];
        for (int i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];

        // 标题
        var title = ws.Range(1, 1, 1, 6);
        title.Merge();
        title.Value = "电缆槽满槽率计算书";
        title.Style.Font.SetBold().Font.SetFontSize(18).Font.SetFontColor(Ink);
        title.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        title.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        ws.Row(1).Height = 36;

        var sub = ws.Range(2, 1, 2, 6);
        sub.Merge();
        sub.Value = "计算依据：电缆截面面积占线槽内腔面积的比例（面积法）＋ 实际排列占用高度（排列法），取更严者判定。";
        sub.Style.Font.SetFontSize(9).Font.SetFontColor(Sub);
        sub.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Row(2).Height = 18;

        // 项目信息
        int r = 4;
        MetaRow(ws, r, "工程名称", header.ProjectName, "计算日期", header.Date.ToString("yyyy-MM-dd"));
        MetaRow(ws, ++r, "部位 / 图号", header.PartName, "计算人", header.Designer);

        if (!string.IsNullOrWhiteSpace(header.Note))
        {
            r++;
            ws.Cell(r, 1).Value = "备注";
            LabelStyle(ws.Cell(r, 1));
            var note = ws.Range(r, 2, r, 6);
            note.Merge();
            note.Value = header.Note!;
            note.Style.Alignment.SetWrapText(true);
            note.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
            ws.Row(r).Height = 28;
        }

        // 一、线槽参数
        r += 2;
        r = Section(ws, r, "一、参数");
        ParamRow(ws, r, "外宽 (mm)", tray.OuterWidth, "外高 (mm)", tray.OuterHeight, "壁厚 (mm)", tray.Thickness);
        ParamRow(ws, ++r, "内宽 (mm)", tray.InnerWidth, "内高 (mm)", tray.InnerHeight, "内腔面积 (mm²)", tray.InnerArea);

        // 二、计算结果
        r += 2;
        r = Section(ws, r, "二、计算结果");

        ResultRow(ws, r,
            "允许满槽率", metrics.LimitPercent / 100.0, "0.0%",
            "实际满槽率", metrics.AreaPercent / 100.0, "0.0%");
        ResultValueStyle(ws.Cell(r, 4), Ink, bold: true, size: 12);

        r++;
        ws.Cell(r, 1).Value = "判定";
        LabelStyle(ws.Cell(r, 1));
        var verdict = ws.Cell(r, 2);
        verdict.Value = metrics.Verdict.ToDisplayName();
        verdict.Style.Font.SetBold().Font.SetFontSize(12);
        verdict.Style.Font.SetFontColor(metrics.Passed ? PassInk : FailInk);
        verdict.Style.Fill.SetBackgroundColor(metrics.Passed
            ? XLColor.FromHtml("#E7F5ED")
            : XLColor.FromHtml("#FBEBEB"));
        NumberStyle(verdict, XLAlignmentHorizontalValues.Left);

        ResultPair(ws, r, 3, "距阈值余量", metrics.AreaMarginPercent, "0.0\" 个百分点\"");

        r++;
        ResultRow(ws, r,
            "占用率 (排列法)", metrics.LayoutPercent / 100.0, "0.0%",
            "占用高度 (mm)", metrics.UsedHeight, "0.0");
        ResultPair(ws, r, 5, "剩余高度 (mm)", metrics.Remaining, "0.0");

        r++;
        ResultPair(ws, r, 1, "空间利用系数", metrics.SpaceUtilization, "0.000");
        ResultPair(ws, r, 3, "线缆总根数", result.CableCount, "0");
        ResultPair(ws, r, 5, "线缆总截面积 (mm²)", result.CableArea, "#,##0");

        // 三、结论
        r += 2;
        r = Section(ws, r, "三、结论");
        var conclusion = ws.Range(r, 1, r + 2, 6);
        conclusion.Merge();
        conclusion.Value = BuildConclusion(input);
        conclusion.Style.Alignment.SetWrapText(true);
        conclusion.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Top);
        conclusion.Style.Font.SetFontSize(10);
        ws.Rows(r, r + 2).Height = 20;

        // 四、排列剖面图
        r += 4;
        r = Section(ws, r, "四、排列剖面图");

        var png = new LayoutImageWriter().RenderPng(tray, result, metrics);
        // ClosedXML 在保存时才读取流，这里不释放它
        var picture = ws.AddPicture(new MemoryStream(png), XLPictureFormat.Png);
        picture.MoveTo(ws.Cell(r, 1));
        picture.WithSize(900, 523);
        picture.Name = "排列剖面图";

        ws.Row(r).Height = 20;

        // 免责声明固定在页脚区域
        var disclaimer = ws.Range(r + 32, 1, r + 34, 6);
        disclaimer.Merge();
        disclaimer.Value =
            "说明：1) 线缆外径为厂家参考值，施工前须按实际到货样本核对；" +
            "2) 本表仅计算直线段，转角与弯曲半径处的额外占位未计入；" +
            "3) 仅计几何占位，未计成束敷设的载流量降容与散热影响。";
        disclaimer.Style.Alignment.SetWrapText(true);
        disclaimer.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Top);
        disclaimer.Style.Font.SetFontSize(9).Font.SetFontColor(Sub);

        PrintSetup(ws);
    }

    private static string BuildConclusion(CalcReportInput input)
    {
        var metrics = input.Metrics;
        var lines = new List<string> { metrics.Summary };

        if (metrics.Passed)
        {
            lines.Add($"满足设计要求，剩余可用高度 {metrics.Remaining:F1} mm，还可敷设约 {metrics.SpareArea:F0} mm² 截面的线缆。");
        }
        else
        {
            if (metrics.Verdict is Verdict.AreaExceeded or Verdict.BothFailed)
                lines.Add($"满槽率超出允许值 {Math.Abs(metrics.AreaMarginPercent):F1} 个百分点，需加大线槽规格或分流部分回路。");

            if (metrics.Verdict is Verdict.LayoutOverflow or Verdict.BothFailed)
                lines.Add($"排列占用高度 {metrics.UsedHeight:F1} mm 已超过内高 {metrics.TrayHeight:F1} mm，" +
                          $"超出 {metrics.Overflow:F1} mm，须加大槽高。");
        }

        if (!string.IsNullOrWhiteSpace(input.Recommendation))
            lines.Add("建议：" + input.Recommendation);

        return string.Join(Environment.NewLine, lines);
    }

    // ── 表二：线缆清单 ────────────────────────────────────────────

    private static void WriteItemSheet(IXLWorksheet ws, CalcReportInput input)
    {
        var metrics = input.Metrics;

        ws.Cell(1, 1).Value = "线缆清单 —— 顺序即排列顺序，外径为计算取值。";
        ws.Range(1, 1, 1, 10).Merge();
        ws.Cell(1, 1).Style.Font.SetFontSize(9).Font.SetFontColor(Sub);

        string[] heads =
        [
            "序号", "型号", "类别", "芯数", "线径 (mm²)", "外径 (mm)",
            "数量", "单根面积 (mm²)", "合计面积 (mm²)", "占内腔面积"
        ];
        int headRow = 3;
        for (int i = 0; i < heads.Length; i++)
        {
            var cell = ws.Cell(headRow, i + 1);
            cell.Value = heads[i];
            cell.Style.Font.SetBold().Font.SetFontColor(Ink);
            cell.Style.Fill.SetBackgroundColor(HeadFill);
            cell.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin).Border.SetBottomBorderColor(Line);
            cell.Style.Alignment.SetHorizontal(i >= 5 ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Left);
        }

        int row = headRow;
        double totalArea = 0;
        int totalCount = 0;

        foreach (var item in input.Items)
        {
            row++;
            double single = Math.PI * Math.Pow(item.OuterDiameter / 2.0, 2);
            double sum = single * item.Quantity;
            totalArea += sum;
            totalCount += item.Quantity;

            ws.Cell(row, 1).Value = row - headRow;
            ws.Cell(row, 2).Value = item.Model;
            ws.Cell(row, 3).Value = item.IsCustom ? "自定义" : item.Kind == CableKind.Wire ? "电线" : "电缆";
            ws.Cell(row, 4).Value = item.CoreCount is > 0 ? item.CoreCount.Value : "—";
            ws.Cell(row, 5).Value = item.CrossSection is > 0 ? item.CrossSection.Value : "—";
            ws.Cell(row, 6).Value = item.OuterDiameter;
            ws.Cell(row, 7).Value = item.Quantity;
            ws.Cell(row, 8).Value = single;
            ws.Cell(row, 9).Value = sum;
            ws.Cell(row, 10).Value = metrics.TrayArea <= 0 ? 0 : sum / metrics.TrayArea;

            ws.Cell(row, 5).Style.NumberFormat.Format = "0.##";
            ws.Cell(row, 6).Style.NumberFormat.Format = "0.0";
            ws.Cell(row, 8).Style.NumberFormat.Format = "#,##0.0";
            ws.Cell(row, 9).Style.NumberFormat.Format = "#,##0.0";
            ws.Cell(row, 10).Style.NumberFormat.Format = "0.00%";
        }

        // 合计行
        row++;
        ws.Cell(row, 1).Value = "合计";
        ws.Cell(row, 7).Value = totalCount;
        ws.Cell(row, 9).Value = totalArea;
        ws.Cell(row, 10).Value = metrics.TrayArea <= 0 ? 0 : totalArea / metrics.TrayArea;
        var total = ws.Range(row, 1, row, 10);
        total.Style.Font.SetBold();
        total.Style.Border.SetTopBorder(XLBorderStyleValues.Thin).Border.SetTopBorderColor(Line);
        ws.Cell(row, 9).Style.NumberFormat.Format = "#,##0.0";
        ws.Cell(row, 10).Style.NumberFormat.Format = "0.00%";

        double[] widths = [6, 26, 8, 7, 11, 11, 7, 16, 16, 14];
        for (int i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];

        ws.SheetView.FreezeRows(headRow);
        ws.Row(headRow).Height = 20;
        PrintSetup(ws, repeatRow: 3);
    }

    // ── 表三：排列明细 ────────────────────────────────────────────

    private static void WritePlacementSheet(IXLWorksheet ws, CalcReportInput input)
    {
        ws.Cell(1, 1).Value = "排列明细 —— 坐标原点在内腔左下角，y 轴向上，单位 mm。可直接用于现场放样。";
        ws.Range(1, 1, 1, 10).Merge();
        ws.Cell(1, 1).Style.Font.SetFontSize(9).Font.SetFontColor(Sub);

        string[] heads = ["序号", "型号", "外径 (mm)", "层", "圆心 X", "圆心 Y", "左缘", "右缘", "底", "顶"];
        int headRow = 3;
        for (int i = 0; i < heads.Length; i++)
        {
            var cell = ws.Cell(headRow, i + 1);
            cell.Value = heads[i];
            cell.Style.Font.SetBold();
            cell.Style.Fill.SetBackgroundColor(HeadFill);
            cell.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin).Border.SetBottomBorderColor(Line);
            cell.Style.Alignment.SetHorizontal(i >= 2 ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Left);
        }

        var ordered = input.Result.Cables
            .OrderBy(c => c.LayerIndex)
            .ThenBy(c => c.X)
            .ToList();

        int row = headRow;
        foreach (var cable in ordered)
        {
            row++;
            ws.Cell(row, 1).Value = row - headRow;
            ws.Cell(row, 2).Value = cable.Model;
            ws.Cell(row, 3).Value = cable.Diameter;
            ws.Cell(row, 4).Value = cable.LayerIndex + 1;
            ws.Cell(row, 5).Value = cable.X;
            ws.Cell(row, 6).Value = cable.Y;
            ws.Cell(row, 7).Value = cable.Left;
            ws.Cell(row, 8).Value = cable.Right;
            ws.Cell(row, 9).Value = cable.Bottom;
            ws.Cell(row, 10).Value = cable.Top;

            ws.Range(row, 3, row, 10).Style.NumberFormat.Format = "0.0";
        }

        double[] widths = [6, 26, 12, 6, 11, 11, 11, 11, 11, 11];
        for (int i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];

        ws.SheetView.FreezeRows(headRow);
        ws.Row(headRow).Height = 20;
        PrintSetup(ws, repeatRow: 3);
    }

    // ── 表四：分层统计 ────────────────────────────────────────────

    private static void WriteLayerSheet(IXLWorksheet ws, CalcReportInput input)
    {
        ws.Cell(1, 1).Value = "分层统计 —— 层为按底边聚类出的显示分组，层高区间可能重叠，仅作参考。";
        ws.Range(1, 1, 1, 9).Merge();
        ws.Cell(1, 1).Style.Font.SetFontSize(9).Font.SetFontColor(Sub);

        string[] heads = ["层", "底高 (mm)", "层顶 (mm)", "层高 (mm)", "根数", "最大外径 (mm)", "占用宽度 (mm)", "占宽率", "密度"];
        int headRow = 3;
        for (int i = 0; i < heads.Length; i++)
        {
            var cell = ws.Cell(headRow, i + 1);
            cell.Value = heads[i];
            cell.Style.Font.SetBold();
            cell.Style.Fill.SetBackgroundColor(HeadFill);
            cell.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin).Border.SetBottomBorderColor(Line);
            cell.Style.Alignment.SetHorizontal(i >= 1 ? XLAlignmentHorizontalValues.Right : XLAlignmentHorizontalValues.Left);
        }

        int row = headRow;
        foreach (var layer in input.Metrics.Layers)
        {
            row++;
            ws.Cell(row, 1).Value = layer.Label;
            ws.Cell(row, 2).Value = layer.Bottom;
            ws.Cell(row, 3).Value = layer.Bottom + layer.Height;
            ws.Cell(row, 4).Value = layer.Height;
            ws.Cell(row, 5).Value = layer.Count;
            ws.Cell(row, 6).Value = layer.MaxDiameter;
            ws.Cell(row, 7).Value = layer.OccupiedWidth;
            ws.Cell(row, 8).Value = layer.WidthRatio;
            ws.Cell(row, 9).Value = layer.Density;

            ws.Range(row, 2, row, 7).Style.NumberFormat.Format = "0.0";
            ws.Range(row, 8, row, 9).Style.NumberFormat.Format = "0.00";
        }

        double[] widths = [6, 12, 12, 12, 8, 15, 15, 11, 10];
        for (int i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];

        ws.SheetView.FreezeRows(headRow);
        ws.Row(headRow).Height = 20;
        PrintSetup(ws, repeatRow: 3);
    }

    // ── 排版助手 ──────────────────────────────────────────────────

    /// <summary>写一条分组标题（整行合并 + 浅底），返回该行号。</summary>
    private static int Section(IXLWorksheet ws, int row, string title)
    {
        var range = ws.Range(row, 1, row, 6);
        range.Merge();
        range.Value = title;
        range.Style.Font.SetBold().Font.SetFontSize(11).Font.SetFontColor(Ink);
        range.Style.Fill.SetBackgroundColor(BandFill);
        range.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin).Border.SetBottomBorderColor(Line);
        range.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        ws.Row(row).Height = 24;
        return row + 1;
    }

    private static void MetaRow(IXLWorksheet ws, int row, string label1, string value1, string label2, string value2)
    {
        ws.Cell(row, 1).Value = label1;
        LabelStyle(ws.Cell(row, 1));

        var v1 = ws.Range(row, 2, row, 3);
        v1.Merge();
        // 没填的栏位留一个占位符，打印出来不会像漏填
        v1.Value = string.IsNullOrWhiteSpace(value1) ? "—" : value1;
        v1.Style.Border.SetBottomBorder(XLBorderStyleValues.Hair).Border.SetBottomBorderColor(Line);
        v1.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);

        ws.Cell(row, 4).Value = label2;
        LabelStyle(ws.Cell(row, 4));

        var v2 = ws.Range(row, 5, row, 6);
        v2.Merge();
        v2.Value = string.IsNullOrWhiteSpace(value2) ? "—" : value2;
        v2.Style.Border.SetBottomBorder(XLBorderStyleValues.Hair).Border.SetBottomBorderColor(Line);
        v2.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);

        ws.Row(row).Height = 22;
    }

    private static void ParamRow(IXLWorksheet ws, int row,
        string label1, double value1,
        string label2, double value2,
        string label3, double value3)
    {
        ParamPair(ws, row, 1, label1, value1);
        ParamPair(ws, row, 3, label2, value2);
        ParamPair(ws, row, 5, label3, value3);
    }

    private static void ParamPair(IXLWorksheet ws, int row, int col, string label, double value)
    {
        ws.Cell(row, col).Value = label;
        LabelStyle(ws.Cell(row, col));

        var cell = ws.Cell(row, col + 1);
        cell.Value = value;
        cell.Style.NumberFormat.Format = "#,##0.0";
        cell.Style.Font.SetFontColor(Ink);
        cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        cell.Style.Border.SetBottomBorder(XLBorderStyleValues.Hair).Border.SetBottomBorderColor(HairLine);
    }

    private static void ResultRow(IXLWorksheet ws, int row,
        string label1, double value1, string format1,
        string label2, double value2, string format2)
    {
        ResultPair(ws, row, 1, label1, value1, format1);
        ResultPair(ws, row, 3, label2, value2, format2);
    }

    private static void ResultPair(IXLWorksheet ws, int row, int col, string label, double value, string format)
    {
        ws.Cell(row, col).Value = label;
        LabelStyle(ws.Cell(row, col));

        var cell = ws.Cell(row, col + 1);
        cell.Value = value;
        cell.Style.NumberFormat.Format = format;
        ResultValueStyle(cell, Ink, bold: false, size: 11);
    }

    private static void ResultValueStyle(IXLCell cell, XLColor color, bool bold, double size)
    {
        cell.Style.Font.SetFontColor(color);
        if (bold) cell.Style.Font.SetBold();
        cell.Style.Font.SetFontSize(size);
        cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        cell.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
        cell.Style.Border.SetBottomBorder(XLBorderStyleValues.Hair).Border.SetBottomBorderColor(HairLine);
    }

    private static void LabelStyle(IXLCell cell)
    {
        cell.Style.Font.SetFontColor(Sub);
        cell.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
    }

    private static void NumberStyle(IXLCell cell, XLAlignmentHorizontalValues align)
        => cell.Style.Alignment.SetHorizontal(align);

    /// <summary>统一 A4 纵向、按 1 页宽缩放。<paramref name="repeatRow"/> 大于 0 时把该行设为跨页重复的表头。</summary>
    private static void PrintSetup(IXLWorksheet ws, int repeatRow = 0)
    {
        ws.PageSetup.PageOrientation = XLPageOrientation.Portrait;
        ws.PageSetup.PaperSize = XLPaperSize.A4Paper;
        ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.Margins.SetLeft(0.4).SetRight(0.4).SetTop(0.5).SetBottom(0.5);

        if (repeatRow > 0) ws.PageSetup.SetRowsToRepeatAtTop(repeatRow, repeatRow);
    }
}
