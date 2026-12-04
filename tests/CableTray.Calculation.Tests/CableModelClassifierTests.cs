using CableTray.Domain;

namespace CableTray.Calculation.Tests;

/// <summary>型号推断类型：型号下拉的候选过滤依赖它，判错会让用户找不到规格。</summary>
public class CableModelClassifierTests
{
    [Theory]
    [InlineData("YJV-4×50", CableKind.Cable)]
    [InlineData("VV-4×25", CableKind.Cable)]
    [InlineData("KVV-4×2.5", CableKind.Cable)]
    [InlineData("KVVP-10×1.5", CableKind.Cable)]
    [InlineData("DJYPVP-2×2×1.0", CableKind.Cable)]
    [InlineData("UTP CAT6 4P", CableKind.Cable)]
    [InlineData("GYTA-12B1", CableKind.Cable)]
    [InlineData("RVV-3×2.5", CableKind.Cable)]
    [InlineData("RVVP-2×1.0", CableKind.Cable)]
    [InlineData("BTTZ-4×16", CableKind.Cable)]
    public void MultiCoreSheathedAreCables(string model, CableKind expected)
        => Assert.Equal(expected, CableModelClassifier.ClassifyKind(model));

    [Theory]
    [InlineData("BV-1.5", CableKind.Wire)]
    [InlineData("BVR-4", CableKind.Wire)]
    [InlineData("BYJ-2.5", CableKind.Wire)]
    [InlineData("RV-2.5", CableKind.Wire)]
    [InlineData("RVS-2×1.5", CableKind.Wire)]
    [InlineData("ZR-BV-2.5", CableKind.Wire)]
    public void SingleCoreAreWires(string model, CableKind expected)
        => Assert.Equal(expected, CableModelClassifier.ClassifyKind(model));

    [Fact]
    public void UnknownModelFallsBackToCable()
        => Assert.Equal(CableKind.Cable, CableModelClassifier.ClassifyKind("特殊定制 X1"));

    [Fact]
    public void EmptyModelFallsBackToCable()
    {
        Assert.Equal(CableKind.Cable, CableModelClassifier.ClassifyKind(null));
        Assert.Equal(CableKind.Cable, CableModelClassifier.ClassifyKind("   "));
    }

    [Fact]
    public void SpecificFamilyWinsOverGenericOne()
    {
        // RV 是电线，但 RVVP 是护套电缆：若先匹配 RV，护套电缆会被误判成电线
        Assert.Equal(CableKind.Cable, CableModelClassifier.ClassifyKind("RVVP-2×1.0"));
        Assert.Equal(CableKind.Wire, CableModelClassifier.ClassifyKind("RV-2.5"));
        // 同理 BVR 在 BV 之前
        Assert.Equal(CableKind.Wire, CableModelClassifier.ClassifyKind("BVR-4"));
    }

    [Fact]
    public void PrefixNoiseDoesNotConfuseClassification()
    {
        // 阻燃前缀 ZR 不应让型号整体失配
        Assert.Equal(CableKind.Cable, CableModelClassifier.ClassifyKind("ZR-YJV-0.6/1kV 4×35"));
        Assert.Equal(CableKind.Wire, CableModelClassifier.ClassifyKind("WDZ-BYJ-2.5"));
        // 型号中间的规格数字会切断字母片段，不应干扰
        Assert.Equal(CableKind.Cable, CableModelClassifier.ClassifyKind("YJV 3×120+2×70"));
    }
}
