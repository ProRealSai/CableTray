namespace CableTray.Domain;

/// <summary>一根已定位的电缆。坐标原点在内腔左下角，y 轴向上，单位 mm。</summary>
public sealed record PlacedCable(
    double X,
    double Y,
    double Diameter,
    int LayerIndex,
    int ItemIndex,
    string Model)
{
    public double Radius => Diameter / 2.0;
    public double Left => X - Radius;
    public double Right => X + Radius;
    public double Top => Y + Radius;
    public double Bottom => Y - Radius;

    /// <summary>单根截面积，mm²。</summary>
    public double Area => Math.PI * Radius * Radius;
}

/// <summary>一层电缆。Bottom 为该层底边高度，Height 为该层占用高度。</summary>
public sealed record ArrangementLayer(
    int Index,
    double Bottom,
    double Height,
    IReadOnlyList<PlacedCable> Cables)
{
    public double Top => Bottom + Height;
    public int Count => Cables.Count;
    public double MaxDiameter => Cables.Count == 0 ? 0 : Cables.Max(c => c.Diameter);

    /// <summary>本层电缆实际占据的水平宽度（最右缘 − 最左缘），不含两侧余量。</summary>
    public double OccupiedWidth => Cables.Count == 0
        ? 0
        : Cables.Max(c => c.Right) - Cables.Min(c => c.Left);

    /// <summary>本层电缆面积之和，mm²。</summary>
    public double CableArea { get; } = Cables.Sum(c => c.Area);
}

/// <summary>一种排列模式的计算结果。占用率等指标由几何直接派生，不重复存储。</summary>
public sealed record ArrangementResult(
    ArrangementMode Mode,
    double TrayWidth,
    IReadOnlyList<ArrangementLayer> Layers,
    IReadOnlyList<PlacedCable> Cables,
    double UsedHeight,
    double TrayHeight,
    bool Fits,
    double Overflow)
{
    /// <summary>夹在各层之间无法利用的空隙总面积，mm²。用于评价排列质量。</summary>
    public double VoidArea { get; init; }

    public int LayerCount => Layers.Count;

    public int CableCount => Cables.Count;

    /// <summary>剩余高度，mm。超高时为负值。</summary>
    public double Remaining => TrayHeight - UsedHeight;

    /// <summary>电缆截面积之和，mm²。</summary>
    public double CableArea { get; } = Cables.Sum(c => c.Area);

    /// <summary>内腔总面积，mm²。</summary>
    public double TrayArea => TrayWidth * TrayHeight;

    // ── 指标一：规范填充率 ────────────────────────────────────────
    /// <summary>电缆面积 ÷ 内腔面积。用于合规判定、报审。</summary>
    public double AreaRatio => TrayArea <= 0 ? 0 : CableArea / TrayArea;

    public double AreaPercent => AreaRatio * 100.0;

    // ── 指标二：排列占用率 ────────────────────────────────────────
    /// <summary>实际占用高度 ÷ 内高。判断能否真正装下，可超过 100%。</summary>
    public double LayoutRatio => TrayHeight <= 0 ? 0 : UsedHeight / TrayHeight;

    public double LayoutPercent => LayoutRatio * 100.0;

    /// <summary>剩余高度占比，超高时为 0。</summary>
    public double RemainingPercent => Math.Max(0, 100.0 - LayoutPercent);

    // ── 指标三：空间利用系数 ──────────────────────────────────────
    /// <summary>电缆面积 ÷ (内宽 × 占用高度)。衡量排列紧凑程度，0.60~0.78 为佳。</summary>
    public double SpaceUtilization
    {
        get
        {
            double band = TrayWidth * UsedHeight;
            return band <= 0 ? 0 : Math.Min(1.0, CableArea / band);
        }
    }
}
