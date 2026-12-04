using System.Windows;
using System.Windows.Input;
using CableTray.Domain;
using CableTray.Rendering;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;

namespace CableTray.App.Controls;

/// <summary>
/// 排列图宿主控件。只负责三件事：把依赖属性转成 <see cref="TrayScene"/>、
/// 把物理像素换算成 DIP、处理缩放平移。绘制逻辑全在 <see cref="TrayLayoutRenderer"/>。
/// </summary>
public sealed class TrayLayoutView : SKElement
{
    private const double MinZoom = 0.4;
    private const double MaxZoom = 8.0;

    private double _zoom = 1.0;
    private double _panX;
    private double _panY;
    private Point _dragOrigin;
    private bool _dragging;

    public static readonly DependencyProperty TrayProperty = DependencyProperty.Register(
        nameof(Tray), typeof(TrayProfile), typeof(TrayLayoutView),
        new FrameworkPropertyMetadata(null, OnSceneChanged));

    public static readonly DependencyProperty ResultProperty = DependencyProperty.Register(
        nameof(Result), typeof(ArrangementResult), typeof(TrayLayoutView),
        new FrameworkPropertyMetadata(null, OnSceneChanged));

    public static readonly DependencyProperty MetricsProperty = DependencyProperty.Register(
        nameof(Metrics), typeof(FillMetrics), typeof(TrayLayoutView),
        new FrameworkPropertyMetadata(null, OnSceneChanged));

    public static readonly DependencyProperty ThemeProperty = DependencyProperty.Register(
        nameof(Theme), typeof(TrayRenderTheme), typeof(TrayLayoutView),
        new FrameworkPropertyMetadata(TrayRenderTheme.Light, OnSceneChanged));

    public static readonly DependencyProperty ShowDimensionsProperty = DependencyProperty.Register(
        nameof(ShowDimensions), typeof(bool), typeof(TrayLayoutView),
        new FrameworkPropertyMetadata(true, OnSceneChanged));

    public TrayProfile? Tray
    {
        get => (TrayProfile?)GetValue(TrayProperty);
        set => SetValue(TrayProperty, value);
    }

    public ArrangementResult? Result
    {
        get => (ArrangementResult?)GetValue(ResultProperty);
        set => SetValue(ResultProperty, value);
    }

    public FillMetrics? Metrics
    {
        get => (FillMetrics?)GetValue(MetricsProperty);
        set => SetValue(MetricsProperty, value);
    }

    public TrayRenderTheme Theme
    {
        get => (TrayRenderTheme)GetValue(ThemeProperty);
        set => SetValue(ThemeProperty, value);
    }

    public bool ShowDimensions
    {
        get => (bool)GetValue(ShowDimensionsProperty);
        set => SetValue(ShowDimensionsProperty, value);
    }

    public TrayLayoutView()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    private static void OnSceneChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TrayLayoutView)d).InvalidateVisual();

    // ── 缩放平移 ──────────────────────────────────────────────────

    public void ResetView()
    {
        _zoom = 1.0;
        _panX = 0;
        _panY = 0;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Tray is null) return;

        var cursor = e.GetPosition(this);
        double factor = e.Delta > 0 ? 1.12 : 1 / 1.12;
        double target = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        if (Math.Abs(target - _zoom) < 1e-9) return;

        // 保持光标下的模型点不动
        _panX = cursor.X - (cursor.X - _panX) * (target / _zoom);
        _panY = cursor.Y - (cursor.Y - _panY) * (target / _zoom);
        _zoom = target;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);

        if (e.ClickCount == 2)
        {
            ResetView();
            return;
        }

        _dragOrigin = e.GetPosition(this);
        _dragging = true;
        CaptureMouse();
        Cursor = Cursors.SizeAll;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;

        var current = e.GetPosition(this);
        _panX += current.X - _dragOrigin.X;
        _panY += current.Y - _dragOrigin.Y;
        _dragOrigin = current;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _dragging = false;
        ReleaseMouseCapture();
        Cursor = Cursors.Arrow;
    }

    // ── 绘制 ──────────────────────────────────────────────────────

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);

        var canvas = e.Surface.Canvas;
        canvas.Clear(Theme.Background);

        if (Tray is null || Result is null || ActualWidth <= 0 || ActualHeight <= 0) return;

        // 按 DPI 缩放绘制，几何按 DIP 计算、物理像素出图，这样文字不会糊也不会变小
        double density = e.Info.Width / ActualWidth;
        if (density <= 0) density = 1;

        canvas.Save();
        canvas.Scale((float)density);

        var dipCanvas = new SKSize((float)ActualWidth, (float)ActualHeight);
        var area = new SKRect(0, 0, dipCanvas.Width, dipCanvas.Height);

        var options = new TrayRenderOptions
        {
            ShowDimensions = ShowDimensions,
            ShowInfoBlock = Metrics is not null,
            ShowCableLabels = Result.CableCount <= 40
        };

        var viewport = TrayLayoutRenderer.Fit(Tray, area, options);
        if (viewport.IsValid && (_zoom != 1.0 || _panX != 0 || _panY != 0))
        {
            viewport = viewport
                .ZoomAt(_zoom, dipCanvas.Width / 2.0, dipCanvas.Height / 2.0)
                .PanBy(_panX, _panY);
        }

        TrayLayoutRenderer.Draw(canvas, new TrayScene
        {
            Tray = Tray,
            Result = Result,
            Metrics = Metrics,
            Viewport = viewport,
            Canvas = dipCanvas,
            Options = options,
            Theme = Theme
        });

        canvas.Restore();
    }
}
