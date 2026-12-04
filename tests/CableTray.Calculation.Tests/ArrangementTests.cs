namespace CableTray.Calculation.Tests;

using CableTray.Calculation;
using CableTray.Domain;

public class ArrangementTests
{
    private const double OuterWidth = 200;
    private const double OuterHeight = 70;
    private const double Thickness = 1.5;

    /// <summary>基准数据：外 200×70×1.5，内 197×68.5，三种规格共 12 根。</summary>
    private static ArrangementInput Baseline(double outerHeight = OuterHeight) => new(
        OuterWidth, outerHeight,
        [
            new CableItem { Model = "YJV-4×50", OuterDiameter = 32, Quantity = 4, SortOrder = 0 },
            new CableItem { Model = "YJV-4×25", OuterDiameter = 22, Quantity = 4, SortOrder = 1 },
            new CableItem { Model = "KVV-4×2.5", OuterDiameter = 12, Quantity = 4, SortOrder = 2 }
        ],
        thickness: Thickness);

    // ── 尺寸换算 ──────────────────────────────────────────────

    [Fact]
    public void TrayProfile_ConvertsOuterToInner()
    {
        var tray = new TrayProfile(200, 70, 1.5);

        Assert.Equal(197.0, tray.InnerWidth, 0.001);   // 200 − 2×1.5
        Assert.Equal(68.5, tray.InnerHeight, 0.001);   // 70 − 1.5
        Assert.True(tray.IsValid);
    }

    [Fact]
    public void TrayProfile_FromInnerRoundTrips()
    {
        var tray = TrayProfile.FromInner(197, 68.5, 1.5);

        Assert.Equal(200.0, tray.OuterWidth, 0.001);
        Assert.Equal(70.0, tray.OuterHeight, 0.001);
    }

    [Fact]
    public void TrayProfile_RejectsThicknessTooLarge()
    {
        Assert.False(new TrayProfile(3, 70, 2).IsValid);    // 内宽为负
        Assert.False(new TrayProfile(200, 1, 1.5).IsValid); // 内高为负
    }

    // ── 面积 ──────────────────────────────────────────────────

    [Fact]
    public void TotalCableArea_MatchesManualCalculation()
    {
        // 4×π×16² + 4×π×11² + 4×π×6²
        double area = FillRateCalculator.TotalCableArea(Baseline().Items);
        Assert.Equal(5189.9, area, 0.5);
    }

    [Fact]
    public void AreaRatio_UsesInnerSection()
    {
        var metrics = FillRateCalculator.Evaluate(ArrangementSolver.Solve(Baseline()));

        // 5189.9 ÷ (197 × 68.5)
        Assert.Equal(38.5, metrics.AreaPercent, 0.1);
    }

    // ── 排列 ──────────────────────────────────────────────────

    [Fact]
    public void Solve_ReturnsGapFillResult()
    {
        var result = ArrangementSolver.Solve(Baseline());

        Assert.Equal(ArrangementMode.GapFill, result.Mode);
        Assert.Equal(12, result.Cables.Count);
        Assert.True(result.Fits);
    }

    [Fact]
    public void Solve_PacksBottomRowTightly()
    {
        var result = ArrangementSolver.Solve(Baseline());

        // 底簇 4×32 + 3×22 = 194 ≤ 197，第 4 根 22 只能上移
        var bottom = result.Layers[0];
        Assert.Equal(7, bottom.Count);
        Assert.Equal(0, bottom.Bottom, 0.001);
        Assert.Equal(32.0, bottom.Height, 0.001);
    }

    [Fact]
    public void Solve_IsLowerThanSimpleShelfStacking()
    {
        // 简单分层堆叠需要 32 + 22 = 54；缝隙填充应明显更低
        var result = ArrangementSolver.Solve(Baseline());

        Assert.Equal(40.1, result.UsedHeight, 0.1);
        Assert.True(result.UsedHeight < 54.0 - 10.0);
    }

