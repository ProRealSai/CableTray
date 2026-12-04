using System.Text;
using CableTray.Calculation;
using CableTray.Domain;
using CableTray.Rendering;
using SkiaSharp;

Console.OutputEncoding = Encoding.UTF8;

string outDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "out"));
Directory.CreateDirectory(outDir);

Render("01-baseline", 200, 70, 1.5,
[
    new CableItem { Model = "YJV-4×50", OuterDiameter = 32, Quantity = 4, SortOrder = 0 },
    new CableItem { Model = "YJV-4×25", OuterDiameter = 22, Quantity = 4, SortOrder = 1 },
    new CableItem { Model = "KVV-4×2.5", OuterDiameter = 12, Quantity = 4, SortOrder = 2 }
]);

Render("02-overflow", 200, 40, 1.5,
[
    new CableItem { Model = "YJV-4×50", OuterDiameter = 32, Quantity = 4, SortOrder = 0 },
    new CableItem { Model = "YJV-4×25", OuterDiameter = 22, Quantity = 4, SortOrder = 1 },
    new CableItem { Model = "KVV-4×2.5", OuterDiameter = 12, Quantity = 4, SortOrder = 2 }
]);

Render("03-busy", 300, 100, 2.0,
[
    new CableItem { Model = "YJV-4×95", OuterDiameter = 46, Quantity = 3, SortOrder = 0 },
    new CableItem { Model = "YJV-4×50", OuterDiameter = 32, Quantity = 4, SortOrder = 1 },
    new CableItem { Model = "YJV-4×25", OuterDiameter = 22, Quantity = 6, SortOrder = 2 },
    new CableItem { Model = "KVV-10×1.5", OuterDiameter = 15, Quantity = 8, SortOrder = 3 },
    new CableItem { Model = "RVVP-2×1.0", OuterDiameter = 8, Quantity = 10, SortOrder = 4 }
]);

Render("04-dark", 120, 50, 1.5,
[
    new CableItem { Model = "YJV-3×16", OuterDiameter = 18, Quantity = 4, SortOrder = 0 },
    new CableItem { Model = "KVV-4×1.5", OuterDiameter = 10, Quantity = 5, SortOrder = 1 }
], dark: true);

Console.WriteLine("已输出：" + outDir);

void Render(string name, double outerW, double outerH, double thickness, List<CableItem> items, bool dark = false)
{
    var input = new ArrangementInput(outerW, outerH, items, thickness: thickness);
    var solution = ArrangementSolver.SolveWithMetrics(input);
    var tray = input.Tray;

    const int width = 980;
    const int height = 560;

    using var surface = SKSurface.Create(new SKImageInfo(width, height));
    var canvas = surface.Canvas;

    var theme = dark ? TrayRenderTheme.Dark : TrayRenderTheme.Light;
    var options = TrayRenderOptions.Default;
    var area = new SKRect(0, 0, width, height);
    var vp = TrayLayoutRenderer.Fit(tray, area, options);

    TrayLayoutRenderer.Draw(canvas, new TrayScene
    {
        Tray = tray,
        Result = solution.Result,
        Metrics = solution.Metrics,
        Viewport = vp,
        Canvas = new SKSize(width, height),
        Options = options,
        Theme = theme
    });

    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    string path = Path.Combine(outDir, $"{name}.png");
    using var stream = File.OpenWrite(path);
    data.SaveTo(stream);

    Console.WriteLine($"{name}: 满槽率 {solution.Metrics.AreaPercent:F1}%  占用率 {solution.Metrics.LayoutPercent:F1}%  " +
                      $"占高 {solution.Result.UsedHeight:F1}/{tray.InnerHeight:F1}  {solution.Metrics.Verdict}");
}
