using System.Text;
using CableTray.Calculation;
using CableTray.Domain;

Console.OutputEncoding = Encoding.UTF8;

var items = new List<CableItem>
{
    new() { Model = "YJV-4×50", OuterDiameter = 32, Quantity = 4, SortOrder = 0 },
    new() { Model = "YJV-4×25", OuterDiameter = 22, Quantity = 4, SortOrder = 1 },
    new() { Model = "KVV-4×2.5", OuterDiameter = 12, Quantity = 4, SortOrder = 2 }
};

var input = new ArrangementInput(outerWidth: 200, outerHeight: 70, items, thickness: 1.5);
var s = ArrangementSolver.SolveWithMetrics(input);
var m = s.Metrics;

Console.WriteLine($"线槽 外 200×70×1.5  ->  内 {input.Width:F1} × {input.Height:F1} mm");
Console.WriteLine($"电缆截面积合计 {m.CableArea:F1} mm²，内腔面积 {m.TrayArea:F1} mm²");
Console.WriteLine(new string('=', 84));
Console.WriteLine($"[{s.Mode.ToDisplayName()}]  {m.Verdict}");
Console.WriteLine($"  满槽率(面积法) {m.AreaPercent,6:F1}%   限 {m.LimitPercent:F0}%   余量 {m.AreaMarginPercent,5:F1} 点");
Console.WriteLine($"  占用率(排列法) {m.LayoutPercent,6:F1}%   {m.UsedHeight:F1}/{m.TrayHeight:F1} mm   余 {m.Remaining:F1} mm");
Console.WriteLine($"  空间利用系数   {m.SpaceUtilization,6:F3}    空隙 {s.Result.VoidArea:F0} mm²   簇 {m.LayerCount}");
Console.WriteLine($"  → {m.Summary}");
Console.WriteLine("  " + new string('-', 80));
Console.WriteLine("   簇    底高    簇高   占宽 / 内宽      占宽率   密度   根数");
foreach (var l in m.Layers)
    Console.WriteLine($"  {l.Label,-4} {l.Bottom,6:F1} {l.Height,7:F1}   {l.OccupiedWidth,5:F1}/{l.TrayWidth:F1}  {l.WidthPercent,6:F1}%  {l.Density,5:F3}  {l.Count,4}");

Console.WriteLine();
Console.WriteLine("逐根坐标（底边起算，y 向上）:");
foreach (var c in s.Result.Cables.OrderBy(c => c.Y).ThenBy(c => c.X))
    Console.WriteLine($"  {c.Model,-12} d{c.Diameter,5:F1}  ({c.X,6:F1}, {c.Y,6:F1})");

var rec = ArrangementSolver.RecommendOuterHeight(200, 1.5, items);
Console.WriteLine($"\n推荐外高（标准序列）: {(rec.HasValue ? rec.Value.ToString("F0") : "无")}");

var shallow = new ArrangementInput(outerWidth: 200, outerHeight: 40, items, thickness: 1.5);
var sm = ArrangementSolver.SolveWithMetrics(shallow);
Console.WriteLine($"\n改用外高 40（内高 {shallow.Height:F1}）: {sm.Metrics.Summary}");
