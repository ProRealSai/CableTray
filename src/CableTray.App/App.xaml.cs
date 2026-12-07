using System.IO;
using System.Windows;
using CableTray.App.Services;
using CableTray.App.ViewModels;
using CableTray.App.Views;
using CableTray.Data.Excel;
using CableTray.Data.Projects;
using CableTray.Domain;
using CableTray.Domain.Sizing;
using CableTray.Reporting;

namespace CableTray.App;

public partial class App : Application
{
    /// <summary>
    /// 自检模式标记。关闭窗口的「未保存」确认框会卡住无人值守流程，必须跳过。
    /// </summary>
    public static bool IsSmokeRun { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // --smoke：构建窗口并跑一遍布局，不显示界面，用于验证 XAML 资源与绑定
        if (e.Args.Contains("--smoke"))
        {
            IsSmokeRun = true;
            RunSmoke();
            Shutdown();
            return;
        }

        var window = new MainWindow();
        window.Show();

        // 双击 .ctproj（安装包里注册了文件关联）、或把工程文件拖到 exe 上时，启动就打开它。
        // 先 Show 再载入：文件坏了要弹原因，这会儿得有主窗口可依，提示框才不会跑到别处。
        if (e.Args.FirstOrDefault(IsProjectFile) is { } path)
            window.LoadProjectFromShell(path);
    }

    private static bool IsProjectFile(string arg)
        => arg.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(arg);

    /// <summary>
    /// 无人值守自检。数据库指向临时文件，不会碰到用户的真实电缆库。
    /// 覆盖：界面渲染、指标联动、型号候选、Excel 导出导入往返。
    /// </summary>
    private static void RunSmoke()
    {
        string log = Path.Combine(AppContext.BaseDirectory, "smoke.txt");
        string tempDb = Path.Combine(Path.GetTempPath(), $"cabletray-smoke-{Guid.NewGuid():N}.db");
        string tempXlsx = Path.Combine(Path.GetTempPath(), $"cabletray-smoke-{Guid.NewGuid():N}.xlsx");
        string tempProject = Path.Combine(Path.GetTempPath(), $"cabletray-smoke-{Guid.NewGuid():N}.ctproj");
        string tempReport = Path.Combine(Path.GetTempPath(), $"cabletray-smoke-{Guid.NewGuid():N}-report.xlsx");

        try
        {
            AppServices.UseDatabase(tempDb);

            var window = new MainWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
                ShowInTaskbar = false
            };
            window.Show();
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            window.UpdateLayout();

            var vm = (MainViewModel)window.DataContext;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"OK|{vm.AreaPercentText}|{vm.LayoutPercentText}|{vm.VerdictText}|{vm.Result?.CableCount}|{vm.RecommendText}");

            // 改外高：应转为装不下。32 是特意挑的——高到这个程度两项都不满足，
            // 建议文案会同时给「加高」和「加宽」两句，正好覆盖最长的一版
            vm.OuterHeight = 32;
            sb.AppendLine($"SHALLOW|{vm.LayoutPercentText}|{vm.VerdictText}|{vm.IsPassed}");
            sb.AppendLine($"SHALLOWTIP|{vm.RecommendText}");

            // 两项都不满足时的建议文案最长，正好用来验证建议条不被顶破
            RenderTo(window, "shallow.png");

            // 放宽阈值到 100%：应只剩排列问题
            vm.LimitPercent = 100;
            sb.AppendLine($"RELAXED|{vm.VerdictText}|{vm.IsPassed}");

            // 恢复
            vm.OuterHeight = 70;
            vm.LimitPercent = 40;
            sb.AppendLine($"RESTORED|{vm.VerdictText}|{vm.IsPassed}");

            // 候选来自数据库，按类型分开
            var library = AppServices.Library;
            var all = library.GetAll();
            sb.AppendLine($"LIB|{all.Count}|{all.Count(s => s.Kind == CableKind.Cable)}|{all.Count(s => s.Kind == CableKind.Wire)}");
            sb.AppendLine($"KINDS|{vm.Rows[0].Kind}|{vm.Rows[2].Kind}|" +
                          $"{vm.Rows[0].ModelOptions.Count}|{library.GetOptions(CableKind.Wire).Count}");

