using System.Globalization;
using CableTray.App.Services;
using CableTray.Data;
using CableTray.Domain;
using CableTray.Domain.Sizing;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CableTray.App.ViewModels;

/// <summary>清单行的输入方式：电线、电缆按结构录入，自定义自己填。</summary>
public enum RowCategory
{
    Wire,
    Cable,
    Custom
}

/// <summary>类别下拉项。</summary>
public sealed record CategoryOption(RowCategory Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>系列下拉项，如 YJV / RVVSP / BV。</summary>
public sealed record FamilyOption(string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// 清单中的一行：<b>按结构录入，型号是唯一的结构来源</b>。
///
/// 录入顺序是「类别 → 系列 → 芯数 → 型号」，型号一旦选定，芯数、截面、外径一起落定：
/// <list type="bullet">
/// <item>型号只从电缆库里挑，芯数、截面、外径都由它反解，三者不会互相打架；</item>
/// <item>等芯与复合芯的差别写在型号里（YJV-3×185 与 YJV-3×185+2×95），4 / 5 芯不用再拆成「主芯 + 中性芯」；</item>
/// <item>成对电缆（RVVSP）的芯数列填的是「对数」，型号写成 6×2×2.5；</item>
/// <item>单芯电力电缆（YJV-1×50）就是「电缆 + 1 芯」，不会再被当成电线；</item>
/// <item>库里查得到就用库里的外径，查不到（库里被停用了）按国标结构试算；</item>
/// <item>库里没有的型号（ZR-YJV22 之类）走「自定义」：型号、外径自己填。</item>
/// </list>
///
/// 每次用户操作只在结束时发一次 <see cref="Changed"/>，主界面据此重算一次排列。
/// 中间字段互相赋值的阶段由 <c>_syncing</c> 挡住，不会触发连环重算。
/// </summary>
public partial class CableRowViewModel : ObservableObject
{
    private readonly ICableSpecRepository _library;

    /// <summary>由代码内部同步字段时置位，避免属性回调互相打架。</summary>
    private bool _syncing;

    /// <summary>用户手改过外径（只在自定义行有意义）：之后改型号不再覆盖它，直到外径被清空。</summary>
    private bool _diameterManual;

    /// <summary>自定义行外径框里的原文。合法输入立刻落成 <see cref="OuterDiameter"/>，非法只标红不动数值。</summary>
    private string _diameterText = string.Empty;

    /// <summary>外径正在从输入框解析进来：此时不能把文本回写，否则用户的光标会被顶掉。</summary>
    private bool _diameterFromText;

    /// <summary>外径输入的问题说明。null 表示这次输入合法。</summary>
    private string? _diameterProblem;

    /// <summary>当前系列。自定义行、或存档里的型号认不出结构时为 null。</summary>
    private CableFamilySpec? _family;

    /// <summary>全库型号索引，型号拿去查库里的外径。</summary>
    private Dictionary<string, CableSpecOption>? _index;

    /// <summary>
    /// 当前型号里的主芯截面。不是录入项，只在换系列 / 换芯数时挑「最接近的那条」用，
    /// 以及作为计算书「截面」列的取值来源。
    /// </summary>
    private double _section;

    [ObservableProperty]
    private RowCategory _category = RowCategory.Cable;

    /// <summary>系列名，如 YJV。绑定用字符串，重建下拉后还能按值选回去。</summary>
    [ObservableProperty]
    private string _familyName = string.Empty;

    /// <summary>芯数。电线固定 1；成对电缆这里是对数；其余是总根数（3×185+2×95 记 5）。</summary>
    [ObservableProperty]
    private int _coreCount = 1;

    /// <summary>型号。电缆行只从库里挑，自定义行由用户直接填写。</summary>
    [ObservableProperty]
    private string _model = string.Empty;

    /// <summary>型号候选：当前系列、当前总芯数在库里的全部型号。</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _modelOptions = [];

    /// <summary>
    /// 用户选过的芯数。换到不收这个芯数的系列（RVVSP 6 对 → YJV）时生效值会被收口，
    /// 但偏好留着：换回原系列 6 对要能回来。
    /// </summary>
    private int _corePreference;

    [ObservableProperty]
    private double _outerDiameter;

    [ObservableProperty]
    private int _quantity = 1;

    /// <summary>
    /// 数量输入框里的原文。用户敲的每个字符都先到这里，解析成功才写进 <see cref="Quantity"/>。
    /// 非法输入（"abc"、"-1"、"3.5"）时保留原文并标红说明，不静默回退成旧值——
    /// 回退会让人以为「改成功了」，等到出图才发现数量不对。
    /// </summary>
    private string _quantityText = "1";

    /// <summary>数量输入的问题说明。null 表示这次输入合法。</summary>
    private string? _quantityProblem;

    /// <summary>数量填的是 0：合法，但这条不参与排列。用黄色区别于错误。</summary>
    private bool _quantityExcluded;

    /// <summary>数量正在从输入框解析进来：此时不能把文本回写，否则用户的光标会被顶掉。</summary>
    private bool _quantityFromText;

    /// <summary>一条清单行的根数上限。再大没有工程意义，也顺手挡掉 int 溢出这类输入。</summary>
    private const int MaxQuantity = 9999;

    /// <summary>外径上限。与电缆库导入同一口径：超过多半是把 cm 当成了 mm。</summary>
    private const double MaxDiameter = 300;

    public static IReadOnlyList<CategoryOption> CategoryOptions { get; } =
    [
        new(RowCategory.Wire, "电线"),
        new(RowCategory.Cable, "电缆"),
        new(RowCategory.Custom, "自定义")
    ];

    /// <summary>系列下拉的显示顺序：电力电缆在前，软电缆与屏蔽线在后。不在表里的按目录顺序垫底。</summary>
    private static readonly string[] CableFamilyOrder = ["YJV", "VV", "VVR", "RVV", "RVVP", "RVVSP"];

    /// <summary>电线：布电线在前，软线在后。</summary>
    private static readonly string[] WireFamilyOrder = ["BV", "BVR", "RV"];

    /// <summary>结构被改动过一次。主界面订阅它来重算，删除行时记得解绑。</summary>
    public event EventHandler? Changed;

    public CableRowViewModel(ICableSpecRepository? library = null)
    {
        _library = library ?? AppServices.Library;
        RebuildAllOptions();
    }

    /// <summary>按结构建行：型号由「系列 + 芯数 + 截面」在库里找，找不到就按型号语法写出来。</summary>
    public static CableRowViewModel Create(RowCategory category, string family, int cores,
        double section, int neutralCores = 0, int quantity = 1, ICableSpecRepository? library = null)
    {
        var row = new CableRowViewModel(library);

        row._syncing = true;
        try
        {
            row.Category = category;
            row.Quantity = quantity;

            if (category != RowCategory.Custom)
            {
                row._family = CableFamilyCatalog.Find(family);
                row.FamilyName = row._family?.Name ?? string.Empty;

                if (row._family is not null)
                {
                    row._section = section;
                    row.CoreCount = ClampCores(row._family, cores);
                    row.Model = ModelFor(row._family, row.CoreCount, section, neutralCores, row._library);
                    row.RebuildModelOptions();
                    row.ApplyModel(row.Model);      // 芯数按型号里的总根数落定（3×300+1×150 是 4 芯）
                    row._corePreference = row.CoreCount;
                }
            }
        }
        finally
        {
            row._syncing = false;
        }

        row.RebuildAllOptions();
        row.NotifyDerived();
        return row;
    }

    /// <summary>
    /// 从清单实体还原一行。先按型号反解结构；解不出结构的（库外型号、老存档）
    /// 保留型号文本，结构留空，等用户自己选系列或改成自定义。
    /// 外径沿用存档快照——清单存的就是当时算过的那份，不拿算法值覆盖。
    /// </summary>
    public static CableRowViewModel FromItem(CableItem item, ICableSpecRepository? library = null)
    {
        var row = new CableRowViewModel(library);

        row._syncing = true;
        try
        {
            row.Category = item.IsCustom
                ? RowCategory.Custom
                : item.Kind == CableKind.Wire ? RowCategory.Wire : RowCategory.Cable;

            // 老存档或手改的文件里可能带着离谱的数量，进界面先收到可填范围
            row.Quantity = Math.Clamp(item.Quantity, 0, MaxQuantity);
            row.OuterDiameter = item.OuterDiameter;
            row.Model = item.Model;

            if (!item.IsCustom &&
                CableSizing.TryParseModel(item.Model, out var family, out int parsedCores, out double section,
                    out int neutralCores, out _) &&
                family.Kind == item.Kind)
            {
                row._family = CableFamilyCatalog.Find(family.Name);
                row.FamilyName = family.Name;
                // 成对电缆芯数列记的是对数（6×2×2.5 是 6 对），口径与录入一致；
                // 其余记总根数（3×185+2×95 是 5 芯），这样型号与芯数列永远对得上
                row.CoreCount = family.PairCable ? parsedCores : parsedCores + neutralCores;
                row._corePreference = row.CoreCount;
                row._section = section;
            }
            else
            {
                row.CoreCount = item.CoreCount ?? 0;
                row._corePreference = row.CoreCount;
                row._section = item.CrossSection ?? 0;
            }

            // 存档没带外径时才补算，带了就尊重快照；顺便把手填标记归零，
            // 否则自定义行改型号时算法值会被"用户手填"挡住
            if (row.OuterDiameter <= 0 && row._family is not null && !item.IsCustom)
                row.OuterDiameter = row.ResolveDiameter(row.Model);

            row._diameterManual = false;
        }
        finally
        {
            row._syncing = false;
        }

        row.RebuildAllOptions();
        row.ResyncSelections();
        row.NotifyDerived();

        return row;
    }

    // ── 派生属性 ──────────────────────────────────────────────────

    /// <summary>当前行的线缆类型。自定义行按型号猜一个，只影响报表里的「类别」文字。</summary>
    public CableKind Kind => IsCustom
        ? CableModelClassifier.ClassifyKind(Model)
        : Category == RowCategory.Wire ? CableKind.Wire : CableKind.Cable;

    public bool IsCustom => Category == RowCategory.Custom;

    /// <summary>只有电缆才让选芯数。电线固定单芯、自定义自己填。</summary>
    public bool IsCable => Category == RowCategory.Cable;

    /// <summary>结构由库里的型号决定：型号格是下拉，芯数、截面、外径都由选中的型号反解。</summary>
    public bool IsStructured => !IsCustom && _family is not null;

    /// <summary>认不出系列的行（老工程里的库外型号）：系列格里要主动提示「选系列」才修得回来。</summary>
    public bool NeedsFamily => !IsCustom && _family is null;

    /// <summary>
    /// 型号下拉的选中项。写回时按型号反解出总芯数与截面，整个结构一次到位——
    /// 所以候选必须来自电缆库，不能自己拼。
    /// </summary>
    public string? ModelChoice
    {
        get => IsStructured && Model.Length > 0 && ModelOptions.Contains(Model) ? Model : null;
        set
        {
            // 换候选列表时 Selector 会先清 null，那不是用户的选择，不能当成「清空型号」
            if (value is null || string.Equals(value, Model, StringComparison.Ordinal)) return;

            if (ApplyModel(value))
            {
                OnPropertyChanged(nameof(ModelChoice));
                NotifyDerived();
                Changed?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                OnPropertyChanged();   // 认不出的型号：让下拉退回到原值
            }
        }
    }

    /// <summary>型号格子的说明：候选有多少条、为什么是这些。</summary>
    public string ModelHint
    {
        get
        {
            if (IsCustom) return "型号：切到自定义会沿用当前型号，直接改前缀或结构即可，如 ZR-YJV22-3×185";
            if (_family is null) return "这个型号认不出系列：先在上面选系列，或把类别改成「自定义」自己填外径";

            string cores = _family.PairCable ? $"{CoreCount} 对（合 {CoreCount * 2} 芯）" : $"{CoreCount} 芯";
            return $"当前是 {_family.Name} {cores}，库里有 {ModelOptions.Count} 条型号可挑：" +
                   "截面与外径都跟着型号走，复合芯（如 3×185+2×95）也在这一档里。";
        }
    }

    /// <summary>芯数格子里的文字，非电缆行、库外型号用它代替下拉。</summary>
    public string CoreText => IsCustom || CoreCount <= 0 ? "—" : CoreCount.ToString();

    /// <summary>成对电缆的芯数是「对数」，界面上要说清，否则 6 对会录成 6 芯。</summary>
    public string CoreHint
    {
        get
        {
            string hint = _family is { PairCable: true }
                ? $"{CoreCount} 对（合 {CoreCount * 2} 芯）：这一列的数和型号里的「{CoreCount}×2×…」一致"
                : "总芯数：复合芯按根数相加（3×185+2×95 是 5 芯）";

            if (HasCoresNote)
            {
                string unit = _family!.PairCable ? "对" : "芯";
                hint += $"；你选的是 {_corePreference} {unit}，{_family.Name} 只做 " +
                        $"{string.Join("/", _family.CoreCounts)} {unit}，已按最接近的一档取 {CoreCount}";
            }

            return hint;
        }
    }

    /// <summary>
    /// 芯数这一格是不是被收口过（换了系列后原芯数该系列不做）。
    /// 电线固定 1 芯不算——那是类别本身决定的，跟「被改掉」不是一回事。
    /// </summary>
    public bool HasCoresNote => _family is not null && Category == RowCategory.Cable
                                && _corePreference > 0 && _corePreference != CoreCount;

    /// <summary>外径的显示文字。单独占一列，只读；自定义行换成可改的数字框。</summary>
    public string DiameterCaption => OuterDiameter > 0 ? $"φ{OuterDiameter:0.#}" : "φ—";

    /// <summary>
    /// 自定义行外径框的原文。
    ///
    /// 直接绑 <see cref="OuterDiameter"/> 的话，把「abc」敲进去 WPF 只会把这个绑定判成无效：
    /// 框里留着 abc、行里还是旧 φ，用户以为改完了，存档和计算用的却是旧值。
    /// 所以这里像数量那样分「原文」和「解析后的值」两层，非法输入当场标红。
    /// </summary>
    public string DiameterText
    {
        get => _diameterText;
        set
        {
            if (!SetProperty(ref _diameterText, value)) return;
            if (_syncing) return;
            ApplyDiameterText();
        }
    }

    /// <summary>外径输入的问题说明，非空时界面标红。</summary>
    public string? DiameterProblem => _diameterProblem;

    public bool HasDiameterProblem => _diameterProblem is not null;

    /// <summary>
    /// 自定义行外径格上的说明：这个 φ 是算出来的、还是沿用上一结构的？
    /// 改了型号却认不出结构时必须说清楚，否则用户会以为旧外径就是新型号的。
    /// </summary>
    public string DiameterHint
    {
        get
        {
            if (_diameterProblem is { } problem) return problem;
            if (!IsCustom || OuterDiameter <= 0) return "外径 (mm)：自定义行按国标算不出时在这里填";

            return CableSizing.TryParseModel(Model, out _, out _, out _, out _, out _)
                ? $"外径按 {Model} 的国标结构试算；如与厂家样本不符请直接改"
                : $"φ{OuterDiameter:0.#} 是切到自定义时带过来的：{Model} 认不出结构，请按厂家样本核对或直接改";
        }
    }

    /// <summary>数量输入框的原文。逐字符更新，输入过程中就能看到是否合法。</summary>
    public string QuantityText
    {
        get => _quantityText;
        set
        {
            if (!SetProperty(ref _quantityText, value)) return;
            if (_syncing) return;
            ApplyQuantityText();
        }
    }

    /// <summary>数量输入的出错原因。非法时才非空，界面拿它标红并做 ToolTip。</summary>
    public string? QuantityProblem => _quantityProblem;

    public bool HasQuantityProblem => _quantityProblem is not null;

    /// <summary>数量填了 0：合法但会被排除在排列之外，界面用黄色提示而不是红色。</summary>
    public bool QuantityExcluded => _quantityExcluded && _quantityProblem is null;

    /// <summary>数量格子的 ToolTip：有错就说错，填 0 就说明 0 的含义。</summary>
    public string QuantityHint => _quantityProblem
        ?? (_quantityExcluded
            ? "数量是 0：这条不参与排列，不会出现在示意图和满槽率里。改成正整数就会回来。"
            : "整数根数。填 0 表示这条暂不参与排列，但清单里会保留。");

    /// <summary>
    /// 这条现在算不算进排列。数量没填好的一律不算，界面和计算书都按这个判断，
    /// 免得「红字但图上还有它」。
    /// </summary>
    public bool IsCounted => QuantityProblem is null && Quantity > 0 && OuterDiameter > 0
        && !string.IsNullOrWhiteSpace(Model);

    /// <summary>规格这一侧（型号、外径）的问题。数量填错不该把型号、外径也染红。</summary>
    public bool HasSpecProblem => OuterDiameter <= 0 || string.IsNullOrWhiteSpace(Model);

    /// <summary>外径、数量或型号无效时标红，由样式触发器读取。</summary>
    public bool HasError => QuantityProblem is not null || HasSpecProblem;

    /// <summary>规格这一侧为什么没算进去。挂在型号和外径两列上。</summary>
    public string SpecIssueText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Model))
                return IsCustom
                    ? "型号为空：填一个型号；认不出结构就在外径里自己填。"
                    : "还没选型号：先在型号里从电缆库挑一条。";

            if (OuterDiameter <= 0)
                return $"外径未知：{Model} 不在电缆库里，也认不出结构。重选一条型号，或把类别改成「自定义」自己填外径。";

            // 型号认得出结构、但库里查不到（老工程、或库管理里停用了）：外径按国标试算或沿用存档值
            return CableSizing.TryParseModel(Model, out _, out _, out _, out _, out _)
                ? $"库外型号：{Model} 在这套电缆库里查不到，外径按国标结构试算。" +
                  "选一次系列会换成库里的型号；要保留这个写法就把类别改成「自定义」。"
                : $"库外型号：{Model} 认不出结构，外径沿用存档值 φ{OuterDiameter:0.#}。" +
                  "选一次系列会换成库里的型号；要保留这个写法就把类别改成「自定义」。";
        }
    }

    /// <summary>为什么这一行没被算进去。界面上挂在型号列，鼠标悬停能看见。</summary>
    public string IssueText =>
        _quantityProblem is { } problem ? problem
        : Quantity <= 0 ? "数量填的是 0：这条不参与排列，不会出现在示意图和满槽率里。"
        : HasSpecProblem ? SpecIssueText
        : string.Empty;

    // ── 用户操作 ──────────────────────────────────────────────────

    partial void OnCategoryChanged(RowCategory value)
    {
        if (_syncing) return;

        bool was = _syncing;
        _syncing = true;
        try
        {
            if (value == RowCategory.Custom)
            {
                // 型号、外径都保留：从 YJV-3×185 切到自定义，十有八九是
                // 「这个型号库里没有」，让用户重新抄一遍反而招人烦。
                _family = null;
                FamilyName = string.Empty;

                // 型号认得出结构就按国标重算外径（φ 必须和型号对得上）；
                // 认不出（ZR-YJV22 这类库里没有的）就沿用带过来的径值，
                // 用户改型号时 OnModelChanged 会再试一次。
                _diameterManual = false;
                if (CableSizing.TryCalculate(Model, out double carried) && carried > 0)
                    OuterDiameter = carried;
            }
            else
            {
                var kind = value == RowCategory.Wire ? CableKind.Wire : CableKind.Cable;

                // 优先沿用原来的系列；从自定义切回来则先按当前型号反解一遍，
                // 让「手写了 YJV-3×120 再切回电缆」能回到 3 芯 120
                _family = _family is { } kept && kept.Kind == kind ? kept : null;

                if (AdoptFromModel(Model, kind, out var parsed, out int pCores, out double pSection))
                {
                    _family = parsed;
                    _section = pSection;
                    _corePreference = pCores;        // 型号里写死的结构优先于旧偏好
                }

                _family ??= DefaultFamily(kind);
                FamilyName = _family.Name;
                CoreCount = ClampCores(_family, _corePreference > 0 ? _corePreference : CoreCount);

                RefreshModelForCurrentCores();
            }
        }
        finally
        {
            _syncing = was;
        }

        RebuildAllOptions();
        ResyncSelections();
        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnFamilyNameChanged(string value)
    {
        if (_syncing) return;

        bool was = _syncing;
        _syncing = true;
        try
        {
            _family = CableFamilyCatalog.Find(value);
            if (_family is null) return;

            // 换系列时从「用户选过的」芯数算起：被上一个系列收口过的值不能当成用户意图
            CoreCount = ClampCores(_family, _corePreference > 0 ? _corePreference : CoreCount);
            RefreshModelForCurrentCores();
        }
        finally
        {
            _syncing = was;
        }

        RebuildAllOptions();
        ResyncSelections();
        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnCoreCountChanged(int value)
    {
        if (_syncing) return;

        // 这一档是用户亲自选的，之后换系列被收口、换回来时要能还原
        _corePreference = value;

        bool was = _syncing;
        _syncing = true;
        try
        {
            RefreshModelForCurrentCores();
        }
        finally
        {
            _syncing = was;
        }

        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>自定义行手打型号。能算出结构就顺带纠正外径，算不出就保持手填值。</summary>
    partial void OnModelChanged(string value)
    {
        if (_syncing) return;

        if (IsCustom && !_diameterManual &&
            CableSizing.TryCalculate(value, out double calculated))
        {
            bool was = _syncing;
            _syncing = true;
            try { OuterDiameter = calculated; }
            finally { _syncing = was; }
        }

        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnOuterDiameterChanged(double value)
    {
        // 型号、系列一变就会重算 φ：输入框里的文字得跟着换（这一步在 _syncing 里也要做）
        if (!_diameterFromText) SyncDiameterText(value);

        if (_syncing) return;

        // 清空外径等于取消手填，之后型号一变就重新试算
        _diameterManual = value > 0;
        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnQuantityChanged(int value)
    {
        if (_syncing)
        {
            // 新建、复制、载入工程：文本跟着走，别让输入框和实际数量对不上
            SyncQuantityText(value);
            return;
        }

        // 从输入框解析出来的值：文本是用户自己敲的，不要回写，否则光标会跳
        if (!_quantityFromText) SyncQuantityText(value);

        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>把 Quantity 的当前值推回输入框。只在代码改动时调，用户输入时不能调。</summary>
    private void SyncQuantityText(int value)
    {
        _quantityText = value.ToString(CultureInfo.InvariantCulture);
        _quantityProblem = null;
        _quantityExcluded = value == 0;

        OnPropertyChanged(nameof(QuantityText));
        OnPropertyChanged(nameof(QuantityProblem));
        OnPropertyChanged(nameof(HasQuantityProblem));
        OnPropertyChanged(nameof(QuantityExcluded));
        OnPropertyChanged(nameof(QuantityHint));
    }

    /// <summary>
    /// 离开输入框时收口：非法原文按最后一次有效值恢复。
    /// 不收口的话会留下「框里空着、存档却是 12」这种界面与数据对不上的状态。
    /// 红字提示在输入当时已经出现过，不算悄悄改。
    /// </summary>
    public void CommitQuantityText()
    {
        if (!HasQuantityProblem) return;

        SyncQuantityText(Math.Max(Quantity, 0));
        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 把输入框的原文解析成根数。用 NumberStyles.None：负号、小数点、千分位一概不收，
    /// 这样「-1」「3.5」「1,000」都会落到「不是有效根数」而不是被偷偷截断成整数。
    /// </summary>
    private void ApplyQuantityText()
    {
        string text = (_quantityText ?? string.Empty).Trim();

        if (text.Length == 0)
        {
            SetQuantityState("数量未填。填正整数根数，或填 0 表示这条暂不参与排列。", excluded: false);
            return;
        }

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
        {
            SetQuantityState(text.All(char.IsAsciiDigit)
                ? $"「{text}」超出可填范围：根数最多 {MaxQuantity}。"
                : $"「{text}」不是有效根数：只能填 0 或正整数，如 1、8、24。", excluded: false);
            return;
        }

        if (parsed > MaxQuantity)
        {
            SetQuantityState($"「{text}」超出可填范围：根数最多 {MaxQuantity}。", excluded: false);
            return;
        }

        if (parsed == 0)
        {
            SetQuantityState(null, excluded: true);
            SetQuantityValue(0);
            return;
        }

        SetQuantityState(null, excluded: false);
        SetQuantityValue(parsed);
    }

    private void SetQuantityValue(int value)
    {
        _quantityFromText = true;
        try { if (Quantity != value) Quantity = value; }
        finally { _quantityFromText = false; }
    }

    /// <summary>
    /// 改数量输入的状态。这里必须发 <see cref="Changed"/>：数量非法时这一行要从排列里拿掉，
    /// 不发事件父层就不会重算，界面上标着红、图上却还算着它。
    /// </summary>
    private void SetQuantityState(string? problem, bool excluded)
    {
        bool problemChanged = !string.Equals(_quantityProblem, problem, StringComparison.Ordinal);
        bool excludedChanged = _quantityExcluded != excluded;

        _quantityProblem = problem;
        _quantityExcluded = excluded;

        if (!problemChanged && !excludedChanged) return;

        OnPropertyChanged(nameof(QuantityProblem));
        OnPropertyChanged(nameof(HasQuantityProblem));
        OnPropertyChanged(nameof(QuantityExcluded));
        OnPropertyChanged(nameof(QuantityHint));
        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ── 外径输入 ──────────────────────────────────────────────────

    /// <summary>
    /// 把输入框的原文解析成外径。合法就当场落值（满槽率跟着变），非法只标红、不动数值，
    /// 免得「框里写着 60、算的还是 52.8」。
    /// </summary>
    private void ApplyDiameterText()
    {
        string text = (_diameterText ?? string.Empty).Trim();

        if (text.Length == 0)
        {
            // 清空 = 外径未知：这一行会被标红并排除，是真的不知道该算多粗，不能拿旧值顶着
            SetDiameterProblem(null);
            SetDiameterValue(0);
            return;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ||
            !double.IsFinite(parsed) || parsed < 0)
        {
            SetDiameterProblem($"「{text}」不是有效外径：填毫米数值，如 52.8。外径暂时按 φ{OuterDiameter:0.#} 算。");
            return;
        }

        if (parsed > MaxDiameter)
        {
            SetDiameterProblem($"「{text}」超出可填范围：外径最多 {MaxDiameter:0} mm，超过多半是把 cm 当成了 mm。");
            return;
        }

        SetDiameterProblem(null);
        SetDiameterValue(parsed);
    }

    private void SetDiameterValue(double value)
    {
        _diameterFromText = true;
        try { if (Math.Abs(OuterDiameter - value) > 1e-9) OuterDiameter = value; }
        finally { _diameterFromText = false; }
    }

    /// <summary>改外径输入的状态。标红与排除都靠这一处通知，界面才会立刻跟上。</summary>
    private void SetDiameterProblem(string? problem)
    {
        if (string.Equals(_diameterProblem, problem, StringComparison.Ordinal)) return;

        _diameterProblem = problem;
        OnPropertyChanged(nameof(DiameterProblem));
        OnPropertyChanged(nameof(HasDiameterProblem));
        OnPropertyChanged(nameof(DiameterHint));
        NotifyDerived();
    }

    /// <summary>把 <see cref="OuterDiameter"/> 推回输入框。只在代码改动时调，用户输入时不能调。</summary>
    private void SyncDiameterText(double value)
    {
        string text = value > 0 ? value.ToString("0.#", CultureInfo.InvariantCulture) : string.Empty;
        bool problemChanged = _diameterProblem is not null;

        if (problemChanged) _diameterProblem = null;

        if (string.Equals(_diameterText, text, StringComparison.Ordinal) && !problemChanged) return;

        _diameterText = text;
        OnPropertyChanged(nameof(DiameterText));

        if (!problemChanged) return;
        OnPropertyChanged(nameof(DiameterProblem));
        OnPropertyChanged(nameof(HasDiameterProblem));
        OnPropertyChanged(nameof(DiameterHint));
    }

    /// <summary>
    /// 离开外径格子时收口：非法原文退回当前有效值，顺手把「52.80」整成「52.8」。
    /// 输入当时已经标红说明过，这里只是不让框里的字和行里的值长期对不上。
    /// </summary>
    public void CommitDiameterText()
    {
        if (HasDiameterProblem)
        {
            _diameterProblem = null;
            OnPropertyChanged(nameof(DiameterProblem));
            OnPropertyChanged(nameof(HasDiameterProblem));
            OnPropertyChanged(nameof(DiameterHint));
        }

        SyncDiameterText(OuterDiameter);
    }

    /// <summary>库内容变化后重取候选，比如用户在库管理里新增了型号。</summary>
    public void RefreshSuggestions()
    {
        _index = null;

        bool was = _syncing;
        _syncing = true;
        try
        {
            if (IsStructured) RefreshModelForCurrentCores();
            else RebuildAllOptions();
        }
        finally
        {
            _syncing = was;
        }

        NotifyDerived();
    }

    // ── 结构维护 ──────────────────────────────────────────────────

    /// <summary>
    /// 按当前的系列 + 芯数重筛型号候选，并挑一条最接近的型号落到行上。
    /// 「最接近」= 主芯截面相同优先、等芯优先，所以 4×95 换到 3 芯还是 3×95。
    /// </summary>
    private void RefreshModelForCurrentCores()
    {
        if (_family is null) return;

        RebuildModelOptions();

        // 当前型号还在候选里就留着（存档还原、换回原系列都靠它），否则挑最接近的一条
        string keep = ModelOptions.Contains(Model) ? Model
            : ModelOptions.Count > 0 ? PickClosest(ModelOptions, NeutralCoresIn(Model))
            : string.Empty;

        ApplyModel(keep);
    }

    /// <summary>
    /// 把一条型号落到这一行：芯数、截面、外径都跟着型号走。
    /// 这里不发 <see cref="Changed"/>，由调用方在整段操作结束时发一次。
    /// </summary>
    private bool ApplyModel(string model)
    {
        if (_family is null) return false;

        bool was = _syncing;
        _syncing = true;
        try
        {
            if (model.Length == 0)
            {
                _section = 0;
                if (Model.Length > 0) Model = string.Empty;
                OuterDiameter = 0;
                return true;
            }

            if (!CableSizing.TryParseModel(model, out var parsed, out int mainCores, out double section,
                    out int neutralCores, out _) ||
                !string.Equals(parsed.Name, _family.Name, StringComparison.Ordinal))
            {
                return false;
            }

            _section = section;

            // 成对电缆的芯数列是对数，复合芯的芯数列是总根数——型号里都写着，照着抄即可
            int cores = parsed.PairCable ? mainCores : mainCores + neutralCores;
            if (cores > 0 && CoreCount != cores) CoreCount = cores;

            if (!string.Equals(Model, model, StringComparison.Ordinal)) Model = model;
            OuterDiameter = ResolveDiameter(model);
            return true;
        }
        finally
        {
            _syncing = was;
        }
    }

    /// <summary>
    /// 默认系列。不能直接取目录第一条——目录是按「前缀长的排前面」排的，
    /// 第一条是 RVVSP，切到电缆会莫名其妙变成对绞屏蔽线。电力电缆默认 YJV，电线默认 BV。
    /// </summary>
    private static CableFamilySpec DefaultFamily(CableKind kind)
    {
        string preferred = kind == CableKind.Wire ? "BV" : "YJV";
        return CableFamilyCatalog.Find(preferred)
               ?? CableFamilyCatalog.All.First(f => f.Kind == kind);
    }

    /// <summary>
    /// 从型号反解结构。自定义行手写了一个规格后再切回电缆，就靠它回到原来的芯数与截面。
    /// 认不出、或认出来的族与目标类别不符（BV 型号切到电缆）就返回 false。
    /// </summary>
    private static bool AdoptFromModel(string model, CableKind kind, out CableFamilySpec? family,
        out int cores, out double section)
    {
        family = null;
        cores = 0;
        section = 0;

        if (!CableSizing.TryParseModel(model, out var parsed, out int parsedCores, out double parsedSection,
                out _, out _))
            return false;

        if (parsed.Kind != kind) return false;

        family = CableFamilyCatalog.Find(parsed.Name);
        if (family is null) return false;

        cores = parsedCores;
        section = parsedSection;
        return true;
    }

    /// <summary>
    /// 库里挑一条型号：「系列 + 芯数 + 截面」对得上就用库里的原文（大小写、乘号与库一致）；
    /// 库里没有（被停用、或规格本来就不在库）按型号语法写出来，外径稍后按国标算。
    /// </summary>
    private static string ModelFor(CableFamilySpec family, int cores, double section, int neutralCores,
        ICableSpecRepository library)
    {
        int total = family.PairCable ? cores * 2 : cores + neutralCores;

        var hit = library.GetOptions(family.Kind)
            .Where(o => o.CoreCount == total && SameFamily(o.Model, family))
            .Where(o => Math.Abs((o.CrossSection ?? 0) - section) < 1e-9)
            .Where(o => NeutralCoresIn(o.Model) == neutralCores)
            .OrderBy(o => o.Model, StringComparer.Ordinal)
            .FirstOrDefault();

        if (hit is not null) return hit.Model;

        if (family.Kind == CableKind.Wire) return $"{family.Name}-{FormatSection(section)}";
        if (family.PairCable) return $"{family.Name}-{cores}×2×{FormatSection(section)}";

        string main = $"{family.Name}-{cores}×{FormatSection(section)}";
        return neutralCores > 0
            ? $"{main}+{neutralCores}×{FormatSection(CableFamilyCatalog.NeutralSection(section))}"
            : main;
    }

    private static int NeutralCoresIn(string model) =>
        CableSizing.TryParseModel(model, out _, out _, out _, out int neutralCores, out _) ? neutralCores : 0;

    /// <summary>库里有这条规格就用库里的外径（用户可能手工改过），没有就按国标结构算。</summary>
    private double ResolveDiameter(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return 0;

        if (Index.TryGetValue(Normalize(model), out var spec) && spec.OuterDiameter > 0)
            return spec.OuterDiameter;

        // 库外型号（库里被停用、或手写的）按国标结构试算；算不出就是 0，界面据实标红
        return CableSizing.TryCalculate(model, out double calculated) && calculated > 0 ? calculated : 0;
    }

    private static int ClampCores(CableFamilySpec family, int cores)
    {
        var allowed = family.CoreCounts;
        if (allowed.Count == 0) return cores <= 0 ? 1 : cores;
        if (allowed.Contains(cores)) return cores;
        if (cores <= 0) return allowed[0];

        // 取最接近的那一档，同距离取小的（不会凭空把 4 芯抬成 5 芯）
        return allowed.OrderBy(c => Math.Abs(c - cores)).ThenBy(c => c).First();
    }

    /// <summary>
    /// 从候选里挑一条跟当前结构最接近的：先看主芯截面，再看复合芯根数。
    /// 换芯数时 3×185+2×95（5 芯）落到 4 芯档会变成 3×185+1×95，
    /// 而不是等芯的 4×185 —— 复合芯这种结构是用户特意选的，能不丢就不丢。
    /// </summary>
    private string PickClosest(IReadOnlyList<string> options, int preferredNeutral)
    {
        string best = options[0];
        double bestSection = double.MaxValue;
        int bestNeutralDistance = int.MaxValue;
        int bestNeutral = int.MaxValue;

        foreach (string model in options)
        {
            if (!CableSizing.TryParseModel(model, out _, out _, out double section, out int neutralCores, out _))
                continue;

            double sectionDistance = Math.Abs(section - _section);
            int neutralDistance = Math.Abs(neutralCores - preferredNeutral);

            if (sectionDistance < bestSection - 1e-9 ||
                (Math.Abs(sectionDistance - bestSection) < 1e-9 &&
                 (neutralDistance < bestNeutralDistance ||
                  (neutralDistance == bestNeutralDistance && neutralCores < bestNeutral))))
            {
                best = model;
                bestSection = sectionDistance;
                bestNeutralDistance = neutralDistance;
                bestNeutral = neutralCores;
            }
        }

        return best;
    }

    // ── 候选集合 ──────────────────────────────────────────────────

    private void RebuildAllOptions()
    {
        RebuildFamilyOptions();
        RebuildCoreOptions();
        RebuildModelOptions();
    }

    /// <summary>型号候选按哪个总芯数筛：成对电缆库里记的是「对数 × 2」，其余就是芯数列本身。</summary>
    private int TotalCoresForLookup => _family is { PairCable: true } ? CoreCount * 2 : CoreCount;

    private IReadOnlyList<string> BuildModelOptions(int totalCores)
    {
        if (_family is null) return [];

        return _library.GetOptions(_family.Kind)
            .Where(option => option.CoreCount == totalCores)
            .Where(option => SameFamily(option.Model, _family))
            .OrderBy(option => option.CrossSection ?? 0)
            .ThenBy(option => option.Model, StringComparer.Ordinal)
            .Select(option => option.Model)
            .ToArray();
    }

    private static bool SameFamily(string model, CableFamilySpec family)
    {
        var matched = CableFamilyCatalog.MatchModel(model);
        return matched is not null && string.Equals(matched.Name, family.Name, StringComparison.Ordinal);
    }

    private void RebuildModelOptions()
    {
        if (IsCustom || _family is null)
        {
            if (ModelOptions.Count > 0) ModelOptions = [];
            OnPropertyChanged(nameof(ModelChoice));
            return;
        }

        int total = TotalCoresForLookup;
        var options = BuildModelOptions(total).ToList();

        // 存档里带过来的型号即使库里已经停用也留在候选里：
        // 不能因为库管理里删了一条，就把用户工程里的型号悄悄换掉
        if (Model.Length > 0 && !options.Contains(Model) && ParsedTotalCores(Model) == total)
            options.Insert(0, Model);

        ModelOptions = Rebuilt(ModelOptions, options);
        OnPropertyChanged(nameof(ModelChoice));
        OnPropertyChanged(nameof(ModelHint));
    }

    /// <summary>型号里的总芯数。认不出系列、或不是当前系列的型号返回 null。</summary>
    private int? ParsedTotalCores(string model)
    {
        if (_family is null) return null;

        if (!CableSizing.TryParseModel(model, out var parsed, out int cores, out _, out int neutralCores, out _) ||
            !string.Equals(parsed.Name, _family.Name, StringComparison.Ordinal))
            return null;

        return parsed.PairCable ? cores * 2 : cores + neutralCores;
    }

    private void RebuildFamilyOptions()
    {
        if (IsCustom)
        {
            FamilyOptions = [];
            return;
        }

        var kind = KindForCategory(Category);

        // 目录本身是按「前缀长的排前面」排的（型号反解要这个顺序），直接拿来当下拉顺序的话
        // 电缆第一眼看到的是 RVVSP，YJV 被挤到中间。这里按实际使用频率重排，不动目录本身。
        string[] order = kind == CableKind.Wire ? WireFamilyOrder : CableFamilyOrder;

        FamilyOptions = Rebuilt(FamilyOptions, CableFamilyCatalog.All
            .Where(f => f.Kind == kind)
            .OrderBy(f => Array.IndexOf(order, f.Name) is var i && i >= 0 ? i : int.MaxValue)
            .Select(f => new FamilyOption(f.Name)));
    }

    private void RebuildCoreOptions()
    {
        if (IsCustom || _family is null)
        {
            CoreOptions = [];
            return;
        }

        CoreOptions = Rebuilt(CoreOptions, _family.CoreCounts);
    }

    /// <summary>系列下拉的可选项。自定义行没有系列。</summary>
    /// <remarks>
    /// 这里刻意不用 ObservableCollection 再 Clear/Add：清空集合会让 ComboBox 把选中项
    /// 置成 null，而 CoreCount 是 int，绑定写不进 null——结果就是「格子空白，行里其实有值」。
    /// 整体换一个列表实例，WPF 会把 SelectedValue 重新对着新列表解析一遍，选中项不会丢。
    /// </remarks>
    [ObservableProperty]
    private IReadOnlyList<FamilyOption> _familyOptions = [];

    /// <summary>芯数候选：当前系列允许的芯数。</summary>
    [ObservableProperty]
    private IReadOnlyList<int> _coreOptions = [];

    /// <summary>
    /// 换完候选列表之后把选中的值再推一遍。
    ///
    /// WPF 的 Selector 在 ItemsSource 换实例时会把选中项清成 null，并且不会拿新的列表
    /// 回头重新解析——于是「类别从电缆切到电线」之后系列格子就空了，而行里明明有 BV。
    /// 发一次 PropertyChanged 让绑定重新 UpdateTarget，选中项就回来了。
    /// </summary>
    private void ResyncSelections()
    {
        OnPropertyChanged(nameof(FamilyName));
        OnPropertyChanged(nameof(CoreCount));
        OnPropertyChanged(nameof(ModelChoice));
    }

    /// <summary>
    /// 内容没变就把原列表原样返回——不触发 PropertyChanged，也就不用换 ItemsSource。
    /// 这一条很重要：展开着的下拉被换 ItemsSource 会丢焦点。
    /// </summary>
    private static IReadOnlyList<T> Rebuilt<T>(IReadOnlyList<T> current, IEnumerable<T> wanted)
    {
        var next = wanted as IReadOnlyList<T> ?? wanted.ToArray();
        return current.SequenceEqual(next) ? current : next;
    }

    private Dictionary<string, CableSpecOption> Index => _index ??= BuildIndex();

    private Dictionary<string, CableSpecOption> BuildIndex()
    {
        var map = new Dictionary<string, CableSpecOption>(StringComparer.Ordinal);

        foreach (var kind in (ReadOnlySpan<CableKind>)[CableKind.Cable, CableKind.Wire])
        {
            foreach (var option in _library.GetOptions(kind))
            {
                map[Normalize(option.Model)] = option;
            }
        }

        return map;
    }

    // ── 属性变化通知 ──────────────────────────────────────────────

    private void NotifyDerived()
    {
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(IsCable));
        OnPropertyChanged(nameof(IsStructured));
        OnPropertyChanged(nameof(NeedsFamily));
        OnPropertyChanged(nameof(ModelChoice));
        OnPropertyChanged(nameof(ModelHint));
        OnPropertyChanged(nameof(CoreText));
        OnPropertyChanged(nameof(CoreHint));
        OnPropertyChanged(nameof(HasCoresNote));
        OnPropertyChanged(nameof(DiameterCaption));
        OnPropertyChanged(nameof(DiameterHint));
        OnPropertyChanged(nameof(DiameterProblem));
        OnPropertyChanged(nameof(HasDiameterProblem));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(HasSpecProblem));
        OnPropertyChanged(nameof(SpecIssueText));
        OnPropertyChanged(nameof(IssueText));
        OnPropertyChanged(nameof(IsCounted));
        OnPropertyChanged(nameof(Kind));
    }

    /// <summary>转成计算层实体。芯数存「总芯数」，截面从型号里读，与存档口径一致。</summary>
    public CableItem ToItem(int sortOrder) => new()
    {
        Model = string.IsNullOrWhiteSpace(Model) ? "未命名" : Model.Trim(),
        Kind = Kind,
        IsCustom = IsCustom,
        // 结构认不出来（自定义行、库外型号还没选系列）时芯数留空。
        // 存 0 会被存档校验判成「芯数不是正整数」，一条这样的行就能让整份工程存不下去。
        CoreCount = IsCustom || TotalCores <= 0 ? null : TotalCores,
        // 截面从型号里读：自定义行认得出结构就写，认不出（ZR-YJV22 之类）就不写，
        // 免得工程文件里出现「型号 ZR-YJV22-3×185 配着截面 50」这种自相矛盾的记录
        CrossSection = CrossSectionOf(Model),
        OuterDiameter = OuterDiameter,
        Quantity = Quantity,
        SortOrder = sortOrder
    };

    /// <summary>总芯数：成对电缆按 2×对数；复合芯的芯数列本来就是总根数。</summary>
    private int TotalCores
    {
        get
        {
            if (IsCustom) return 0;
            if (Category == RowCategory.Wire) return 1;
            return _family is { PairCable: true } ? CoreCount * 2 : CoreCount;
        }
    }

    private static double? CrossSectionOf(string model) =>
        CableSizing.TryParseModel(model, out _, out _, out double section, out _, out _) && section > 0
            ? section
            : null;

    private static CableKind KindForCategory(RowCategory category) =>
        category == RowCategory.Wire ? CableKind.Wire : CableKind.Cable;

    /// <summary>
    /// 统一写法再比较：小写 x 与全角 × 都当乘号，空格去掉。
    /// 用户手打型号很难和库里一字不差，这一步不做就基本匹配不上。
    /// </summary>
    private static string Normalize(string text) =>
        text.Trim().ToUpperInvariant()
            .Replace('X', '×')
            .Replace('＊', '×')
            .Replace("*", "×")
            .Replace(" ", string.Empty);

    /// <summary>型号里的数字写法：1.0 mm² 保留一位小数（行业里写 1.0），其余去掉多余的 0。</summary>
    private static string FormatSection(double value) => value == 1.0
        ? "1.0"
        : value.ToString("0.##", CultureInfo.InvariantCulture);
}
