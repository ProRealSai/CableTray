namespace CableTray.Domain;

/// <summary>库记录的数据来源。内置项只可停用、不可删除，避免误删后无法恢复。</summary>
public static class CableSource
{
    /// <summary>随程序发布的内置规格。</summary>
    public const string Builtin = "Builtin";

    /// <summary>用户在库管理界面手工新增。</summary>
    public const string User = "User";

    /// <summary>由 Excel 导入。</summary>
    public const string Import = "Import";

    public static string ToDisplayName(string source) => source switch
    {
        Builtin => "内置",
        User => "自建",
        Import => "导入",
        _ => source
    };
}
