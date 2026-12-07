using System.IO;
using CableTray.App.ViewModels;
using CableTray.Data;
using CableTray.Data.Projects;
using CableTray.Domain;
using CableTray.Domain.Sizing;

namespace CableTray.App.Tests;

/// <summary>
/// 线缆清单的录入逻辑。这里守的是「改一个字段不能把别的字段弄丢」：
/// 型号是结构的唯一来源、复合芯、单芯电力电缆、成对电缆、存档往返，以及一次编辑只重算一次。
/// </summary>
public sealed class CableRowTests : IDisposable
{
    private readonly string _dbPath;
    private readonly ICableSpecRepository _library;

    public CableRowTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"cabletray-row-{Guid.NewGuid():N}.db");
        _library = new SqliteCableSpecRepository(_dbPath);
        _library.EnsureCreated();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        TryDelete(_dbPath);
        TryDelete(_dbPath + "-wal");
        TryDelete(_dbPath + "-shm");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // 临时文件删不掉不影响测试结论
        }
    }

    private CableRowViewModel Row(RowCategory category, string family, int cores, double section,
        int neutralCores = 0, int quantity = 1)
        => CableRowViewModel.Create(category, family, cores, section, neutralCores, quantity, _library);

    [Fact]
    public void 选中复合芯型号后芯数截面外径一起跟上()
    {
        var row = Row(RowCategory.Cable, "YJV", 5, 50);

        row.ModelChoice = "YJV-3×185+2×95";

        Assert.Equal("YJV-3×185+2×95", row.Model);
        Assert.Equal(5, row.CoreCount);                 // 3 + 2 = 5 芯
        Assert.Equal(185, row.ToItem(0).CrossSection);
        Assert.True(row.OuterDiameter > 0);
        Assert.True(row.IsCounted);

        // 存盘记的是总根数，不会是 5 + 2 = 7
        Assert.Equal(5, row.ToItem(0).CoreCount);
    }

    [Fact]
    public void 候选是该系列该芯数在库里的全部型号()
    {
        var row = Row(RowCategory.Cable, "YJV", 5, 50);

        Assert.True(row.IsStructured);

        // 5 芯这一档：5 等芯、3+2、4+1 都算，全都来自库，不是自己按矩阵拼的
        Assert.Contains("YJV-5×50", row.ModelOptions);
        Assert.Contains("YJV-3×50+2×25", row.ModelOptions);
        Assert.Contains("YJV-4×50+1×25", row.ModelOptions);

        // 只能出现该系列、且总芯数是 5 的型号
        Assert.All(row.ModelOptions, model => Assert.StartsWith("YJV-", model));
        Assert.All(row.ModelOptions, model =>
            Assert.True(CableSizing.TryParseModel(model, out _, out int cores, out _, out int neutral, out _)
                        && cores + neutral == 5, $"{model} 不是 5 芯"));
    }

    [Fact]
    public void 四芯这一档包含三等芯加一与四等芯()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);

        Assert.Contains("YJV-4×50", row.ModelOptions);
        Assert.Contains("YJV-3×50+1×25", row.ModelOptions);
        Assert.DoesNotContain(row.ModelOptions, m => m.Contains("+2×"));   // 3+2 是 5 芯，不进 4 芯档
    }

    [Fact]
    public void 换系列时保留结构最接近的那条()
    {
        var row = Row(RowCategory.Cable, "YJV", 5, 120);
        row.ModelChoice = "YJV-4×120+1×70";

        row.FamilyName = "VV";

        Assert.Equal("VV-4×120+1×70", row.Model);
        Assert.Equal(5, row.CoreCount);
        Assert.Equal(120, row.ToItem(0).CrossSection);
    }

    [Fact]
    public void 换芯数时复合芯结构尽量保住()
    {
        var row = Row(RowCategory.Cable, "YJV", 5, 185);
        row.ModelChoice = "YJV-3×185+2×95";

        row.CoreCount = 4;                              // 3+2 是 5 芯，4 芯档最接近的是 3+1
        Assert.Equal("YJV-3×185+1×95", row.Model);
        Assert.Equal(4, row.CoreCount);

        row.CoreCount = 3;                              // 3 芯档只有等芯
        Assert.Equal("YJV-3×185", row.Model);

        row.CoreCount = 4;                              // 回到 4 芯，等芯型号就在候选里
        Assert.Equal("YJV-4×185", row.Model);
    }

    [Fact]
    public void 电线也用库里的型号下拉()
    {
        var row = Row(RowCategory.Wire, "BV", 1, 2.5);

        Assert.True(row.IsStructured);
        Assert.Equal(1, row.CoreCount);
        Assert.Contains("BV-2.5", row.ModelOptions);
        Assert.Contains("BV-16", row.ModelOptions);

        row.ModelChoice = "BV-16";

        Assert.Equal("BV-16", row.Model);
        Assert.True(row.OuterDiameter > 0);
        Assert.Equal(1, row.ToItem(0).CoreCount);
        Assert.Equal(16, row.ToItem(0).CrossSection);
    }

    [Fact]
    public void 型号为空时提示去库里挑一条()
    {
        var row = new CableRowViewModel(_library) { Category = RowCategory.Cable };

        Assert.False(row.IsCounted);
        Assert.True(row.HasSpecProblem);
        Assert.Contains("还没选型号", row.SpecIssueText);

        // 选了系列就会自动落到一条型号上，不用再逐项填结构
        row.FamilyName = "YJV";
        row.CoreCount = 4;

        Assert.Equal("YJV-4×1.5", row.Model);
        Assert.True(row.IsCounted);
    }

    [Fact]
    public void 单芯电力电缆仍然是电缆()
    {
        var row = Row(RowCategory.Cable, "YJV", 1, 50);

        Assert.Equal("YJV-1×50", row.Model);
        Assert.Equal(CableKind.Cable, row.Kind);

        row.CoreCount = 2;
        row.CoreCount = 1;

        Assert.Equal(RowCategory.Cable, row.Category);
        Assert.Equal("YJV-1×50", row.Model);
        Assert.Equal(13.2, row.OuterDiameter, 1);
    }

    [Fact]
    public void 成对电缆的芯数是对数()
    {
        var row = Row(RowCategory.Cable, "RVVSP", 6, 2.5);

        Assert.Equal("RVVSP-6×2×2.5", row.Model);
        Assert.Equal(6, row.CoreCount);
        Assert.Contains("6 对", row.CoreHint);

        // 候选按「对数 × 2」去库里筛：库里这条记的是 12 芯
        Assert.Contains("RVVSP-6×2×2.5", row.ModelOptions);

        // 存档里仍然记总芯数，与老工程口径一致
        Assert.Equal(12, row.ToItem(0).CoreCount);
    }

    [Fact]
    public void 一次编辑只发一次变更事件()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);
        int changed = 0;
        row.Changed += (_, _) => changed++;

        row.ModelChoice = "YJV-4×95";
        Assert.Equal(1, changed);

        changed = 0;
        row.CoreCount = 3;
        Assert.Equal(1, changed);

        changed = 0;
        row.FamilyName = "VV";
        Assert.Equal(1, changed);
    }

    [Fact]
    public void 改系列后芯数不变式()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 25);

        row.FamilyName = "VV";
        Assert.Equal("VV-4×25", row.Model);
        Assert.Equal(4, row.CoreCount);

        row.FamilyName = "YJV";
        Assert.Equal("YJV-4×25", row.Model);
        Assert.Equal(4, row.CoreCount);
    }

    [Fact]
    public void 自定义行填了型号切回电缆能回到原结构()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);

        row.Category = RowCategory.Custom;
        row.Model = "YJV-3×120";
        row.Category = RowCategory.Cable;

        Assert.Equal("YJV-3×120", row.Model);
        Assert.Equal(3, row.CoreCount);
        Assert.Equal(120, row.ToItem(0).CrossSection);
    }

    [Fact]
    public void 存档往返保留复合芯与芯数()
    {
        var row = Row(RowCategory.Cable, "YJV", 3, 300, neutralCores: 1, quantity: 2);
        CableItem item = row.ToItem(0);

        Assert.Equal(4, item.CoreCount);        // 总芯数 3 + 1
        Assert.Equal(300, item.CrossSection);

        var restored = CableRowViewModel.FromItem(item, _library);

        Assert.Equal("YJV-3×300+1×150", restored.Model);
        Assert.Equal(4, restored.CoreCount);        // 复合芯记总根数，读回来落在 4 芯这一档
        Assert.True(restored.IsStructured);         // 型号仍是唯一的结构来源
        Assert.Equal(2, restored.Quantity);
        Assert.Equal(row.OuterDiameter, restored.OuterDiameter, 2);
    }

    [Fact]
    public void 存档里库里没有的型号不会被悄悄换掉()
    {
        // 5 芯最大只做到 400，所以这条库里查不到——但型号写法认得出来
        var restored = CableRowViewModel.FromItem(new CableItem
        {
            Model = "YJV-5×630",
            Kind = CableKind.Cable,
            CoreCount = 5,
            CrossSection = 630,
            OuterDiameter = 96.5,
            Quantity = 2
        }, _library);

        Assert.Equal("YJV-5×630", restored.Model);
        Assert.Equal(5, restored.CoreCount);
        Assert.Contains("YJV-5×630", restored.ModelOptions);   // 留在候选里，用户能看见自己存的是什么
        Assert.True(restored.IsCounted);                        // 外径沿用存档，照样算进排列
        Assert.Contains("库外型号", restored.SpecIssueText);    // 悬停能看出它没走库里的外径
    }

    [Fact]
    public void 认不出系列的型号只显示原文并提示怎么修()
    {
        var restored = CableRowViewModel.FromItem(new CableItem
        {
            Model = "ZR-YJV22-3×185",       // 库外型号，前缀不在九个系列里
            Kind = CableKind.Cable,
            OuterDiameter = 52.8,
            Quantity = 2
        }, _library);

        Assert.Equal("ZR-YJV22-3×185", restored.Model);
        Assert.False(restored.IsStructured);            // 型号格退回只显示文字，不给下拉
        Assert.True(restored.IsCounted);                // 外径是存档里的实测值，照样能算
        Assert.Contains("认不出结构", restored.SpecIssueText);
        Assert.Contains("自定义", restored.SpecIssueText);
    }

    [Fact]
    public void 减掉的行不再触发重算()
    {
        var vm = new MainViewModel(_library);
        int renders = 0;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Result)) renders++;
        };

        var victim = vm.Rows[0];
        vm.Rows.Remove(victim);

        renders = 0;
        victim.Quantity = 99;

        Assert.Equal(0, renders);
    }

    [Fact]
    public void 外径未知的行会被提示而不是静默丢掉()
    {
        var vm = new MainViewModel(_library);
        vm.Rows.Clear();

        vm.Rows.Add(Row(RowCategory.Cable, "YJV", 4, 50, quantity: 2));

        var custom = Row(RowCategory.Custom, "", 0, 0, quantity: 2);
        custom.Model = "ZR-YVV22-3×185";        // 库外型号，认不出结构
        vm.Rows.Add(custom);

        Assert.True(vm.HasNotIncluded);
        Assert.Contains("1 条未计入", vm.NotIncludedText);
        Assert.False(string.IsNullOrWhiteSpace(custom.IssueText));
    }

    [Fact]
    public void 数量输错时保留原文并停止计入排列()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50, quantity: 6);

        row.QuantityText = "abc";

        Assert.Equal("abc", row.QuantityText);      // 原文留着，不是悄悄退回 6
        Assert.Equal(6, row.Quantity);              // 上一次有效值还在，用户改回来不用重算
        Assert.True(row.HasQuantityProblem);
        Assert.False(row.IsCounted);
        Assert.Contains("abc", row.QuantityHint);
    }

    [Fact]
    public void 数量填零是合法的不参与排列而不是报错()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50, quantity: 6);

        row.QuantityText = "0";

        Assert.Equal(0, row.Quantity);
        Assert.False(row.HasQuantityProblem);
        Assert.True(row.QuantityExcluded);
        Assert.False(row.IsCounted);
    }

    [Fact]
    public void 离开输入框时非法数量恢复成上次有效值()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50, quantity: 6);
        row.QuantityText = "-1";

        row.CommitQuantityText();

        Assert.Equal("6", row.QuantityText);
        Assert.Equal(6, row.Quantity);
        Assert.False(row.HasQuantityProblem);
        Assert.True(row.IsCounted);
    }

    [Fact]
    public void 数量超出上限会被明确拒绝()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50, quantity: 6);

        row.QuantityText = "123456";

        Assert.Equal(6, row.Quantity);
        Assert.True(row.HasQuantityProblem);
        Assert.Contains("9999", row.QuantityProblem);
    }

    [Fact]
    public void 删掉的行能撤销并回到原来的位置()
    {
        var vm = new MainViewModel(_library);
        vm.Rows.Clear();
        vm.Rows.Add(Row(RowCategory.Cable, "YJV", 4, 50, quantity: 2));
        vm.Rows.Add(Row(RowCategory.Cable, "VV", 4, 25, quantity: 3));
        vm.Rows.Add(Row(RowCategory.Wire, "BV", 1, 2.5, quantity: 9));

        var middle = vm.Rows[1];
        string model = middle.Model;

        vm.RemoveRowCommand.Execute(middle);
        Assert.Equal(2, vm.Rows.Count);
        Assert.True(vm.CanUndoRemove);

        vm.UndoRemoveCommand.Execute(null);
        Assert.Equal(3, vm.Rows.Count);
        Assert.Equal(model, vm.Rows[1].Model);
        Assert.False(vm.CanUndoRemove);
    }

    [Fact]
    public void 清空清单后单行撤销的记录一并作废()
    {
        var vm = new MainViewModel(_library);
        vm.RemoveRowCommand.Execute(vm.Rows[0]);
        Assert.True(vm.CanUndoRemove);

        vm.ClearRows();

        Assert.False(vm.CanUndoRemove);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void 添加行沿用最近一条有效行而不是空白行()
    {
        var vm = new MainViewModel(_library);
        vm.Rows.Clear();
        vm.Rows.Add(Row(RowCategory.Cable, "YJV", 3, 50, quantity: 2));

        var blank = Row(RowCategory.Custom, "", 0, 0);
        blank.Model = "";
        vm.Rows.Add(blank);

        vm.AddRowCommand.Execute(null);

        var added = vm.Rows[^1];
        Assert.Equal("YJV-3×50", added.Model);
        Assert.Equal(1, added.Quantity);
    }

    [Fact]
    public void 切到自定义保留型号与外径()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);
        double diameter = row.OuterDiameter;
        Assert.True(diameter > 0);

        row.Category = RowCategory.Custom;

        Assert.True(row.IsCustom);
        Assert.Equal("YJV-4×50", row.Model);        // 型号带过来，不用重新抄一遍
        Assert.Equal(diameter, row.OuterDiameter);  // 外径也带过来
        Assert.True(row.IsCounted);

        // 型号认得出来，计算书的「截面」列就有值
        Assert.Equal(50, row.ToItem(1).CrossSection);

        // 认不出的库外型号不写截面，免得工程文件里「ZR-YJV22-3×185 配着截面 50」自相矛盾
        row.Model = "ZR-YJV22-3×185";
        Assert.Null(row.ToItem(1).CrossSection);
    }

    [Fact]
    public void 自定义写了能认出的型号再切回电缆结构跟着型号走()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);
        row.Category = RowCategory.Custom;

        row.Model = "YJV-3×120";
        Assert.True(row.OuterDiameter > 0);

        row.Category = RowCategory.Cable;

        Assert.Equal("YJV", row.FamilyName);
        Assert.Equal(3, row.CoreCount);
        Assert.Equal(120, row.ToItem(0).CrossSection);
        Assert.Equal("YJV-3×120", row.Model);
    }

    [Fact]
    public void 自定义型号认不出结构时外径提示是沿用值()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);
        row.Category = RowCategory.Custom;
        row.Model = "ZR-YJV22-3×185";

        Assert.Contains("认不出结构", row.DiameterHint);
        Assert.Contains("核对", row.DiameterHint);
    }

    [Fact]
    public void 库外型号行的芯数留空而不是写零()
    {
        // 老工程里的型号库里查不到、也认不出系列：结构未知，芯数只能是 null。
        // 写成 0 会被存档校验判成「芯数不是正整数」，一条这样的行就让整份工程存不下去。
        var row = CableRowViewModel.FromItem(new CableItem
        {
            Model = "ZR-YJV22-3×185",
            Kind = CableKind.Cable,
            OuterDiameter = 52.8,
            Quantity = 2
        }, _library);

        Assert.True(row.NeedsFamily);
        Assert.Null(row.ToItem(0).CoreCount);

        // 真的能存、能读回来，才算没坏
        string path = Path.Combine(Path.GetTempPath(), $"cabletray-odd-{Guid.NewGuid():N}{ProjectFile.Extension}");
        try
        {
            var document = ProjectDocument.Create(new TrayProfile(200, 70, 1.5), 40, [row.ToItem(0)]);
            ProjectFile.Save(path, document);

            Assert.True(ProjectFile.TryLoad(path, out var loaded, out string? error), error);
            Assert.Equal("ZR-YJV22-3×185", loaded!.Cables![0].Model);
            Assert.Null(loaded.Cables[0].CoreCount);
        }
        finally
        {
            TryDelete(path);
        }
    }

    [Fact]
    public void 手打外径不是数字时标红但不改数值()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);
        row.Category = RowCategory.Custom;

        double before = row.OuterDiameter;
        Assert.True(before > 0);

        row.DiameterText = "abc";

        Assert.True(row.HasDiameterProblem);
        Assert.Contains("不是有效外径", row.DiameterHint);
        Assert.Equal(before, row.OuterDiameter);        // 不静默改成别的值

        // 失焦收口：框里退回有效值，提示消失
        row.CommitDiameterText();

        Assert.False(row.HasDiameterProblem);
        Assert.Equal(before.ToString("0.#"), row.DiameterText);
    }

    [Fact]
    public void 手打外径超过上限时说明多半是单位错了()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);
        row.Category = RowCategory.Custom;

        row.DiameterText = "999";

        Assert.True(row.HasDiameterProblem);
        Assert.Contains("300", row.DiameterProblem);
        Assert.Contains("cm", row.DiameterProblem);
    }

    [Fact]
    public void 手打合法外径立刻参与计算()
    {
        var row = Row(RowCategory.Cable, "YJV", 4, 50);
        row.Category = RowCategory.Custom;
        row.Model = "ZR-YJV22-3×185";

        row.DiameterText = "52.8";

        Assert.False(row.HasDiameterProblem);
        Assert.Equal(52.8, row.OuterDiameter, 3);
        Assert.Equal(52.8, row.ToItem(0).OuterDiameter, 3);
        Assert.True(row.IsCounted);
    }
}
