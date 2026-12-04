using CableTray.Data;
using CableTray.Domain.Sizing;

namespace CableTray.Data.Tests;

/// <summary>
/// 内置库的数据质量约束。外径现在是由国标结构算出来的，最怕两类错：
/// 一是算法走偏（同一族里截面变大外径反而变小），二是来历说不清。
/// 这两类错在界面上都看不出来，但会原样传进满槽率——所以在数据层拦住。
/// </summary>
public class SeedCatalogTests
{
    /// <summary>收编的九个系列。多一个少一个都要在这里改，避免悄悄把别的族塞回库里。</summary>
    private static readonly string[] Families =
        ["YJV", "VV", "VVR", "RVV", "RVVP", "RVVSP", "BV", "BVR", "RV"];

    private static readonly (string Model, string Family, int Cores, double Section, double Diameter)[] Parsed =
        SeedData.CreateBuiltinSpecs()
            .Select(s =>
            {
                bool ok = CableSizing.TryParseModel(s.Model, out var family, out int cores,
                    out double section, out int neutralCores, out _);

                // 复合芯（3+1 / 3+2 / 4+1）与等芯的芯数相同但结构不同，
                // 混在一组会得出「多一芯反而更细」的假警报，所以按结构分开分组
                string name = family is null
                    ? string.Empty
                    : neutralCores > 0 ? $"{family.Name}+{neutralCores}" : family.Name;

                return (s.Model, Ok: ok, Family: name, Cores: cores, Section: section, s.OuterDiameter);
            })
            .Where(x => x.Ok)
            .Select(x => (x.Model, x.Family, x.Cores, x.Section, x.OuterDiameter))
            .ToArray();

    [Fact]
    public void Catalog_ContainsOnlyTheNineFamilies()
    {
        var families = SeedData.CreateBuiltinSpecs()
            .Select(s => CableFamilyCatalog.MatchModel(s.Model)?.Name)
            .OfType<string>()
            .Distinct()
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(Families.OrderBy(x => x, StringComparer.Ordinal), families);
    }

    /// <summary>每个型号都必须能被族表认出来，否则调用方拿不到算法结果。</summary>
    [Fact]
    public void EveryModel_IsRecognized()
        => Assert.Equal(SeedData.Count, Parsed.Length);

