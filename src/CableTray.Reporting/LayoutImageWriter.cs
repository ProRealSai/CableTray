namespace CableTray.Reporting;

using CableTray.Domain;
using CableTray.Rendering;
using SkiaSharp;

/// <summary>
/// 排列剖面图导出。复用界面同一套 <see cref="TrayLayoutRenderer"/>，
/// 所以导出的图和屏幕上看到的完全一致，不需要维护第二份绘制代码。
/// </summary>
public sealed class LayoutImageWriter
{
    /// <summary>默认逻辑尺寸（DIP）。2 倍超采样后实际输出 2480×1440，打印也够用。</summary>
    public const int DefaultWidth = 1240;
    public const int DefaultHeight = 720;

    /// <summary>渲染为 PNG 字节。用超采样而不是放大位图，线条与文字才不糊。</summary>
    public byte[] RenderPng(
        TrayProfile tray,
        ArrangementResult result,
        FillMetrics? metrics = null,
        int width = DefaultWidth,
        int height = DefaultHeight,
        float scale = 2f,
        TrayRenderTheme? theme = null,
        TrayRenderOptions? options = null)
    {
        var opt = options ?? TrayRenderOptions.Default;
        var skin = theme ?? TrayRenderTheme.Light;

        int pixelWidth = Math.Max(1, (int)Math.Round(width * scale));
        int pixelHeight = Math.Max(1, (int)Math.Round(height * scale));

        using var surface = SKSurface.Create(new SKImageInfo(pixelWidth, pixelHeight));
        if (surface is null) throw new InvalidOperationException("无法创建绘图表面（内存不足？）");

        var canvas = surface.Canvas;
        canvas.Scale(scale);

        var area = new SKRect(0, 0, width, height);
        var viewport = TrayLayoutRenderer.Fit(tray, area, opt);

        TrayLayoutRenderer.Draw(canvas, new TrayScene
        {
            Tray = tray,
            Result = result,
            Metrics = metrics,
            Viewport = viewport,
            Canvas = new SKSize(width, height),
            Options = opt,
            Theme = skin
        });

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>直接写文件。</summary>
    public void SavePng(string path,
        TrayProfile tray,
        ArrangementResult result,
        FillMetrics? metrics = null,
        int width = DefaultWidth,
        int height = DefaultHeight,
        float scale = 2f,
        TrayRenderTheme? theme = null,
        TrayRenderOptions? options = null)
        => File.WriteAllBytes(path, RenderPng(tray, result, metrics, width, height, scale, theme, options));
}
