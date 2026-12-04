namespace CableTray.Domain.Sizing;

/// <summary>导体类别，决定单线芯直径怎么算。</summary>
public enum ConductorClass
{
    /// <summary>第 1、2 种铜导体（实心或紧压绞合）。按 GB/T 12706.1 附录 A 的假定直径取 1.13√S。</summary>
    Compact = 0,

    /// <summary>第 5 种软导体。绞合外径比紧压导体大，按根数×单丝直径逐根累加再计绞入系数。</summary>
    Flexible = 1,

    /// <summary>无护套的单芯布电线，绝缘线芯直径就是成品外径。</summary>
    Solid = 2
}

/// <summary>阶梯表的一档：自变量不超过 <paramref name="UpTo"/> 时取 <paramref name="Value"/>。</summary>
public readonly record struct Step(double UpTo, double Value);

public static class StepTable
{
    /// <summary>按上界查找；超过最后一档时取最后一档的值（表尾是开区间）。</summary>
    public static double Lookup(this IReadOnlyList<Step> table, double x)
    {
        for (int i = 0; i < table.Count; i++)
        {
            if (x <= table[i].UpTo) return table[i].Value;
        }

        return table.Count == 0 ? 0 : table[^1].Value;
    }
}

/// <summary>
/// 一个电缆族的全部结构参数。族是「同一型号前缀 + 同一结构体系」，
/// 后面所有规格都由这些参数算出来，不再逐条抄样本。
/// </summary>
public sealed record CableFamilySpec
{
    /// <summary>型号前缀，如 YJV、RVVP。生成型号时直接拼在前面。</summary>
    public required string Name { get; init; }

    public required CableKind Kind { get; init; }

    /// <summary>执行的产品标准，写进备注方便核对。</summary>
    public required string Standard { get; init; }

    public ConductorClass Conductor { get; init; } = ConductorClass.Compact;

    /// <summary>
    /// 软导体外径修正系数。VVR 的软导体外面还绕了一层包带，样本给的导体直径
    /// 比按根数算出来的绞合外径大 18%，不修正整条链都会偏细。
    /// </summary>
    public double ConductorFactor { get; init; } = 1.0;

    /// <summary>绝缘标称厚度表：按标称截面查。</summary>
    public required IReadOnlyList<Step> Insulation { get; init; }

    /// <summary>
    /// 结构附加量（mm，直接计入成品直径）。内衬层、填充绳、编织屏蔽这些层没有
    /// 单独的「标称厚度」可言，但确实撑大了外径，所以按整层折算成一个直径增量。
    /// </summary>
    public double Allowance { get; init; }

    /// <summary>成缆系数表：按线芯根数查，乘绝缘线芯直径得到缆芯直径。单芯族留空。</summary>
    public IReadOnlyList<Step> Layup { get; init; } = [];

    /// <summary>护套标称厚度表。按缆芯直径查，单芯与多芯分开（多芯更厚）。</summary>
    public IReadOnlyList<Step> SheathMulti { get; init; } = [];

    /// <inheritdoc cref="SheathMulti"/>
    public IReadOnlyList<Step> SheathSingle { get; init; } = [];

    /// <summary>是否带护套。布电线没有护套，绝缘层外面就是空气。</summary>
    public bool HasSheath { get; init; } = true;

    /// <summary>
    /// 对绞结构：型号写成 n×2×S，<see cref="CoreCounts"/> 里的数字是「对数」而不是芯数。
    /// </summary>
    public bool PairCable { get; init; }

    /// <summary>是否生成 3+1 / 3+2 / 4+1 复合芯规格。</summary>
    public bool PowerComposite { get; init; }

    /// <summary>等芯规格的芯数集合。</summary>
    public IReadOnlyList<int> CoreCounts { get; init; } = [];

    /// <summary>截面集合（mm²），按升序。</summary>
    public IReadOnlyList<double> Sections { get; init; } = [];

    /// <summary>1 芯可用截面；为空表示与 <see cref="Sections"/> 相同。</summary>
    public IReadOnlyList<double> SingleSections { get; init; } = [];

    /// <summary>多芯族允许的最大芯数对应的截面（大芯数只做小截面），按「芯数→截面上限」给。</summary>
    public IReadOnlyList<Step> SectionLimitByCores { get; init; } = [];
}

/// <summary>解析出来的一个具体型号的结构：族 + 主芯数 + 截面 + 中性芯。</summary>
public readonly record struct CableSizeRequest(
    CableFamilySpec Family,
    int Cores,
    double Section,
    int NeutralCores,
    double NeutralSection)
{
    /// <summary>总根数，复合芯算上中性芯。</summary>
    public int TotalCores => Cores + NeutralCores;
}
