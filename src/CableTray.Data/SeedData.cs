using System.Globalization;
using CableTray.Domain;
using CableTray.Domain.Sizing;

namespace CableTray.Data;

/// <summary>
/// 内置规格。外径不再逐条抄样本，而是由 <see cref="CableSizing"/> 按国标结构算出来：
/// 导体直径取 GB/T 3956，绝缘与护套厚度取 GB/T 12706.1、GB/T 5023、JB/T 8734，
/// 逐层叠加得到成品外径。厂家样本只用来校核算法（与起帆样本平均差 0.5 mm）。
///
/// 只收九个常用系列：YJV、VV、VVR、RVV、RVVP、RVVSP、BV、BVR、RV。
/// 内置记录 <c>Source = Builtin</c>，在库管理界面只可停用、不可删除。
/// </summary>
public static class SeedData
{
    /// <summary>
    /// 内置库版本。改动算法、厚度表或收编的系列就要 +1：老库启动时会按新数据同步，
    /// 已经下线的系列也会一并清掉。
    /// </summary>
    public const int Version = 6;

    /// <summary>内置规格条数。只数型号矩阵，不构造实体，测试里可以随便调。</summary>
    public static int Count => CableFamilyCatalog.All.Sum(f => CableSizing.EnumerateSpecs(f).Count());

    /// <summary>备注写法，库里每一条都靠它说明外径是怎么来的。</summary>
    public static string NoteFor(string standard) => $"{standard} 计算外径";

    /// <summary>
    /// 生成内置规格。全部由族参数与规格矩阵推导，改一个厚度表就能影响整族，
    /// 不用再逐行改几百条数据。
    /// </summary>
    public static IReadOnlyList<CableSpec> CreateBuiltinSpecs()
    {
        var now = DateTime.Now;
        var specs = new List<CableSpec>();

        foreach (var family in CableFamilyCatalog.All)
        {
            foreach (var (model, cores, section, neutralCores, _) in CableSizing.EnumerateSpecs(family))
            {
                double diameter = CableSizing.Calculate(family, cores, section, neutralCores);

                specs.Add(new CableSpec
                {
                    Model = model,
                    Kind = family.Kind,
                    OuterDiameter = diameter,
                    // 对绞型号写的是对数，实际芯数要乘 2；复合芯要把中性芯算进去
                    CoreCount = family.PairCable ? cores * 2 : cores + neutralCores,
                    CrossSection = section,
                    Remark = NoteFor(family.Standard),
                    Source = CableSource.Builtin,
                    CreatedAt = now,
                    UpdatedAt = now
                });
            }
        }

        return specs;
    }

    /// <summary>
    /// 型号里能读出来的信息（芯数 / 截面），供 Excel 导入时补列。
    /// 只认内置这九个系列的写法，认不出的返回空，不猜。
    /// </summary>
    public static (int? Cores, double? Section) DescribeModel(string? model)
    {
        if (!CableSizing.TryParseModel(model, out var family, out int cores, out double section,
                out int neutralCores, out _))
        {
            return (null, null);
        }

        int total = family.PairCable ? cores * 2 : cores + neutralCores;
        return (total, section);
    }

    /// <summary>把数字写成型号里的样子：4 而不是 4.0，2.5 保留一位。</summary>
    internal static string Format(double value) => value == 1.0
        ? "1.0"
        : value.ToString("0.##", CultureInfo.InvariantCulture);
}
