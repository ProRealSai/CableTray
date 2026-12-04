namespace CableTray.Data;

using CableTray.Domain;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// SQLite 实现。每次操作新建短生命周期 DbContext，桌面应用的写入频率低，
/// 这样比长期持有一个上下文更不容易踩到变更跟踪残留的问题。
/// 型号下拉的候选列表单独缓存，写操作后失效重建。
/// </summary>
public sealed class SqliteCableSpecRepository : ICableSpecRepository
{
    private readonly DbContextOptions<CableTrayDbContext> _options;

    private IReadOnlyList<CableSpecOption>? _cableOptions;
    private IReadOnlyList<CableSpecOption>? _wireOptions;

    public SqliteCableSpecRepository(string databasePath)
    {
        DatabasePath = databasePath;

        var dir = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        _options = new DbContextOptionsBuilder<CableTrayDbContext>()
            .UseSqlite($"Data Source={databasePath}")
            .Options;
    }

    public string DatabasePath { get; }

    private CableTrayDbContext CreateContext() => new(_options);

    public void EnsureCreated()
    {
        using var db = CreateContext();
        db.Database.EnsureCreated();

        // 内置库版本记在 SQLite 头部的 user_version 里：不给数据库加表，
        // 老库（版本 0）也能被识别出来，从而把修正后的外径同步进去。
        var connection = db.Database.GetDbConnection();
        bool openedHere = connection.State != System.Data.ConnectionState.Open;
        if (openedHere) connection.Open();

        try
        {
            int applied = ReadUserVersion(connection);
            if (applied >= SeedData.Version) return;

            SyncBuiltins(db);
            WriteUserVersion(connection, SeedData.Version);
            InvalidateCache();
        }
        finally
        {
            if (openedHere) connection.Close();
        }
    }

