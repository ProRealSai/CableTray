namespace CableTray.Rendering;

using SkiaSharp;

/// <summary>绘制选项。留白量决定标注能放多开，不影响几何计算。</summary>
public sealed record TrayRenderOptions
{
    /// <summary>左侧留给内高标注的像素。</summary>
    public double GutterLeft { get; init; } = 58;

    /// <summary>底部留给内宽标注的像素。</summary>
    public double GutterBottom { get; init; } = 52;

    /// <summary>右侧留给占用率标注的像素。</summary>
    public double GutterRight { get; init; } = 104;

    /// <summary>顶部留白。</summary>
    public double GutterTop { get; init; } = 26;

    /// <summary>是否绘制尺寸标注。</summary>
    public bool ShowDimensions { get; init; } = true;

    /// <summary>是否绘制右上角信息块。</summary>
    public bool ShowInfoBlock { get; init; } = true;

    /// <summary>信息块在顶部预留的高度，避免压住槽口。</summary>
    public double InfoBlockReserve { get; init; } = 178;

    /// <summary>是否在每根电缆上标注型号（数量大时自动关闭）。</summary>
    public bool ShowCableLabels { get; init; }

    public static TrayRenderOptions Default { get; } = new();
}

/// <summary>一次绘制所需的全部输入。渲染器只读，不持有状态。</summary>
public sealed record TrayScene
{
    public required Domain.TrayProfile Tray { get; init; }
    public required Domain.ArrangementResult Result { get; init; }
    public required Viewport Viewport { get; init; }
    public required SKSize Canvas { get; init; }

    public Domain.FillMetrics? Metrics { get; init; }
    public TrayRenderOptions Options { get; init; } = TrayRenderOptions.Default;
    public TrayRenderTheme Theme { get; init; } = TrayRenderTheme.Light;
}
