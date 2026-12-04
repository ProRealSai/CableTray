using CableTray.Data;
using CableTray.Domain;
using Microsoft.EntityFrameworkCore;

namespace CableTray.Data.Tests;

/// <summary>
/// 内置库升级。已经建过库的用户不会因为换了一份新样本就自动拿到新外径——
/// 除非启动时做一次同步。这里把老库的状态手工还原出来，验证同步只改该改的。
/// </summary>
public sealed class SeedUpgradeTests : IDisposable
{
    private readonly string _dbPath;

    public SeedUpgradeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"cabletray-upgrade-{Guid.NewGuid():N}.db");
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

    private DbContextOptions<CableTrayDbContext> Options()
        => new DbContextOptionsBuilder<CableTrayDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;

    /// <summary>把库退回「上一版」：版本号归零、外径改回旧值、停用一条、加一条自建。</summary>
    private void DowngradeToLegacy()
    {
        using var db = new CableTrayDbContext(Options());

        var yjv = db.CableSpecs.Single(x => x.Model == "YJV-4×50");
        yjv.OuterDiameter = 32.0;              // 旧版本手填的值

        var rvv = db.CableSpecs.Single(x => x.Model == "RVV-4×1.5");
        rvv.IsDisabled = true;                 // 用户停用的，升级后不该自己复活

        db.CableSpecs.Add(new CableSpec
        {
            Model = "自有-XX-1",
            Kind = CableKind.Cable,
            OuterDiameter = 21.5,
            Source = CableSource.User
        });
        db.SaveChanges();

        SetUserVersion(SeedData.Version - 1);
    }

    /// <summary>
    /// 直接改 SQLite 头部的版本号。PRAGMA 不接受参数，EF 的 ExecuteSqlRaw 会因此报警告，
    /// 所以走裸 DbCommand——顺便和仓储里读写版本号的写法保持一致。
    /// </summary>
    private void SetUserVersion(int version)
    {
        using var db = new CableTrayDbContext(Options());
        var conn = db.Database.GetDbConnection();
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version = " + version;
        cmd.ExecuteNonQuery();

        conn.Close();
    }

    [Fact]
    public void Upgrade_RefreshesBuiltinDiameters()
    {
        var repo = new SqliteCableSpecRepository(_dbPath);
        repo.EnsureCreated();

        DowngradeToLegacy();
        Assert.Equal(32.0, repo.GetAll().Single(s => s.Model == "YJV-4×50").OuterDiameter);

        repo.EnsureCreated();       // 相当于升级后重启

        var seeded = SeedData.CreateBuiltinSpecs().Single(s => s.Model == "YJV-4×50");
        var refreshed = repo.GetAll().Single(s => s.Model == "YJV-4×50");
        Assert.Equal(seeded.OuterDiameter, refreshed.OuterDiameter);
        Assert.Equal(seeded.Remark, refreshed.Remark);
    }

    [Fact]
    public void Upgrade_KeepsDisabledStateAndUserItems()
    {
        var repo = new SqliteCableSpecRepository(_dbPath);
        repo.EnsureCreated();

        DowngradeToLegacy();
        repo.EnsureCreated();

        Assert.True(repo.Find("RVV-4×1.5")!.IsDisabled, "升级不该把用户停用的规格重新启用");
        Assert.DoesNotContain(repo.GetOptions(CableKind.Cable), o => o.Model == "RVV-4×1.5");

        var own = repo.Find("自有-XX-1");
        Assert.NotNull(own);
        Assert.Equal(CableSource.User, own!.Source);
        Assert.Equal(21.5, own.OuterDiameter);
    }

    [Fact]
    public void Upgrade_DoesNotDuplicateRows()
    {
        var repo = new SqliteCableSpecRepository(_dbPath);
        repo.EnsureCreated();

        DowngradeToLegacy();
        repo.EnsureCreated();
        repo.EnsureCreated();       // 再启动一次也不该变

        int builtin = repo.GetAll().Count(s => s.Source == CableSource.Builtin);
        Assert.Equal(SeedData.Count, builtin);
        Assert.Equal(SeedData.Count + 1, repo.GetAll().Count);
    }

    [Fact]
    public void Upgrade_CanBeRepeatedFromScratch()
    {
        // 版本号归零（比如手工删过 user_version）会再同步一遍，结果必须一致
        var repo = new SqliteCableSpecRepository(_dbPath);
        repo.EnsureCreated();

        SetUserVersion(0);

        repo.EnsureCreated();

        Assert.Equal(SeedData.Count, repo.GetAll().Count);
        Assert.All(repo.GetAll(), s => Assert.False(string.IsNullOrWhiteSpace(s.Remark)));
    }

    /// <summary>
    /// 真实场景：老库里只有上一版的几十条，这一版新增的规格要能被补进去。
    /// </summary>
    [Fact]
    public void Upgrade_AddsBuiltinsMissingFromLegacyDatabase()
    {
        var repo = new SqliteCableSpecRepository(_dbPath);
        repo.EnsureCreated();

        string[] missing = ["YJV-4×300", "BV-95", "RVVP-8×1.0", "RVV-5×2.5"];
        using (var db = new CableTrayDbContext(Options()))
        {
            foreach (string model in missing)
            {
                var entity = db.CableSpecs.SingleOrDefault(x => x.Model == model);
                if (entity is not null) db.CableSpecs.Remove(entity);
            }
            db.SaveChanges();
        }
        SetUserVersion(SeedData.Version - 1);

        repo.EnsureCreated();

        Assert.Equal(SeedData.Count, repo.GetAll().Count);
        foreach (string model in missing) Assert.NotNull(repo.Find(model));
    }

    /// <summary>
    /// 这一版把控制电缆、光缆这些系列从内置目录里去掉了。老库里那些标记为内置的记录
    /// 必须跟着删，否则候选列表里会永远留着已经不在目录里的型号。
    /// 用户自己建的记录不受影响，哪怕型号跟下线项一模一样。
    /// </summary>
    [Fact]
    public void Upgrade_RemovesRetiredBuiltinFamilies()
    {
        var repo = new SqliteCableSpecRepository(_dbPath);
        repo.EnsureCreated();

        using (var db = new CableTrayDbContext(Options()))
        {
            db.CableSpecs.Add(new CableSpec
            {
                Model = "KVV-4×1.5",              // 上一版的内置项，这一版不在目录里
                Kind = CableKind.Cable,
                OuterDiameter = 11.5,
                Source = CableSource.Builtin
            });
            db.CableSpecs.Add(new CableSpec
            {
                Model = "KVV-10×1.5",             // 用户自建，型号同样不属于九个系列
                Kind = CableKind.Cable,
                OuterDiameter = 19.0,
                Source = CableSource.User
            });
            db.SaveChanges();
        }
        SetUserVersion(SeedData.Version - 1);

        repo.EnsureCreated();

        Assert.Null(repo.Find("KVV-4×1.5"));
        Assert.NotNull(repo.Find("KVV-10×1.5"));
        Assert.Equal(SeedData.Count + 1, repo.GetAll().Count);
    }

    [Fact]
    public void FreshDatabase_IsStampedWithCurrentVersion()
    {
        var repo = new SqliteCableSpecRepository(_dbPath);
        repo.EnsureCreated();

        using var db = new CableTrayDbContext(Options());
        var conn = db.Database.GetDbConnection();
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";

        Assert.Equal(SeedData.Version, Convert.ToInt32(cmd.ExecuteScalar()));
    }
}
