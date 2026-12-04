namespace CableTray.Calculation;

using CableTray.Domain;

/// <summary>
/// 排列求解入口。只有一种算法：底部缝隙填充，从槽底起算。
/// </summary>
public static class ArrangementSolver
{
    /// <summary>求解排列。</summary>
    public static ArrangementResult Solve(ArrangementInput input)
    {
        if (!input.Tray.IsValid || input.Items.Count == 0)
            return Empty(input);

        return CirclePacker.Pack(input);
    }

    /// <summary>求解并直接给出指标，界面绑定用。</summary>
    /// <param name="limitRatio">允许满槽率（0~1），由界面输入的百分比换算。</param>
    public static ArrangementSolution SolveWithMetrics(ArrangementInput input, double limitRatio = 0.40)
    {
        var result = Solve(input);
        return new ArrangementSolution(result, FillRateCalculator.Evaluate(result, limitRatio));
    }

    /// <summary>按标准槽高序列推荐能满足要求的最小外高。</summary>
    public static double? RecommendOuterHeight(
        double outerWidth,
        double thickness,
        IReadOnlyList<CableItem> items,
        double gapHorizontal = 0,
        double gapVertical = 0,
        IEnumerable<double>? heightSeries = null)
    {
        var series = heightSeries ?? [30, 40, 50, 60, 70, 80, 100, 120, 150, 200];

        foreach (double h in series.Where(x => x > thickness).OrderBy(x => x))
        {
            var input = new ArrangementInput(outerWidth, h, items, gapHorizontal, gapVertical, thickness);
            if (Solve(input).Fits) return h;
        }

        return null;
    }

    private static ArrangementResult Empty(ArrangementInput input)
        => new(ArrangementMode.GapFill, Math.Max(0, input.Width), Array.Empty<ArrangementLayer>(),
               Array.Empty<PlacedCable>(), 0, Math.Max(0, input.Height), true, 0);
}
