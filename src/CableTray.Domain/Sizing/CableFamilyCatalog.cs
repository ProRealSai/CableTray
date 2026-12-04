namespace CableTray.Domain.Sizing;

/// <summary>
/// 内置的九个电缆族。每个族的结构参数（绝缘厚度、成缆系数、护套厚度）都来自国标表格，
/// 外径由这些参数算出来，而不是逐条抄厂家样本——样本只用来校核算法。
/// </summary>
public static class CableFamilyCatalog
{
    /// <summary>按型号前缀定位族。前缀长的排前面，RVVSP 要早于 RVV、BVR 要早于 BV。</summary>
    private static readonly string[] Order =
        ["RVVSP", "RVVP", "RVV", "BVR", "BV", "RV", "YJV", "VVR", "VV"];

    private static IReadOnlyList<CableFamilySpec>? _cache;

    /// <summary>
    /// 九个族。用惰性属性而不是静态字段：族定义引用了下面那些厚度表，
    /// 静态字段按文本顺序初始化，写成字段的话这里会读到还没赋值的 null 表。
    /// </summary>
    public static IReadOnlyList<CableFamilySpec> All =>
        _cache ??= [Rvvsp(), Rvvp(), Rvv(), Bvr(), Bv(), Rv(), Yjv(), Vvr(), Vv()];

