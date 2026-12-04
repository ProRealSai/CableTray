using System.IO;
using CableTray.Data;

namespace CableTray.App.Services;

/// <summary>
/// 应用级服务入口。桌面单用户应用，只有一个仓储，没必要为它引入一整套 DI 容器；
/// 但保留一个可替换的入口，冒烟测试可以指向临时库，不污染用户的真实数据。
/// </summary>
public static class AppServices
{
    private static ICableSpecRepository? _library;
    private static string? _databasePath;

    /// <summary>默认数据库位置：%LocalAppData%\CableTray\cables.db。</summary>
    public static string DefaultDatabasePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CableTray",
        "cables.db");

    public static string DatabasePath => _databasePath ??= DefaultDatabasePath;

    public static ICableSpecRepository Library => _library ??= Open(DatabasePath);

    /// <summary>切换数据库文件（冒烟测试用），会重置已缓存的仓储。</summary>
    public static void UseDatabase(string path)
    {
        _library = null;
        _databasePath = path;
    }

    private static ICableSpecRepository Open(string path)
    {
        var repository = new SqliteCableSpecRepository(path);
        repository.EnsureCreated();
        return repository;
    }
}
