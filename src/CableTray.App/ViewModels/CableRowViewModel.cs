using System.Collections.ObjectModel;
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
/// 中性芯下拉项。<see cref="Cores"/> 为 0 表示等芯规格（没有中性芯）。
/// 复合芯的写法是「3×300+1×150」，这里只选根数，截面由主芯截面按国标往下两档推。
/// </summary>
public sealed record NeutralOption(int Cores, double Section)
{
    public static readonly NeutralOption None = new(0, 0);

    public string Label => Cores <= 0 ? "—" : $"{Cores}×{CableRowViewModel.FormatSection(Section)}";

    public override string ToString() => Label;
}

/// <summary>
/// 清单中的一行：<b>按电缆结构录入，型号是算出来的结果</b>。
///
/// 录入顺序是「类别 → 系列 → 芯数 × 截面 → 中性芯」，型号与外径随后生成：
/// <list type="bullet">
/// <item>芯数、截面、中性芯是唯一的输入，型号永远不会反过来改写它们；</item>
/// <item>3+1 复合芯选中性芯根数即可，改芯数、改截面都不会把 +1×150 弄丢；</item>
/// <item>成对电缆（RVVSP）的芯数列填的是「对数」，型号写成 6×2×2.5；</item>
/// <item>单芯电力电缆（YJV-1×50）就是「电缆 + 1 芯」，不会再被当成电线；</item>
/// <item>生成的型号在库里查得到就用库里的外径，查不到按国标结构算；</item>
/// <item>系列里没有的型号（ZR-YJV22 之类）走「自定义」：型号、截面、外径自己填。</item>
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

    /// <summary>用户手改过外径：之后改型号、改截面都不再覆盖它，直到外径被清空。</summary>
    private bool _diameterManual;

    /// <summary>当前系列。自定义行、或存档里的型号认不出结构时为 null。</summary>
    private CableFamilySpec? _family;

    /// <summary>全库型号索引，生成的型号拿去查库里的外径。</summary>
    private Dictionary<string, CableSpecOption>? _index;

    /// <summary>线径解析后的数值。文本框里是字符串，这里放可用值，避免每次筛选都重新解析。</summary>
    private double _section;

    [ObservableProperty]
    private RowCategory _category = RowCategory.Cable;

    /// <summary>系列名，如 YJV。绑定用字符串，重建下拉后还能按值选回去。</summary>
    [ObservableProperty]
    private string _familyName = string.Empty;

    /// <summary>主芯数。电线固定 1；成对电缆这里是对数。</summary>
    [ObservableProperty]
    private int _coreCount = 1;

    /// <summary>主芯截面的输入文本。用字符串而不是 double：用户清空、只打一半时不该变成 0。</summary>
    [ObservableProperty]
    private string _sectionText = string.Empty;

    /// <summary>中性芯根数：0 表示等芯，1 表示 +1×n，2 表示 +2×n。这是当前生效的值。</summary>
    [ObservableProperty]
    private int _neutralCores;

    /// <summary>
    /// 用户选过的中性芯根数。5 芯、小截面这些不支持复合芯的状态下生效值为 0，
    /// 但偏好留着——芯数改回 3 或 4 时 +1×150 要能回来，不能悄悄丢掉。
    /// </summary>
    private int _neutralPreference;

    /// <summary>生成的型号。自定义行由用户直接填写。</summary>
    [ObservableProperty]
    private string _model = string.Empty;

    [ObservableProperty]
    private double _outerDiameter;

    [ObservableProperty]
    private int _quantity = 1;

    public static IReadOnlyList<CategoryOption> CategoryOptions { get; } =
    [
        new(RowCategory.Wire, "电线"),
        new(RowCategory.Cable, "电缆"),
        new(RowCategory.Custom, "自定义")
    ];

    /// <summary>结构被改动过一次。主界面订阅它来重算，删除行时记得解绑。</summary>
    public event EventHandler? Changed;

    public CableRowViewModel(ICableSpecRepository? library = null)
    {
        _library = library ?? AppServices.Library;
        RebuildAllOptions();
    }

    /// <summary>按结构建行。型号与外径由结构生成，不用逐项传。</summary>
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
                row.CoreCount = cores;
                row._section = section;
                row.SectionText = section > 0 ? FormatSection(section) : string.Empty;
                row._neutralPreference = neutralCores;
                row.NeutralCores = neutralCores;
                row.NormalizeStructure();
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

            row.Quantity = item.Quantity;
            row.OuterDiameter = item.OuterDiameter;
            row.Model = item.Model;

            if (!item.IsCustom &&
                CableSizing.TryParseModel(item.Model, out var family, out int cores, out double section,
                    out int neutralCores, out _) &&
                family.Kind == item.Kind)
            {
                row._family = CableFamilyCatalog.Find(family.Name);
                row.FamilyName = family.Name;
                row.CoreCount = cores;          // 成对电缆是对数，与录入口径一致
                row._section = section;
                row.SectionText = FormatSection(section);
                row._neutralPreference = neutralCores;
                row.NeutralCores = neutralCores;
            }
            else
            {
                row._section = item.CrossSection ?? 0;
                row.SectionText = item.CrossSection is > 0 ? FormatSection(item.CrossSection.Value) : string.Empty;
                row.CoreCount = item.CoreCount ?? 0;
            }

            // 存档没带外径时才补算，带了就尊重快照；顺便把手填标记归零，
            // 否则第一次改截面时算法值会被"用户手填"挡住
            if (row.OuterDiameter <= 0 && row._family is not null && !item.IsCustom)
                row.OuterDiameter = row.ResolveDiameter(row.Model, row._family);

            row._diameterManual = false;
        }
        finally
        {
            row._syncing = false;
        }

        row.RebuildAllOptions();
        row.NotifyDerived();

        return row;
    }

    // ── 派生属性 ──────────────────────────────────────────────────

    /// <summary>当前行的线缆类型。自定义行按型号猜一个，只影响报表里的「类别」文字。</summary>
    public CableKind Kind => IsCustom
        ? CableModelClassifier.ClassifyKind(Model)
        : Category == RowCategory.Wire ? CableKind.Wire : CableKind.Cable;

    public bool IsCustom => Category == RowCategory.Custom;

    /// <summary>只有电缆才让选芯数与中性芯。电线固定单芯、自定义自己填。</summary>
    public bool IsCable => Category == RowCategory.Cable;

    /// <summary>结构齐全，型号是算出来的（而不是存档里原样带过来的）。</summary>
    public bool IsStructured => !IsCustom && _family is not null;

    /// <summary>芯数格子里的文字，非电缆行用它代替下拉。</summary>
    public string CoreText => IsCustom ? "—" : CoreCount.ToString();

    /// <summary>成对电缆的芯数是「对数」，界面上要说清，否则 6 对会录成 6 芯。</summary>
    public string CoreHint => _family is { PairCable: true }
        ? $"{CoreCount} 对（{CoreCount * 2} 芯）：型号写成 {CoreCount}×2×{FormatSection(_section)}"
        : "主芯根数";

    /// <summary>线径数值，0 表示还没填或填错了。</summary>
    public double Section => _section;

    /// <summary>中性芯截面，按主芯截面推。没有中性芯时是 0。</summary>
    public double NeutralSectionValue => NeutralCores > 0 ? CableFamilyCatalog.NeutralSection(_section) : 0;

    /// <summary>能不能选中性芯：只有 3+1 / 3+2 / 4+1 结构的电力电缆才有。</summary>
    public bool CanPickNeutral => NeutralOptions.Count > 1;

    /// <summary>中性芯格子里的文字，不能选的时候显示「—」。</summary>
    public string NeutralText => !IsCustom && NeutralCores > 0
        ? $"{NeutralCores}×{FormatSection(NeutralSectionValue)}"
        : "—";

    /// <summary>系列下拉的可选项。自定义行没有系列。</summary>
    public ObservableCollection<FamilyOption> FamilyOptions { get; } = [];

    /// <summary>芯数候选：当前系列允许的芯数。</summary>
    public ObservableCollection<int> CoreOptions { get; } = [];

    /// <summary>截面候选：当前系列 + 芯数允许的截面。可编辑，库外截面也能直接打。</summary>
    public ObservableCollection<string> SectionOptions { get; } = [];

    /// <summary>中性芯候选：等芯 / +1×n / +2×n。</summary>
    public ObservableCollection<NeutralOption> NeutralOptions { get; } = [];

    /// <summary>外径的显示文字。单独占一列，只读；自定义行换成可改的数字框。</summary>
    public string DiameterCaption => OuterDiameter > 0 ? $"φ{OuterDiameter:0.#}" : "φ—";

    /// <summary>外径或数量无效时标红，由样式触发器读取。</summary>
    public bool HasError => OuterDiameter <= 0 || Quantity <= 0 || string.IsNullOrWhiteSpace(Model);

    /// <summary>为什么这一行没被算进去。界面上挂在型号列，鼠标悬停能看见。</summary>
    public string IssueText => OuterDiameter > 0 && Quantity > 0 && !string.IsNullOrWhiteSpace(Model)
        ? string.Empty
        : OuterDiameter <= 0 ? $"外径未知：{Model} 不在电缆库里，也认不出结构。请选系列，或改成自定义填外径。"
        : Quantity <= 0 ? "数量必须是正整数。"
        : "型号为空。";

    // ── 用户操作 ──────────────────────────────────────────────────

    partial void OnCategoryChanged(RowCategory value)
    {
        if (_syncing) return;

        _syncing = true;
        try
        {
            if (value == RowCategory.Custom)
            {
                // 型号、截面、芯数、外径都保留：从 YJV-3×185 切到自定义，十有八九是
                // 「这个型号库里没有」，让用户重新抄一遍反而招人烦。
                // 芯数只是界面上不显示（换成「—」），切回来还要接着用。
                _family = null;
                FamilyName = string.Empty;
                _diameterManual = false;
            }
            else
            {
                var kind = value == RowCategory.Wire ? CableKind.Wire : CableKind.Cable;

                // 优先沿用原来的系列；从自定义切回来则先按当前型号反解一遍，
                // 让「手写了 YJV-3×120 再切回电缆」能回到 3 芯 120
                _family = _family is { } kept && kept.Kind == kind ? kept : null;

                int cores = CoreCount;
                double section = _section;

                if (_family is null && AdoptFromModel(Model, kind, out var parsed, out int pCores,
                        out double pSection, out int pNeutral))
                {
                    _family = parsed;
                    cores = pCores;
                    section = pSection;
                    _neutralPreference = pNeutral;
                }

                _family ??= DefaultFamily(kind);
                FamilyName = _family.Name;

                CoreCount = ClampCores(_family, cores);
                _section = ClampSection(_family, CoreCount, section);
                SectionText = _section > 0 ? FormatSection(_section) : string.Empty;
                NeutralCores = EffectiveNeutral(_family, CoreCount);
                Regenerate();
            }
        }
        finally
        {
            _syncing = false;
        }

        RebuildAllOptions();
        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnFamilyNameChanged(string value)
    {
        if (_syncing) return;

        _syncing = true;
        try
        {
            _family = CableFamilyCatalog.Find(value);
            if (_family is not null)
            {
                CoreCount = ClampCores(_family, CoreCount);
                _section = ClampSection(_family, CoreCount, _section);
                SectionText = _section > 0 ? FormatSection(_section) : string.Empty;
                NeutralCores = EffectiveNeutral(_family, CoreCount);
                Regenerate();
            }
        }
        finally
        {
            _syncing = false;
        }

        RebuildAllOptions();
        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnCoreCountChanged(int value)
    {
        if (_syncing) return;

        _syncing = true;
        try
        {
            if (_family is not null)
            {
                _section = ClampSection(_family, value, _section);
                SectionText = _section > 0 ? FormatSection(_section) : string.Empty;
                NeutralCores = EffectiveNeutral(_family, value);
                Regenerate();
            }
        }
        finally
        {
            _syncing = false;
        }

        RebuildSectionOptions();
        RebuildNeutralOptions();
        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSectionTextChanged(string value)
    {
        if (_syncing) return;

        _section = ParseSection(value);

        _syncing = true;
        try
        {
            if (IsCustom)
            {
                // 自定义行按国标结构试算外径；用户手填过就不动
                if (!_diameterManual && _section > 0 && CableSizing.TryCalculate(Model, out double calculated))
                    OuterDiameter = calculated;

                RebuildNeutralOptions();
            }
            else if (_family is not null)
            {
                // 截面降到 2.5 以下就不再是复合芯规格，先把中性芯收回来再生成型号
                NeutralCores = EffectiveNeutral(_family, CoreCount);
                Regenerate();
                RebuildNeutralOptions();
            }
        }
        finally
        {
            _syncing = false;
        }

        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnNeutralCoresChanged(int value)
    {
        if (_syncing) return;

        // 记下用户的意图：样子不支持的工况（5 芯、小截面）下生效值为 0，
        // 但改回 3 芯 / 4 芯时它还要回来
        _neutralPreference = value;

        _syncing = true;
        try
        {
            if (_family is not null) Regenerate();
        }
        finally
        {
            _syncing = false;
        }

        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>自定义行手打型号。能算出结构就顺带纠正截面与外径，算不出就保持手填值。</summary>
    partial void OnModelChanged(string value)
    {
        if (_syncing) return;

        if (IsCustom && !_diameterManual &&
            CableSizing.TryCalculate(value, out double calculated))
        {
            _syncing = true;
            try { OuterDiameter = calculated; }
            finally { _syncing = false; }
        }

        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnOuterDiameterChanged(double value)
    {
        if (_syncing) return;

        // 清空外径等于取消手填，之后结构一变就重新试算
        _diameterManual = value > 0;
        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    partial void OnQuantityChanged(int value)
    {
        if (_syncing) return;

        NotifyDerived();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>库内容变化后重取候选，比如用户在库管理里新增了型号。</summary>
    public void RefreshSuggestions()
    {
        _index = null;
        RebuildAllOptions();

        if (IsStructured)
        {
            _syncing = true;
            try { Regenerate(); }
            finally { _syncing = false; }
        }

        NotifyDerived();
    }

    // ── 结构维护 ──────────────────────────────────────────────────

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
        out int cores, out double section, out int neutralCores)
    {
        family = null;
        cores = 0;
        section = 0;
        neutralCores = 0;

        if (!CableSizing.TryParseModel(model, out var parsed, out int parsedCores, out double parsedSection,
                out int parsedNeutral, out _))
            return false;

        if (parsed.Kind != kind) return false;

        family = CableFamilyCatalog.Find(parsed.Name);
        if (family is null) return false;

        cores = parsedCores;
        section = parsedSection;
        neutralCores = parsedNeutral;
        return true;
    }

    /// <summary>把芯数、截面、中性芯收进当前系列允许的范围，一次调用即可自洽。</summary>
    private void NormalizeStructure()
    {
        if (_family is null) return;

        CoreCount = ClampCores(_family, CoreCount);
        _section = ClampSection(_family, CoreCount, _section);
        SectionText = _section > 0 ? FormatSection(_section) : string.Empty;
        NeutralCores = EffectiveNeutral(_family, CoreCount);
        Regenerate();
    }

    /// <summary>重算型号与外径。型号只由结构决定，不再有任何反向回写。</summary>
    private void Regenerate()
    {
        if (_family is null || IsCustom) return;

        string model = ComposeModel(_family);
        if (!string.Equals(Model, model, StringComparison.Ordinal)) Model = model;

        OuterDiameter = ResolveDiameter(model, _family);
    }

    private string ComposeModel(CableFamilySpec family)
    {
        string section = FormatSection(_section);

        if (family.Kind == CableKind.Wire) return $"{family.Name}-{section}";

        // 成对电缆：芯数列是「对数」，型号写成 n×2×S
        if (family.PairCable) return $"{family.Name}-{CoreCount}×2×{section}";

        if (NeutralCores > 0)
        {
            double neutral = CableFamilyCatalog.NeutralSection(_section);
            return $"{family.Name}-{CoreCount}×{section}+{NeutralCores}×{FormatSection(neutral)}";
        }

        return $"{family.Name}-{CoreCount}×{section}";
    }

    /// <summary>库里有这条规格就用库里的外径（用户可能手工改过），没有就按国标结构算。</summary>
    private double ResolveDiameter(string model, CableFamilySpec family)
    {
        if (string.IsNullOrWhiteSpace(model) || _section <= 0) return 0;

        if (Index.TryGetValue(Normalize(model), out var spec) && spec.OuterDiameter > 0)
            return spec.OuterDiameter;

        double neutral = NeutralCores > 0 ? CableFamilyCatalog.NeutralSection(_section) : 0;
        double calculated = CableSizing.Calculate(family, CoreCount, _section, NeutralCores, neutral);
        return calculated > 0 ? calculated : 0;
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

    private static double ClampSection(CableFamilySpec family, int cores, double section)
    {
        var allowed = SectionsFor(family, cores);
        if (allowed.Count == 0) return section;
        if (allowed.Any(s => Math.Abs(s - section) < 1e-9)) return section;
        if (section <= 0) return allowed[0];

        return allowed.OrderBy(s => Math.Abs(s - section)).ThenBy(s => s).First();
    }

    /// <summary>
    /// 中性芯只在 3+1 / 3+2 / 4+1 的电力电缆里有意义：3 芯可带 1 或 2 根，
    /// 4 芯只带 1 根，截面小于 2.5 不做复合芯。不满足时生效值为 0，但偏好保留。
    /// </summary>
    private int EffectiveNeutral(CableFamilySpec family, int cores)
    {
        if (_neutralPreference <= 0) return 0;
        if (!family.PowerComposite) return 0;
        if (_section < 2.5) return 0;
        if (cores is not (3 or 4)) return 0;

        int max = cores == 3 ? 2 : 1;
        return Math.Min(_neutralPreference, max);
    }

    /// <summary>某系列某芯数允许的截面。大芯数只做小截面，靠 SectionLimitByCores 收口。</summary>
    public static IReadOnlyList<double> SectionsFor(CableFamilySpec family, int cores)
    {
        var source = cores == 1 && family.SingleSections.Count > 0
            ? family.SingleSections
            : family.Sections;

        if (family.SectionLimitByCores.Count == 0) return source;

        double limit = family.SectionLimitByCores.Lookup(cores);
        return source.Where(s => s <= limit + 1e-9).ToArray();
    }

    // ── 候选集合 ──────────────────────────────────────────────────

    private void RebuildAllOptions()
    {
        RebuildFamilyOptions();
        RebuildCoreOptions();
        RebuildSectionOptions();
        RebuildNeutralOptions();
    }

    private void RebuildFamilyOptions()
    {
        if (IsCustom)
        {
            Sync(FamilyOptions, []);
            return;
        }

        var kind = KindForCategory(Category);
        Sync(FamilyOptions, CableFamilyCatalog.All
            .Where(f => f.Kind == kind)
            .Select(f => new FamilyOption(f.Name)));
    }

    private void RebuildCoreOptions()
    {
        if (IsCustom || _family is null)
        {
            Sync(CoreOptions, []);
            return;
        }

        Sync(CoreOptions, _family.CoreCounts);
    }

    private void RebuildSectionOptions()
    {
        if (IsCustom || _family is null)
        {
            Sync(SectionOptions, []);
            return;
        }

        Sync(SectionOptions, SectionsFor(_family, CoreCount).Select(FormatSection));
    }

    private void RebuildNeutralOptions()
    {
        if (IsCustom || _family is null || !_family.PowerComposite || CoreCount is not (3 or 4))
        {
            Sync(NeutralOptions, [NeutralOption.None]);
            OnPropertyChanged(nameof(NeutralText));
            OnPropertyChanged(nameof(CanPickNeutral));
            return;
        }

        double neutral = CableFamilyCatalog.NeutralSection(_section);
        int max = CoreCount == 3 ? 2 : 1;

        Sync(NeutralOptions, Enumerable.Range(0, max + 1).Select(n => n == 0 ? NeutralOption.None : new NeutralOption(n, neutral)));
        OnPropertyChanged(nameof(NeutralText));
        OnPropertyChanged(nameof(CanPickNeutral));
    }

    /// <summary>
    /// 只改有变化的项。直接 Clear + Add 会让下拉把选中项重置掉，
    /// 正在编辑的单元格也会被顶掉。
    /// </summary>
    private static void Sync<T>(ObservableCollection<T> target, IEnumerable<T> source)
    {
        var wanted = source.ToList();
        if (target.SequenceEqual(wanted)) return;

        target.Clear();
        foreach (var item in wanted) target.Add(item);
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
        OnPropertyChanged(nameof(CoreText));
        OnPropertyChanged(nameof(CoreHint));
        OnPropertyChanged(nameof(Section));
        OnPropertyChanged(nameof(NeutralText));
        OnPropertyChanged(nameof(CanPickNeutral));
        OnPropertyChanged(nameof(DiameterCaption));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(IssueText));
        OnPropertyChanged(nameof(Kind));
    }

    /// <summary>转成计算层实体。芯数存「总芯数」，与存档口径一致。</summary>
    public CableItem ToItem(int sortOrder) => new()
    {
        Model = string.IsNullOrWhiteSpace(Model) ? "未命名" : Model.Trim(),
        Kind = Kind,
        IsCustom = IsCustom,
        CoreCount = IsCustom ? null : TotalCores,
        CrossSection = _section > 0 ? _section : null,
        OuterDiameter = OuterDiameter,
        Quantity = Quantity,
        SortOrder = sortOrder
    };

    /// <summary>总芯数：成对电缆按 2×对数，复合芯算上中性芯。</summary>
    private int TotalCores
    {
        get
        {
            if (IsCustom) return 0;
            if (Category == RowCategory.Wire) return 1;
            if (_family is { PairCable: true }) return CoreCount * 2 + NeutralCores;
            return CoreCount + NeutralCores;
        }
    }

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

    public static string FormatSection(double value) => value == 1.0
        ? "1.0"
        : value.ToString("0.##", CultureInfo.InvariantCulture);

    private static double ParseSection(string? text)
    {
        string clean = (text ?? string.Empty).Trim()
            .Replace("mm²", string.Empty)
            .Replace("mm2", string.Empty);

        return double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : 0;
    }
}