    /// <summary>
    /// 把内置规格同步到当前版本：缺的补上，已有的更新外径与来源说明，
    /// 已经下线的系列（如早期版本里的控制电缆、光缆）直接删掉。
    /// 两条底线——用户自建 / 导入的同名型号不动；停用状态保留（升级不该把停用的规格
    /// 悄悄放回候选列表）。
    /// </summary>
    private static void SyncBuiltins(CableTrayDbContext db)
    {
        // 唯一索引区分大小写，老库里理论上可能同时存在 BV-2.5 与 bv-2.5；
        // 这里按不区分大小写分组取第一条，避免升级时因为一条脏数据起不来
        var existing = db.CableSpecs
            .AsEnumerable()
            .GroupBy(x => x.Model.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First());

        var builtins = SeedData.CreateBuiltinSpecs();
        var now = DateTime.Now;

        // 收编的系列变了（比如从 30 多个系列精简到 9 个），旧的内置项要清掉，
        // 否则候选列表里会永远留着 KVV、光缆这些已经不在目录里的型号
        var keep = builtins.Select(b => b.Model.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var retired = existing.Values
            .Where(x => string.Equals(x.Source, CableSource.Builtin, StringComparison.Ordinal))
            .Where(x => !keep.Contains(x.Model.ToLowerInvariant()))
            .ToList();

        foreach (var entity in retired) db.CableSpecs.Remove(entity);

        foreach (var builtin in builtins)
        {
            if (!existing.TryGetValue(builtin.Model.ToLowerInvariant(), out var entity))
            {
                db.CableSpecs.Add(builtin);
                continue;
            }

            if (!string.Equals(entity.Source, CableSource.Builtin, StringComparison.Ordinal)) continue;

            entity.Kind = builtin.Kind;
            entity.OuterDiameter = builtin.OuterDiameter;
            entity.CoreCount = builtin.CoreCount;
            entity.CrossSection = builtin.CrossSection;
            entity.Remark = builtin.Remark;
            entity.UpdatedAt = now;
        }

        db.SaveChanges();
    }

    private static int ReadUserVersion(System.Data.Common.DbConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    private static void WriteUserVersion(System.Data.Common.DbConnection connection, int version)
    {
        using var cmd = connection.CreateCommand();
        // PRAGMA 不支持参数化，这里拼的是编译期常量，不存在注入面
        cmd.CommandText = $"PRAGMA user_version = {version}";
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<CableSpec> GetAll()
    {
        using var db = CreateContext();
        return db.CableSpecs
            .AsNoTracking()
            .AsEnumerable()
            .OrderBy(x => x.Kind)
            .ThenBy(x => x.Model, ModelNaturalComparer.Instance)
            .ToList();
    }

    public IReadOnlyList<CableSpecOption> GetOptions(CableKind kind)
    {
        // 停用项不进候选：这正是「内置可停用」的意义所在
        if (kind == CableKind.Wire)
        {
            return _wireOptions ??= LoadOptions(CableKind.Wire);
        }

        return _cableOptions ??= LoadOptions(CableKind.Cable);
    }

    private CableSpecOption[] LoadOptions(CableKind kind)
    {
        using var db = CreateContext();
        return db.CableSpecs
            .AsNoTracking()
            .Where(x => x.Kind == kind && !x.IsDisabled)
            .Select(x => new CableSpecOption(x.Id, x.Model, x.Kind, x.OuterDiameter, x.CoreCount, x.CrossSection))
            .AsEnumerable()
            .OrderBy(x => x.Model, ModelNaturalComparer.Instance)
            .ToArray();
    }

    public CableSpec? Find(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;
        string key = model.Trim();

        using var db = CreateContext();
        return db.CableSpecs
            .AsNoTracking()
            .FirstOrDefault(x => x.Model.ToLower() == key.ToLower());
    }

    public CableSpec Add(CableSpec spec)
    {
        Normalize(spec);
        using var db = CreateContext();

        if (ModelExists(db, spec.Model, excludeId: null))
            throw new InvalidOperationException($"型号「{spec.Model}」已存在于库中。");

        spec.CreatedAt = DateTime.Now;
        spec.UpdatedAt = spec.CreatedAt;
        db.CableSpecs.Add(spec);
        db.SaveChanges();

        InvalidateCache();
        return spec;
    }

    public void Update(CableSpec spec)
    {
        Normalize(spec);
        using var db = CreateContext();

        var entity = db.CableSpecs.FirstOrDefault(x => x.Id == spec.Id)
                     ?? throw new InvalidOperationException($"库记录 Id={spec.Id} 不存在。");

        if (ModelExists(db, spec.Model, excludeId: spec.Id))
            throw new InvalidOperationException($"型号「{spec.Model}」已被其他记录占用。");

        entity.Model = spec.Model;
        entity.Kind = spec.Kind;
        entity.OuterDiameter = spec.OuterDiameter;
        entity.CrossSection = spec.CrossSection;
        entity.CoreCount = spec.CoreCount;
        entity.VoltageLevel = spec.VoltageLevel;
        entity.Manufacturer = spec.Manufacturer;
        entity.Remark = spec.Remark;
        entity.IsDisabled = spec.IsDisabled;
        entity.UpdatedAt = DateTime.Now;
        db.SaveChanges();

        InvalidateCache();
    }

    public void SetDisabled(int id, bool disabled)
    {
        using var db = CreateContext();
        var entity = db.CableSpecs.FirstOrDefault(x => x.Id == id);
        if (entity is null) return;

        entity.IsDisabled = disabled;
        entity.UpdatedAt = DateTime.Now;
        db.SaveChanges();

        InvalidateCache();
    }

    public bool Delete(int id)
    {
        using var db = CreateContext();
        var entity = db.CableSpecs.FirstOrDefault(x => x.Id == id);
        if (entity is null) return false;

        // 内置数据允许停用但不允许删除：删掉后无法从种子恢复，会与用户自建数据混在一起
        if (string.Equals(entity.Source, CableSource.Builtin, StringComparison.Ordinal))
            return false;

        db.CableSpecs.Remove(entity);
        db.SaveChanges();

        InvalidateCache();
        return true;
    }

    public ImportOutcome ApplyImport(IReadOnlyList<CableSpec> specs, bool overwrite)
    {
        if (specs.Count == 0) return default;

        using var db = CreateContext();

        // 一次把现有型号读进字典，避免每行一次查询
        var existing = db.CableSpecs
            .ToDictionary(x => x.Model.ToLowerInvariant(), x => x);

        int added = 0, updated = 0, skipped = 0;
        var now = DateTime.Now;

        foreach (var spec in specs)
        {
            Normalize(spec);
            string key = spec.Model.ToLowerInvariant();

            if (existing.TryGetValue(key, out var entity))
            {
                if (!overwrite)
                {
                    skipped++;
                    continue;
                }

                entity.Kind = spec.Kind;
                entity.OuterDiameter = spec.OuterDiameter;
                entity.CrossSection = spec.CrossSection;
                entity.CoreCount = spec.CoreCount;
                entity.VoltageLevel = spec.VoltageLevel;
                entity.Manufacturer = spec.Manufacturer;
                entity.Remark = spec.Remark;
                entity.UpdatedAt = now;
                updated++;
                continue;
            }

            // 来源由仓储统一标记，不依赖调用方是否设过
            spec.Source = CableSource.Import;
            spec.CreatedAt = now;
            spec.UpdatedAt = now;
            db.CableSpecs.Add(spec);
            existing[key] = spec;
            added++;
        }

        db.SaveChanges();
        InvalidateCache();
        return new ImportOutcome(added, updated, skipped);
    }

    public void InvalidateCache()
    {
        _cableOptions = null;
        _wireOptions = null;
    }

    private static void Normalize(CableSpec spec)
    {
        spec.Model = (spec.Model ?? string.Empty).Trim();
        spec.VoltageLevel = Nullify(spec.VoltageLevel);
        spec.Manufacturer = Nullify(spec.Manufacturer);
        spec.Remark = Nullify(spec.Remark);
        if (string.IsNullOrEmpty(spec.Source)) spec.Source = CableSource.User;
    }

    private static string? Nullify(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool ModelExists(CableTrayDbContext db, string model, int? excludeId)
    {
        string key = model.ToLowerInvariant();
        return db.CableSpecs.Any(x =>
            x.Model.ToLower() == key && (excludeId == null || x.Id != excludeId));
    }
}
