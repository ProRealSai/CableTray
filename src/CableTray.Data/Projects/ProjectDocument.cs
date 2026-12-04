namespace CableTray.Data.Projects;

using CableTray.Domain;

/// <summary>
/// 工程存档。纯 JSON，一行一个字段，便于用 Git 做版本比较，
/// 也便于甲方直接打开看参数。只存输入，不存计算结果——
/// 算法改进后重新打开能立刻得到新结果，不会拿到一份过期快照。
/// </summary>
public sealed class ProjectDocument
{
    /// <summary>当前格式版本。读到更高版本时拒绝打开，避免静默丢字段。</summary>
    public const int CurrentVersion = 2;

    public int FormatVersion { get; set; } = CurrentVersion;

    public string Name { get; set; } = "未命名工程";

    /// <summary>工程编号 / 图号，可空。</summary>
    public string? Code { get; set; }

    public string? Designer { get; set; }

    public string? Note { get; set; }

    public DateTime SavedAt { get; set; } = DateTime.Now;

    public double OuterWidth { get; set; } = 200;

    public double OuterHeight { get; set; } = 70;

    public double Thickness { get; set; } = 1.5;

    /// <summary>允许满槽率，百分比。</summary>
    public double LimitPercent { get; set; } = 40;

    public List<ProjectCableLine> Cables { get; set; } = [];

    public TrayProfile ToTray() => new(OuterWidth, OuterHeight, Thickness);

    public IReadOnlyList<CableItem> ToItems() =>
        Cables.Select((c, i) => c.ToItem(i)).ToList();

    /// <summary>从当前界面状态生成存档。</summary>
    public static ProjectDocument Create(
        TrayProfile tray,
        double limitPercent,
        IEnumerable<CableItem> items,
        string name = "未命名工程",
        string? code = null,
        string? designer = null,
        string? note = null) => new()
    {
        Name = name,
        Code = code,
        Designer = designer,
        Note = note,
        SavedAt = DateTime.Now,
        OuterWidth = tray.OuterWidth,
        OuterHeight = tray.OuterHeight,
        Thickness = tray.Thickness,
        LimitPercent = limitPercent,
        Cables = items.Select(ProjectCableLine.From).ToList()
    };
}

/// <summary>存档中的一行线缆。外径按存档值固定，不随电缆库变更。</summary>
public sealed class ProjectCableLine
{
    public string Model { get; set; } = string.Empty;

    public CableKind Kind { get; set; } = CableKind.Cable;

    /// <summary>自定义行：型号与线径不来自电缆库。v1 存档没有这一项，读出来是 false。</summary>
    public bool IsCustom { get; set; }

    /// <summary>总芯数。v1 存档为空，打开时按型号反推。</summary>
    public int? CoreCount { get; set; }

    /// <summary>标称截面，mm²。v1 存档为空，打开时按型号反推。</summary>
    public double? CrossSection { get; set; }

    public double OuterDiameter { get; set; }

    public int Quantity { get; set; } = 1;

    public CableItem ToItem(int sortOrder) => new()
    {
        Model = Model,
        Kind = Kind,
        IsCustom = IsCustom,
        CoreCount = CoreCount,
        CrossSection = CrossSection,
        OuterDiameter = OuterDiameter,
        Quantity = Quantity,
        SortOrder = sortOrder
    };

    public static ProjectCableLine From(CableItem item) => new()
    {
        Model = item.Model,
        Kind = item.Kind,
        IsCustom = item.IsCustom,
        CoreCount = item.CoreCount,
        CrossSection = item.CrossSection,
        OuterDiameter = item.OuterDiameter,
        Quantity = item.Quantity
    };
}
