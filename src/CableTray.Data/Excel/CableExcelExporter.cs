namespace CableTray.Data.Excel;

using CableTray.Domain;
using ClosedXML.Excel;

/// <summary>
/// 库导出器。固定输出「电缆」「电线」两张表，即使某张表当前为空也保留表头，
/// 用户可以直接拿导出的文件当导入模板用。
/// </summary>
public sealed class CableExcelExporter
{
    /// <summary>导出到文件。目标被占用时抛 IOException，由界面提示用户关闭文件。</summary>
    public void Write(string path, IReadOnlyList<CableSpec> specs)
    {
        using var workbook = Build(specs);
        workbook.SaveAs(path);
    }

    /// <summary>生成工作簿，测试与预览用。</summary>
    public XLWorkbook Build(IReadOnlyList<CableSpec> specs)
    {
        var workbook = new XLWorkbook();

        foreach (var kind in new[] { CableKind.Cable, CableKind.Wire })
        {
            var sheet = workbook.Worksheets.Add(CableExcelSchema.SheetName(kind));
            int row = WriteHeader(sheet);

            var rows = specs
                .Where(s => s.Kind == kind)
                .OrderBy(s => s.Model, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var spec in rows)
            {
                row++;
                sheet.Cell(row, 1).SetValue(spec.Model);
                sheet.Cell(row, 2).SetValue(spec.OuterDiameter);
                if (spec.CrossSection is { } cs) sheet.Cell(row, 3).SetValue(cs);
                if (spec.CoreCount is { } cc) sheet.Cell(row, 4).SetValue(cc);
                if (spec.VoltageLevel is { } v) sheet.Cell(row, 5).SetValue(v);
                if (spec.Manufacturer is { } m) sheet.Cell(row, 6).SetValue(m);
                if (spec.Remark is { } r) sheet.Cell(row, 7).SetValue(r);
                sheet.Cell(row, 8).SetValue(CableSource.ToDisplayName(spec.Source));
                sheet.Cell(row, 9).SetValue(spec.IsDisabled ? "停用" : "启用");
            }

            ApplyLayout(sheet, row);
        }

        return workbook;
    }

    private static int WriteHeader(IXLWorksheet sheet)
    {
        // 第一行放一句说明，表头在第 3 行：导入器会自动向下寻找表头，不依赖固定行号
        // 必须点明「来源」「状态」是只读参考——否则用户改完状态再导入，会以为没生效是 bug
        sheet.Cell(1, 1).SetValue(
            $"{sheet.Name}库 —— 外径为厂家参考值，请按样本核对。带 * 的列为必填；「来源」「状态」仅供参考，导入时不读取。");
        sheet.Range(1, 1, 1, 9).Merge();
        sheet.Cell(1, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.FromHtml("#6B7280")).Font.SetFontSize(9);

        var headers = CableExcelSchema.HeaderRow.Append("来源").Append("状态").ToArray();
        for (int i = 0; i < headers.Length; i++)
        {
            bool required = i < CableExcelSchema.Columns.Count && CableExcelSchema.Columns[i].Required;
            // 必填列在表头后加星号；导入器归一化表头时会去掉它，因此不影响识别
            sheet.Cell(3, i + 1).SetValue(required ? headers[i] + " *" : headers[i]);
        }

        var header = sheet.Range(3, 1, 3, headers.Length);
        header.Style.Font.SetBold();
        header.Style.Fill.SetBackgroundColor(XLColor.FromHtml("#F3F4F6"));
        header.Style.Border.SetBottomBorder(XLBorderStyleValues.Thin);
        header.Style.Border.SetBottomBorderColor(XLColor.FromHtml("#9CA3AF"));

        return 3;
    }

    private static void ApplyLayout(IXLWorksheet sheet, int lastRow)
    {
        sheet.Column(1).Width = 22;
        sheet.Column(2).Width = 11;
        sheet.Column(3).Width = 15;
        sheet.Column(4).Width = 8;
        sheet.Column(5).Width = 12;
        sheet.Column(6).Width = 16;
        sheet.Column(7).Width = 30;
        sheet.Column(8).Width = 8;
        sheet.Column(9).Width = 8;

        if (lastRow > 3)
        {
            sheet.Range(4, 2, lastRow, 3).Style.NumberFormat.Format = "0.0##";
            sheet.Range(4, 4, lastRow, 4).Style.NumberFormat.Format = "0";
            sheet.Range(4, 1, lastRow, 9).Style.Border.SetBottomBorder(XLBorderStyleValues.Hair);
            sheet.Range(4, 1, lastRow, 9).Style.Border.SetBottomBorderColor(XLColor.FromHtml("#E5E7EB"));

            sheet.Range(3, 1, lastRow, 9).SetAutoFilter();
        }

        // 表头冻结，几百行时定位方便
        sheet.SheetView.FreezeRows(3);
        sheet.Row(3).Height = 20;
    }
}
