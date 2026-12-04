namespace CableTray.Rendering;

using CableTray.Domain;
using SkiaSharp;

/// <summary>
/// 线槽剖面渲染器。纯几何 + SkiaSharp，不含任何 UI 框架依赖，
/// 因此同一份代码可输出到 WPF 控件、PNG、PDF。
/// 绘制顺序：内腔底色 → 槽体钢板 → 电缆（裁到内腔）→ 超高提示 → 尺寸标注 → 信息块。
/// </summary>
public static class TrayLayoutRenderer
{
    private static readonly Lazy<SKTypeface> Regular = new(() => Resolve(SKFontStyleWeight.Normal));
    private static readonly Lazy<SKTypeface> Bold = new(() => Resolve(SKFontStyleWeight.SemiBold));

    private static SKTypeface Resolve(SKFontStyleWeight weight)
        => SKTypeface.FromFamilyName("Microsoft YaHei UI", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
           ?? SKTypeface.FromFamilyName("Microsoft YaHei", weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
           ?? SKTypeface.Default;

    // ── 布局 ──────────────────────────────────────────────────────

    /// <summary>把线槽按比例放进给定区域，居中，并留出标注所需的边距。</summary>
    public static Viewport Fit(TrayProfile tray, SKRect area, TrayRenderOptions options)
    {
        if (!tray.IsValid || area.Width <= 1 || area.Height <= 1)
            return Viewport.Empty;

        double contentW = tray.InnerWidth + 2 * tray.Thickness;
        double contentH = tray.InnerHeight + tray.Thickness;

        double availW = area.Width - options.GutterLeft - options.GutterRight;
        double bandHeight = area.Height - options.GutterTop - options.GutterBottom;

        // 信息块固定占右上角，从绘图带顶部切掉一条，保证槽口与右侧标注都不被遮住
        double reserve = options.ShowInfoBlock
            ? Math.Min(options.InfoBlockReserve, bandHeight * 0.4)
            : 0;

        double bandTop = area.Top + options.GutterTop + reserve;
        double availH = bandHeight - reserve;
        if (availW <= 1 || availH <= 1) return Viewport.Empty;

        double scale = Math.Min(availW / contentW, availH / contentH);

        double left = area.Left + options.GutterLeft + (availW - contentW * scale) / 2.0;
        double top = bandTop + (availH - contentH * scale) / 2.0;

        // 模型原点在内腔左下角：屏幕 x = left + t，屏幕 y = top + H
        return new Viewport(scale, left + tray.Thickness * scale, top + tray.InnerHeight * scale);
    }

    // ── 主绘制 ────────────────────────────────────────────────────

    public static void Draw(SKCanvas canvas, TrayScene scene)
    {
        var theme = scene.Theme;
        canvas.Clear(theme.Background);

        var tray = scene.Tray;
        if (!tray.IsValid || !scene.Viewport.IsValid)
        {
            DrawCenterNote(canvas, scene, "线槽尺寸无效");
            return;
        }

        var vp = scene.Viewport;
        var result = scene.Result;
        double w = tray.InnerWidth;
        double h = tray.InnerHeight;
        double t = tray.Thickness;

        // 1. 内腔
        var cavity = ModelRect(vp, 0, 0, w, h);
        using (var fill = Fill(theme.CavityFill))
            canvas.DrawRect(cavity, fill);

        // 2. 槽体钢板（压在腔体边上，壁厚视觉上盖住电缆边缘）
        using (var steelPath = BuildSteelPath(vp, w, h, t))
        {
            using var steelFill = Fill(theme.SteelFill);
            using var steelStroke = Stroke(theme.SteelStroke, 1f);
            canvas.DrawPath(steelPath, steelFill);
            canvas.DrawPath(steelPath, steelStroke);
        }

        // 3. 电缆，裁到内腔，避免因四舍五入穿出槽壁
        var colorOf = BuildColorIndex(result.Cables);
        canvas.Save();
        canvas.ClipRect(cavity);
        foreach (var cable in result.Cables)
            DrawCable(canvas, vp, cable, theme, scene.Options, colorOf(cable.Diameter));
        canvas.Restore();

        // 4. 超高：把冒出槽口的部分补画在槽体之上，并在内高位置打一条虚线
        if (!result.Fits)
            DrawOverflow(canvas, vp, scene);

        // 5. 空清单提示
        if (result.Cables.Count == 0)
            DrawCenterNote(canvas, scene, "尚未录入电缆");

        // 6. 尺寸标注
        if (scene.Options.ShowDimensions)
            DrawDimensions(canvas, vp, scene);

        // 7. 信息块
        if (scene.Options.ShowInfoBlock)
            DrawInfoBlock(canvas, scene);
    }

    // ── 槽体轮廓 ──────────────────────────────────────────────────

    /// <summary>
    /// U 形槽钢板闭合路径（模型坐标，顺时针）：
    /// 左上外角 → 下 → 右下外角 → 上 → 右内壁顶 → 下 → 左内壁顶 → 闭合。
    /// 中间留空即为内腔。
    /// </summary>
    private static SKPath BuildSteelPath(Viewport vp, double w, double h, double t)
    {
        var path = new SKPath();
        var (x0, y0) = vp.ToScreen(-t, h);
        var (x1, y1) = vp.ToScreen(-t, -t);
        var (x2, y2) = vp.ToScreen(w + t, -t);
        var (x3, y3) = vp.ToScreen(w + t, h);
        var (x4, y4) = vp.ToScreen(w, h);
        var (x5, y5) = vp.ToScreen(w, 0);
        var (x6, y6) = vp.ToScreen(0, 0);
        var (x7, y7) = vp.ToScreen(0, h);

        path.MoveTo(x0, y0);
        path.LineTo(x1, y1);
        path.LineTo(x2, y2);
        path.LineTo(x3, y3);
        path.LineTo(x4, y4);
        path.LineTo(x5, y5);
        path.LineTo(x6, y6);
        path.LineTo(x7, y7);
        path.Close();

        return path;
    }

    /// <summary>
    /// 按规格配色：外径去重后从小到大排序，依次分配调色板序号，
    /// 于是同外径的电缆在图上同色，不同规格彼此可辨。
    /// </summary>
    private static Func<double, int> BuildColorIndex(IReadOnlyList<PlacedCable> cables)
    {
        var diameters = cables.Select(c => c.Diameter).Distinct().OrderBy(d => d).ToArray();
        var map = new Dictionary<double, int>(diameters.Length);
        for (int i = 0; i < diameters.Length; i++) map[diameters[i]] = i;
        return d => map.TryGetValue(d, out int i) ? i : 0;
    }

    private static void DrawCable(SKCanvas canvas, Viewport vp, PlacedCable cable, TrayRenderTheme theme, TrayRenderOptions options, int colorIndex)
    {
        var (cx, cy) = vp.ToScreen(cable.X, cable.Y);
        float r = (float)(cable.Radius * vp.PixelsPerMm);
        if (r < 0.4f) return;

        var color = theme.CableColor(colorIndex);

        using var fill = Fill(color);
        canvas.DrawCircle(cx, cy, r, fill);

        if (r > 2.5f)
        {
            using var stroke = Stroke(color.WithAlpha(90), Math.Min(1.2f, r * 0.08f));
            canvas.DrawCircle(cx, cy, r - 0.5f, stroke);
        }

        if (options.ShowCableLabels && r > 13f)
        {
            using var text = TextPaint(theme.Background, Math.Min(11f, r * 0.55f));
            var label = cable.Diameter.ToString("F0");
            canvas.DrawText(label, cx - text.MeasureText(label) / 2f, cy + text.TextSize / 3f, text);
        }
    }

    private static void DrawOverflow(SKCanvas canvas, Viewport vp, TrayScene scene)
    {
        var theme = scene.Theme;
        double h = scene.Tray.InnerHeight;
        double w = scene.Tray.InnerWidth;

        // 槽口高度线
        var (lx, ly) = vp.ToScreen(0, h);
        var (rx, _) = vp.ToScreen(w, h);
        using (var dash = SKPathEffect.CreateDash([5f, 4f], 0))
        using (var paint = Stroke(theme.Danger, 1.4f))
        {
            paint.PathEffect = dash;
            canvas.DrawLine(lx, ly, rx, ly, paint);
        }

        // 冒出槽口的电缆轮廓
        using var outline = Stroke(theme.Danger, 1.6f);
        foreach (var cable in scene.Result.Cables.Where(c => c.Top > h + 1e-6))
        {
            var (cx, cy) = vp.ToScreen(cable.X, cable.Y);
            float r = (float)(cable.Radius * vp.PixelsPerMm);
            canvas.DrawCircle(cx, cy, r, outline);
        }
    }

    // ── 尺寸标注 ──────────────────────────────────────────────────

    private static void DrawDimensions(SKCanvas canvas, Viewport vp, TrayScene scene)
    {
        var theme = scene.Theme;
        var tray = scene.Tray;
        var result = scene.Result;

        double w = tray.InnerWidth;
        double h = tray.InnerHeight;
        double t = tray.Thickness;

        using var line = Stroke(theme.DimLine, 1f);
        using var dashLine = Stroke(theme.DimLine, 1f);
        dashLine.PathEffect = SKPathEffect.CreateDash([4f, 3f], 0);
        using var label = TextPaint(theme.SubText, 11.5f);
        using var value = TextPaint(theme.Text, 12f);

        // 内宽（槽底下方）
        var (x0, yBase) = vp.ToScreen(0, -t);
        var (x1, _) = vp.ToScreen(w, -t);
        float dimY = yBase + 22f;
        canvas.DrawLine(x0, yBase + 2f, x0, dimY + 5f, line);
        canvas.DrawLine(x1, yBase + 2f, x1, dimY + 5f, line);
        canvas.DrawLine(x0, dimY, x1, dimY, line);
        DrawArrow(canvas, x0, dimY, -1, line, theme.DimLine);
        DrawArrow(canvas, x1, dimY, 1, line, theme.DimLine);
        DrawTextCentered(canvas, $"{w:F1}", (x0 + x1) / 2f, dimY - 6f, value);

        // 内高（槽体左侧）
        var (leftOuter, yTop) = vp.ToScreen(-t, h);
        var (_, yBottom) = vp.ToScreen(-t, 0);
        float dimX = leftOuter - 22f;
        canvas.DrawLine(leftOuter - 2f, yTop, dimX - 5f, yTop, line);
        canvas.DrawLine(leftOuter - 2f, yBottom, dimX - 5f, yBottom, line);
        canvas.DrawLine(dimX, yTop, dimX, yBottom, line);
        DrawTextRight(canvas, $"{h:F1}", dimX - 6f, (yTop + yBottom) / 2f + 4f, value);

        // 占用高度（槽体右侧）
        var (rightOuter, _) = vp.ToScreen(w + t, 0);
        var (_, yUsed) = vp.ToScreen(w + t, result.UsedHeight);
        float usedX = rightOuter + 24f;
        var usedColor = result.Fits ? theme.Success : theme.Danger;

        using var usedLine = Stroke(usedColor, 1.4f);
        canvas.DrawLine(rightOuter + 2f, yBottom, usedX + 5f, yBottom, usedLine);
        canvas.DrawLine(rightOuter + 2f, yUsed, usedX + 5f, yUsed, usedLine);
        canvas.DrawLine(usedX, yBottom, usedX, yUsed, usedLine);

        using var usedText = TextPaint(usedColor, 12f);
        canvas.DrawText($"{result.UsedHeight:F1}", usedX + 8f, (yBottom + yUsed) / 2f + 4f, usedText);

        // 剩余 / 超出
        if (result.Fits)
        {
            var (_, yTopInner) = vp.ToScreen(w + t, h);
            canvas.DrawLine(usedX, yUsed, usedX, yTopInner, dashLine);
            canvas.DrawLine(usedX, yTopInner, rightOuter + 2f, yTopInner, dashLine);
            using var restText = TextPaint(theme.SubText, 11f);
            canvas.DrawText($"余 {result.Remaining:F1}", usedX + 8f, (yUsed + yTopInner) / 2f + 4f, restText);
        }
        else
        {
            using var overText = TextPaint(theme.Danger, 11.5f);
            var (_, yTopInner) = vp.ToScreen(w + t, h);
            canvas.DrawLine(usedX, yUsed, usedX, yTopInner - 2f, usedLine);
            canvas.DrawText($"超 {result.Overflow:F1}", usedX + 8f, yTopInner - 6f, overText);
        }

        // 壁厚引线（左下角，太窄时省略）
        if (t * vp.PixelsPerMm > 2.5)
        {
            var (sx, sy) = vp.ToScreen(-t, -t);
            var (ex, ey) = vp.ToScreen(0, -t);
            using var thickText = TextPaint(theme.SubText, 10.5f);
            string text = $"t={t:F1}";
            float tx = sx - 4f;
            float ty = sy + 14f;
            canvas.DrawLine(sx, sy + 2f, tx, ty - 4f, dashLine);
            canvas.DrawText(text, tx - thickText.MeasureText(text), ty + 6f, thickText);
        }
    }

    private static void DrawArrow(SKCanvas canvas, float x, float y, int dir, SKPaint paint, SKColor color)
    {
        var old = paint.Style;
        paint.Style = SKPaintStyle.Fill;
        using var path = new SKPath();
        path.MoveTo(x, y);
        path.LineTo(x + dir * -5f, y - 3f);
        path.LineTo(x + dir * -5f, y + 3f);
        path.Close();
        canvas.DrawPath(path, paint);
        paint.Style = old;
    }

    // ── 信息块 ────────────────────────────────────────────────────

    private static void DrawInfoBlock(SKCanvas canvas, TrayScene scene)
    {
        var theme = scene.Theme;
        var metrics = scene.Metrics;
        var result = scene.Result;

        if (metrics is null) return;

        const float padX = 14f;
        const float padY = 12f;
        float width = 208f;

        var lines = new List<(string Text, float Size, SKColor Color, float Gap)>
        {
            ($"外 {scene.Tray.OuterWidth:F0}×{scene.Tray.OuterHeight:F0}×{scene.Tray.Thickness:F1}", 10.5f, theme.SubText, 8f),
            ("满槽率（面积法）", 10.5f, theme.SubText, 3f),
            ($"{metrics.AreaPercent:F1}%", 21f, theme.Text, 2f),
            ($"占用率 {metrics.LayoutPercent:F1}%", 12f, theme.Text, 3f),
            ($"{result.UsedHeight:F1} / {result.TrayHeight:F1} mm", 10.5f, theme.SubText, 10f)
        };

        string verdictText = metrics.Verdict switch
        {
            Verdict.Pass => "通过",
            Verdict.AreaExceeded => "面积超标",
            Verdict.LayoutOverflow => "装不下",
            Verdict.BothFailed => "两项均超标",
            _ => "—"
        };
        var verdictColor = metrics.Passed ? theme.Success : theme.Danger;

        // 先量出高度
        float contentHeight = padY * 2 + 22f;
        foreach (var l in lines)
        {
            using var probe = TextPaint(l.Color, l.Size);
            contentHeight += probe.FontMetrics.Descent - probe.FontMetrics.Ascent + l.Gap;
        }
        contentHeight += 8f;

        float x = scene.Canvas.Width - width - 12f;
        float y = 12f;
        var card = new SKRect(x, y, x + width, y + contentHeight);

        using (var cardFill = Fill(theme.CardFill))
        using (var cardStroke = Stroke(theme.CardBorder, 1f))
        {
            canvas.DrawRoundRect(card, 10f, 10f, cardFill);
            canvas.DrawRoundRect(card, 10f, 10f, cardStroke);
        }

        float cursor = y + padY;
        foreach (var l in lines)
        {
            using var paint = TextPaint(l.Color, l.Size);
            var fm = paint.FontMetrics;
            cursor += fm.Descent - fm.Ascent - 2f;
            canvas.DrawText(l.Text, x + padX, cursor, paint);
            cursor += l.Gap;
        }

        // 判定徽标
        float badgeY = card.Bottom - padY - 20f;
        using (var badge = TextPaint(verdictColor, 11f))
        {
            var textWidth = badge.MeasureText(verdictText);
            var badgeRect = new SKRect(x + padX, badgeY, x + padX + textWidth + 18f, badgeY + 20f);
            using var badgeFill = Fill(verdictColor.WithAlpha(28));
            canvas.DrawRoundRect(badgeRect, 6f, 6f, badgeFill);
            canvas.DrawText(verdictText, badgeRect.Left + 9f, badgeY + 14f, badge);
        }

        using (var meta = TextPaint(theme.SubText, 10.5f))
        {
            string metaText = $"{result.CableCount} 根 · 利用 {metrics.SpaceUtilization:F2}";
            canvas.DrawText(metaText, card.Right - padX - meta.MeasureText(metaText), badgeY + 14f, meta);
        }
    }

    private static void DrawCenterNote(SKCanvas canvas, TrayScene scene, string text)
    {
        using var paint = TextPaint(scene.Theme.SubText, 13f);
        float cx = scene.Canvas.Width / 2f;
        float cy = scene.Canvas.Height / 2f;
        canvas.DrawText(text, cx - paint.MeasureText(text) / 2f, cy, paint);
    }

    // ── 工具 ──────────────────────────────────────────────────────

    private static SKRect ModelRect(Viewport vp, double x, double y, double w, double h)
    {
        var (l, t) = vp.ToScreen(x, y + h);
        var (r, b) = vp.ToScreen(x + w, y);
        return new SKRect(l, t, r, b);
    }

    private static SKPaint Fill(SKColor color) => new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Fill,
        Color = color
    };

    private static SKPaint Stroke(SKColor color, float width) => new()
    {
        IsAntialias = true,
        Style = SKPaintStyle.Stroke,
        Color = color,
        StrokeWidth = width
    };

    private static SKPaint TextPaint(SKColor color, float size) => new()
    {
        IsAntialias = true,
        Color = color,
        TextSize = size,
        Typeface = size >= 18f ? Bold.Value : Regular.Value
    };

    private static void DrawTextCentered(SKCanvas canvas, string text, float cx, float y, SKPaint paint)
        => canvas.DrawText(text, cx - paint.MeasureText(text) / 2f, y, paint);

    private static void DrawTextRight(SKCanvas canvas, string text, float rx, float y, SKPaint paint)
        => canvas.DrawText(text, rx - paint.MeasureText(text), y, paint);
}