    /// <summary>
    /// 同一族、同一芯数下，截面越大外径必须越大。算法里导体直径与绝缘厚度都随截面
    /// 单调递增，这条一旦破了就说明某张厚度表的档位写反了。
    /// </summary>
    [Fact]
    public void Diameter_GrowsWithSection_WithinSameCoreCount()
    {
        var offenders = new List<string>();

        foreach (var group in Parsed.GroupBy(p => (p.Family, p.Cores)))
        {
            var ordered = group.OrderBy(p => p.Section).ToArray();
            for (int i = 1; i < ordered.Length; i++)
            {
                if (ordered[i].Diameter <= ordered[i - 1].Diameter)
                {
                    offenders.Add(
                        $"{group.Key.Family} {group.Key.Cores} 芯：" +
                        $"{ordered[i - 1].Model}={ordered[i - 1].Diameter} 应细于 {ordered[i].Model}={ordered[i].Diameter}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "外径没有随截面增长：\n" + string.Join("\n", offenders));
    }

    /// <summary>
    /// 同一族、同一截面下，芯数越多外径越大。软电缆芯数多到十几芯时，成缆系数与护套
    /// 厚度都是分段查表，容易在跳档处出现「多一芯反而更细」，所以这条必须守着。
    /// </summary>
    [Fact]
    public void Diameter_GrowsWithCoreCount_WithinSameSection()
    {
        var offenders = new List<string>();

        foreach (var group in Parsed.GroupBy(p => (p.Family, p.Section)))
        {
            var ordered = group.OrderBy(p => p.Cores).ToArray();
            for (int i = 1; i < ordered.Length; i++)
            {
                if (ordered[i].Diameter < ordered[i - 1].Diameter - 0.05)
                {
                    offenders.Add(
                        $"{group.Key.Family} {group.Key.Section} mm²：" +
                        $"{ordered[i - 1].Model}={ordered[i - 1].Diameter} 应细于 {ordered[i].Model}={ordered[i].Diameter}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "芯数增加外径却没变大：\n" + string.Join("\n", offenders));
    }

    /// <summary>每条内置规格都要写明执行的是哪本国标，不能出现来历不明的数字。</summary>
    [Fact]
    public void EverySpec_DeclaresItsStandard()
    {
        foreach (var spec in SeedData.CreateBuiltinSpecs())
        {
            Assert.False(string.IsNullOrWhiteSpace(spec.Remark), $"{spec.Model} 没写来源");
            // 电力与布电线执行 GB/T，屏蔽软电缆执行 JB/T，两种都算数
            Assert.Matches(@"^(GB|JB)/T [\d.]+ 计算外径$", spec.Remark);
            Assert.EndsWith("计算外径", spec.Remark, StringComparison.Ordinal);
        }
    }

    /// <summary>外径落在合理区间：细于 2 mm 或粗于 100 mm 都该怀疑单位填错了。</summary>
    [Fact]
    public void AllDiameters_AreInPlausibleRange()
    {
        foreach (var spec in SeedData.CreateBuiltinSpecs())
        {
            Assert.InRange(spec.OuterDiameter, 2.0, 100.0);
        }
    }

    /// <summary>
    /// 抽查几条常用规格。这些数字由算法得出，与起帆样本的近似外径相差 0.2~0.7 mm
    /// （样本取的是制造上限），写死了才能发现算法被悄悄改动。
    /// </summary>
    [Theory]
    [InlineData("YJV-4×50", 30.3)]
    [InlineData("YJV-4×25", 24.1)]
    [InlineData("YJV-4×240", 60.6)]
    [InlineData("YJV-3×95", 36.4)]
    [InlineData("VV-4×50", 32.7)]
    [InlineData("RVVP-2×1.5", 8.3)]
    [InlineData("RVVSP-2×2×0.75", 9.9)]
    [InlineData("BV-2.5", 3.7)]
    [InlineData("BVR-16", 7.0)]
    [InlineData("RVV-3×2.5", 10.1)]
    public void CommonSpecs_HoldTheirCalculatedValues(string model, double diameter)
    {
        var spec = SeedData.CreateBuiltinSpecs().Single(s => s.Model == model);
        Assert.Equal(diameter, spec.OuterDiameter, 0.01);
    }

    /// <summary>
    /// 芯数与截面要跟着型号一起写进库里，拆错会直接算错面积。
    /// </summary>
    [Theory]
    [InlineData("YJV-4×50", 4, 50.0)]
    [InlineData("YJV-3×240+2×120", 5, 240.0)]
    [InlineData("RVVSP-3×2×0.75", 6, 0.75)]   // 3 对 × 每对 2 芯
    [InlineData("BV-2.5", 1, 2.5)]
    public void CrossSection_IsParsedFromModel(string model, int cores, double section)
    {
        var spec = SeedData.CreateBuiltinSpecs().Single(s => s.Model == model);

        Assert.Equal(cores, spec.CoreCount);
        Assert.Equal(section, spec.CrossSection!.Value, 0.001);
    }

    /// <summary>不认识的型号一律不给数，宁可空着也不要猜。</summary>
    [Theory]
    [InlineData("KVV-4×2.5")]
    [InlineData("UTP CAT6 4P")]
    [InlineData("SYV-75-5")]
    [InlineData("YJV22-4×16")]
    public void UnknownModels_AreNotGuessed(string model)
    {
        Assert.False(CableSizing.TryCalculate(model, out _));
        Assert.Null(SeedData.DescribeModel(model).Cores);
    }
}
