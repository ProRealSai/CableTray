using System.Collections.ObjectModel;
using System.IO;
using CableTray.App.Services;
using CableTray.Data;
using CableTray.Data.Excel;
using CableTray.Domain;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace CableTray.App.ViewModels;

/// <summary>
/// 电缆库管理。分电缆 / 电线两张表，导入导出都按这个结构走。
/// 导入分两步：先解析并展示校验结果，用户确认后才落库——这样错误清单还有机会被读到。
/// </summary>
public partial class CableLibraryViewModel : ObservableObject
{
    private readonly ICableSpecRepository _library;
    private readonly CableExcelImporter _importer = new();
    private readonly CableExcelExporter _exporter = new();

    private ImportParseResult? _preview;

    [ObservableProperty]
    private CableKind _currentKind = CableKind.Cable;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private string _importSummary = string.Empty;

    [ObservableProperty]
    private bool _isPreviewOpen;

    [ObservableProperty]
    private bool _canConfirmImport;

    [ObservableProperty]
    private CableSpec? _selected;

    public ObservableCollection<CableSpec> Items { get; } = [];

    public ObservableCollection<ImportIssueRow> ImportIssues { get; } = [];

    public bool HasIssues => ImportIssues.Count > 0;

    public string DatabasePath => AppServices.DatabasePath;

    public string CurrentKindName => CurrentKind.ToDisplayName();

    public CableLibraryViewModel(ICableSpecRepository? library = null)
    {
        _library = library ?? AppServices.Library;
        Load();
    }

    // ── 列表 ──────────────────────────────────────────────────────

    partial void OnCurrentKindChanged(CableKind value)
    {
        OnPropertyChanged(nameof(CurrentKindName));
        ClosePreview();
        Load();
    }

    partial void OnSearchTextChanged(string value) => Load();

    public void Load()
    {
        string keyword = SearchText.Trim();

        var rows = _library.GetAll()
            .Where(s => s.Kind == CurrentKind)
            .Where(s => keyword.Length == 0 || s.Model.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            // 和型号下拉用同一套自然排序：否则 RVV-10×0.5 会排在 RVV-2×0.5 前面
            .OrderBy(s => s.Model, ModelNaturalComparer.Instance)
            .ToList();

        Items.Clear();
        foreach (var row in rows) Items.Add(row);

        int total = _library.GetAll().Count(s => s.Kind == CurrentKind);
        StatusText = keyword.Length == 0
            ? $"共 {total} 条"
            : $"共 {total} 条，筛选出 {rows.Count} 条";
    }

    [RelayCommand]
    private void Add()
    {
        var spec = new CableSpec
        {
            Model = string.Empty,
            Kind = CurrentKind,
            OuterDiameter = 0,
            Source = CableSource.User
        };

        Items.Insert(0, spec);
        Selected = spec;
        StatusText = "已新增一行，请填写型号与外径后保存（切换行或回车即保存）";
    }

    /// <summary>单元格编辑结束后写库。返回 false 时界面应把焦点留在该行。</summary>
    public bool Save(CableSpec spec)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(spec.Model))
            {
                StatusText = "型号不能为空";
                return false;
            }

            if (spec.OuterDiameter <= 0)
            {
                StatusText = "外径必须大于 0";
                return false;
            }

            if (spec.Id == 0)
            {
                _library.Add(spec);
                StatusText = $"已新增「{spec.Model}」";
                Load();
                Selected = Items.FirstOrDefault(s => s.Id == spec.Id);
            }
            else
            {
                _library.Update(spec);
                StatusText = $"已保存「{spec.Model}」";
            }

