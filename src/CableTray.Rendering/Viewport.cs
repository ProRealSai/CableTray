namespace CableTray.Rendering;

/// <summary>
/// 毫米坐标到屏幕像素的映射。模型坐标系：内腔左下角为原点，y 轴向上。
/// 所有视觉量（线宽、字号）不参与此映射，始终按屏幕像素固定，避免缩放时失真。
/// </summary>
public readonly record struct Viewport(double PixelsPerMm, double OffsetX, double OffsetY)
{
    public static readonly Viewport Empty = new(1, 0, 0);

    public bool IsValid => PixelsPerMm > 0 && double.IsFinite(PixelsPerMm);

    /// <summary>模型坐标 → 屏幕坐标。</summary>
    public (float X, float Y) ToScreen(double xMm, double yMm)
        => ((float)(OffsetX + xMm * PixelsPerMm), (float)(OffsetY - yMm * PixelsPerMm));

    /// <summary>屏幕坐标 → 模型坐标。</summary>
    public (double X, double Y) ToModel(double xPx, double yPx)
        => ((xPx - OffsetX) / PixelsPerMm, (OffsetY - yPx) / PixelsPerMm);

    /// <summary>以某个屏幕点为锚缩放，锚点下的模型坐标保持不动。</summary>
    public Viewport ZoomAt(double factor, double anchorX, double anchorY)
    {
        double scale = Math.Clamp(PixelsPerMm * factor, 0.02, 400);
        double applied = scale / PixelsPerMm;
        return new Viewport(scale,
            anchorX - (anchorX - OffsetX) * applied,
            anchorY - (anchorY - OffsetY) * applied);
    }

    /// <summary>平移，单位像素。</summary>
    public Viewport PanBy(double dxPx, double dyPx)
        => this with { OffsetX = OffsetX + dxPx, OffsetY = OffsetY + dyPx };
}
