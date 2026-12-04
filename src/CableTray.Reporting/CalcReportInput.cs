namespace CableTray.Reporting;

using CableTray.Domain;

/// <summary>计算书的封面信息。都可空，缺省时表头留白而不是报错。</summary>
public sealed record ReportHeader
{
    /// <summary>工程名称。</summary>
    public string ProjectName { get; init; } = string.Empty;

    /// <summary>部位 / 回路 / 图号，用于区分同一个工程里的多段线槽。</summary>
    public string PartName { get; init; } = string.Empty;

    /// <summary>计算人。</summary>
    public string Designer { get; init; } = string.Empty;

    /// <summary>计算日期。</summary>
    public DateOnly Date { get; init; } = DateOnly.FromDateTime(DateTime.Today);

    /// <summary>备注，写在结论上方。</summary>
    public string? Note { get; init; }
}

/// <summary>
/// 一次导出的全部输入。几何与指标都由调用方算好后传入，
/// 报表层只负责排版，不重新计算——保证「纸上写的」和「屏幕上看的」是同一份结果。
/// </summary>
public sealed record CalcReportInput
{
    public required TrayProfile Tray { get; init; }

    /// <summary>参与计算的线缆行，顺序即清单顺序。与 Result.Cables 的 ItemIndex 对应。</summary>
    public required IReadOnlyList<CableItem> Items { get; init; }

    public required ArrangementResult Result { get; init; }

    public required FillMetrics Metrics { get; init; }

    public ReportHeader Header { get; init; } = new();

    /// <summary>建议 / 整改意见。为空时报表只写判定结论。</summary>
    public string? Recommendation { get; init; }
}
