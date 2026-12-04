namespace CableTray.Rendering;

using SkiaSharp;

/// <summary>绘制配色。浅色 / 深色两套，界面切换主题时整体替换。</summary>
public sealed record TrayRenderTheme
{
    public required SKColor Background { get; init; }
    public required SKColor CavityFill { get; init; }
    public required SKColor CavityStroke { get; init; }
    public required SKColor SteelFill { get; init; }
    public required SKColor SteelStroke { get; init; }
    public required SKColor Text { get; init; }
    public required SKColor SubText { get; init; }
    public required SKColor DimLine { get; init; }
    public required SKColor Success { get; init; }
    public required SKColor Danger { get; init; }
    public required SKColor CardFill { get; init; }
    public required SKColor CardBorder { get; init; }

    /// <summary>
    /// 电缆配色。同一规格（同一外径）取同一色，不同规格依次取下一色，
    /// 因此图上看到同色的圆就是同一种电缆，便于和技术规格表对上。
    /// </summary>
    public required SKColor[] CableColors { get; init; }

    public static TrayRenderTheme Light { get; } = new()
    {
        Background = SKColors.White,
        CavityFill = new SKColor(0xF7, 0xF8, 0xFA),
        CavityStroke = new SKColor(0xD8, 0xDE, 0xE6),
        SteelFill = new SKColor(0xB9, 0xC2, 0xCE),
        SteelStroke = new SKColor(0x7C, 0x88, 0x98),
        Text = new SKColor(0x1F, 0x23, 0x29),
        SubText = new SKColor(0x6B, 0x72, 0x80),
        DimLine = new SKColor(0x9A, 0xA3, 0xAF),
        Success = new SKColor(0x1F, 0x8A, 0x50),
        Danger = new SKColor(0xC0, 0x2A, 0x2A),
        CardFill = new SKColor(0xFF, 0xFF, 0xFF),
        CardBorder = new SKColor(0xDD, 0xE1, 0xE8),
        CableColors =
        [
            new SKColor(0x3F, 0x6F, 0xB5),
            new SKColor(0x2E, 0x9E, 0x8F),
            new SKColor(0xD8, 0x8C, 0x2E),
            new SKColor(0x8A, 0x6C, 0xB8),
            new SKColor(0x5C, 0x8D, 0x3A),
            new SKColor(0xC0, 0x5B, 0x7A)
        ]
    };

    public static TrayRenderTheme Dark { get; } = new()
    {
        Background = new SKColor(0x1B, 0x1F, 0x24),
        CavityFill = new SKColor(0x22, 0x27, 0x2D),
        CavityStroke = new SKColor(0x3A, 0x41, 0x4A),
        SteelFill = new SKColor(0x4A, 0x53, 0x5E),
        SteelStroke = new SKColor(0x77, 0x82, 0x8F),
        Text = new SKColor(0xE8, 0xEB, 0xEF),
        SubText = new SKColor(0x9A, 0xA3, 0xAF),
        DimLine = new SKColor(0x76, 0x80, 0x8C),
        Success = new SKColor(0x4F, 0xC1, 0x84),
        Danger = new SKColor(0xEC, 0x6F, 0x6F),
        CardFill = new SKColor(0x24, 0x29, 0x30),
        CardBorder = new SKColor(0x3A, 0x41, 0x4A),
        CableColors =
        [
            new SKColor(0x6E, 0x9F, 0xE8),
            new SKColor(0x4F, 0xC1, 0xB0),
            new SKColor(0xE8, 0xA9, 0x54),
            new SKColor(0xA9, 0x8C, 0xD8),
            new SKColor(0x86, 0xC0, 0x5C),
            new SKColor(0xE0, 0x88, 0xA4)
        ]
    };

    public SKColor CableColor(int index)
    {
        if (CableColors.Length == 0) return SubText;
        int i = index % CableColors.Length;
        if (i < 0) i += CableColors.Length;
        return CableColors[i];
    }
}