            return true;
        }
        catch (InvalidOperationException ex)
        {
            // 型号重复之类的可预期错误，直接给结论，不弹异常对话框
            StatusText = ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is null) return;

        if (Selected.Id == 0)
        {
            Items.Remove(Selected);
            StatusText = "已取消未保存的新增行";
            Selected = null;
            return;
        }

        if (!_library.Delete(Selected.Id))
        {
            StatusText = "内置规格不可删除，可改为「停用」——停用后不出现在清单的型号下拉里";
            return;
        }

        StatusText = $"已删除「{Selected.Model}」";
        Selected = null;
        Load();
    }

    [RelayCommand]
    private void ToggleDisabled()
    {
        if (Selected is null || Selected.Id == 0) return;

        _library.SetDisabled(Selected.Id, !Selected.IsDisabled);
        StatusText = Selected.IsDisabled
            ? $"已启用「{Selected.Model}」"
            : $"已停用「{Selected.Model}」，清单的型号下拉将不再显示它";
        Load();
    }

    // ── 导出 / 导入 ───────────────────────────────────────────────

    [RelayCommand]
    private void Export()
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出电缆库",
            FileName = $"电缆库-{DateTime.Now:yyyyMMdd}.xlsx",
            Filter = "Excel 工作簿|*.xlsx",
            DefaultExt = "xlsx"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            _exporter.Write(dialog.FileName, _library.GetAll());
            StatusText = $"已导出到 {dialog.FileName}（含电缆、电线两张表）";
        }
        catch (IOException ex)
        {
            StatusText = $"导出失败：{ex.Message}。若文件正被 Excel 打开，请先关闭。";
        }
        catch (Exception ex)
        {
            StatusText = $"导出失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void Import()
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入电缆库",
            Filter = "Excel 工作簿|*.xlsx;*.xlsm",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true) PreviewFile(dialog.FileName);
    }

    /// <summary>
    /// 解析指定文件并进入预览。全部合法时直接落库，不要求二次确认；
    /// 有错误则停在预览态，把每处问题连同 Excel 行号列出来。
    /// </summary>
    public void PreviewFile(string path)
    {
        // 已知型号用于提示「已存在」，真正的覆盖/跳过在落库时按 overwrite 决定
        var known = _library.GetAll().Select(s => s.Model).ToList();
        _preview = _importer.Read(path, known);
        ShowPreview(_preview);
    }

    private void ShowPreview(ImportParseResult preview)
    {
        ImportIssues.Clear();
        foreach (var issue in preview.Issues.OrderByDescending(i => i.IsError).ThenBy(i => i.Sheet).ThenBy(i => i.Row))
            ImportIssues.Add(new ImportIssueRow(issue));

        OnPropertyChanged(nameof(HasIssues));

        int valid = preview.ValidRows.Count;

        if (preview.HasError)
        {
            ImportSummary = $"校验未通过：共扫描 {preview.ScannedRows} 行，" +
                            $"{preview.InvalidRowCount} 行有问题（{preview.ErrorCount} 处错误），" +
                            $"{valid} 行可导入。修正后可重新导入，或直接导入合法行。";
            CanConfirmImport = valid > 0;
            IsPreviewOpen = true;
            return;
        }

        if (valid == 0)
        {
            ImportSummary = preview.Issues.Count > 0
                ? preview.Issues[0].Message
                : "文件中没有可导入的数据。";
            CanConfirmImport = false;
            IsPreviewOpen = true;
            return;
        }

        // 全部合法：直接落库，不再要求二次确认
        ImportSummary = $"校验通过：{valid} 行全部合法" +
                        (preview.WarningCount > 0 ? $"，{preview.WarningCount} 条提示" : string.Empty);
        IsPreviewOpen = preview.WarningCount > 0;
        CanConfirmImport = false;
        Commit(overwrite: false);
    }

    /// <summary>预览状态下确认导入（跳过错误行）。</summary>
    [RelayCommand]
    private void ConfirmImport() => Commit(overwrite: false);

    [RelayCommand]
    private void ClosePreview()
    {
        IsPreviewOpen = false;
        CanConfirmImport = false;
        ImportIssues.Clear();
        OnPropertyChanged(nameof(HasIssues));
        ImportSummary = string.Empty;
        _preview = null;
    }

    /// <summary>覆盖已有型号。用于「导出→改→再导入」的批量更新场景。</summary>
    [RelayCommand]
    private void ImportAsOverwrite()
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入并覆盖已有型号",
            Filter = "Excel 工作簿|*.xlsx;*.xlsm",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true) return;

        var known = _library.GetAll().Select(s => s.Model).ToList();
        _preview = _importer.Read(dialog.FileName, known);

        if (_preview.HasError)
        {
            ShowPreview(_preview);
            return;
        }

        Commit(overwrite: true);
    }

    private void Commit(bool overwrite)
    {
        if (_preview is null) return;

        try
        {
            var outcome = _library.ApplyImport(_preview.ValidRows, overwrite);

            ImportSummary = $"导入完成：新增 {outcome.Added} 条，更新 {outcome.Updated} 条，跳过 {outcome.Skipped} 条" +
                            (_preview.HasError ? $"；已忽略 {_preview.InvalidRowCount} 行有问题的数据" : string.Empty);

            _preview = null;
            CanConfirmImport = false;
            Load();
            Selected = null;
        }
        catch (Exception ex)
        {
            ImportSummary = $"写入失败：{ex.Message}";
        }
    }

    // ── 其他 ──────────────────────────────────────────────────────

    public bool HasSelection => Selected is not null;

    [RelayCommand]
    private void RevealDatabase()
    {
        try
        {
            string? dir = Path.GetDirectoryName(AppServices.DatabasePath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"无法打开目录：{ex.Message}";
        }
    }
}

/// <summary>错误清单的一行，把 <see cref="ImportIssue"/> 摊平成表格可读的列。</summary>
public sealed class ImportIssueRow(ImportIssue issue)
{
    public string Level => issue.IsError ? "错误" : "提示";

    public string Location => issue.Row > 0 ? $"{issue.Sheet} 第 {issue.Row} 行" : issue.Sheet;

    public string Column => issue.Column;

    public string? Value => issue.Value;

    public string Message => issue.Message;

    public bool IsError => issue.IsError;
}
