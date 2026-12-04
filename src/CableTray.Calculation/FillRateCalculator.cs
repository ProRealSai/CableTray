namespace CableTray.Calculation;

using CableTray.Domain;

/// <summary>
/// 满槽率指标计算。三个口径并列：
/// 面积法用于合规判定，排列法用于判断能否真正装入，利用系数用于评价排列质量。
/// </summary>
public static class FillRateCalculator
{
    /// <summary>所有电缆的圆形截面积之和，mm²。清单未计算排列时也能直接得到。</summary>
    public static double TotalCableArea(IEnumerable<CableItem> items)
        => items.Sum(i => i.Quantity * Math.PI * Math.Pow(i.OuterDiameter / 2.0, 2));

    /// <summary>由排列结果评估各项指标。</summary>
    /// <param name="result">排列结果，占用率与面积均由几何派生。</param>
    /// <param name="limitRatio">
    /// 允许满槽率（0~1）。由用户直接填百分比换算而来，不再走标准枚举，
    /// 这样甲方要求 35% 还是 45% 都能原样录入。超出范围会被夹到 0.01~1。
    /// </param>
    public static FillMetrics Evaluate(ArrangementResult result, double limitRatio = 0.40)
    {
        double limit = double.IsNaN(limitRatio) ? 0.40 : Math.Clamp(limitRatio, 0.01, 1.0);
        double areaRatio = result.AreaRatio;
        double layoutRatio = result.LayoutRatio;

        bool areaOk = areaRatio <= limit + 1e-9;
        bool layoutOk = result.Fits;

        var verdict = (areaOk, layoutOk) switch
        {
            (true, true) => Verdict.Pass,
            (true, false) => Verdict.LayoutOverflow,
            (false, true) => Verdict.AreaExceeded,
            (false, false) => Verdict.BothFailed
        };

        var layers = result.Layers
            .Select(l => new LayerOccupancy(
                Index: l.Index,
                Bottom: l.Bottom,
                Height: l.Height,
                OccupiedWidth: l.OccupiedWidth,
                TrayWidth: result.TrayWidth,
                Count: l.Count,
                CableArea: l.CableArea,
                MaxDiameter: l.MaxDiameter))
            .ToList();

        return new FillMetrics(
            CableArea: result.CableArea,
            TrayArea: result.TrayArea,
            AreaRatio: areaRatio,
            UsedHeight: result.UsedHeight,
            TrayHeight: result.TrayHeight,
            LayoutRatio: layoutRatio,
            SpaceUtilization: result.SpaceUtilization,
            LayerCount: result.LayerCount,
            Overflow: result.Overflow,
            Limit: limit,
            Verdict: verdict,
            Layers: layers);
    }
}