    [Fact]
    public void SmallCable_NestsIntoGroove()
    {
        // 内宽 70 刚好放不下 32+32+12 = 76，小缆只能嵌进两缆之间的凹槽
        var input = new ArrangementInput(73, 100,
            [
                new CableItem { Model = "big", OuterDiameter = 32, Quantity = 2, SortOrder = 0 },
                new CableItem { Model = "small", OuterDiameter = 12, Quantity = 1, SortOrder = 1 }
            ],
            thickness: Thickness);

        var result = ArrangementSolver.Solve(input);

        // 两缆圆心距 38（中间留 6 mm），小缆相切嵌入：
        // 圆心高 16 + √(22² − 19²) = 27.1，顶到 33.1；平铺堆叠则为 44
        Assert.Equal(33.1, result.UsedHeight, 0.1);
        Assert.True(result.UsedHeight < 44.0);
    }

    [Fact]
    public void Cables_StartFromTrayBottom()
    {
        var result = ArrangementSolver.Solve(Baseline());

        Assert.Equal(0, result.Cables.Min(c => c.Bottom), 0.001);
    }

    [Fact]
    public void Cables_AreHorizontallyCentered()
    {
        var inner = new TrayProfile(OuterWidth, OuterHeight, Thickness).InnerWidth;
        var result = ArrangementSolver.Solve(Baseline());

        double leftGap = result.Cables.Min(c => c.Left);
        double rightGap = inner - result.Cables.Max(c => c.Right);

        Assert.Equal(leftGap, rightGap, 0.01);
    }

    [Fact]
    public void Cables_DoNotOverlap()
    {
        var cables = ArrangementSolver.Solve(Baseline()).Cables;

        for (int i = 0; i < cables.Count; i++)
        {
            for (int j = i + 1; j < cables.Count; j++)
            {
                double dx = cables[i].X - cables[j].X;
                double dy = cables[i].Y - cables[j].Y;
                double distance = Math.Sqrt(dx * dx + dy * dy);
                double minDistance = cables[i].Radius + cables[j].Radius;

                Assert.True(distance >= minDistance - 0.01,
                    $"第 {i} 与第 {j} 根重叠，间距 {distance:F2} < {minDistance:F2}");
            }
        }
    }

    [Fact]
    public void Cables_StayInsideInnerWidth()
    {
        double inner = new TrayProfile(OuterWidth, OuterHeight, Thickness).InnerWidth;
        var result = ArrangementSolver.Solve(Baseline());

        Assert.True(result.Cables.All(c => c.Left >= -0.01 && c.Right <= inner + 0.01),
            $"有电缆超出内宽 {inner:F1}");
    }

    [Fact]
    public void PlacedCables_PreserveModel()
    {
        var result = ArrangementSolver.Solve(Baseline());

        Assert.Equal(4, result.Cables.Count(c => c.Model == "YJV-4×50"));
        Assert.Equal(4, result.Cables.Count(c => c.Model == "KVV-4×2.5"));
    }

    // ── 指标 ──────────────────────────────────────────────────

    [Fact]
    public void LayoutPercent_IsUsedHeightOverInnerHeight()
    {
        var metrics = FillRateCalculator.Evaluate(ArrangementSolver.Solve(Baseline()));

        // 占用 40.1 ÷ 内高 68.5
        Assert.Equal(40.1 / 68.5 * 100.0, metrics.LayoutPercent, 0.1);
        Assert.Equal(28.4, metrics.Remaining, 0.1);
        Assert.Equal(100.0 - metrics.LayoutPercent, metrics.RemainingPercent, 0.001);
    }

    [Fact]
    public void SpaceUtilization_ReflectsPackingTightness()
    {
        var metrics = FillRateCalculator.Evaluate(ArrangementSolver.Solve(Baseline()));

        // 5189.9 ÷ (197 × 40.1)
        Assert.Equal(0.657, metrics.SpaceUtilization, 0.005);
    }

    [Fact]
    public void Metrics_ExposeLayerOccupancy()
    {
        var input = Baseline();
        var metrics = FillRateCalculator.Evaluate(ArrangementSolver.Solve(input));

        Assert.Equal(12, metrics.Layers.Sum(l => l.Count));
        Assert.All(metrics.Layers, l => Assert.Equal(input.Width, l.TrayWidth, 0.001));

        // 底簇铺满整个内宽
        Assert.Equal(197.0, metrics.Layers[0].OccupiedWidth, 0.01);
        Assert.Equal(100.0, metrics.Layers[0].WidthPercent, 0.1);
        Assert.Equal("L1", metrics.Layers[0].Label);
    }

