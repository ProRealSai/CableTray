using System.IO;
using System.Windows;
using System.Windows.Controls;
using CableTray.App.ViewModels;
using CableTray.Data.Projects;
using CableTray.Domain;
using CableTray.Reporting;
using Microsoft.Win32;

namespace CableTray.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }

    /// <summary>窗口不得超出工作区，否则在小屏或高缩放下底部会被切掉。</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, work.Width - 32);
        Height = Math.Min(Height, work.Height - 32);
        Left = work.Left + (work.Width - Width) / 2;
        Top = work.Top + (work.Height - Height) / 2;
    }

    /// <summary>
    /// 关闭前拦一下未保存的改动。少了这一步，IsDirty 就只是个装饰：
    /// 用户改完尺寸直接点 ✕，刚输入的东西一声不响地没了。
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.IsDirty && !App.IsSmokeRun)
        {
            var answer = MessageBox.Show(this,
                $"「{vm.ProjectName}」还有未保存的改动。\n\n" +
                "是：保存后关闭\n否：不保存，直接关闭\n取消：返回继续编辑",
                "未保存的改动", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning,
                MessageBoxResult.Cancel);

            if (answer == MessageBoxResult.Cancel)
            {
                e.Cancel = true;
                return;
            }

            // 保存对话框被取消或写盘失败时留在原窗口，别让用户以为已经存上了
            if (answer == MessageBoxResult.Yes && !SaveProjectAs(saveAs: false))
            {
                e.Cancel = true;
                return;
            }
        }

        base.OnClosing(e);
    }

    private void OnResetViewClick(object sender, RoutedEventArgs e) => Preview.ResetView();

    /// <summary>清空整个清单。没有撤销，所以先问一句。</summary>
    private void OnClearRowsClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.Rows.Count == 0) return;

        var answer = MessageBox.Show(this,
            $"清单里有 {vm.Rows.Count} 条线缆，清空后无法撤销。\n\n确定清空？",
            "清空清单", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (answer == MessageBoxResult.Yes) vm.ClearRows();
    }

    /// <summary>打开电缆库管理。库可能被增删改过，关闭后让清单的下拉重新取一次候选。</summary>
    private void OnOpenLibraryClick(object sender, RoutedEventArgs e)
    {
        var window = new Views.CableLibraryWindow { Owner = this };
        window.ShowDialog();

        if (DataContext is MainViewModel vm) vm.RefreshLibrary();
    }

    // ── 工程存档 ──────────────────────────────────────────────────

    private void OnOpenProjectClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        var dialog = new OpenFileDialog
        {
            Title = "打开工程",
            Filter = ProjectFile.DialogFilter,
            DefaultExt = ProjectFile.Extension,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true) return;

        if (!ProjectFile.TryLoad(dialog.FileName, out var document, out var error) || document is null)
        {
            MessageBox.Show(this, error ?? "工程文件无法读取。", "打开工程",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        vm.LoadProject(document, dialog.FileName);
        Preview.ResetView();
    }

    private void OnSaveProjectClick(object sender, RoutedEventArgs e) => SaveProjectAs(saveAs: false);

    private void OnSaveProjectAsClick(object sender, RoutedEventArgs e) => SaveProjectAs(saveAs: true);

    private bool SaveProjectAs(bool saveAs)
    {
        if (DataContext is not MainViewModel vm) return false;

        string? path = vm.ProjectPath;

        if (saveAs || string.IsNullOrEmpty(path))
        {
            var dialog = new SaveFileDialog
            {
                Title = saveAs ? "工程另存为" : "保存工程",
                Filter = ProjectFile.DialogFilter,
                DefaultExt = ProjectFile.Extension,
                AddExtension = true,
                FileName = SafeFileName(vm.ProjectName) + ProjectFile.Extension
            };

            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
        }

        try
        {
            ProjectFile.Save(path, vm.ToDocument());
            vm.MarkSaved(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"保存失败：{ex.Message}", "保存工程",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    // ── 计算书导出 ────────────────────────────────────────────────

    private void OnExportReportClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        var report = vm.BuildReport();
        if (report is null)
        {
            MessageBox.Show(this, "请先填写有效的线槽尺寸并录入至少一条线缆。", "导出计算书",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "导出计算书",
            Filter = "Excel 工作簿 (*.xlsx)|*.xlsx",
            DefaultExt = "xlsx",
            AddExtension = true,
            FileName = $"{SafeFileName(vm.ProjectName)}-满槽率计算书-{DateTime.Now:yyyyMMdd}.xlsx"
        };

        if (dialog.ShowDialog(this) != true) return;

        try
        {
            new CalcReportWriter().Write(dialog.FileName, report);
            vm.StatusText = $"计算书已导出：{Path.GetFileName(dialog.FileName)}";
        }
        catch (IOException ex)
        {
            MessageBox.Show(this, $"导出失败：{ex.Message}\n若文件正被 Excel 打开，请先关闭后重试。",
                "导出计算书", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"导出失败：{ex.Message}", "导出计算书",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>工程名可能含路径分隔符或日期不认的字符，落成文件名前先滤一遍。</summary>
    private static string SafeFileName(string name)
    {
        string trimmed = string.IsNullOrWhiteSpace(name) ? "未命名工程" : name.Trim();
        foreach (char c in Path.GetInvalidFileNameChars())
            trimmed = trimmed.Replace(c, '_');

        return trimmed.Trim();
    }
}
