namespace CableTray.Domain;

/// <summary>
/// 线缆类型。用户明确选择，只分电缆与电线，
/// 用作型号候选列表的筛选条件（电缆：多芯护套；电线：单芯布电线）。
/// </summary>
public enum CableKind
{
    /// <summary>电缆：YJV、VV、KVV、RVV、弱电线缆等。</summary>
    Cable = 0,

    /// <summary>电线：BV、BVR、BVY、RV、RVS 等单芯布电线。</summary>
    Wire = 1
}

/// <summary>排列模式。从槽底起算，y 轴向上。</summary>
public enum ArrangementMode
{
    /// <summary>缝隙填充：圆相切嵌套，小电缆嵌入大电缆之间的凹槽，取最低可行位置。</summary>
    GapFill = 0
}

/// <summary>判定结论。</summary>
public enum Verdict
{
    Pass = 0,

    /// <summary>面积合规但实排装不下。</summary>
    LayoutOverflow = 1,

    /// <summary>面积超标。</summary>
    AreaExceeded = 2,

    /// <summary>两项均不满足。</summary>
    BothFailed = 3
}

public static class DisplayExtensions
{
    public static string ToDisplayName(this CableKind kind) => kind switch
    {
        CableKind.Cable => "电缆",
        CableKind.Wire => "电线",
        _ => "电缆"
    };

    public static string ToDisplayName(this ArrangementMode mode) => mode switch
    {
        ArrangementMode.GapFill => "缝隙填充",
        _ => mode.ToString()
    };

    public static string ToDisplayName(this Verdict verdict) => verdict switch
    {
        Verdict.Pass => "通过",
        Verdict.AreaExceeded => "面积超标",
        Verdict.LayoutOverflow => "装不下",
        Verdict.BothFailed => "两项均超标",
        _ => "—"
    };
}
