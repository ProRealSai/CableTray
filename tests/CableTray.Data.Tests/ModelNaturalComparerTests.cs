using CableTray.Domain;

namespace CableTray.Data.Tests;

/// <summary>
/// 型号排序。内置库到 160 多条以后，下拉列表的排序直接决定好不好找：
/// 字符串排序会把 4×120 排到 4×25 前面，看上去毫无规律。
/// </summary>
public class ModelNaturalComparerTests
{
    private static int Cmp(string a, string b) => ModelNaturalComparer.Instance.Compare(a, b);

    [Theory]
    [InlineData("YJV-4×2.5", "YJV-4×10")]
    [InlineData("YJV-4×10", "YJV-4×95")]
    [InlineData("YJV-4×95", "YJV-4×120")]
    [InlineData("BV-2.5", "BV-25")]
    [InlineData("BV-95", "BV-120")]
    [InlineData("KVV-2×1.5", "KVV-10×1.5")]
    [InlineData("YJV-4×50", "YJV-5×10")]
    public void SmallerDiameterOrCoreComesFirst(string smaller, string larger)
    {
        Assert.True(Cmp(smaller, larger) < 0, $"{smaller} 应排在 {larger} 之前");
        Assert.True(Cmp(larger, smaller) > 0, $"{larger} 应排在 {smaller} 之后");
    }

    [Fact]
    public void IdenticalModels_CompareEqual()
        => Assert.Equal(0, Cmp("YJV-4×50", "YJV-4×50"));

    [Fact]
    public void LetterCase_DoesNotAffectOrder()
        => Assert.Equal(0, Cmp("yjv-4×50", "YJV-4×50"));

    [Fact]
    public void ShortPrefix_SortsBeforeLonger()
    {
        // "BV-4" 是 "BV-4…" 家族里最短的一个，应排在 BV-40 类之前
        Assert.True(Cmp("BV-4", "BV-40") < 0);
    }

    [Fact]
    public void LeadingZeros_AreIgnored()
        => Assert.Equal(0, Cmp("BV-02.5", "BV-2.5"));

    [Fact]
    public void SortingLibrary_KeepsFamiliesTogetherAndOrdered()
    {
        string[] models =
        [
            "YJV-4×120", "YJV-4×25", "BV-2.5", "YJV-4×2.5", "YJV-4×10", "BV-2.5A", "BV-16"
        ];

        var sorted = models.OrderBy(m => m, ModelNaturalComparer.Instance).ToArray();

        Assert.Equal(["BV-2.5", "BV-2.5A", "BV-16", "YJV-4×2.5", "YJV-4×10", "YJV-4×25", "YJV-4×120"], sorted);
    }

    [Fact]
    public void NullSafe()
    {
        Assert.True(Cmp(null!, "BV-4") < 0);
        Assert.True(Cmp("BV-4", null!) > 0);
        Assert.Equal(0, Cmp(null!, null!));
    }
}
