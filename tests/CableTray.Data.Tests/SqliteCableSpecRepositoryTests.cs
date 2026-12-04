using CableTray.Data;
using CableTray.Domain;

namespace CableTray.Data.Tests;

/// <summary>
/// 仓储行为。每个测试用独立的临时数据库文件，互不干扰。
/// </summary>
public sealed class SqliteCableSpecRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteCableSpecRepository _repo;

    public SqliteCableSpecRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"cabletray-test-{Guid.NewGuid():N}.db");
        _repo = new SqliteCableSpecRepository(_dbPath);
        _repo.EnsureCreated();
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
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }

    [Fact]
    public void EnsureCreated_SeedsBuiltinSpecsOnce()
    {
        int first = _repo.GetAll().Count;
        Assert.Equal(SeedData.Count, first);

        _repo.EnsureCreated();          // 再调一次不应重复灌入
        Assert.Equal(first, _repo.GetAll().Count);
        Assert.All(_repo.GetAll(), s => Assert.Equal(CableSource.Builtin, s.Source));
    }

    [Fact]
    public void GetOptions_SplitsByKind()
    {
        var cables = _repo.GetOptions(CableKind.Cable);
        var wires = _repo.GetOptions(CableKind.Wire);

        Assert.NotEmpty(cables);
        Assert.NotEmpty(wires);
        Assert.All(cables, o => Assert.Equal(CableKind.Cable, o.Kind));
        Assert.All(wires, o => Assert.Equal(CableKind.Wire, o.Kind));
        Assert.Equal(_repo.GetAll().Count, cables.Count + wires.Count);
    }

    [Fact]
    public void Add_RejectsDuplicateModelIgnoringCase()
    {
        var spec = new CableSpec { Model = "YJV-4×50", Kind = CableKind.Cable, OuterDiameter = 32 };

        var ex = Assert.Throws<InvalidOperationException>(() => _repo.Add(spec));
        Assert.Contains("已存在", ex.Message);
    }

    [Fact]
    public void Add_UserSpec_AppearsInOptions()
    {
        var added = _repo.Add(new CableSpec
        {
            Model = "  我的电缆-4×70  ",
            Kind = CableKind.Cable,
            OuterDiameter = 33.5
        });

        Assert.True(added.Id > 0);
        Assert.Equal("我的电缆-4×70", added.Model);      // 两端空格已修剪
        Assert.Equal(CableSource.User, added.Source);
        Assert.Contains(_repo.GetOptions(CableKind.Cable), o => o.Model == "我的电缆-4×70");
    }

    [Fact]
    public void Delete_BuiltinIsRefused_UserIsAllowed()
    {
        var builtin = _repo.GetAll().First(s => s.Source == CableSource.Builtin);
        Assert.False(_repo.Delete(builtin.Id));
        Assert.Contains(_repo.GetAll(), s => s.Id == builtin.Id);

        var mine = _repo.Add(new CableSpec { Model = "自定义-A", Kind = CableKind.Cable, OuterDiameter = 9 });
        Assert.True(_repo.Delete(mine.Id));
        Assert.DoesNotContain(_repo.GetAll(), s => s.Id == mine.Id);
    }

    [Fact]
    public void SetDisabled_HidesFromOptionsButKeepsInLibrary()
    {
        var custom = _repo.Add(new CableSpec { Model = "自定义-B", Kind = CableKind.Cable, OuterDiameter = 9 });

        _repo.SetDisabled(custom.Id, true);

        Assert.DoesNotContain(_repo.GetOptions(CableKind.Cable), o => o.Id == custom.Id);
        Assert.Contains(_repo.GetAll(), s => s.Id == custom.Id && s.IsDisabled);
    }

    [Fact]
    public void Update_ChangesDiameterAndRefreshesOptions()
    {
        var custom = _repo.Add(new CableSpec { Model = "自定义-C", Kind = CableKind.Cable, OuterDiameter = 9 });

        custom.OuterDiameter = 11.5;
        custom.Manufacturer = "某厂";
        _repo.Update(custom);

        var reloaded = _repo.GetAll().Single(s => s.Id == custom.Id);
        Assert.Equal(11.5, reloaded.OuterDiameter);
        Assert.Equal("某厂", reloaded.Manufacturer);
        Assert.Equal(11.5, _repo.GetOptions(CableKind.Cable).Single(o => o.Id == custom.Id).OuterDiameter);
    }

    [Fact]
    public void Update_RefusesModelTakenByAnotherRecord()
    {
        var a = _repo.Add(new CableSpec { Model = "自定义-D", Kind = CableKind.Cable, OuterDiameter = 9 });
        var b = _repo.Add(new CableSpec { Model = "自定义-E", Kind = CableKind.Cable, OuterDiameter = 9 });

        b.Model = a.Model;
        var ex = Assert.Throws<InvalidOperationException>(() => _repo.Update(b));
        Assert.Contains("已被其他记录占用", ex.Message);
    }

    [Fact]
    public void ApplyImport_WithoutOverwrite_SkipsExisting()
    {
        var outcome = _repo.ApplyImport(
        [
            new CableSpec { Model = "YJV-4×50", Kind = CableKind.Cable, OuterDiameter = 99 },
            new CableSpec { Model = "导入-新增1", Kind = CableKind.Cable, OuterDiameter = 12 }
        ], overwrite: false);

        Assert.Equal(1, outcome.Added);
        Assert.Equal(1, outcome.Skipped);
        Assert.Equal(0, outcome.Updated);

        // 已存在的那条外径不能被改（对照内置定义，别写死数字——内置库会随版本调整）
        double builtin = SeedData.CreateBuiltinSpecs().Single(s => s.Model == "YJV-4×50").OuterDiameter;
        Assert.Equal(builtin, _repo.GetAll().Single(s => s.Model == "YJV-4×50").OuterDiameter);
    }

    [Fact]
    public void ApplyImport_WithOverwrite_UpdatesExisting()
    {
        var outcome = _repo.ApplyImport(
        [
            new CableSpec { Model = "YJV-4×50", Kind = CableKind.Cable, OuterDiameter = 33.2 }
        ], overwrite: true);

        Assert.Equal(1, outcome.Updated);
        Assert.Equal(33.2, _repo.GetAll().Single(s => s.Model == "YJV-4×50").OuterDiameter);
    }

    [Fact]
    public void ApplyImport_MarksSourceAsImport()
    {
        _repo.ApplyImport([new CableSpec { Model = "导入-A", Kind = CableKind.Wire, OuterDiameter = 5 }], false);
        Assert.Equal(CableSource.Import, _repo.GetAll().Single(s => s.Model == "导入-A").Source);
    }

    [Fact]
    public void Find_IgnoresCaseAndSpaces()
    {
        Assert.NotNull(_repo.Find("  yjv-4×50 "));
        Assert.Null(_repo.Find("不存在的型号"));
        Assert.Null(_repo.Find(""));
    }
}
