namespace CableTray.Data.Excel;

using CableTray.Domain;

/// <summary>库表格的列。</summary>
public enum CableColumn
{
    Model = 0,
    OuterDiameter = 1,
    CrossSection = 2,
    CoreCount = 3,
    VoltageLevel = 4,
    Manufacturer = 5,
    Remark = 6
}

/// <summary>列定义：表头文字、识别别名、是否必填。</summary>
public sealed record CableColumnSpec(CableColumn Column, string Header, string[] Aliases, bool Required);

/// <summary>
/// Excel 模板结构。分「电缆」「电线」两张工作表，列完全一致，靠工作表区分类型。
/// 导入时按表头文字定位列，因此用户调整列顺序、增加自定义列都不会影响导入。
/// </summary>
public static class CableExcelSchema
{
    public const string CableSheet = "电缆";
    public const string WireSheet = "电线";

    /// <summary>型号最大长度，与数据库一致。</summary>
    public const int MaxModelLength = 120;

    /// <summary>外径合理区间，mm。超出说明多半是单位填成了 cm 或小数点错位。</summary>
    public const double MinDiameter = 0.1;
    public const double MaxDiameter = 300;

    /// <summary>标称截面上限，mm²。</summary>
    public const double MaxCrossSection = 1000;

    /// <summary>芯数区间。</summary>
    public const int MinCoreCount = 1;
    public const int MaxCoreCount = 60;

    public static readonly IReadOnlyList<CableColumnSpec> Columns =
    [
        new(CableColumn.Model, "型号", ["型号", "规格", "规格型号", "型号规格", "MODEL"], true),
        new(CableColumn.OuterDiameter, "外径(mm)", ["外径", "外径MM", "外径MM2", "直径", "DIAMETER"], true),
        new(CableColumn.CrossSection, "标称截面(mm²)", ["标称截面", "截面", "截面积", "截面MM2"], false),
        new(CableColumn.CoreCount, "芯数", ["芯数", "芯"], false),
        new(CableColumn.VoltageLevel, "电压等级", ["电压等级", "电压", "额定电压"], false),
        new(CableColumn.Manufacturer, "厂家", ["厂家", "生产厂家", "制造商", "品牌"], false),
        new(CableColumn.Remark, "备注", ["备注", "说明", "REMARK"], false)
    ];

    public static CableColumnSpec Get(CableColumn column) => Columns.First(c => c.Column == column);

    /// <summary>导出用的表头文字，顺序即 write 顺序。</summary>
    public static string[] HeaderRow => Columns.Select(c => c.Header).ToArray();

    public static string SheetName(CableKind kind) => kind == CableKind.Wire ? WireSheet : CableSheet;

    public static CableKind KindOfSheetName(string sheetName)
        => sheetName.Contains("电线", StringComparison.OrdinalIgnoreCase) ||
           sheetName.Contains("wire", StringComparison.OrdinalIgnoreCase)
            ? CableKind.Wire
            : CableKind.Cable;

    /// <summary>
    /// 表头归一化：去空格与全角括号、截掉括号内的单位、去掉必填标记的星号、统一大小写。
    /// 这样「外径(mm)」「外径 mm」「外径 *」「外径」都能落到同一列上。
    /// </summary>
    public static string NormalizeHeader(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        string s = raw
            .Replace(" ", string.Empty)
            .Replace("\u3000", string.Empty)
            .Replace('（', '(')
            .Replace('）', ')')
            .Replace('²', '2')
            .Replace("*", string.Empty)
            .Replace("＊", string.Empty);

        int paren = s.IndexOf('(');
        if (paren > 0) s = s[..paren];

        return s.Trim().ToUpperInvariant();
    }

    public static bool Matches(CableColumnSpec spec, string? header)
    {
        string normalized = NormalizeHeader(header);
        if (normalized.Length == 0) return false;

        return spec.Aliases.Any(alias =>
            string.Equals(NormalizeHeader(alias), normalized, StringComparison.OrdinalIgnoreCase));
    }
}
