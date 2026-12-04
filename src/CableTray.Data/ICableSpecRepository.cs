namespace CableTray.Data;

using CableTray.Domain;

/// <summary>一次批量导入的落库结果。</summary>
public readonly record struct ImportOutcome(int Added, int Updated, int Skipped)
{
    public int Total => Added + Updated + Skipped;
}

/// <summary>
/// 电缆库仓储。桌面单用户场景，接口保持同步：SQLite 本地文件查几十到几千条是微秒级，
/// 引入 async 只会让 ViewModel 里到处 async void 命令。
/// </summary>
public interface ICableSpecRepository
{
    /// <summary>数据库文件路径，界面上显示给用户便于备份。</summary>
    string DatabasePath { get; }

    /// <summary>建库并注入内置种子（已存在则跳过）。</summary>
    void EnsureCreated();

    IReadOnlyList<CableSpec> GetAll();

    /// <summary>型号下拉用的轻量投影，结果缓存。</summary>
    IReadOnlyList<CableSpecOption> GetOptions(CableKind kind);

    /// <summary>按型号查找，忽略大小写与首尾空格。</summary>
    CableSpec? Find(string model);

    /// <summary>新增，返回落库后的 Id。型号重复时抛 <see cref="InvalidOperationException"/>。</summary>
    CableSpec Add(CableSpec spec);

    /// <summary>按 Id 更新全部可编辑字段。</summary>
    void Update(CableSpec spec);

    /// <summary>启用 / 停用。停用后不出现在型号下拉里，但历史计算单不受影响。</summary>
    void SetDisabled(int id, bool disabled);

    /// <summary>删除。内置记录（Source = Builtin）拒绝删除，返回 false。</summary>
    bool Delete(int id);

    /// <summary>批量落库。型号已存在时按 overwrite 决定覆盖还是跳过。</summary>
    ImportOutcome ApplyImport(IReadOnlyList<CableSpec> specs, bool overwrite);
}
