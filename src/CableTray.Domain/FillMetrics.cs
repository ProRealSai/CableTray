namespace CableTray.Domain;

/// <summary>单层的占用情况，供图上标注与清单显示。</summary>
public sealed record LayerOccupancy(
    int Index,
    double Bottom,
    double Height,
    double OccupiedWidth,
    double TrayWidth,
    int Count,
    double CableArea,
    double MaxDiameter)
{
    /// <summary>本层宽度占用率。反映这一层还剩多少横向空间。</summary>
    public double WidthRatio => TrayWidth <= 0 ? 0 : OccupiedWidth / TrayWidth;

    public double WidthPercent => WidthRatio * 100.0;

    /// <summary>本层截面密度 = 电缆面积 ÷ (占用宽 × 层高)。越接近 0.785 越饱满。</summary>
    public double Density
    {
        get
        {
            double band = OccupiedWidth * Height;
            return band <= 0 ? 0 : Math.Min(1.0, CableArea / band);
        }
    }

    /// <summary>层序号，从底部 L1 起。</summary>
    public string Label => $"L{Index + 1}";
}

/// <summary>
/// 满槽率相关的全部指标。三个口径并列，不互相替代：
/// 面积法管合规，排列法管装不装得下，利用系数管排得好不好。
/// </summary>
public sealed record FillMetrics(
    double CableArea,
    double TrayArea,
    double AreaRatio,
    double UsedHeight,
    double TrayHeight,
    double LayoutRatio,
    double SpaceUtilization,
    int LayerCount,
    double Overflow,
    double Limit,
    Verdict Verdict,
    IReadOnlyList<LayerOccupancy> Layers)
{
    // ── 指标一：规范填充率 ────────────────────────────────────────
    /// <summary>规范填充率百分比（面积法）。</summary>
    public double AreaPercent => AreaRatio * 100.0;

    /// <summary>合规阈值百分比，如 40。</summary>
    public double LimitPercent => Limit * 100.0;

    /// <summary>距阈值还有多少余量，百分点。超标时为负值。</summary>
    public double AreaMarginPercent => LimitPercent - AreaPercent;

    // ── 指标二：排列占用率 ────────────────────────────────────────
    /// <summary>排列占用率百分比。可超过 100。</summary>
    public double LayoutPercent => LayoutRatio * 100.0;

    /// <summary>剩余高度占比，超高时为 0。</summary>
    public double RemainingPercent => Math.Max(0, 100.0 - LayoutPercent);

    /// <summary>剩余高度，mm。超高时为负值。</summary>
    public double Remaining => TrayHeight - UsedHeight;

    // ── 指标三：空间利用系数 ──────────────────────────────────────
    /// <summary>空间利用系数，0~1。低于 0.55 说明排得松，可作为换模式的依据。</summary>
    public double SpaceUtilizationRatio => SpaceUtilization;

    public bool Passed => Verdict == Verdict.Pass;

    /// <summary>还能再塞多少 mm² 的电缆面积才碰阈值。</summary>
    public double SpareArea => Math.Max(0, TrayArea * Limit - CableArea);

    /// <summary>把指标渲染成一句可直接放进报告的话。</summary>
    public string Summary
    {
        get
        {
            var area = $"满槽率 {AreaPercent:F1}%（限 {LimitPercent:F0}%）";
            var layout = $"占用率 {LayoutPercent:F1}%";
            var height = $"{UsedHeight:F1}/{TrayHeight:F1} mm";
            return Verdict switch
            {
                Verdict.Pass => $"{area}，{layout}（{height}），余 {Remaining:F1} mm",
                Verdict.AreaExceeded => $"{area} 超标，{layout}（{height}）",
                Verdict.LayoutOverflow => $"{area} 合规，但{layout}（{height}），超出 {Overflow:F1} mm",
                Verdict.BothFailed => $"{area} 超标，且超出槽高 {Overflow:F1} mm",
                _ => $"{area}，{layout}"
            };
        }
    }

    /// <summary>界面顶部的两行大字：一个是合规口径，一个是能否装下。</summary>
    public string Headline => $"满槽率 {AreaPercent:F1}% ｜ 占用率 {LayoutPercent:F1}%";
}

/// <summary>排列结果与其指标的配对，界面绑定单位。</summary>
public sealed record ArrangementSolution(ArrangementResult Result, FillMetrics Metrics)
{
    public ArrangementMode Mode => Result.Mode;
    public bool Fits => Result.Fits;
    public double UsedHeight => Result.UsedHeight;
}
