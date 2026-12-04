using System.IO;
using CableTray.App.ViewModels;
using CableTray.Data;
using CableTray.Domain;

namespace CableTray.App.Tests;

/// <summary>
/// 线缆清单的录入逻辑。这里守的是「改一个字段不能把别的字段弄丢」：
/// 复合芯、单芯电力电缆、成对电缆、存档往返，以及一次编辑只重算一次。
/// </summary>
public sealed class CableRowTests : IDisposable
{
    private readonly string _dbPath;
    private readonly ICableSpecRepository _library;

    public CableRowTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"cabletray-row-{Guid.NewGuid():N}.db");
        _library = new SqliteCableSpecRepository(_dbPath);
        _library.EnsureCreated();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TryDelete(_dbPath);
        TryDelete(_dbPath + "-wal");
        TryDelete(_dbPath + "-shm");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // 临时文件删不掉不影响测试结论
        }
    }

    private CableRowViewModel Row(RowCategory category, string family, int cores, double section,
        int neutralCores = 0, int quantity = 1)
        => CableRowViewModel.Create(category, family, cores, section, neutralCores, quantity, _library);

    [Fact]
    public void 复合芯改芯数再改回来不会丢掉中性芯()
    {
        var row = Row(RowCategory.Cable, "YJV", 3, 300, neutralCores: 1);

        Assert.Equal("YJV-3×300+1×150", row.Model);
        Assert.Equal("1×150", row.NeutralText);

        row.CoreCount = 5;
        Assert.Equal("YJV-5×300", row.Model);          // 5 芯没有复合芯规格

        row.CoreCount = 4;
        Assert.Equal("YJV-4×300+1×150", row.Model);    // 改回来中性芯要恢复
    }

    [Fact]
    public void 改截面时中性芯截面跟着主芯重推()
    {
        var row = Row(RowCategory.Cable, "YJV", 3, 300, neutralCores: 1);

        row.SectionText = "240";

        Assert.Equal("YJV-3×240+1×120", row.Model);
        Assert.Equal("1×120", row.NeutralText);
    }

    [Fact]
    public void 单芯电力电缆仍然是电缆()
    {
        var row = Row(RowCategory.Cable, "YJV", 1, 50);

        Assert.Equal("YJV-1×50", row.Model);
        Assert.Equal(CableKind.Cable, row.Kind);

        row.CoreCount = 2;
        row.CoreCount = 1;

        Assert.Equal(RowCategory.Cable, row.Category);
        Assert.Equal("YJV-1×50", row.Model);
        Assert.Equal(13.2, row.OuterDiameter, 1);
    }

    [Fact]
    public void 成对电缆的芯数是对数()
    {
        var row = Row(RowCategory.Cable, "RVVSP", 6, 2.5);

        Assert.Equal("RVVSP-6×2×2.5", row.Model);
        Assert.Equal(6, row.CoreCount);
        Assert.Contains("6 对", row.CoreHint);

        // 存档里仍然记总芯数，与老工程口径一致
        Assert.Equal(12, row.ToItem(0).CoreCount);
    }

    [Fact]
    public void 一次编辑只发一次变更事件()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);
        int changed = 0;
        row.Changed += (_, _) => changed++;

        row.SectionText = "95";
        Assert.Equal(1, changed);

        changed = 0;
        row.CoreCount = 3;
        Assert.Equal(1, changed);

        changed = 0;
        row.NeutralCores = 1;
        Assert.Equal(1, changed);
    }

    [Fact]
    public void 改系列后芯数不变式()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 25);

        row.FamilyName = "VV";
        Assert.Equal("VV-4×25", row.Model);
        Assert.Equal(4, row.CoreCount);

        row.FamilyName = "YJV";
        Assert.Equal("YJV-4×25", row.Model);
        Assert.Equal(4, row.CoreCount);
    }

    [Fact]
    public void 自定义行填了型号切回电缆能回到原结构()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);

        row.Category = RowCategory.Custom;
        row.Model = "YJV-3×120";
        row.Category = RowCategory.Cable;

        Assert.Equal("YJV-3×120", row.Model);
        Assert.Equal(3, row.CoreCount);
        Assert.Equal("120", row.SectionText);
    }

    [Fact]
    public void 存档往返保留复合芯与芯数()
    {
        var row = Row(RowCategory.Cable, "YJV", 3, 300, neutralCores: 1, quantity: 2);
        CableItem item = row.ToItem(0);

        Assert.Equal(4, item.CoreCount);        // 总芯数 3 + 1
        Assert.Equal(300, item.CrossSection);

        var restored = CableRowViewModel.FromItem(item, _library);

        Assert.Equal("YJV-3×300+1×150", restored.Model);
        Assert.Equal(3, restored.CoreCount);
        Assert.Equal("1×150", restored.NeutralText);
        Assert.Equal(2, restored.Quantity);
        Assert.Equal(row.OuterDiameter, restored.OuterDiameter, 2);
    }

    [Fact]
    public void 减掉的行不再触发重算()
    {
        var vm = new MainViewModel(_library);
        int renders = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Result)) renders++;
        };

        var victim = vm.Rows[0];
        vm.Rows.Remove(victim);

        renders = 0;
        victim.Quantity = 99;

        Assert.Equal(0, renders);
    }

    [Fact]
    public void 外径未知的行会被提示而不是静默丢掉()
    {
        var vm = new MainViewModel(_library);
        vm.Rows.Clear();

        vm.Rows.Add(Row(RowCategory.Cable, "YJV", 4, 50, quantity: 2));

        var custom = Row(RowCategory.Custom, "", 0, 0, quantity: 2);
        custom.Model = "ZR-YVV22-3×185";        // 库外型号，认不出结构
        vm.Rows.Add(custom);

        Assert.True(vm.HasNotIncluded);
        Assert.Contains("1 条未计入", vm.NotIncludedText);
        Assert.False(string.IsNullOrWhiteSpace(custom.IssueText));
    }
}
