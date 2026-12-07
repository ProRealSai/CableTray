using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using CableTray.App.Services;
using CableTray.Calculation;
using CableTray.Data;
using CableTray.Data.Projects;
using CableTray.Domain;
using CableTray.Domain.Sizing;
using CableTray.Reporting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CableTray.App.ViewModels;

/// <summary>主界面视图模型。参数一变立刻重算，几百根电缆是毫秒级，不需要防抖。</summary>
public partial class MainViewModel : ObservableObject
{
    private readonly ICableSpecRepository _library;
    private bool _suspended;

    /// <summary>构造期间不置脏标记，否则一启动就显示「未保存」。</summary>
    private bool _ready;

    [ObservableProperty]
    private double _outerWidth = 200;

    [ObservableProperty]
    private double _outerHeight = 70;

    [ObservableProperty]
    private double _thickness = 1.5;

    /// <summary>允许满槽率，百分比。用户直接填，不再从标准里选。</summary>
    [ObservableProperty]
    private double _limitPercent = 40;

    [ObservableProperty]
    private TrayProfile? _tray;

    [ObservableProperty]
    private ArrangementResult? _result;

    [ObservableProperty]
    private FillMetrics? _metrics;

    [ObservableProperty]
    private string _innerSizeText = string.Empty;

    [ObservableProperty]
    private string _areaPercentText = "—";

    [ObservableProperty]
    private string _layoutPercentText = "—";

    [ObservableProperty]
    private string _heightText = "—";

    [ObservableProperty]
    private string _verdictText = "—";

    [ObservableProperty]
    private string _utilizationText = string.Empty;

    /// <summary>清单里有行没被算进去时的提示。没有这种情况就是空串，界面上不占位置。</summary>
    [ObservableProperty]
    private string _notIncludedText = string.Empty;

    [ObservableProperty]
    private bool _hasNotIncluded;

    [ObservableProperty]
    private string _limitAreaText = string.Empty;

    [ObservableProperty]
    private string _recommendText = string.Empty;

    [ObservableProperty]
    private bool _isPassed = true;

    // ── 工程存档 ──────────────────────────────────────────────────

    [ObservableProperty]
    private string _projectName = "未命名工程";

    [ObservableProperty]
    private string? _projectPath;

    [ObservableProperty]
    private bool _isDirty;

    /// <summary>工具条右侧的一行反馈，保存/导出后在这里说话，不弹对话框。</summary>
    [ObservableProperty]
    private string _statusText = string.Empty;

    public string WindowTitle => $"{ProjectName}{(IsDirty ? " *" : string.Empty)} — 电缆槽满槽率计算";

    /// <summary>工具条上的文件状态。文件名不重复显示（左边就有工程名），完整路径放 ToolTip。</summary>
    public string ProjectStatusText => ProjectPath is null
        ? "尚未保存为工程文件"
        : IsDirty ? "有未保存的改动" : "已保存为工程文件";

    public ObservableCollection<CableRowViewModel> Rows { get; } = [];

    public MainViewModel(ICableSpecRepository? library = null)
    {
        _library = library ?? AppServices.Library;
        Rows.CollectionChanged += OnRowsChanged;

        AddRow(RowCategory.Cable, "YJV", 4, 50, 0, 4);
        AddRow(RowCategory.Cable, "YJV", 4, 25, 0, 3);
        AddRow(RowCategory.Wire, "BV", 1, 2.5, 0, 12);

        Recompute();
        _ready = true;
    }

    /// <summary>库管理窗口关闭后调用：让每行的型号下拉重新取一次候选。</summary>
    public void RefreshLibrary()
    {
        foreach (var row in Rows) row.RefreshSuggestions();
    }

    // ── 工程存档 ──────────────────────────────────────────────────

    partial void OnProjectNameChanged(string value)
    {
        OnPropertyChanged(nameof(WindowTitle));
        if (!_ready) return;
        IsDirty = true;
        OnPropertyChanged(nameof(ProjectStatusText));
    }