    public static CableFamilySpec? Find(string family) =>
        All.FirstOrDefault(f => string.Equals(f.Name, family, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 从型号里认出族。只在已知族里找，认不出就返回 null——
    /// 认不出时不要猜，让调用方退回用户输入的外径。
    /// </summary>
    public static CableFamilySpec? MatchModel(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;

        string head = model.Trim().ToUpperInvariant();
        foreach (string name in Order)
        {
            if (head.StartsWith(name, StringComparison.Ordinal) &&
                (head.Length == name.Length || !char.IsAsciiLetter(head[name.Length])))
            {
                return Find(name);
            }
        }

        return null;
    }

    // ── 0.6/1 kV 挤包绝缘电力电缆 ─────────────────────────────────────────

    /// <summary>GB/T 12706.1 表 2，交联聚乙烯绝缘（XLPE）。</summary>
    private static readonly IReadOnlyList<Step> XlpeInsulation =
    [
        new(1.5, 0.7), new(6, 0.7), new(16, 0.7), new(35, 0.9), new(50, 1.0),
        new(95, 1.1), new(120, 1.2), new(150, 1.4), new(185, 1.6), new(240, 1.7),
        new(300, 1.8), new(400, 2.0), new(500, 2.2), new(630, 2.4)
    ];

    /// <summary>GB/T 12706.1 表 2，聚氯乙烯绝缘（PVC）。同一截面比 XLPE 厚一档。</summary>
    private static readonly IReadOnlyList<Step> PvcPowerInsulation =
    [
        new(1.5, 0.8), new(2.5, 0.8), new(4, 1.0), new(6, 1.0), new(16, 1.0),
        new(25, 1.2), new(35, 1.2), new(50, 1.4), new(70, 1.4), new(95, 1.6),
        new(120, 1.6), new(150, 1.8), new(185, 2.0), new(240, 2.2), new(300, 2.4),
        new(400, 2.6), new(500, 2.8), new(630, 2.8)
    ];

    /// <summary>1~5 芯的成缆系数：等径圆最密排列的外接圆直径与单圆直径之比。</summary>
    private static readonly IReadOnlyList<Step> PowerLayup =
    [
        new(1, 1.00), new(2, 2.05), new(3, 2.21), new(4, 2.47), new(5, 2.75)
    ];

    /// <summary>GB/T 12706.1 表 4，非铠装电缆护套厚度（多芯）。</summary>
    private static readonly IReadOnlyList<Step> PowerSheathMulti =
    [
        new(27, 1.8), new(34, 2.0), new(40, 2.1), new(46, 2.4), new(52, 2.7),
        new(58, 2.9), new(65, 3.0), new(75, 3.2), new(999, 3.6)
    ];

    /// <summary>单芯电缆护套更薄，GB/T 12706.1 表 4 单列一档。</summary>
    private static readonly IReadOnlyList<Step> PowerSheathSingle =
    [
        new(13, 1.4), new(18, 1.6), new(23, 1.7), new(26.5, 1.8), new(30, 1.9),
        new(33, 2.0), new(36, 2.1), new(40, 2.2), new(999, 2.5)
    ];

    private static readonly double[] PowerSections =
        [1.5, 2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150, 185, 240, 300, 400];

    private static readonly double[] PowerSingleSections =
        [1.5, 2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150, 185, 240, 300, 400, 500, 630];

    private static CableFamilySpec Yjv() => new()
    {
        Name = "YJV",
        Kind = CableKind.Cable,
        Standard = "GB/T 12706.1",
        PowerComposite = true,
        Conductor = ConductorClass.Compact,
        Insulation = XlpeInsulation,
        Allowance = 1.0,                      // 内衬层 2×0.5
        Layup = PowerLayup,
        SheathMulti = PowerSheathMulti,
        SheathSingle = PowerSheathSingle,
        CoreCounts = [1, 2, 3, 4, 5],
        Sections = PowerSections,
        SingleSections = PowerSingleSections,
        SectionLimitByCores = [new(5, 400)]
    };

    private static CableFamilySpec Vv() => new()
    {
        Name = "VV",
        Kind = CableKind.Cable,
        Standard = "GB/T 12706.1",
        PowerComposite = true,
        Conductor = ConductorClass.Compact,
        Insulation = PvcPowerInsulation,
        Allowance = 1.0,
        Layup = PowerLayup,
        SheathMulti = PowerSheathMulti,
        SheathSingle = PowerSheathSingle,
        CoreCounts = [1, 2, 3, 4, 5],
        Sections = PowerSections,
        SingleSections = PowerSingleSections,
        SectionLimitByCores = [new(5, 400)]
    };

    private static CableFamilySpec Vvr() => new()
    {
        Name = "VVR",
        Kind = CableKind.Cable,
        Standard = "GB/T 12706.1",
        PowerComposite = true,
        // 软导体按紧压导体外径乘 1.14 更贴样本：按根数表算，400 mm² 会细掉 5 mm
        Conductor = ConductorClass.Compact,
        ConductorFactor = 1.12,
        Insulation = PvcPowerInsulation,
        Allowance = 1.0,
        Layup = PowerLayup,
        SheathMulti = PowerSheathMulti,
        SheathSingle = PowerSheathSingle,
        CoreCounts = [1, 2, 3, 4, 5],
        Sections = PowerSections,
        SingleSections = PowerSingleSections,
        SectionLimitByCores = [new(5, 400)]
    };

    // ── 450/750 V 及以下软电缆、软线（GB/T 5023.5、JB/T 8734.5）──────────

    /// <summary>GB/T 5023.5 表 1，RVV 300/500 V 的绝缘厚度。</summary>
    private static readonly IReadOnlyList<Step> RvvInsulation =
    [
        new(0.5, 0.5), new(0.75, 0.6), new(1.0, 0.6), new(1.5, 0.7),
        new(2.5, 0.8), new(4, 0.8), new(6, 0.8)
    ];

    /// <summary>JB/T 8734.5 屏蔽软电缆的绝缘比 RVV 薄一档。</summary>
    private static readonly IReadOnlyList<Step> ShieldedInsulation =
    [
        new(0.3, 0.5), new(0.4, 0.5), new(0.5, 0.5), new(0.75, 0.5),
        new(1.0, 0.6), new(1.5, 0.6), new(2.5, 0.7), new(4, 0.8), new(6, 0.8)
    ];

    /// <summary>
    /// 软电缆成缆系数。软导体可以压缩变形，实际成缆比等径圆最密排列更紧，
    /// 所以不能直接用几何系数：这些值由起帆样本的缆芯外径反解中位数得到，
    /// 大芯数（15 芯以上）偏离几何值最多。
    /// </summary>
    private static readonly IReadOnlyList<Step> RvvLayup =
    [
        new(2, 2.00), new(3, 2.17), new(4, 2.47), new(5, 2.76), new(6, 3.08),
        new(7, 3.08), new(8, 3.53), new(9, 3.62), new(10, 4.10), new(11, 4.15),
        new(12, 4.24), new(13, 4.45), new(14, 4.60), new(15, 4.84), new(16, 4.84),
        new(17, 5.00), new(18, 5.10), new(19, 5.18), new(20, 5.52), new(21, 5.60),
        new(22, 5.80), new(23, 6.00), new(24, 6.23), new(25, 6.23), new(26, 6.30),
        new(30, 6.68), new(37, 7.31), new(40, 7.65), new(41, 8.04), new(999, 8.04)
    ];

    /// <summary>RVVP 的成缆系数，比 RVV 再松一点（多了一层编织屏蔽，绞合不易收紧）。</summary>
    private static readonly IReadOnlyList<Step> RvvpLayup =
    [
        new(2, 2.09), new(3, 2.26), new(4, 2.55), new(5, 2.85), new(6, 3.15),
        new(7, 3.15), new(8, 3.65), new(9, 4.04), new(10, 4.33), new(11, 4.40),
        new(12, 4.50), new(13, 4.60), new(14, 4.79), new(15, 4.90), new(16, 5.08),
        new(17, 5.30), new(18, 5.50), new(19, 5.71), new(20, 5.76), new(21, 5.90),
        new(22, 6.10), new(23, 6.30), new(24, 6.47), new(26, 6.47), new(999, 6.47)
    ];

    /// <summary>RVVSP 每对线芯绞合成一个「对」之后的成缆系数，自变量是对数。</summary>
    private static readonly IReadOnlyList<Step> PairLayup =
    [
        new(1, 2.02), new(2, 3.45), new(3, 3.90), new(4, 4.24),
        new(5, 4.56), new(6, 4.96), new(999, 4.96)
    ];

    private static readonly IReadOnlyList<Step> RvvSheath =
    [
        new(5.0, 0.6), new(6.4, 0.8), new(7.1, 0.9), new(8.1, 1.0), new(9.0, 1.1),
        new(10.5, 1.2), new(13, 1.2), new(16, 1.4), new(999, 1.4)
    ];

    private static readonly IReadOnlyList<Step> RvvpSheath =
    [
        new(5.5, 0.6), new(7.5, 0.8), new(9.5, 1.0), new(12, 1.1), new(14, 1.2),
        new(17, 1.4), new(999, 1.4)
    ];

    private static readonly IReadOnlyList<Step> PairSheath =
    [
        new(6.0, 0.8), new(7.0, 0.9), new(8.0, 1.0), new(9.0, 1.1), new(10.5, 1.2),
        new(13, 1.3), new(15, 1.4), new(19, 1.5), new(22, 1.7), new(25, 2.0),
        new(30, 2.2), new(999, 2.2)
    ];

    private static CableFamilySpec Rvv() => new()
    {
        Name = "RVV",
        Kind = CableKind.Cable,
        Standard = "GB/T 5023.5",
        Conductor = ConductorClass.Flexible,
        Insulation = RvvInsulation,
        Allowance = 0.6,                       // 填充 + 包带
        Layup = RvvLayup,
        SheathMulti = RvvSheath,
        SheathSingle = RvvSheath,
        CoreCounts = [2, 3, 4, 5, 6, 7, 8, 10, 12, 16, 19, 24],
        Sections = [0.5, 0.75, 1.0, 1.5, 2.5, 4, 6],
        // 大芯数只做到小截面：24 芯 6 mm² 的软电缆实际不做
        SectionLimitByCores = [new(5, 6), new(8, 2.5), new(12, 1.5), new(999, 1.0)]
    };

    private static CableFamilySpec Rvvp() => new()
    {
        Name = "RVVP",
        Kind = CableKind.Cable,
        Standard = "JB/T 8734.5",
        Conductor = ConductorClass.Flexible,
        Insulation = ShieldedInsulation,
        Allowance = 1.2,                       // 填充 0.6 + 编织屏蔽 2×0.15
        Layup = RvvpLayup,
        SheathMulti = RvvpSheath,
        SheathSingle = RvvpSheath,
        CoreCounts = [2, 3, 4, 5, 6, 7, 8, 10, 12, 16, 19, 24, 26],
        Sections = [0.3, 0.4, 0.5, 0.75, 1.0, 1.5, 2.5, 4],
        SectionLimitByCores = [new(5, 4), new(8, 1.5), new(12, 1.0), new(999, 1.0)]
    };

    private static CableFamilySpec Rvvsp() => new()
    {
        Name = "RVVSP",
        Kind = CableKind.Cable,
        Standard = "JB/T 8734.5",
        Conductor = ConductorClass.Flexible,
        PairCable = true,
        Insulation = ShieldedInsulation,
        Allowance = 0.9,                       // 填充 0.5 + 分屏蔽 + 总屏蔽
        Layup = PairLayup,
        SheathMulti = PairSheath,
        SheathSingle = PairSheath,
        // 这里的「芯数」是对数：RVVSP-2×2×0.75 是 2 对、每对 2 芯
        CoreCounts = [1, 2, 3, 4, 5, 6],
        Sections = [0.3, 0.4, 0.5, 0.75, 1.0, 1.5, 2.5],
        SectionLimitByCores = [new(6, 2.5)]
    };

    // ── 450/750 V 单芯布电线（GB/T 5023.3）────────────────────────────────

    private static readonly IReadOnlyList<Step> WireInsulation =
    [
        new(1.5, 0.7), new(2.5, 0.8), new(4, 0.8), new(6, 0.8), new(10, 1.0),
        new(16, 1.0), new(25, 1.2), new(35, 1.2), new(50, 1.4), new(70, 1.4),
        new(95, 1.6), new(120, 1.6), new(150, 1.8), new(185, 2.0), new(240, 2.2)
    ];

    private static CableFamilySpec Bv() => new()
    {
        Name = "BV",
        Kind = CableKind.Wire,
        Standard = "GB/T 5023.3",
        Allowance = 0.3,
        Conductor = ConductorClass.Solid,
        Insulation = WireInsulation,
        HasSheath = false,
        CoreCounts = [1],
        Sections = [1.5, 2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150, 185, 240],
        SingleSections = [1.5, 2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150, 185, 240]
    };

    private static CableFamilySpec Bvr() => new()
    {
        Name = "BVR",
        Kind = CableKind.Wire,
        Standard = "GB/T 5023.3",
        Allowance = 0.3,
        Conductor = ConductorClass.Flexible,
        Insulation = WireInsulation,
        HasSheath = false,
        CoreCounts = [1],
        Sections = [2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150, 185, 240],
        SingleSections = [2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150, 185, 240]
    };

    private static CableFamilySpec Rv() => new()
    {
        Name = "RV",
        Kind = CableKind.Wire,
        Standard = "GB/T 5023.3",
        Allowance = 0.3,
        Conductor = ConductorClass.Flexible,
        Insulation = WireInsulation,
        HasSheath = false,
        CoreCounts = [1],
        Sections = [0.5, 0.75, 1.0, 1.5, 2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150, 185, 240],
        SingleSections = [0.5, 0.75, 1.0, 1.5, 2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150, 185, 240]
    };

    /// <summary>
    /// 第 5 种软导体的结构（根数 / 单丝直径）。同一截面下软导体的绞合外径比
    /// 紧压导体大，不查这张表就只能拍一个系数。
    /// </summary>
    public static (int Count, double Wire) FlexibleConductor(double section) => section switch
    {
        <= 0.3 => (16, 0.15),
        <= 0.4 => (23, 0.15),
        <= 0.5 => (16, 0.20),
        <= 0.75 => (24, 0.20),
        <= 1.0 => (32, 0.20),
        <= 1.5 => (48, 0.20),
        <= 2.5 => (77, 0.20),
        <= 4 => (56, 0.30),
        <= 6 => (84, 0.30),
        <= 10 => (80, 0.40),
        <= 16 => (126, 0.40),
        <= 25 => (196, 0.40),
        <= 35 => (276, 0.40),
        <= 50 => (396, 0.40),
        <= 70 => (360, 0.50),
        <= 95 => (475, 0.50),
        <= 120 => (608, 0.50),
        <= 150 => (756, 0.50),
        <= 185 => (925, 0.50),
        _ => (1221, 0.50)
    };

    /// <summary>
    /// 3+1、3+2、4+1 芯里中性芯的标称截面。按主芯截面往下降两档取，
    /// 低压配电里就是这么配的（3×50+1×25）。
    /// </summary>
    public static double NeutralSection(double main) => main switch
    {
        <= 2.5 => 1.5,
        <= 4 => 2.5,
        <= 6 => 4,
        <= 10 => 6,
        <= 16 => 10,
        <= 25 => 16,
        <= 35 => 16,
        <= 50 => 25,
        <= 70 => 35,
        <= 95 => 50,
        <= 120 => 70,
        <= 150 => 70,
        <= 185 => 95,
        <= 240 => 120,
        <= 300 => 150,
        _ => 185
    };
}
