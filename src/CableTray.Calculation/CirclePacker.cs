namespace CableTray.Calculation;

using CableTray.Domain;

/// <summary>
/// 底部缝隙填充，本工具唯一的排列算法。
/// 小电缆可嵌入相邻大电缆之间的凹槽，因此不产生整齐的"层"，而是取每根电缆的最低可行位置。
/// 这是圆填充的 bottom-left 启发式：在候选位置中选 y 最小且不重叠的那个。
/// </summary>
public static class CirclePacker
{
    private const double Epsilon = 1e-9;

    public static ArrangementResult Pack(ArrangementInput input)
    {
        double width = input.Width;
        double height = input.Height;
        double gap = Math.Max(0, input.GapHorizontal);

        // 大件先定位，小件才有机会填进尾部和凹槽；同外径按清单顺序，保证结果可复现
        var ordered = input.Items
            .OrderByDescending(i => i.OuterDiameter)
            .ThenBy(i => i.SortOrder)
            .ToList();

        if (width <= 0 || ordered.Count == 0)
            return new ArrangementResult(ArrangementMode.GapFill, width,
                Array.Empty<ArrangementLayer>(), Array.Empty<PlacedCable>(), 0, height, true, 0);

        var raw = new List<(double X, double Y, double D, int ItemIndex, string Model)>();
        var placedSoFar = new List<PlacedCable>();

        for (int itemIndex = 0; itemIndex < ordered.Count; itemIndex++)
        {
            var item = ordered[itemIndex];
            for (int k = 0; k < item.Quantity; k++)
            {
                var (x, y) = FindLowestPosition(placedSoFar, item.OuterDiameter, width, gap);
                var probe = new PlacedCable(x, y, item.OuterDiameter, -1, itemIndex, item.Model);
                placedSoFar.Add(probe);
                raw.Add((x, y, item.OuterDiameter, itemIndex, item.Model));
            }
        }

        // 铺排阶段按左对齐生长，结束时整体水平居中，兼顾施工顺序与视觉对称
        double minLeft = raw.Min(p => p.X - p.D / 2.0);
        double maxRight = raw.Max(p => p.X + p.D / 2.0);
        double shift = (width - (maxRight - minLeft)) / 2.0 - minLeft;

        if (Math.Abs(shift) > Epsilon)
        {
            for (int i = 0; i < raw.Count; i++)
                raw[i] = raw[i] with { X = raw[i].X + shift };
        }

        // 按底边聚类成视觉上的"簇"，仅用于分层标注与统计。
        // 注意：簇之间在竖直方向上可能重叠，这不是真实铺层，不能与行式层数比较，
        // 图上标注只在簇内根数 ≥ 2 时才显示层号。
        var layerOf = new int[raw.Count];
        var layerBottoms = new List<double>();
        var order = Enumerable.Range(0, raw.Count)
            .OrderBy(i => raw[i].Y - raw[i].D / 2.0)
            .ThenBy(i => raw[i].X)
            .ToArray();

        int currentLayer = -1;
        double anchor = double.NaN;

        foreach (int i in order)
        {
            double bottom = raw[i].Y - raw[i].D / 2.0;
            if (currentLayer < 0 || Math.Abs(bottom - anchor) > 0.5)
            {
                currentLayer = layerBottoms.Count;
                layerBottoms.Add(bottom);
                anchor = bottom;
            }
            layerOf[i] = currentLayer;
        }

        var cables = new List<PlacedCable>(raw.Count);
        for (int i = 0; i < raw.Count; i++)
        {
            cables.Add(new PlacedCable(raw[i].X, raw[i].Y, raw[i].D, layerOf[i],
                raw[i].ItemIndex, raw[i].Model));
        }

        var layers = Enumerable.Range(0, layerBottoms.Count).Select(li =>
        {
            var members = cables.Where(c => c.LayerIndex == li).ToList();
            double bottom = layerBottoms[li];
            double top = members.Count == 0 ? bottom : members.Max(c => c.Top);
            return new ArrangementLayer(li, bottom, top - bottom, members);
        }).ToList();

        double usedHeight = cables.Count == 0 ? 0 : cables.Max(c => c.Top);
        double overflow = Math.Max(0, usedHeight - height);

        return new ArrangementResult(
            Mode: ArrangementMode.GapFill,
            TrayWidth: width,
            Layers: layers,
            Cables: cables,
            UsedHeight: usedHeight,
            TrayHeight: height,
            Fits: usedHeight <= height + Epsilon,
            Overflow: overflow)
        {
            VoidArea = width * usedHeight - cables.Sum(c => Math.PI * c.Radius * c.Radius)
        };
    }