    partial void OnProjectPathChanged(string? value)
    {
        OnPropertyChanged(nameof(ProjectStatusText));
    }

    partial void OnIsDirtyChanged(bool value)
    {
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(ProjectStatusText));
    }

    /// <summary>打包成可存档的文档。无效行也照存，用户可能只是存个草稿。</summary>
    public ProjectDocument ToDocument()
    {
        var tray = new TrayProfile(OuterWidth, OuterHeight, Thickness);
        var items = Rows.Select((row, index) => row.ToItem(index)).ToList();
        return ProjectDocument.Create(tray, LimitPercent, items, ProjectName.Trim() is { Length: > 0 } name ? name : "未命名工程");
    }

    /// <summary>载入工程存档，整块替换当前状态。</summary>
    public void LoadProject(ProjectDocument document, string? path = null)
    {
        _suspended = true;
        try
        {
            OuterWidth = document.OuterWidth;
            OuterHeight = document.OuterHeight;
            Thickness = document.Thickness;
            LimitPercent = document.LimitPercent;

            Rows.Clear();
            _removed.Clear();
            foreach (var row in document.ToItems())
                Rows.Add(CableRowViewModel.FromItem(row, _library));

            ProjectName = document.Name;
            ProjectPath = path;
        }
        finally
        {
            _suspended = false;
        }

        NotifyUndoState();
        Recompute();
        IsDirty = false;
        StatusText = path is null ? "已载入工程" : $"已打开 {Path.GetFileName(path)}";
    }

    /// <summary>保存成功后回填路径并清脏标记。</summary>
    public void MarkSaved(string path)
    {
        ProjectPath = path;
        IsDirty = false;
        StatusText = $"已保存到 {Path.GetFileName(path)}";
    }

    /// <summary>
    /// 保存前把还没离开的输入格子收口（Ctrl+S 不会让格子失焦）。
    /// 返回被修正的行数，好让界面说一句「有 3 行按上一次有效值记的」。
    /// </summary>
    public int CommitQuantityInputs()
    {
        int fixedRows = 0;

        foreach (var row in Rows)
        {
            if (!row.HasQuantityProblem && !row.HasDiameterProblem) continue;
            row.CommitQuantityText();
            row.CommitDiameterText();
            fixedRows++;
        }

        return fixedRows;
    }

    /// <summary>生成计算书输入。没有有效结果时返回 null，由界面提示先补线缆。</summary>
    public CalcReportInput? BuildReport()
    {
        if (Tray is null || Result is null || Metrics is null) return null;

        var items = Rows
            .Select((row, index) => (row, index))
            .Where(pair => pair.row.IsCounted)
            .Select(pair => pair.row.ToItem(pair.index))
            .ToList();

        return new CalcReportInput
        {
            Tray = Tray,
            Items = items,
            Result = Result,
            Metrics = Metrics,
            Header = new ReportHeader
            {
                ProjectName = ProjectName.Trim(),
                Date = DateOnly.FromDateTime(DateTime.Today)
            },
            Recommendation = RecommendText
        };
    }

    // ── 命令 ──────────────────────────────────────────────────────

    /// <summary>新增行沿用上一行的结构，只把数量归 1：实际录入多是「同型号再来一根」。</summary>
    [RelayCommand]
    private void AddRow()
    {
        if (Rows.Count == 0)
        {
            AddRow(RowCategory.Cable, "YJV", 3, 50, 0, 1);
            return;
        }

        // 沿用的是「最近一条算得进去的行」，不是最后一行：把一条没填完的自定义行
        // 当模板，新行会继承一堆空型号、空外径，加完还得手工清一遍。
        var source = Rows.LastOrDefault(row => row.IsCounted) ?? Rows[^1];

        var item = source.ToItem(Rows.Count);
        item.Quantity = 1;
        item.SortOrder = Rows.Count;
        Rows.Add(CableRowViewModel.FromItem(item, _library));
    }

    /// <summary>
    /// 删掉的行，最近的在栈顶。✕ 是即点即删、没有确认框，所以必须留一次反悔的机会——
    /// 手滑删掉一行、又不记得刚才填的截面，是很容易发生的。
    /// </summary>
    private readonly Stack<(CableItem Item, int Index)> _removed = new();

    public bool CanUndoRemove => _removed.Count > 0;

    public string UndoRemoveText => _removed.Count switch
    {
        0 => "删除一行后可以撤销（✕ 是即点即删，不留确认框）",
        1 => $"撤销删除：{_removed.Peek().Item.Model}（原第 {_removed.Peek().Index + 1} 行）",
        _ => $"撤销删除：最近删的是 {_removed.Peek().Item.Model}，还有 {_removed.Count - 1} 条可继续恢复"
    };

    [RelayCommand]
    private void RemoveRow(CableRowViewModel? row)
    {
        if (row is null) return;

        int index = Rows.IndexOf(row);
        if (index < 0) return;

        _removed.Push((row.ToItem(index), index));
        Rows.RemoveAt(index);
        NotifyUndoState();
    }

    [RelayCommand]
    private void UndoRemove()
    {
        if (_removed.Count == 0) return;

        var (item, index) = _removed.Pop();
        Rows.Insert(Math.Clamp(index, 0, Rows.Count), CableRowViewModel.FromItem(item, _library));
        NotifyUndoState();
    }

    private void NotifyUndoState()
    {
        OnPropertyChanged(nameof(CanUndoRemove));
        OnPropertyChanged(nameof(UndoRemoveText));
    }

    [RelayCommand]
    private void Clear() => ClearRows();

    /// <summary>清空清单。会先问一句；清空后单行撤销的记录也一并作废，免得撤回来一半。</summary>
    public void ClearRows()
    {
        _suspended = true;
        try
        {
            foreach (var row in Rows) row.Changed -= OnRowChanged;
            Rows.Clear();
            _removed.Clear();
        }
        finally
        {
            _suspended = false;
        }

        NotifyUndoState();
        Recompute();
    }

    /// <summary>新行只需给类别与结构：型号、外径都由行自己生成。</summary>
    private void AddRow(RowCategory category, string family, int cores, double section,
        int neutralCores, int quantity)
        => Rows.Add(CableRowViewModel.Create(category, family, cores, section, neutralCores, quantity, _library));


    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var row in e.OldItems?.OfType<CableRowViewModel>() ?? []) row.Changed -= OnRowChanged;
        foreach (var row in e.NewItems?.OfType<CableRowViewModel>() ?? []) row.Changed += OnRowChanged;

        Recompute();
    }

    /// <summary>
    /// 一行改完才回调一次。行内部会把「改芯数连带换型号、换外径」这一串动作
    /// 合并在一次事件里，所以这里不会一次编辑重算十几遍。
    /// </summary>
    private void OnRowChanged(object? sender, EventArgs e) => Recompute();

    // ── 重算 ──────────────────────────────────────────────────────

    partial void OnOuterWidthChanged(double value) => Recompute();
    partial void OnOuterHeightChanged(double value) => Recompute();
    partial void OnThicknessChanged(double value) => Recompute();
    partial void OnLimitPercentChanged(double value) => Recompute();

    private void Recompute()
    {
        if (_suspended) return;

        if (_ready) IsDirty = true;

        var tray = new TrayProfile(OuterWidth, OuterHeight, Thickness);
        Tray = tray;
        InnerSizeText = tray.IsValid ? $"内 {tray.InnerWidth:F1} × {tray.InnerHeight:F1}" : "尺寸无效";

        double limit = double.IsNaN(LimitPercent) ? 0.40 : Math.Clamp(LimitPercent / 100.0, 0.01, 1.0);

        var items = Rows
            .Where(row => row.IsCounted)
            .Select((row, index) => row.ToItem(index))
            .ToList();

        // 清单里有行没算进去时必须说出来：外径未知、数量非法或填 0 的行不进排列，
        // 图上没有、计算书里也没有，用户很容易以为已经算过了
        int skipped = Rows.Count - items.Count;
        HasNotIncluded = skipped > 0;
        NotIncludedText = skipped <= 0
            ? string.Empty
            : BuildNotIncludedText(skipped);

        if (!tray.IsValid)
        {
            Result = null;
            Metrics = null;
            AreaPercentText = LayoutPercentText = HeightText = VerdictText = "—";
            UtilizationText = string.Empty;
            LimitAreaText = string.Empty;
            RecommendText = "请检查线槽尺寸";
            IsPassed = false;
            return;
        }

        var input = new ArrangementInput(tray, items);
        var result = ArrangementSolver.Solve(input);
        var metrics = FillRateCalculator.Evaluate(result, limit);

        Result = result;
        Metrics = metrics;

        AreaPercentText = $"{metrics.AreaPercent:F1}%";
        LayoutPercentText = $"{metrics.LayoutPercent:F1}%";
        HeightText = $"{result.UsedHeight:F1} / {result.TrayHeight:F1} mm";
        UtilizationText = $"空间利用 {metrics.SpaceUtilization:F2} · {result.CableCount} 根";
        LimitAreaText = $"线缆面积 {metrics.CableArea:F0} / 允许 {metrics.TrayArea * metrics.Limit:F0} mm²";
        IsPassed = metrics.Passed;
        VerdictText = metrics.Verdict.ToDisplayName();

        // 不合格时直接给出可用槽高，省一轮试算
        RecommendText = metrics.Passed
            ? $"余量 {(limit - metrics.AreaRatio) * 100:F1} 个百分点，余高 {result.Remaining:F1} mm"
            : BuildRecommendation(tray, items, metrics);
    }

    /// <summary>
    /// 说清是哪些行没算进去、为什么。「有 N 条没算」太笼统，用户得逐行找哪个格子是红的。
    /// </summary>
    private string BuildNotIncludedText(int skipped)
    {
        int badQuantity = Rows.Count(row => row.HasQuantityProblem);
        int zeroQuantity = Rows.Count(row => row.QuantityExcluded);

        var reasons = new List<string>();
        if (badQuantity > 0) reasons.Add($"{badQuantity} 条数量没填对");
        if (zeroQuantity > 0) reasons.Add($"{zeroQuantity} 条数量为 0");

        int unfilled = skipped - badQuantity - zeroQuantity;
        if (unfilled > 0) reasons.Add($"{unfilled} 条型号或外径没填完");

        return $"{skipped} 条未计入：{string.Join("、", reasons)}，未参与排列（清单里已标记）";
    }

    private string BuildRecommendation(TrayProfile tray, IReadOnlyList<CableItem> items, FillMetrics metrics)
    {
        var parts = new List<string>();

        if (metrics.Verdict is Verdict.LayoutOverflow or Verdict.BothFailed)
        {
            double? height = ArrangementSolver.RecommendOuterHeight(tray.OuterWidth, tray.Thickness, items);

            // 两项都不满足时必须点明：加高只解决「装不下」，面积还得靠加宽。
            // 否则用户按第一条改完，回来还是不合格。
            string scope = metrics.Verdict == Verdict.BothFailed ? "，仅解决超高" : string.Empty;

            parts.Add(height.HasValue
                ? $"建议外高 ≥ {height.Value:F0}（当前需 {metrics.UsedHeight + tray.Thickness:F1}{scope}）"
                : "标准槽高序列无法容纳，需加大槽宽");
        }

        if (metrics.Verdict is Verdict.AreaExceeded or Verdict.BothFailed)
        {
            // 按当前阈值反算可用内腔面积，再折算所需槽宽
            double limit = metrics.Limit;
            if (limit > 0)
            {
                double neededWidth = metrics.CableArea / limit / Math.Max(1e-6, tray.InnerHeight);
                if (neededWidth > tray.InnerWidth)
                    parts.Add($"面积超标，按当前内高需内宽 ≥ {neededWidth:F0} mm");
            }
        }

        return string.Join("；", parts);
    }
}
