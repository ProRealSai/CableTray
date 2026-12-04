using System.Globalization;

namespace CableTray.Domain.Sizing;

/// <summary>
/// 按国标结构算电缆外径。逐层叠：导体 → 绝缘 → 成缆 → 内衬/填充/屏蔽 → 护套。
///
/// 各层厚度都取自国标表（GB/T 12706.1、GB/T 5023.3、GB/T 5023.5、JB/T 8734.5），
/// 导体直径取 GB/T 3956 的圆形紧压导体外径；软导体按第 5 种导体的根数×单丝直径算。
/// 算出来的是标称外径，比厂家样本的「近似外径」小 1~4%（样本取的是制造上限），
/// 想保守取值就手动把外径改大一点。
/// </summary>
public static class CableSizing
{
    /// <summary>
    /// GB/T 3956 圆形紧压绞合铜导体外径。不用 1.13√S 那个假定直径——
    /// 假定直径是给「算绝缘厚度」用的，实际绞合导体要粗 5%~12%。
    /// </summary>
    private static readonly IReadOnlyList<Step> CompactConductor =
    [
        new(1.5, 1.4), new(2.5, 1.8), new(4, 2.3), new(6, 2.8), new(10, 4.0),
        new(16, 5.0), new(25, 6.1), new(35, 7.2), new(50, 8.4), new(70, 10.0),
        new(95, 12.0), new(120, 13.0), new(150, 14.9), new(185, 16.5),
        new(240, 18.4), new(300, 21.0), new(400, 23.4), new(500, 26.6), new(630, 30.0)
    ];

    /// <summary>按型号算外径。认不出的型号返回 false，不要拿 0 当结果。</summary>
    public static bool TryCalculate(string? model, out double diameter)
    {
        diameter = 0;
        if (!TryParseModel(model, out var family, out int cores, out double section,
                out int neutralCores, out double neutralSection))
        {
            return false;
        }

        diameter = Calculate(family, cores, section, neutralCores, neutralSection);
        return true;
    }

    /// <summary>按族与结构算外径。</summary>
    public static double Calculate(CableFamilySpec family, int cores, double section,
        int neutralCores = 0, double neutralSection = 0)
    {
        int total = cores + neutralCores;

        // 「1 芯」在电力电缆里是真的只有一根线芯（不成缆、没有内衬层），
        // 而在 RVVSP 里指的是「1 对」，照样要乘对绞系数。
        bool plainSingle = total == 1 && !family.PairCable;

        double insulated = InsulatedDiameter(family, section);
        double core = plainSingle
            // 单芯电力电缆没有内衬层，所以不加 Allowance；布电线反过来，
            // 它的 Allowance 指的是绝缘外面那层绕包，必须加。
            ? insulated + (family.HasSheath ? 0 : family.Allowance)
            : family.Layup.Lookup(total) * insulated + family.Allowance;

        double sheath = family.HasSheath
            ? (plainSingle ? family.SheathSingle : family.SheathMulti).Lookup(core)
            : 0;

        return Round(core + 2 * sheath);
    }

    /// <summary>绝缘线芯直径 = 导体直径 + 2×绝缘厚度。</summary>
    public static double InsulatedDiameter(CableFamilySpec family, double section)
    {
        double conductor = ConductorDiameter(family, section);
        return conductor + 2 * family.Insulation.Lookup(section);
    }

    /// <summary>导体直径。</summary>
    public static double ConductorDiameter(CableFamilySpec family, double section)
    {
        if (family.Conductor == ConductorClass.Flexible)
        {
            var (count, wire) = CableFamilyCatalog.FlexibleConductor(section);
            // 绞合后各层单丝互相错开，外径比「根数开方×单丝」再大 5%
            return Math.Sqrt(count) * wire * 1.05 * family.ConductorFactor;
        }

        return CompactConductor.Lookup(section) * family.ConductorFactor;
    }

