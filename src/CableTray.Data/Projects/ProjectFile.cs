namespace CableTray.Data.Projects;

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// 工程存档读写。默认扩展名 .ctproj，内容是 JSON。
/// 打开时做一次完整校验：宁可当场拒绝并说清哪一项不对，也不要把半截数据灌进界面。
/// </summary>
public static class ProjectFile
{
    public const string Extension = ".ctproj";

    public const string DialogFilter =
        "电缆槽工程 (*.ctproj)|*.ctproj|所有文件 (*.*)|*.*";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // 中文不转成 \uXXXX，存档要能直接肉眼读
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>补上扩展名。用户输入「A 段」时存成「A 段.ctproj」。</summary>
    public static string EnsureExtension(string path)
        => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? path : path + Extension;

    public static string Serialize(ProjectDocument document)
        => JsonSerializer.Serialize(document, JsonOptions);

    public static ProjectDocument Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("工程文件是空的。");

        ProjectDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<ProjectDocument>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"工程文件不是有效的 JSON：{ex.Message}", ex);
        }

        if (document is null)
            throw new InvalidDataException("工程文件内容为空对象。");

        Validate(document);
        return document;
    }

    /// <summary>保存。先写同目录临时文件再替换，中途崩溃不会留下半截工程。</summary>
    public static void Save(string path, ProjectDocument document)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        document.FormatVersion = ProjectDocument.CurrentVersion;
        document.SavedAt = DateTime.Now;

        string full = Path.GetFullPath(EnsureExtension(path));
        string? directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        string temp = full + ".tmp";
        File.WriteAllText(temp, Serialize(document), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, full, overwrite: true);
    }

    public static ProjectDocument Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!File.Exists(path)) throw new FileNotFoundException("找不到工程文件。", path);
        return Deserialize(File.ReadAllText(path));
    }

    /// <summary>不抛异常的打开，界面用。</summary>
    public static bool TryLoad(string path, out ProjectDocument? document, out string? error)
    {
        try
        {
            document = Load(path);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            document = null;
            error = ex.Message;
            return false;
        }
    }

    private static void Validate(ProjectDocument document)
    {
        if (document.FormatVersion > ProjectDocument.CurrentVersion)
            throw new InvalidDataException(
                $"该工程由更新版本的工具创建（格式 v{document.FormatVersion}），当前仅支持 v{ProjectDocument.CurrentVersion}，请升级后再打开。");

        if (document.FormatVersion < 1)
            throw new InvalidDataException("工程文件的格式版本无效，可能不是本工具的存档。");

        if (!IsPositive(document.OuterWidth) || !IsPositive(document.OuterHeight) || !IsPositive(document.Thickness))
            throw new InvalidDataException("线槽尺寸无效：外宽、外高、壁厚都必须是正数。");

        if (!document.ToTray().IsValid)
            throw new InvalidDataException("线槽尺寸无效：按当前外尺寸与壁厚算出的内腔面积不大于 0。");

        if (!double.IsFinite(document.LimitPercent) || document.LimitPercent is <= 0 or > 100)
            throw new InvalidDataException($"允许满槽率 {document.LimitPercent}% 超出 0～100 的范围。");

        document.Cables ??= [];

        for (int i = 0; i < document.Cables.Count; i++)
        {
            var line = document.Cables[i];
            int row = i + 1;

            if (line is null) throw new InvalidDataException($"第 {row} 条线缆为空。");

            line.Model = (line.Model ?? string.Empty).Trim();

            if (!double.IsFinite(line.OuterDiameter) || line.OuterDiameter < 0)
                throw new InvalidDataException($"第 {row} 条线缆（{Describe(line)}）的外径不是有效数值。");

            if (line.Quantity < 0)
                throw new InvalidDataException($"第 {row} 条线缆（{Describe(line)}）的数量为负数。");

            if (line.CoreCount is <= 0)
                throw new InvalidDataException($"第 {row} 条线缆（{Describe(line)}）的芯数不是正整数。");

            if (line.CrossSection is <= 0)
                throw new InvalidDataException($"第 {row} 条线缆（{Describe(line)}）的线径不是正数。");
        }

        if (string.IsNullOrWhiteSpace(document.Name)) document.Name = "未命名工程";
    }

    private static string Describe(ProjectCableLine line)
        => string.IsNullOrWhiteSpace(line.Model) ? "未命名" : line.Model;

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0;
}