    [Fact]
    public void Metrics_LayerAreasSumToCableArea()
    {
        var metrics = FillRateCalculator.Evaluate(ArrangementSolver.Solve(Baseline()));

        Assert.Equal(metrics.CableArea, metrics.Layers.Sum(l => l.CableArea), 0.01);
        Assert.Equal(5189.9, metrics.CableArea, 0.5);
    }

    [Fact]
    public void Metrics_ReportThresholdMargin()
    {
        var metrics = FillRateCalculator.Evaluate(ArrangementSolver.Solve(Baseline()), 0.40);

        Assert.Equal(40.0, metrics.LimitPercent, 0.001);
        Assert.Equal(40.0 - metrics.AreaPercent, metrics.AreaMarginPercent, 0.001);
        Assert.True(metrics.Passed);
        Assert.Contains("占用率", metrics.Headline);
    }

    [Fact]
    public void Metrics_OverflowShowsZeroRemainingPercent()
    {
        var result = ArrangementSolver.Solve(Baseline(outerHeight: 40));
        var metrics = FillRateCalculator.Evaluate(result, 1.0);

        Assert.False(result.Fits);
        Assert.Equal(1.6, result.Overflow, 0.1);
        Assert.True(metrics.LayoutPercent > 100);
        Assert.Equal(0, metrics.RemainingPercent);
        Assert.True(metrics.Remaining < 0);
    }

    [Fact]
    public void Verdict_BothFailedWhenTrayTooShallow()
    {
        // 内高 38.5，占用 40.1；面积率 68.4% 也超 40%
        var metrics = FillRateCalculator.Evaluate(ArrangementSolver.Solve(Baseline(outerHeight: 40)));

        Assert.Equal(Verdict.BothFailed, metrics.Verdict);
        Assert.False(metrics.Passed);
    }

    [Fact]
    public void Verdict_LayoutOverflowWhenLimitRelaxed()
    {
        var metrics = FillRateCalculator.Evaluate(
            ArrangementSolver.Solve(Baseline(outerHeight: 40)), 1.0);

        Assert.Equal(Verdict.LayoutOverflow, metrics.Verdict);
        Assert.Contains("超出", metrics.Summary);
    }

    // ── 边界 ──────────────────────────────────────────────────

    [Fact]
    public void EmptyList_ReturnsZeroHeight()
    {
        var result = ArrangementSolver.Solve(new ArrangementInput(200, 70, []));

        Assert.Empty(result.Cables);
        Assert.Equal(0, result.UsedHeight);
        Assert.True(result.Fits);
    }

    [Fact]
    public void InvalidTray_DoesNotThrow()
    {
        var input = new ArrangementInput(2, 70,
            [new CableItem { Model = "x", OuterDiameter = 10, Quantity = 1 }]);

        Assert.Empty(ArrangementSolver.Solve(input).Cables);
    }

    [Fact]
    public void CableWiderThanTray_DoesNotThrow()
    {
        var input = new ArrangementInput(200, 70,
            [new CableItem { Model = "oversize", OuterDiameter = 250, Quantity = 1 }]);

        var result = ArrangementSolver.Solve(input);

        Assert.Single(result.Cables);
        Assert.False(result.Fits);
    }

    [Fact]
    public void RecommendOuterHeight_ReturnsFirstFittingStandardSize()
    {
        // 需内高 ≥ 40.1，外高 − 1.5 ≥ 40.1 → 50 是最小标准值
        double? height = ArrangementSolver.RecommendOuterHeight(OuterWidth, Thickness, Baseline().Items);

        Assert.NotNull(height);
        Assert.Equal(50, height!.Value, 0.01);
    }

    [Fact]
    public void SolveWithMetrics_CarriesMetrics()
    {
        var solution = ArrangementSolver.SolveWithMetrics(Baseline());

        Assert.Equal(ArrangementMode.GapFill, solution.Mode);
        Assert.Equal(solution.Result.UsedHeight, solution.Metrics.UsedHeight, 0.001);
        Assert.Equal(38.5, solution.Metrics.AreaPercent, 0.1);
    }
}