            // 只填外宽外高，不选任何标准：判定应跟随输入的百分比
            vm.LimitPercent = 30;
            sb.AppendLine($"LIMIT30|{vm.VerdictText}|{vm.IsPassed}");

            // 增删行：表格命令能正常增删并重算
            int before = vm.Rows.Count;
            vm.AddRowCommand.Execute(null);
            int added = vm.Rows.Count;
            vm.RemoveRowCommand.Execute(vm.Rows[^1]);
            sb.AppendLine($"ROWS|{before}|{added}|{vm.Rows.Count}");

            // Excel 往返：导出后原样导入，应无错误（库中已有的型号只给提示）
            new CableExcelExporter().Write(tempXlsx, all);
            var parsed = new CableExcelImporter().Read(tempXlsx, all.Select(s => s.Model).ToList());
            sb.AppendLine($"EXCEL|{parsed.ScannedRows}|{parsed.ValidRows.Count}|{parsed.ErrorCount}|{parsed.WarningCount}");

            // 结构化录入：换系列，芯数与型号跟着重筛
            var pickRow = vm.Rows[1];                      // 初始 YJV-4×25
            pickRow.FamilyName = "VV";
            sb.AppendLine($"STRUCT|{pickRow.Model}|{pickRow.CoreCount}|" +
                          $"{pickRow.OuterDiameter:F1}");
            pickRow.FamilyName = "YJV";
            sb.AppendLine($"AFTERSTRUCT|{vm.AreaPercentText}|{vm.VerdictText}|{pickRow.Model}");

            // ── 结构联动：芯数、型号互相收口，3+1 不会被改成等芯 ──
            var link = vm.Rows[0];                         // 初始 YJV-4×50
            link.CoreCount = 3;                            // 同系列同截面 → YJV-3×50
            string byCores = $"{link.Model}|{link.CoreCount}";
            link.ModelChoice = "YJV-3×95+1×50";            // 复合芯就写在型号里，不用另填中性芯
            string byPick = $"{link.Model}|{link.CoreCount}|{link.OuterDiameter:0.0}";
            link.CoreCount = 4;                            // 3+1 是 4 芯，回到 4 芯档型号不该变
            string byCoresBack = link.Model;
            link.CoreCount = 5;                            // 5 芯重筛，仍取 95 那一档
            sb.AppendLine($"LINK|{byCores}|{byPick}|{byCoresBack}|{link.Model}");

            // 单芯电力电缆：1 芯仍是电缆，不会再被当成 BV 电线
            link.CoreCount = 1;
            sb.AppendLine($"CORE1|{link.Category}|{link.Kind}|{link.Model}");

            // 切自定义再切回来：按型号反解回原结构
            link.Category = RowCategory.Custom;
            string custom = $"{link.IsCustom}|{link.FamilyOptions.Count}|{link.CoreText}";
            link.Model = "YJV-3×120";
            link.Category = RowCategory.Cable;
            sb.AppendLine($"CUSTOM|{custom}|{link.Model}|{link.CoreCount}|" +
                          $"{link.OuterDiameter:F1}");

            link.CoreCount = 4;
            link.ModelChoice = "YJV-4×50";                 // 复原初始工况，截图才对得上

            // ── 工程存档往返：存什么读什么，重算结果必须一致 ──
            vm.LimitPercent = 40;
            vm.ProjectName = "1#变电所 A 段线槽";

            var document = vm.ToDocument();
            ProjectFile.Save(tempProject, document);
            var reloaded = ProjectFile.Load(tempProject);
            sb.AppendLine($"PROJCORE|{reloaded.Cables[0].CoreCount}|{reloaded.Cables[0].CrossSection}|" +
                          $"{reloaded.Cables[0].IsCustom}|{reloaded.Cables[1].IsCustom}");
            sb.AppendLine($"PROJFILE|{reloaded.Cables.Count}|{reloaded.OuterWidth:F0}×{reloaded.OuterHeight:F0}|" +
                          $"{reloaded.LimitPercent:F0}|{File.Exists(tempProject)}");

            vm.LoadProject(reloaded, tempProject);
            sb.AppendLine($"PROJLOAD|{vm.Rows.Count}|{vm.AreaPercentText}|{vm.VerdictText}|" +
                          $"{vm.ProjectPath is not null}|{vm.IsDirty}|{vm.ProjectStatusText}");

