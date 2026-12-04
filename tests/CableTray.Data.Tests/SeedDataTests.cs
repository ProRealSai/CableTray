using CableTray.Data;
using CableTray.Domain;

namespace CableTray.Data.Tests;

/// <summary>内置种子数据的质量约束：库里数据一旦标错，清单筛选就会跟着错。</summary>
public class SeedDataTests
{
    [Fact]
    public void BuiltinSpecs_AreAllBuiltinSource()
    {
        var specs = SeedData.CreateBuiltinSpecs();

        Assert.NotEmpty(specs);
        Assert.Equal(SeedData.Count, specs.Count);
        Assert.All(specs, s => Assert.Equal(CableSource.Builtin, s.Source));
        Assert.All(specs, s => Assert.True(s.OuterDiameter > 0));
    }

    [Fact]
    public void BuiltinSpecs_SplitAcrossBothKinds()
    {
        var specs = SeedData.CreateBuiltinSpecs();

        Assert.Contains(specs, s => s.Kind == CableKind.Cable);
        Assert.Contains(specs, s => s.Kind == CableKind.Wire);
    }

    /// <summary>
    /// 每条内置规格的类型都必须和型号推断一致。
    /// 这条能挡住后续加数据时把 BV 标成电缆之类的错标。
    /// </summary>
    [Fact]
    public void BuiltinSpecs_AgreeWithClassifier()
    {
        foreach (var spec in SeedData.CreateBuiltinSpecs())
        {
            var kind = CableModelClassifier.ClassifyKind(spec.Model);
            Assert.True(kind == spec.Kind,
                $"{spec.Model} 类型不一致：库中 {spec.Kind}，推断 {kind}");
        }
    }

    [Fact]
    public void BuiltinModels_AreUniqueIgnoringCase()
        => Assert.Equal(SeedData.Count,
            SeedData.CreateBuiltinSpecs()
                .Select(s => s.Model)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count());

    [Fact]
    public void CreateBuiltinSpecs_ReturnsFreshInstances()
    {
        // 每次调用都要新实例，否则一处修改会污染后续种子
        var first = SeedData.CreateBuiltinSpecs();
        first[0].OuterDiameter = 999;

        var second = SeedData.CreateBuiltinSpecs();
        Assert.NotEqual(999, second[0].OuterDiameter);
    }

    [Fact]
    public void SpecOption_ToStringReturnsBareModel()
    {
        // 可编辑下拉会把 ToString() 回写进型号格，不能带外径等附加信息
        var option = new CableSpecOption(1, "YJV-4×50", CableKind.Cable, 32);
        Assert.Equal("YJV-4×50", option.ToString());
    }
}