    /// <summary>
    /// 列出族内全部规格。型号写法跟库里已有的保持一致：
    /// 布电线写 BV-2.5，电力电缆写 YJV-1×50，复合芯写 YJV-3×50+1×25。
    /// </summary>
    public static IEnumerable<(string Model, int Cores, double Section, int NeutralCores, double NeutralSection)>
        EnumerateSpecs(CableFamilySpec family)
    {
        foreach (int cores in family.CoreCounts)
        {
            var sections = cores == 1 && family.SingleSections.Count > 0
                ? family.SingleSections
                : family.Sections;

            // 大芯数只做小截面：24 芯 6 mm² 的软电缆没有厂家生产
            double limit = family.SectionLimitByCores.Count == 0
                ? double.MaxValue
                : family.SectionLimitByCores.Lookup(cores);

            foreach (double section in sections)
            {
                if (section > limit) continue;

                string model = family.Kind == CableKind.Wire
                    ? $"{family.Name}-{Format(section)}"
                    : family.PairCable
                        ? $"{family.Name}-{cores}×2×{Format(section)}"
                        : $"{family.Name}-{cores}×{Format(section)}";

                yield return (model, cores, section, 0, 0);
            }
        }

        if (!family.PowerComposite) yield break;

        // 3+1 / 3+2 / 4+1 芯：中性芯截面由主芯决定
        foreach (double section in family.Sections)
        {
            if (section < 2.5) continue;

            double neutral = CableFamilyCatalog.NeutralSection(section);
            yield return ($"{family.Name}-3×{Format(section)}+1×{Format(neutral)}", 3, section, 1, neutral);
            yield return ($"{family.Name}-3×{Format(section)}+2×{Format(neutral)}", 3, section, 2, neutral);
            yield return ($"{family.Name}-4×{Format(section)}+1×{Format(neutral)}", 4, section, 1, neutral);
        }
    }

    /// <summary>
    /// 从型号里拆出族与结构。只认库里这九个族，型号格式不认识就返回 false。
    /// </summary>
    public static bool TryParseModel(string? model, out CableFamilySpec family,
        out int cores, out double section, out int neutralCores, out double neutralSection)
    {
        family = null!;
        cores = 0;
        section = 0;
        neutralCores = 0;
        neutralSection = 0;

        var matched = CableFamilyCatalog.MatchModel(model);
        if (matched is null) return false;

        string text = model!.Trim();
        int at = text.IndexOf(matched.Name, StringComparison.OrdinalIgnoreCase);
        string spec = text[(at + matched.Name.Length)..].TrimStart('-', ' ');

        if (spec.Length == 0) return false;

        // 复合芯：3×50+1×25
        string[] segments = spec.Split('+');
        if (!TryParseSegment(segments[0], matched, out cores, out section)) return false;

        if (segments.Length > 1)
        {
            if (!TryParseSegment(segments[1], matched, out int n, out double s)) return false;
            neutralCores = n;
            neutralSection = s;
        }

        family = matched;
        return true;
    }

    private static bool TryParseSegment(string text, CableFamilySpec family,
        out int cores, out double section)
    {
        cores = 1;
        section = 0;

        string[] parts = text.Split('×', 'x', 'X');
        switch (parts.Length)
        {
            // 「2.5」——单芯布电线的写法
            case 1:
                return TryNumber(parts[0], out section);

            // 「4×50」——芯数×截面
            case 2:
                if (!TryNumber(parts[0], out double n) || !TryNumber(parts[1], out section)) return false;
                cores = (int)n;
                return cores > 0 && section > 0;

            // 「2×2×0.75」——对数×每对芯数×截面
            case 3:
                if (!family.PairCable) return false;
                if (!TryNumber(parts[0], out double pairs) || !TryNumber(parts[2], out section)) return false;
                cores = (int)pairs;
                return cores > 0 && section > 0;

            default:
                return false;
        }
    }

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value > 0;

    /// <summary>
    /// 型号里的数字写法。1.0 mm² 要保留一位小数（行业里写 1.0 而不是 1），
    /// 其余去掉多余的 0：4 而不是 4.0。
    /// </summary>
    private static string Format(double value) => value == 1.0
        ? "1.0"
        : value.ToString("0.##", CultureInfo.InvariantCulture);

    private static double Round(double value) => Math.Round(value, 1, MidpointRounding.AwayFromZero);
}