            // 换回初始样例，后续报表与截图都用这份数据，图才像真实工况。
            // 外径一律从库里取：内置库一升级，写死的数字就和界面上的对不上了
            vm.LoadProject(ProjectDocument.Create(
                new TrayProfile(200, 70, 1.5), 40,
                [
                    Sample("YJV-4×50", 4, 30.3),
                    Sample("YJV-4×25", 3, 24.1),
                    Sample("BV-2.5", 12, 3.7)
                ],
                "1#变电所 A 段线槽"), tempProject);

            // 结构改动只动该动的：换条型号不出系列，换系列不丢芯数
            var probeRow = vm.Rows[0];
            probeRow.ModelChoice = "YJV-4×95";
            sb.AppendLine($"MODEL|{probeRow.Model}|{probeRow.OuterDiameter:0.0}");
            probeRow.FamilyName = "VV";
            sb.AppendLine($"FAMILY|{probeRow.Model}");
            probeRow.FamilyName = "YJV";
            sb.AppendLine($"FAMILYBACK|{probeRow.Model}|{probeRow.CoreCount}");
            probeRow.ModelChoice = "YJV-4×50";
            probeRow.OuterDiameter = 30.3;

            // 主界面截图取这份真实工况，不要拍成 20 种规格的压测图
            RenderTo(window, "window.png");

            // ── 计算书：四张表 + 一张剖面图，明细行数应等于电缆根数 ──
            var report = vm.BuildReport()!;
            new CalcReportWriter().Write(tempReport, report);

            using (var workbook = new ClosedXML.Excel.XLWorkbook(tempReport))
            {
                sb.AppendLine($"REPORT|{workbook.Worksheets.Count}|{workbook.Worksheet("计算书").Pictures.Count}|" +
                              $"{workbook.Worksheet("排列明细").LastRowUsed()!.RowNumber() - 3}|" +
                              $"{workbook.Worksheet("分层统计").LastRowUsed()!.RowNumber() - 3}");
            }

            // 留一份样例给人工核对排版
            new CalcReportWriter().Write(Path.Combine(AppContext.BaseDirectory, "report-sample.xlsx"), report);
            new LayoutImageWriter().SavePng(Path.Combine(AppContext.BaseDirectory, "report-layout.png"),
                report.Tray, report.Result, report.Metrics, 900, 520, 2f);

            // ── 20 种线缆同屏：验证清单滚动、图形密度与指标联动 ──
            // 九个系列轮流各取最粗的几条。只按外径取前 20 名，结果清一色是 60 mm 以上的
            // 电力电缆，图上全是一个尺寸的圆，看不出「大电缆压底、小电缆填缝」。
            // 跨族抽样后外径从 4 mm 铺到 68 mm，多层堆叠才看得出来。
            var pool = all
                .Where(s => s.Kind == CableKind.Cable && s.OuterDiameter <= 70)
                .GroupBy(s => CableFamilyCatalog.MatchModel(s.Model)?.Name ?? "其它")
                .Select(g => g.OrderByDescending(s => s.OuterDiameter).ToList())
                .OrderByDescending(g => g[0].OuterDiameter)
                .ToList();

            var batch = new List<CableItem>();
            for (int round = 0; batch.Count < 20 && pool.Any(g => round < g.Count); round++)
            {
                foreach (var group in pool)
                {
                    if (round >= group.Count || batch.Count >= 20) continue;

                    var spec = group[round];
                    batch.Add(new CableItem
                    {
                        Model = spec.Model,
                        Kind = spec.Kind,
                        OuterDiameter = spec.OuterDiameter,
                        Quantity = 1
                    });
                }
            }

            vm.LoadProject(ProjectDocument.Create(
                new TrayProfile(520, 240, 2.0), 40, batch, "20 种线缆工况"), tempProject);

            sb.AppendLine($"BATCH20|{batch.Count}|{vm.Rows.Count}|{vm.Result?.CableCount}|" +
                          $"{vm.AreaPercentText}|{vm.LayoutPercentText}|{vm.VerdictText}");

            RenderTo(window, "batch20.png");

