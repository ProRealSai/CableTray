namespace CableTray.Calculation.Tests;

using CableTray.Calculation;
using CableTray.Domain;

/// <summary>
/// 20 种规格混在一个线槽里算一遍。
/// 单根能算不代表混排能算：直径从 3.7 mm 跨到 60.6 mm 时，最容易出现
/// 贴壁越界、圆重叠、分层层聚类错乱——这些错误在界面上很难用眼睛发现。
/// </summary>
public class MixedBatchTests
{
    /// <summary>20 种规格各一根，覆盖交联、聚氯乙烯、软电缆、屏蔽、对绞与布电线。外径与内置库一致。</summary>
    private static readonly (string Model, double Diameter)[] Batch =
    [
        ("YJV-4×240", 60.6),
        ("YJV-3×95", 36.4),
        ("YJV-1×400", 31.2),
        ("VV-4×50", 32.7),
        ("VVR-4×50", 35.2),
        ("YJV-2×35", 23.1),
        ("YJV-5×16", 22.2),
        ("VV-1×16", 9.8),
        ("BV-95", 15.5),
        ("BVR-70", 13.1),
        ("BVR-50", 11.5),
        ("RVV-4×6", 14.1),
        ("RVVP-8×1.0", 12.1),
        ("RVVSP-3×2×0.75", 11.0),
        ("RVV-5×1.5", 10.7),
        ("RVV-4×1.5", 9.7),
        ("RV-16", 7.0),
        ("RVV-2×0.5", 5.5),
        ("BV-4", 4.2),
        ("RV-2.5", 3.7)
    ];

    private static ArrangementInput Build(double outerWidth = 600, double outerHeight = 120,
        double thickness = 2.0, int quantity = 1)
        => new(new TrayProfile(outerWidth, outerHeight, thickness),
            Batch.Select((b, i) => new CableItem
            {
                Model = b.Model,
                Kind = CableModelClassifier.ClassifyKind(b.Model),
                OuterDiameter = b.Diameter,
                Quantity = quantity,
                SortOrder = i
            }).ToList());

    [Fact]
    public void Batch_CoversTwentySpecs()
        => Assert.Equal(20, Batch.Length);

    [Fact]
    public void TwentySpecs_AllFitInWideTray()
    {
        var tray = new TrayProfile(600, 120, 2.0);
        var solution = ArrangementSolver.SolveWithMetrics(Build(), limitRatio: 0.6);

        Assert.True(solution.Result.Fits,
            $"放不下：占用高度 {solution.Result.UsedHeight:0.##} / 内高 {tray.InnerHeight:0.##}");
        Assert.Equal(20, solution.Result.CableCount);
        Assert.True(solution.Metrics.AreaPercent < 30,
            $"面积率 {solution.Metrics.AreaPercent:0.#}% 偏高，像是根数算重了");
    }

    /// <summary>几何合法性：越出内腔的圆在图上会被裁掉一半，但数字仍然"通过"，必须钉住。</summary>
    [Fact]
    public void EveryCable_StaysInsideInnerCavity()
    {
        var tray = new TrayProfile(600, 120, 2.0);
        var result = ArrangementSolver.Solve(Build());

        foreach (var cable in result.Cables)
        {
            Assert.True(cable.Left >= -0.01, $"{cable.Model} 左缘越界：{cable.Left:0.###}");
            Assert.True(cable.Right <= tray.InnerWidth + 0.01,
                $"{cable.Model} 右缘越界：{cable.Right:0.###} > {tray.InnerWidth:0.##}");
            Assert.True(cable.Bottom >= -0.01, $"{cable.Model} 下缘越界：{cable.Bottom:0.###}");
        }
    }

    [Fact]
    public void NoTwoCables_Overlap()
    {
        var result = ArrangementSolver.Solve(Build());

        for (int i = 0; i < result.Cables.Count; i++)
        {
            for (int j = i + 1; j < result.Cables.Count; j++)
            {
                var a = result.Cables[i];
                var b = result.Cables[j];
                double distance = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

                Assert.True(distance >= a.Radius + b.Radius - 0.05,
                    $"{a.Model} 与 {b.Model} 重叠：间距 {distance:0.###} < {a.Radius + b.Radius:0.###}");
            }
        }
    }

    /// <summary>20 种各来 3 根：考验多根重复时的排布，总高度应仍在内腔里。</summary>
    [Fact]
    public void ThreeOfEach_StillFitsAndKeepsMetricsSane()
    {
        var tray = new TrayProfile(800, 200, 3.0);
        var input = Build(outerWidth: 800, outerHeight: 200, thickness: 3.0, quantity: 3);

        var solution = ArrangementSolver.SolveWithMetrics(input, limitRatio: 0.5);

        Assert.Equal(60, solution.Result.CableCount);
        Assert.True(solution.Result.Fits,
            $"放不下：占用高度 {solution.Result.UsedHeight:0.##} / 内高 {tray.InnerHeight:0.##}");
        Assert.True(double.IsFinite(solution.Metrics.AreaPercent));
        Assert.True(double.IsFinite(solution.Metrics.LayoutPercent));
        Assert.InRange(solution.Metrics.AreaPercent, 1, 100);
        Assert.InRange(solution.Metrics.LayoutPercent, 1, 100);
    }

    /// <summary>直径跨度大的混排，层数不应退化成「一根一层」。</summary>
    [Fact]
    public void Layers_AreGroupedNotOnePerCable()
    {
        var result = ArrangementSolver.Solve(Build());

        Assert.True(result.LayerCount < result.CableCount,
            $"各自成层：{result.LayerCount} 层 / {result.CableCount} 根");
        Assert.All(result.Layers, layer => Assert.NotEmpty(layer.Cables));
        Assert.Equal(result.Cables.Count, result.Layers.Sum(l => l.Count));
    }

    /// <summary>同样 20 根塞进窄槽应判超高，并且建议外高不能低于实际需要。</summary>
    [Fact]
    public void NarrowTray_ReportsOverflowAndSuggestsUsableHeight()
    {
        var items = Build(quantity: 1).Items;

        var cramped = ArrangementSolver.SolveWithMetrics(
            new ArrangementInput(new TrayProfile(200, 60, 2.0), items), 1.0);

        Assert.False(cramped.Result.Fits);
        Assert.True(cramped.Result.Overflow > 0);

        double? suggested = ArrangementSolver.RecommendOuterHeight(200, 2.0, items);
        Assert.NotNull(suggested);

        var adopted = ArrangementSolver.Solve(
            new ArrangementInput(new TrayProfile(200, suggested!.Value, 2.0), items));
        Assert.True(adopted.Fits, $"建议外高 {suggested:0} 仍放不下");
        Assert.True(suggested.Value >= adopted.UsedHeight + 2.0 - 0.01);
    }
}
