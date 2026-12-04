using System.IO.Compression;
using CableTray.Acceptance;
using CableTray.Calculation;
using CableTray.Data;
using CableTray.Data.Excel;
using CableTray.Data.Projects;
using CableTray.Domain;
using CableTray.Reporting;
using ClosedXML.Excel;

// 端到端验收：从空库开始，按真实使用顺序走一遍
//   建库 → 导出模板 → 导入 → 维护 → 建工程 → 保存 → 重开 → 计算 → 出计算书 → 文件占用
// 每一步都当作「用户第一次用」来检查，而不是调 API 看返回值。

// 重定向到文件时 .NET 会用系统 ANSI（中文下是 GBK），报告存下来会乱码
try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch (IOException) { }

var h = new Harness();

string dir = Path.Combine(Path.GetTempPath(), "cabletray-accept-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(dir);
Console.WriteLine($"临时目录：{dir}");

// ════════════════════════════════════════════════════════════════
h.Stage("1. 首次启动：建库与种子");
// ════════════════════════════════════════════════════════════════

string dbPath = Path.Combine(dir, "cables.db");
var repo = new SqliteCableSpecRepository(dbPath);

h.Check("建库前文件不存在（模拟全新安装）", !File.Exists(dbPath));

repo.EnsureCreated();
var seed = repo.GetAll();

int seedCable = SeedData.CreateBuiltinSpecs().Count(s => s.Kind == CableKind.Cable);
int seedWire = SeedData.Count - seedCable;

h.Equal("种子总量", SeedData.Count, seed.Count);
h.Equal("电缆", seedCable, seed.Count(s => s.Kind == CableKind.Cable));
h.Equal("电线", seedWire, seed.Count(s => s.Kind == CableKind.Wire));
h.Check("全部为内置来源", seed.All(s => s.Source == CableSource.Builtin), "否则用户会误以为是自己加的");
h.Check("全部默认启用", seed.All(s => !s.IsDisabled));
h.Check("型号无空值", seed.All(s => !string.IsNullOrWhiteSpace(s.Model)));
h.Check("外径都在合理区间", seed.All(s => s.OuterDiameter is > 0.1 and < 300),
    $"最小 {seed.Min(s => s.OuterDiameter):0.##}，最大 {seed.Max(s => s.OuterDiameter):0.##}");

// 第二次启动：种子不能重复灌
var repo2 = new SqliteCableSpecRepository(dbPath);
repo2.EnsureCreated();
h.Equal("再次启动不重复灌种子", SeedData.Count, repo2.GetAll().Count);

// 库文件落在用户目录下才算真正可用
h.Check("库文件已落盘", File.Exists(dbPath), $"{new FileInfo(dbPath).Length / 1024} KB");

// ════════════════════════════════════════════════════════════════
h.Stage("2. 导出模板：用户拿它当导入模板");
// ════════════════════════════════════════════════════════════════

string templatePath = Path.Combine(dir, "库导出.xlsx");
var exporter = new CableExcelExporter();

h.NoThrow("导出不抛异常", () => exporter.Write(templatePath, seed));
h.Check("文件已生成", File.Exists(templatePath), $"{new FileInfo(templatePath).Length / 1024} KB");

using (var wb = new XLWorkbook(templatePath))
{
    h.Equal("工作表数量", 2, wb.Worksheets.Count);
    h.Check("含「电缆」表", wb.Worksheets.Any(w => w.Name == CableExcelSchema.CableSheet));
    h.Check("含「电线」表", wb.Worksheets.Any(w => w.Name == CableExcelSchema.WireSheet));

    var cableSheet = wb.Worksheet(CableExcelSchema.CableSheet);
    // 第 1 行是说明、第 2 行空、第 3 行表头——用户若手动插行，导入器要能自适应
    h.Equal("电缆表数据行数", seedCable, cableSheet.LastRowUsed()!.RowNumber() - 3);
    h.Check("表头在第 3 行", cableSheet.Cell(3, 1).GetString().Contains("型号"),
        cableSheet.Cell(3, 1).GetString());

    // 导出文件里两列是只读参考（来源/状态），导入时必须被忽略而不是报"未知列"
    h.Check("末两列为来源/状态", cableSheet.Cell(3, 8).GetString() is "来源" && cableSheet.Cell(3, 9).GetString() is "状态");
}

// ════════════════════════════════════════════════════════════════
h.Stage("3. 导出文件原样导入（自循环，最容易踩的一步）");
// ════════════════════════════════════════════════════════════════

var importer = new CableExcelImporter();
var known = seed.Select(s => s.Model).ToList();

var roundTrip = importer.Read(templatePath, known);
h.Equal("错误数（导出再导入不该报错）", 0, roundTrip.ErrorCount);
h.Equal("识别出的数据行", SeedData.Count, roundTrip.ValidRows.Count);
h.Check("全部只是「库中已存在」提示", roundTrip.WarningCount == SeedData.Count,
    $"提示 {roundTrip.WarningCount} 条，说明导出文件里没有被误判的列");

var rtOutcome = repo.ApplyImport(roundTrip.ValidRows, overwrite: false);
h.Equal("不覆盖时新增", 0, rtOutcome.Added);
h.Equal("不覆盖时跳过", SeedData.Count, rtOutcome.Skipped);
h.Equal("库总量不变", SeedData.Count, repo.GetAll().Count);

// ════════════════════════════════════════════════════════════════
h.Stage("4. 脏数据导入：逐条定位问题");
// ════════════════════════════════════════════════════════════════

string messyPath = Path.Combine(dir, "脏数据.xlsx");
string longModel = new string('X', 130) + "-4×50";

using (var wb = new XLWorkbook())
{
    var cableRows = new List<object?[]>
    {
        new object?[] { "YJV-4×95", 40.0, 95.0, 4, "0.6/1kV", "远东电缆", "" },   // 2 正常
        new object?[] { null, 20.0, null, null, null, null, null },                // 3 型号空
        new object?[] { "YJV-4×95", 30.0, null, null, null, null, null },          // 4 与第 2 行重号
        new object?[] { "YJV-4×120", 0.0, null, null, null, null, null },          // 5 外径 0
        new object?[] { "YJV-4×150", 400.0, null, null, null, null, null },        // 6 外径 400
        new object?[] { "BV-2.5", 3.8, null, null, null, null, null },             // 7 电线放进电缆表
        new object?[] { longModel, 10.0, null, null, null, null, null },           // 8 型号超长
        new object?[] { "YJV-4×185", 33.0, 95.0, 0, null, null, null },            // 9 芯数 0
        new object?[] { "ZZ-UNKNOWN", 12.0, null, null, null, null, null },        // 10 认不出来 → 提示
        new object?[] { "YJV-4×240", 45.0, 120.0, 4, "", "", "" }                  // 11 正常
    };
    WriteSheet(wb.Worksheets.Add(CableExcelSchema.CableSheet), CableExcelSchema.HeaderRow, cableRows);

    // 电线表：列顺序打乱 + 加一列自定义列，验证按表头定位而不是按列号
    var wireSheet = wb.Worksheets.Add(CableExcelSchema.WireSheet);
    string[] wireHeaders = ["外径(mm)", "型号 *", "备注", "自定义列"];
    var wireRows = new List<object?[]>
    {
        new object?[] { 3.8, "BV-2.5", "单芯硬线", "随便写" },   // 2 正常
        new object?[] { 5.2, "BVR-4", null, null }               // 3 正常
    };
    WriteSheet(wireSheet, wireHeaders, wireRows);

    wb.SaveAs(messyPath);
}

var messy = importer.Read(messyPath);

h.Equal("错误总数", 7, messy.ErrorCount);
h.Equal("提示总数", 1, messy.WarningCount);   // 只有 ZZ-UNKNOWN 认不出类型
h.Equal("可用数据行", 5, messy.ValidRows.Count);  // 电缆 3 行 + 电线 2 行

// 每一条错误都要能指到表、行、列、原值——否则用户在一千行里根本改不动
void ExpectIssue(string sheet, int row, string column, string keyword)
{
    bool found = messy.Issues.Any(i =>
        i.Sheet == sheet && i.Row == row &&
        i.Column.StartsWith(column, StringComparison.Ordinal) &&
        i.Message.Contains(keyword, StringComparison.Ordinal));
    h.Check($"{sheet} 第 {row} 行「{column}」→ {keyword}", found,
        found ? null : $"实际：{string.Join(" / ", messy.Issues.Where(i => i.Row == row).Select(i => i.Display))}");
}

ExpectIssue(CableExcelSchema.CableSheet, 3, "型号", "必填");
ExpectIssue(CableExcelSchema.CableSheet, 4, "型号", "重复");
ExpectIssue(CableExcelSchema.CableSheet, 5, "外径", "0.1");
ExpectIssue(CableExcelSchema.CableSheet, 6, "外径", "300");
ExpectIssue(CableExcelSchema.CableSheet, 7, "型号", "属于「电线」");
ExpectIssue(CableExcelSchema.CableSheet, 8, "型号", "120");
ExpectIssue(CableExcelSchema.CableSheet, 9, "芯数", "1");

h.Check("同一行多处错误都收集（第 9 行）",
    messy.Issues.Where(i => i.Sheet == CableExcelSchema.CableSheet && i.Row == 9).Count(i => i.IsError) >= 1);
h.Check("电线表乱序表头照常识别", messy.ValidRows.Count(s => s.Kind == CableKind.Wire) == 2);
h.Check("自定义列被忽略而不是报未知列",
    !messy.Issues.Any(i => i.Column.Contains("自定义")));

// 空工作簿、找不到表这些「一整本都不对」的情况要给出可读提示，而不是一堆行级错误
string noSheetPath = Path.Combine(dir, "乱名.xlsx");
using (var wb = new XLWorkbook())
{
    wb.Worksheets.Add("Sheet1").Cell(1, 1).SetValue("型号");
    wb.SaveAs(noSheetPath);
}
var noSheet = importer.Read(noSheetPath);
h.Check("找不到工作表时只报一条总述", noSheet.Issues.Count == 1,
    noSheet.Issues.FirstOrDefault()?.Message);
h.Check("总述里列出实际表名", noSheet.Issues[0].Message.Contains("Sheet1"), noSheet.Issues[0].Message);

string missingColPath = Path.Combine(dir, "缺列.xlsx");
using (var wb = new XLWorkbook())
{
    var ws = wb.Worksheets.Add(CableExcelSchema.CableSheet);
    ws.Cell(1, 1).SetValue("型号");
    ws.Cell(1, 2).SetValue("备注");
    ws.Cell(2, 1).SetValue("YJV-4×50");
    wb.SaveAs(missingColPath);
}
var missingCol = importer.Read(missingColPath);
h.Check("缺必需列时整表跳过并说明", missingCol.Issues.Any(i => i.Message.Contains("缺少必需列")),
    missingCol.Issues.FirstOrDefault()?.Message);
h.Check("不会刷出几十条行级错误", missingCol.ErrorCount == 1, $"错误 {missingCol.ErrorCount} 条");

// ════════════════════════════════════════════════════════════════
h.Stage("5. 落库：新增 / 跳过 / 覆盖");
// ════════════════════════════════════════════════════════════════

var before = repo.GetAll().Select(s => s.Model).ToHashSet(StringComparer.OrdinalIgnoreCase);
int expectedNew = messy.ValidRows.Count(s => !before.Contains(s.Model));
h.Check("部分型号种子库里已有（其余才是新增）", expectedNew < messy.ValidRows.Count,
    $"{messy.ValidRows.Count} 行中 {messy.ValidRows.Count - expectedNew} 行与种子重复，新增 {expectedNew} 行");

var added = repo.ApplyImport(messy.ValidRows, overwrite: false);
h.Equal("首次导入新增", expectedNew, added.Added);
h.Equal("其余按已存在跳过", messy.ValidRows.Count - expectedNew, added.Skipped);
h.Equal("新增 + 跳过 = 可用行数", messy.ValidRows.Count, added.Added + added.Skipped);
h.Equal("库总量", SeedData.Count + expectedNew, repo.GetAll().Count);

var again = repo.ApplyImport(messy.ValidRows, overwrite: false);
h.Equal("再次导入全部跳过", 5, again.Skipped);
h.Equal("再次导入不新增", 0, again.Added);

// 改一处外径再覆盖导入，验证真正写进去了
var tweak = messy.ValidRows.Select(s => new CableSpec
{
    Model = s.Model,
    Kind = s.Kind,
    OuterDiameter = s.Model == "YJV-4×95" ? 41.5 : s.OuterDiameter,
    Source = s.Source
}).ToList();

var overwritten = repo.ApplyImport(tweak, overwrite: true);
h.Equal("覆盖导入全部更新", messy.ValidRows.Count, overwritten.Updated);
h.Equal("覆盖后不产生重复", SeedData.Count + expectedNew, repo.GetAll().Count);
h.Equal("外径已更新", 41.5, repo.Find("YJV-4×95")!.OuterDiameter);

// 用户自建项与内置项的权限差异
var builtin = repo.Find("YJV-4×50")!;
h.Check("内置项不允许删除", !repo.Delete(builtin.Id));
repo.SetDisabled(builtin.Id, true);
h.Check("内置项可以停用", repo.Find("YJV-4×50")!.IsDisabled);
h.Check("停用后不进候选", repo.GetOptions(CableKind.Cable).All(o => o.Model != "YJV-4×50"),
    $"电缆候选 {repo.GetOptions(CableKind.Cable).Count} 个");
repo.SetDisabled(builtin.Id, false);
h.Check("重新启用后回到候选", repo.GetOptions(CableKind.Cable).Any(o => o.Model == "YJV-4×50"));

var userSpec = repo.Add(new CableSpec { Model = "ZZ-USER-1", Kind = CableKind.Cable, OuterDiameter = 18.0 });
h.Check("用户项允许删除", repo.Delete(userSpec.Id));

// 导出文件里带「来源」「状态」两列，用户很可能以为改了就生效——实测一下
repo.SetDisabled(repo.Find("YJV-4×50")!.Id, true);

string statePath = Path.Combine(dir, "含停用项.xlsx");
exporter.Write(statePath, repo.GetAll());

using (var wb = new XLWorkbook(statePath))
{
    var ws = wb.Worksheet(CableExcelSchema.CableSheet);
    var row = ws.RowsUsed().FirstOrDefault(r => r.Cell(1).GetString() == "YJV-4×50");
    h.Check("导出文件里停用项的状态列写「停用」", row?.Cell(9).GetString() == "停用",
        row?.Cell(9).GetString());
}

var stateBack = importer.Read(statePath);
repo.ApplyImport(stateBack.ValidRows, overwrite: true);
h.Check("覆盖导入不会把已停用的型号悄悄启用",
    repo.Find("YJV-4×50")!.IsDisabled,
    "状态列是只读参考，导入不读它");
h.Note("反直觉点：用户在导出表里把「状态」改成停用，重新导入不会生效，界面上也没有提示");

// 恢复启用，避免影响后续计算
repo.SetDisabled(repo.Find("YJV-4×50")!.Id, false);

// ════════════════════════════════════════════════════════════════
h.Stage("6. 工程存档：保存与重开");
// ════════════════════════════════════════════════════════════════

var projectItems = new List<CableItem>
{
    new() { Model = "YJV-4×50", Kind = CableKind.Cable, OuterDiameter = 32.0, Quantity = 4 },
    new() { Model = "YJV-4×25", Kind = CableKind.Cable, OuterDiameter = 25.5, Quantity = 3 },
    // 故意把控制电缆标成电线：存档必须原样保留用户的选择，不能按型号重新推断
    new() { Model = "KVV-4×2.5", Kind = CableKind.Wire, OuterDiameter = 12.0, Quantity = 4 }
};

var doc = ProjectDocument.Create(new TrayProfile(200, 70, 1.5), 40, projectItems, "1#变电所 A 段线槽");
doc.Code = "E-01";
doc.Designer = "张工";

string projectPath = Path.Combine(dir, "存档", "A 段.ctproj");   // 目录故意不存在
h.NoThrow("保存到不存在的目录时自动创建", () => ProjectFile.Save(projectPath, doc));
h.Check("工程文件已生成", File.Exists(projectPath), $"{new FileInfo(projectPath).Length} B");

var reloaded = ProjectFile.Load(projectPath);
h.Equal("工程名", "1#变电所 A 段线槽", reloaded.Name);
h.Equal("图号", "E-01", reloaded.Code);
h.Equal("计算人", "张工", reloaded.Designer);
h.Equal("外宽", 200, reloaded.OuterWidth);
h.Equal("外高", 70, reloaded.OuterHeight);
h.Equal("壁厚", 1.5, reloaded.Thickness);
h.Equal("阈值", 40, reloaded.LimitPercent);
h.Equal("线缆条数", 3, reloaded.Cables.Count);
h.Equal("第 1 条数量", 4, reloaded.Cables[0].Quantity);
h.Check("第 3 条类型按用户选择保留（而非按型号推断）",
    reloaded.Cables[2].Kind == CableKind.Wire, reloaded.Cables[2].Kind.ToString());
h.Check("内尺寸派生正确",
    Math.Abs(reloaded.ToTray().InnerWidth - 197) < 0.01 && Math.Abs(reloaded.ToTray().InnerHeight - 68.5) < 0.01,
    $"{reloaded.ToTray().InnerWidth:0.##} × {reloaded.ToTray().InnerHeight:0.##}");

string json = File.ReadAllText(projectPath);
h.Check("存档是 UTF-8 无 BOM", File.ReadAllBytes(projectPath)[0] == (byte)'{');
h.Check("中文没有被转义成 \\u", json.Contains("1#变电所"));

// ════════════════════════════════════════════════════════════════
h.Stage("7. 坏工程文件：必须拒绝且说清原因");
// ════════════════════════════════════════════════════════════════

string badVersionPath = Path.Combine(dir, "未来版本.ctproj");
// 版本号的字面量会随格式升级而变，按当前常量拼，别写死
File.WriteAllText(badVersionPath, ProjectFile.Serialize(doc).Replace(
    $"\"formatVersion\": {ProjectDocument.CurrentVersion}", "\"formatVersion\": 99"));
h.Check("版本过新时 TryLoad 返回 false", !ProjectFile.TryLoad(badVersionPath, out _, out string? verErr));
h.Check("提示里有版本号", verErr?.Contains("99") == true, verErr);

string brokenPath = Path.Combine(dir, "坏 JSON.ctproj");
File.WriteAllText(brokenPath, "{ \"name\": \"A\" , ");
h.Check("坏 JSON 不抛到界面", !ProjectFile.TryLoad(brokenPath, out _, out string? jsonErr));
h.Check("提示里说明不是有效 JSON", jsonErr?.Contains("JSON") == true, jsonErr);

string emptyPath = Path.Combine(dir, "空文件.ctproj");
File.WriteAllText(emptyPath, "");
h.Check("空文件被拒绝", !ProjectFile.TryLoad(emptyPath, out _, out string? emptyErr), emptyErr);

var thinDoc = ProjectDocument.Create(new TrayProfile(200, 1.5, 1.5), 40, [], "薄板");
h.Throws<InvalidDataException>("内腔高度为 0 时拒绝打开",
    () => ProjectFile.Deserialize(ProjectFile.Serialize(thinDoc)));

var negativeDoc = ProjectDocument.Create(new TrayProfile(200, 70, 1.5), 40, [], "负数");
negativeDoc.Cables.Add(new ProjectCableLine { Model = "YJV-4×50", OuterDiameter = 32, Quantity = -2 });
h.Throws<InvalidDataException>("数量为负数时拒绝打开",
    () => ProjectFile.Deserialize(ProjectFile.Serialize(negativeDoc)));

var badLimitDoc = ProjectDocument.Create(new TrayProfile(200, 70, 1.5), 120, [], "阈值越界");
h.Throws<InvalidDataException>("阈值超过 100% 时拒绝打开",
    () => ProjectFile.Deserialize(ProjectFile.Serialize(badLimitDoc)));

h.Check("TryLoad 对不存在的文件不抛", !ProjectFile.TryLoad(Path.Combine(dir, "没有这个.ctproj"), out _, out _));

// ════════════════════════════════════════════════════════════════
h.Stage("8. 计算：正常 / 超限 / 边界");
// ════════════════════════════════════════════════════════════════

var tray = reloaded.ToTray();
var items = reloaded.ToItems();
var input = new ArrangementInput(tray, items);

var solution = ArrangementSolver.SolveWithMetrics(input, limitRatio: 0.40);
var result = solution.Result;
var metrics = solution.Metrics;

h.Equal("根数", 11, result.CableCount);
h.Check("全部放下", result.Fits, $"占用高度 {result.UsedHeight:0.##} / 内高 {tray.InnerHeight:0.##}");
h.Check("面积法满槽率在 35%～42% 之间", metrics.AreaPercent is > 35 and < 42, $"{metrics.AreaPercent:0.###}%");
h.Check("排列法占用率在 50%～65% 之间", metrics.LayoutPercent is > 50 and < 65, $"{metrics.LayoutPercent:0.###}%");
h.Check("空间利用系数 0.6～0.75", metrics.SpaceUtilization is > 0.6 and < 0.75, $"{metrics.SpaceUtilization:0.###}");
h.Check("40% 阈值下判定通过", metrics.Passed, metrics.Headline);
h.Check("分层数 1～6", metrics.Layers.Count is >= 1 and <= 6, $"{metrics.Layers.Count} 层");
h.Check("每层都有电缆", metrics.Layers.All(l => l.Count > 0));
h.Check("最高层的层顶 = 占用高度",
    Math.Abs(metrics.Layers.Max(l => l.Bottom + l.Height) - result.UsedHeight) < 0.01,
    $"{metrics.Layers.Max(l => l.Bottom + l.Height):0.##} vs {result.UsedHeight:0.##}");
h.Check("各层底高单调递增",
    metrics.Layers.Select(l => l.Bottom).SequenceEqual(metrics.Layers.Select(l => l.Bottom).OrderBy(x => x)));
h.Check("层高之和 ≥ 占用高度（层按底边聚类，垂直方向允许重叠）",
    metrics.Layers.Sum(l => l.Height) >= result.UsedHeight - 0.01,
    $"求和 {metrics.Layers.Sum(l => l.Height):0.##}，占用 {result.UsedHeight:0.##}");

// 几何合法性：这是最容易出错又最难肉眼发现的地方
bool inside = result.Cables.All(c =>
    c.Left >= -0.01 && c.Right <= tray.InnerWidth + 0.01 && c.Bottom >= -0.01);
h.Check("所有电缆在内腔范围内", inside,
    result.Cables.Where(c => c.Left < -0.01 || c.Right > tray.InnerWidth + 0.01 || c.Bottom < -0.01)
        .Select(c => $"{c.Model}@({c.X:0.#},{c.Y:0.#})").FirstOrDefault());

bool noOverlap = true;
string? overlapPair = null;
for (int i = 0; i < result.Cables.Count && noOverlap; i++)
{
    for (int j = i + 1; j < result.Cables.Count; j++)
    {
        var a = result.Cables[i];
        var b = result.Cables[j];
        double dist = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        if (dist < a.Radius + b.Radius - 0.05)
        {
            noOverlap = false;
            overlapPair = $"{a.Model} 与 {b.Model} 间距 {dist:0.###} < {a.Radius + b.Radius:0.###}";
            break;
        }
    }
}
h.Check("任意两根不重叠", noOverlap, overlapPair);

h.Check("无超高溢出", result.Overflow <= 0.01, $"{result.Overflow:0.###}");

// 阈值收紧后判定翻转，并给出建议
var strict = ArrangementSolver.SolveWithMetrics(input, limitRatio: 0.30);
h.Check("30% 阈值下判定不通过", !strict.Metrics.Passed, strict.Metrics.Headline);
h.Check("不通过时给出建议", !string.IsNullOrWhiteSpace(strict.Metrics.Summary), strict.Metrics.Summary);
h.Check("判定只改结论不改几何",
    Math.Abs(strict.Result.UsedHeight - result.UsedHeight) < 0.001,
    "阈值不应影响排列结果");

// 单根比内腔还宽
var tooWide = ArrangementSolver.SolveWithMetrics(
    new ArrangementInput(new TrayProfile(100, 60, 1.5),
        [new CableItem { Model = "超大", Kind = CableKind.Cable, OuterDiameter = 120, Quantity = 1 }]), 0.4);
h.Check("单根超宽时标记放不下", !tooWide.Result.Fits, $"溢出 {tooWide.Result.Overflow:0.##} mm");
h.Check("超宽时占用率为 0 而不是负数或 NaN",
    double.IsFinite(tooWide.Metrics.LayoutPercent) && tooWide.Metrics.LayoutPercent >= 0,
    $"{tooWide.Metrics.LayoutPercent:0.##}%");

// 空清单：界面允许清空，计算不能崩
var empty = ArrangementSolver.SolveWithMetrics(
    new ArrangementInput(tray, []), 0.4);
h.Check("空清单不崩且根数为 0", empty.Result.CableCount == 0);
h.Check("空清单指标为 0 而非 NaN",
    empty.Metrics.AreaPercent == 0 && empty.Metrics.LayoutPercent == 0,
    $"{empty.Metrics.AreaPercent:0.##}% / {empty.Metrics.LayoutPercent:0.##}%");

// 数量为 0 或外径为 0 的行应被忽略，不能算进根数
var zeroQty = ArrangementSolver.SolveWithMetrics(
    new ArrangementInput(tray,
    [
        new CableItem { Model = "YJV-4×50", Kind = CableKind.Cable, OuterDiameter = 32, Quantity = 0 },
        new CableItem { Model = "YJV-4×25", Kind = CableKind.Cable, OuterDiameter = 25.5, Quantity = 3 }
    ]), 0.4);
h.Equal("数量为 0 的行不计入", 3, zeroQty.Result.CableCount);

// 建议外高：超限时应给出可行值，且该值本身必须能通过
var cramped = new ArrangementInput(new TrayProfile(200, 50, 1.5), items);
var crampedSolution = ArrangementSolver.SolveWithMetrics(cramped, 0.40);
if (!crampedSolution.Metrics.Passed)
{
    double? suggest = ArrangementSolver.RecommendOuterHeight(200, 1.5, items);
    h.Check("给出建议外高", suggest is not null, $"{suggest:0.#} mm");

    if (suggest is { } suggested)
    {
        var check = ArrangementSolver.SolveWithMetrics(
            new ArrangementInput(new TrayProfile(200, suggested, 1.5), items), 0.40);
        h.Check("采纳建议后确实装得下", check.Result.Fits,
            $"占用高度 {check.Result.UsedHeight:0.##} / 内高 {check.Result.TrayHeight:0.##}");
        h.Check("建议值不小于实际需要的外高", suggested >= check.Result.UsedHeight + 1.5 - 0.01);

        if (!check.Metrics.Passed)
            h.Note($"注意：按当前阈值该外高仍面积超标（{check.Metrics.AreaPercent:0.#}%），" +
                   "建议外高只回答「装得下」，回答不了「面积达标」");
    }
}
else
{
    h.Skip("建议外高", "50 mm 高已经通过，构造不出超限工况");
}

// ════════════════════════════════════════════════════════════════
h.Stage("9. 计算书导出");
// ════════════════════════════════════════════════════════════════

var reportInput = new CalcReportInput
{
    Tray = tray,
    Items = items,
    Result = result,
    Metrics = metrics,
    Header = new ReportHeader
    {
        ProjectName = "1#变电所 A 段线槽",
        PartName = "A 段",
        Designer = "张工",
        Date = new DateOnly(2026, 12, 4)
    },
    Recommendation = metrics.Passed ? "满槽率满足要求。" : metrics.Summary
};

string reportPath = Path.Combine(dir, "计算书.xlsx");
var writer = new CalcReportWriter();
h.NoThrow("导出计算书不抛异常", () => writer.Write(reportPath, reportInput));
h.Check("计算书已生成", File.Exists(reportPath), $"{new FileInfo(reportPath).Length / 1024} KB");

string[] sheetNames;
using (var wb = new XLWorkbook(reportPath))
{
    sheetNames = wb.Worksheets.Select(w => w.Name).ToArray();
    h.Equal("工作表数量", 4, wb.Worksheets.Count);

    var main = wb.Worksheets.First();
    h.Check("封面含工程名", main.CellsUsed().Any(c =>
        c.GetString().Contains("1#变电所 A 段线槽")));
    h.Check("封面含计算人", main.CellsUsed().Any(c => c.GetString().Contains("张工")));
    h.Check("封面含日期", main.CellsUsed().Any(c => c.GetString().Contains("2026")));

    // 指标必须是数值而不是字符串，否则拿到 Excel 里没法再算
    bool numericPercent = main.CellsUsed().Any(c =>
        c.DataType == XLDataType.Number && Math.Abs(c.GetDouble() - metrics.AreaRatio) < 0.0001);
    h.Check("满槽率存为数值并靠格式显示百分比", numericPercent,
        $"面积比 {metrics.AreaRatio:0.####}");

    var detail = wb.Worksheets.First(w => w.Name.Contains("排列"));
    int detailRows = 0;
    foreach (var row in detail.RowsUsed().Skip(1))
        if (row.Cell(1).DataType == XLDataType.Number) detailRows++;
    h.Equal("排列明细行数 = 电缆根数", result.CableCount, detailRows);

    var list = wb.Worksheets.First(w => w.Name.Contains("清单"));
    h.Check("清单含合计行", list.CellsUsed().Any(c => c.GetString().Contains("合计")));

    var layerSheet = wb.Worksheets.First(w => w.Name.Contains("分层"));
    int layerRows = layerSheet.RowsUsed().Count(r => r.Cell(2).DataType == XLDataType.Number);
    h.Equal("分层统计行数 = 层数", metrics.Layers.Count, layerRows);
}

// 剖面图必须真的嵌进去，而不是留一个空白占位
using (var zip = ZipFile.OpenRead(reportPath))
{
    int media = zip.Entries.Count(e => e.FullName.StartsWith("xl/media/", StringComparison.Ordinal));
    h.Equal("内嵌剖面图张数", 1, media);
    h.Check("剖面图有实际内容",
        zip.Entries.Where(e => e.FullName.StartsWith("xl/media/", StringComparison.Ordinal)).All(e => e.Length > 10_000),
        $"{zip.Entries.FirstOrDefault(e => e.FullName.StartsWith("xl/media/", StringComparison.Ordinal))?.Length / 1024} KB");
}

// 不合格工况：结论必须写「不合格」，不能照抄通过
var failInput = new CalcReportInput
{
    Tray = tray,
    Items = items,
    Result = strict.Result,
    Metrics = strict.Metrics,
    Header = reportInput.Header,
    Recommendation = strict.Metrics.Summary
};
string failPath = Path.Combine(dir, "计算书-不合格.xlsx");
writer.Write(failPath, failInput);

using (var wb = new XLWorkbook(failPath))
{
    var main = wb.Worksheets.First();
    string all = string.Join("\n", main.CellsUsed().Select(c => c.GetString()));
    string expectedVerdict = strict.Metrics.Verdict.ToDisplayName();
    h.Check($"不合格工况判定写「{expectedVerdict}」", all.Contains(expectedVerdict),
        all.Contains(expectedVerdict) ? null : $"封面判定文字里没有 {expectedVerdict}");
}

// 空清单也要能出表（用户可能先建工程再填）
string emptyReportPath = Path.Combine(dir, "计算书-空.xlsx");
h.NoThrow("空清单也能导出", () => writer.Write(emptyReportPath, new CalcReportInput
{
    Tray = tray,
    Items = [],
    Result = empty.Result,
    Metrics = empty.Metrics,
    Header = new ReportHeader { ProjectName = "空清单" }
}));

// ════════════════════════════════════════════════════════════════
h.Stage("10. 文件被占用：给出可处理的错误");
// ════════════════════════════════════════════════════════════════

string lockedPath = Path.Combine(dir, "被占用.xlsx");
using (var hold = new FileStream(lockedPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
{
    h.Throws<IOException>("计算书目标被 Excel 打开时抛 IOException",
        () => writer.Write(lockedPath, reportInput));
}

h.Throws<IOException>("库导出目标被占用时抛 IOException",
    () =>
    {
        using var hold = new FileStream(lockedPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        exporter.Write(lockedPath, seed);
    });

// ════════════════════════════════════════════════════════════════
int code = h.Report();
Console.WriteLine($"产物目录：{dir}");
return code;

// ── 辅助 ────────────────────────────────────────────────────────

static void WriteSheet(IXLWorksheet sheet, string[] headers, IEnumerable<object?[]> rows)
{
    for (int i = 0; i < headers.Length; i++)
        sheet.Cell(1, i + 1).SetValue(headers[i]);

    int r = 1;
    foreach (var row in rows)
    {
        r++;
        for (int c = 0; c < row.Length; c++)
            if (row[c] is not null)
                sheet.Cell(r, c + 1).Value = XLCellValue.FromObject(row[c]);
    }
}