            // ── 自定义行：系列让位，型号 / 外径都由自己填 ──
            var customShot = vm.Rows[0];
            string keepModel = customShot.Model;
            customShot.Category = RowCategory.Custom;
            customShot.Model = "ZR-YJV22-3×185";    // 库里没有的型号，外径只能手填
            customShot.OuterDiameter = 52.8;
            sb.AppendLine($"CUSTOMROW|{customShot.IsCustom}|{customShot.CoreText}|" +
                          $"{customShot.FamilyOptions.Count}|{customShot.Model}|" +
                          $"{customShot.OuterDiameter:0.0}");
            RenderTo(window, "custom.png");
            customShot.Category = RowCategory.Cable;
            customShot.ModelChoice = keepModel;

            File.WriteAllText(log, sb.ToString().TrimEnd());

            // 库管理窗口单独出一张图，便于检查表格与工具条排版
            var libWindow = new CableLibraryWindow
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = 0,
                Top = 0,
                ShowInTaskbar = false
            };
            libWindow.Show();
            libWindow.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            libWindow.UpdateLayout();
            RenderTo(libWindow, "library.png");

            // 再造一份「有错」的文件，验证导入校验面板的排版与错误定位
            var libVm = (CableLibraryViewModel)libWindow.DataContext;
            libVm.PreviewFile(BuildFaultyWorkbook());
            libWindow.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            libWindow.UpdateLayout();
            RenderTo(libWindow, "library-import.png");
            sb.AppendLine($"PREVIEW|{libVm.ImportIssues.Count}|{libVm.ImportSummary}");
            File.WriteAllText(log, sb.ToString().TrimEnd());

            libWindow.Close();

            window.Close();

            // 截图与报表用的样例行：外径从库里取，取不到才用兜底值
            CableItem Sample(string model, int quantity, double fallback)
            {
                var spec = library.Find(model);
                return new CableItem
                {
                    Model = model,
                    Kind = spec?.Kind ?? CableKind.Cable,
                    OuterDiameter = spec?.OuterDiameter ?? fallback,
                    Quantity = quantity
                };
            }
        }
        catch (Exception ex)
        {
            File.WriteAllText(log, "FAIL|" + ex);
        }
        finally
        {
            TryDelete(tempDb);
            TryDelete(tempDb + "-wal");
            TryDelete(tempDb + "-shm");
            TryDelete(tempXlsx);
            TryDelete(tempProject);
            TryDelete(tempProject + ProjectFile.Extension);
            TryDelete(tempReport);
        }
    }

    /// <summary>造一份含典型错误的导入文件：非数字外径、放错表、型号重复。</summary>
    private static string BuildFaultyWorkbook()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cabletray-faulty-{Guid.NewGuid():N}.xlsx");

        using var wb = new ClosedXML.Excel.XLWorkbook();

        var cable = wb.Worksheets.Add("电缆");
        cable.Cell(1, 1).SetValue("型号");
        cable.Cell(1, 2).SetValue("外径(mm)");
        cable.Cell(1, 3).SetValue("芯数");
        cable.Cell(2, 1).SetValue("YJV-4×70");
        cable.Cell(2, 2).SetValue(36);
        cable.Cell(2, 3).SetValue(4);
        cable.Cell(3, 1).SetValue("YJV-4×95");
        cable.Cell(3, 2).SetValue("约41.5");
        cable.Cell(4, 1).SetValue("BV-2.5");
        cable.Cell(4, 2).SetValue(3.8);
        cable.Cell(5, 1).SetValue("YJV-4×70");
        cable.Cell(5, 2).SetValue(36);
        cable.Cell(6, 1).SetValue("YJV-4×120");
        cable.Cell(6, 2).SetValue(45.5);
        cable.Cell(6, 3).SetValue(8.5);

        var wire = wb.Worksheets.Add("电线");
        wire.Cell(1, 1).SetValue("型号");
        wire.Cell(1, 2).SetValue("外径");
        wire.Cell(2, 1).SetValue("BV-4");
        wire.Cell(2, 2).SetValue(4.4);

        wb.SaveAs(path);
        return path;
    }

    private static void RenderTo(Window window, string fileName)
    {
        // 表格行是布局后才生成的，清空重填后直接截图会拍到空表，先让消息队列跑一轮
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        window.UpdateLayout();

        int w = (int)Math.Ceiling(window.ActualWidth);
        int h = (int)Math.Ceiling(window.ActualHeight);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window);

        using var stream = File.Create(Path.Combine(AppContext.BaseDirectory, fileName));
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }

    private static void TryDelete(string path)
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // 临时文件删不掉不影响冒烟结论
        }
    }
}
