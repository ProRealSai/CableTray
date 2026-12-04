namespace CableTray.Data.Excel;

using CableTray.Domain;

/// <summary>问题级别。错误会阻止该行入库，警告只提示、不拦。</summary>
public enum IssueLevel
{
    Warning = 0,
    Error = 1
}

/// <summary>
/// 一条导入问题。<c>Row</c> 为 0 表示表级问题（缺工作表、缺列、文件打不开），
/// 大于 0 时与该 Excel 里看到的数据行号一致，用户可直接定位。
/// </summary>
public sealed record ImportIssue(
    string Sheet,
    int Row,
    string Column,
    string? Value,
    string Message,
    IssueLevel Level = IssueLevel.Error)
{
    public bool IsError => Level == IssueLevel.Error;

    /// <summary>界面上的一行摘要，格式对齐 Excel 的定位习惯。</summary>
    public string Display => Row > 0
        ? $"{Sheet} 第 {Row} 行 · {Column}：{Message}"
        : $"{Sheet}：{Message}";
}

/// <summary>解析结果：能落库的行 + 全部问题。</summary>
public sealed record ImportParseResult(
    IReadOnlyList<CableSpec> ValidRows,
    IReadOnlyList<ImportIssue> Issues,
    int ScannedRows)
{
    public int ErrorCount => Issues.Count(i => i.IsError);

    public int WarningCount => Issues.Count(i => !i.IsError);

    public bool HasError => ErrorCount > 0;

    /// <summary>按错误行号去重后的行数，用于「N 行有问题」的提示。</summary>
    public int InvalidRowCount => Issues
        .Where(i => i.IsError && i.Row > 0)
        .Select(i => (i.Sheet, i.Row))
        .Distinct()
        .Count();
}
