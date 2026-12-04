using CableTray.Data;
using CableTray.Domain;

namespace CableTray.Data.Tests;

/// <summary>
/// 九个系列的收编验收。加数据最容易出的错是型号打错、类型标反、外径算错——
/// 库里的候选列表一旦脏了，用户在下拉里选中就会把错的外径带进计算。
/// </summary>
public class SeedBatchTests
{
    /// <summary>每族挑两条代表规格，型号 + 承诺的类型。</summary>
    public static TheoryData<string, CableKind> Representative => new()
    {
        { "YJV-1×50", CableKind.Cable },
        { "YJV-4×240", CableKind.Cable },
        { "VV-4×50", CableKind.Cable },
        { "VVR-5×16", CableKind.Cable },
        { "RVV-3×2.5", CableKind.Cable },
        { "RVV-2×0.75", CableKind.Cable },
        { "RVVP-4×1.5", CableKind.Cable },
        { "RVVP-8×1.0", CableKind.Cable },
        { "RVVSP-1×2×0.5", CableKind.Cable },
        { "RVVSP-3×2×1.5", CableKind.Cable },
        { "BV-2.5", CableKind.Wire },
        { "BV-95", CableKind.Wire },
        { "BVR-16", CableKind.Wire },
        { "BVR-95", CableKind.Wire },
        { "RV-1.5", CableKind.Wire },
        { "RV-70", CableKind.Wire }
    };

    [Theory]
    [MemberData(nameof(Representative))]
    public void Spec_ExistsWithDeclaredKind(string model, CableKind kind)
    {
        var spec = SeedData.CreateBuiltinSpecs().SingleOrDefault(s => s.Model == model);

        Assert.NotNull(spec);
        Assert.Equal(kind, spec!.Kind);
    }

    /// <summary>
    /// 必须用 TryClassifyKind 而不是 ClassifyKind：后者认不出来时会退化成「电缆」，
    /// 于是标错的电线也能"通过"，这条测试就白写了。
    /// </summary>
    [Theory]
    [MemberData(nameof(Representative))]
    public void Spec_IsRecognizedByClassifier(string model, CableKind kind)
    {
        Assert.True(CableModelClassifier.TryClassifyKind(model, out var inferred),
            $"{model} 未被分类器识别，会退化成默认类型");
        Assert.Equal(kind, inferred);
    }

    [Theory]
    [MemberData(nameof(Representative))]
    public void Spec_HasPlausibleDiameter(string model, CableKind _)
    {
        var spec = SeedData.CreateBuiltinSpecs().Single(s => s.Model == model);

        Assert.InRange(spec.OuterDiameter, 2.0, 80.0);
    }

    /// <summary>
    /// 不同系列之间的粗细关系也要对得上：截面相同、芯数相同时，
    /// 交联比聚氯乙烯细（绝缘薄）、软电缆比同规格电力电缆粗（导体蓬松）。
    /// </summary>
    [Fact]
    public void Diameters_RespectMaterialAndConductorOrder()
    {
        var specs = SeedData.CreateBuiltinSpecs()
            .ToDictionary(s => s.Model, s => s.OuterDiameter, StringComparer.OrdinalIgnoreCase);

        (string Thinner, string Thicker)[] pairs =
        [
            ("YJV-4×50", "VV-4×50"),          // XLPE 绝缘比 PVC 薄
            ("VV-4×50", "VVR-4×50"),          // 软导体更蓬松
            // BV-50 与 BVR-50 算下来都是 11.5：50 mm² 的软导体绞合外径
            // 和紧压导体几乎一样，这个截面上不该硬分出粗细
            ("RVV-2×1.5", "RVVP-2×1.5"),      // 多一层编织屏蔽
            ("RVVP-2×1.5", "RVVSP-2×2×1.5"),  // 对绞 + 两层屏蔽
            ("BV-35", "BV-50"),
            ("BVR-70", "BVR-95"),
            ("YJV-4×185", "YJV-4×240"),
            ("YJV-4×120", "YJV-4×150")
        ];

        foreach (var (thinner, thicker) in pairs)
        {
            Assert.True(specs[thinner] < specs[thicker],
                $"{thinner}（{specs[thinner]}）应细于 {thicker}（{specs[thicker]}）");
        }
    }

    /// <summary>内置库的总量与两类配比，防止以后误删。</summary>
    [Fact]
    public void Totals_MatchBuiltinCatalog()
    {
        var specs = SeedData.CreateBuiltinSpecs();

        Assert.Equal(628, specs.Count);
        Assert.Equal(581, specs.Count(s => s.Kind == CableKind.Cable));
        Assert.Equal(47, specs.Count(s => s.Kind == CableKind.Wire));
    }

    /// <summary>每个系列都得有足够的规格，不能被一格两格撑门面。</summary>
    [Fact]
    public void EveryFamily_HasEnoughSpecs()
    {
        var counts = SeedData.CreateBuiltinSpecs()
            .GroupBy(s => s.Model[..s.Model.IndexOf('-')])
            .ToDictionary(g => g.Key, g => g.Count());

        foreach (string family in new[] { "YJV", "VV", "VVR", "RVV", "RVVP", "RVVSP", "BV", "BVR", "RV" })
        {
            Assert.True(counts.TryGetValue(family, out int count) && count >= 10,
                $"{family} 只有 {count} 条规格");
        }
    }
}
