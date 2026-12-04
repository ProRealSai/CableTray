namespace CableTray.Domain;

/// <summary>电缆库中的规格定义。</summary>
public sealed class CableSpec
{
    public int Id { get; set; }

    /// <summary>型号，如 YJV-0.6/1kV 4×50。唯一索引。</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>线缆类型：电缆 / 电线。库分两张表维护，靠这个字段区分。</summary>
    public CableKind Kind { get; set; } = CableKind.Cable;

    /// <summary>外径，mm。所有计算的基础。</summary>
    public double OuterDiameter { get; set; }

    /// <summary>标称截面，mm²，可空。</summary>
    public double? CrossSection { get; set; }

    /// <summary>芯数，可空。</summary>
    public int? CoreCount { get; set; }

    public string? VoltageLevel { get; set; }

    public string? Manufacturer { get; set; }

    /// <summary>数据来源：Builtin / User / Import。内置项只可停用不可删除。</summary>
    public string Source { get; set; } = CableSource.User;

    /// <summary>停用标记，停用后不出现在候选列表，但不影响历史计算。</summary>
    public bool IsDisabled { get; set; }

    public string? Remark { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

/// <summary>清单中的一行。外径取快照值，不随库变更。</summary>
public sealed class CableItem
{
    /// <summary>关联的库规格 Id，临时输入时为 null。</summary>
    public int? SpecId { get; set; }

    public string Model { get; set; } = string.Empty;

    /// <summary>线缆类型：电缆 / 电线。用户选择，用于筛选型号候选。</summary>
    public CableKind Kind { get; set; } = CableKind.Cable;

    /// <summary>
    /// 自定义项：型号不取自电缆库，芯数与线径由用户直接填。
    /// 存一个标记而不是给 <see cref="CableKind"/> 加第三个成员——
    /// 「电缆 / 电线」是物理分类，库、导入导出、报表都按它分组，
    /// 混进一个「自定义」会让所有按类型过滤的地方都要额外判断。
    /// </summary>
    public bool IsCustom { get; set; }

    /// <summary>总芯数，自定义或旧存档可为空。</summary>
    public int? CoreCount { get; set; }

    /// <summary>标称截面，mm²。</summary>
    public double? CrossSection { get; set; }

    /// <summary>外径快照，mm。</summary>
    public double OuterDiameter { get; set; }

    /// <summary>根数。</summary>
    public int Quantity { get; set; } = 1;

    /// <summary>清单顺序，决定同层内的排列先后。</summary>
    public int SortOrder { get; set; }

    public bool IsTemporary => SpecId is null;
}

/// <summary>
/// 线槽参数。用户填外宽、外高、壁厚，内尺寸由系统换算。
/// U 形槽：两侧壁各占一个壁厚，底板占一个壁厚。
/// </summary>
public sealed record TrayProfile(double OuterWidth, double OuterHeight, double Thickness = 1.5)
{
    /// <summary>内宽 = 外宽 − 2×壁厚。</summary>
    public double InnerWidth => OuterWidth - 2 * Thickness;

    /// <summary>内高 = 外高 − 壁厚（仅扣底板，顶部开口）。</summary>
    public double InnerHeight => OuterHeight - Thickness;

    public double InnerArea => Math.Max(0, InnerWidth) * Math.Max(0, InnerHeight);

    public bool IsValid => Thickness > 0 && InnerWidth > 0 && InnerHeight > 0;

    /// <summary>直接以内尺寸构造，用于按内尺寸设计的项目。</summary>
    public static TrayProfile FromInner(double innerWidth, double innerHeight, double thickness = 1.5)
        => new(innerWidth + 2 * thickness, innerHeight + thickness, thickness);

    public string ToDisplay() => $"内 {InnerWidth:F1}×{InnerHeight:F1}";
}

/// <summary>排列计算的输入。宽高一律取内尺寸。</summary>
public sealed record ArrangementInput(
    TrayProfile Tray,
    IReadOnlyList<CableItem> Items,
    double GapHorizontal = 0,
    double GapVertical = 0)
{
    public double Width => Tray.InnerWidth;
    public double Height => Tray.InnerHeight;

    public ArrangementInput(double outerWidth, double outerHeight, IReadOnlyList<CableItem> items,
        double gapHorizontal = 0, double gapVertical = 0, double thickness = 1.5)
        : this(new TrayProfile(outerWidth, outerHeight, thickness), items, gapHorizontal, gapVertical)
    {
    }
}