    /// <summary>在候选位置里挑 y 最小的落点。</summary>
    private static (double X, double Y) FindLowestPosition(
        List<PlacedCable> placed, double diameter, double width, double gap)
    {
        double r = diameter / 2.0;

        if (placed.Count == 0) return (r, r);
        if (diameter > width) return (width / 2.0, r);

        var candidates = new List<double>(placed.Count * 2 + 8) { r, width - r };

        foreach (var c in placed)
        {
            double reach = c.Radius + r + gap;
            candidates.Add(c.X - reach);
            candidates.Add(c.X + reach);
        }

        // 关键：加入两两相切的交点横坐标，否则找不到凹槽最低点
        for (int i = 0; i < placed.Count; i++)
        {
            for (int j = i + 1; j < placed.Count; j++)
            {
                double? tx = TangentX(placed[i], placed[j], r, gap);
                if (tx.HasValue) candidates.Add(tx.Value);
            }
        }

        double minX = r;
        double maxX = width - r;
        double bestX = width / 2.0;
        double bestY = double.MaxValue;

        foreach (double candidate in candidates)
        {
            if (candidate < minX - Epsilon || candidate > maxX + Epsilon) continue;

            double x = Math.Clamp(candidate, minX, maxX);
            double y = LowestY(placed, x, r, gap);

            if (y < bestY - 1e-9)
            {
                bestY = y;
                bestX = x;
            }
        }

        return (bestX, bestY == double.MaxValue ? r : bestY);
    }

    /// <summary>给定横坐标，求不与任何已放电缆重叠的最低圆心高度。</summary>
    private static double LowestY(List<PlacedCable> placed, double x, double r, double gap)
    {
        double y = r;

        foreach (var c in placed)
        {
            double reach = c.Radius + r + gap;
            double dx = Math.Abs(x - c.X);
            if (dx >= reach) continue;

            double lifted = c.Y + Math.Sqrt(reach * reach - dx * dx);
            if (lifted > y) y = lifted;
        }

        return y;
    }

    /// <summary>求与两个已放圆同时相切的第三个圆的横坐标，取上方解。</summary>
    private static double? TangentX(PlacedCable c1, PlacedCable c2, double r, double gap)
    {
        double r1 = c1.Radius + r + gap;
        double r2 = c2.Radius + r + gap;

        double dx = c2.X - c1.X;
        double dy = c2.Y - c1.Y;
        double d = Math.Sqrt(dx * dx + dy * dy);

        if (d < 1e-9) return null;
        if (d > r1 + r2 - 1e-9) return null;
        if (d < Math.Abs(r1 - r2) + 1e-9) return null;

        double a = (r1 * r1 - r2 * r2 + d * d) / (2 * d);
        double h2 = r1 * r1 - a * a;
        if (h2 < 0) return null;

        double h = Math.Sqrt(h2);
        double px = c1.X + a * dx / d;
        double py = c1.Y + a * dy / d;

        double xA = px + h * dy / d;
        double yA = py - h * dx / d;
        double xB = px - h * dy / d;
        double yB = py + h * dx / d;

        return yA >= yB ? xA : xB;
    }
}
