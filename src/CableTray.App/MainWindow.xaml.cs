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

    /// <summary>
    /// 加一行之后把它送到眼前。只加行不滚动，长清单里的表现就是「点了按钮什么都没发生」，
    /// 用户会连点几下，一次多出好几条垃圾行。
    /// </summary>
    private void OnAddRowClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        // 加行在这里做，不挂在 Command 上：Button 先发 Click 再执行 Command，
        // 挂 Command 的话这里拿到的还是旧的最后一行，滚动和聚焦会落偏。
        vm.AddRowCommand.Execute(null);
        if (vm.Rows.Count == 0) return;

        var row = vm.Rows[^1];
        CableList.ScrollIntoView(row);

        // 滚动是在下一轮布局才生效的，行容器这时候还没生成，必须等布局跑完再找格子。
        // 表格是 SelectionUnit=Cell，给 SelectedItem 赋值会直接抛异常，所以只动 CurrentCell。
        // 落到「型号」列（第 4 列）：这里挑完型号，整行结构就定下来了。
        Dispatcher.BeginInvoke(() =>
        {
            CableList.UpdateLayout();
            CableList.CurrentCell = new DataGridCellInfo(row, CableList.Columns[3]);
            FocusCell(CableList.Columns[3], row);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// 离开数量格子时收口非法输入。输入过程中已经标红给过提示，
    /// 这里把框里的内容恢复成最后一次有效值，避免「框空着、存档却是 12」。
    /// </summary>
    private void OnQuantityCellLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CableRowViewModel row }) row.CommitQuantityText();
    }

    /// <summary>离开外径格子时同理：手打的非数字退回当前有效值，别让框里的字和算的值长期对不上。</summary>
    private void OnDiameterCellLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CableRowViewModel row }) row.CommitDiameterText();
    }

    /// <summary>
    /// 把焦点所在格子的绑定写回 View-Model。
    ///
    /// Ctrl+S、点「导出计算书」都不会让当前格子失焦，而型号、外径这两格是 LostFocus 提交的——
    /// 不补这一步，刚敲进去的型号就存不进工程、也进不了计算书。
    /// </summary>
    private static void CommitFocusedCell()
    {
        if (System.Windows.Input.Keyboard.FocusedElement is TextBox box &&
            box.GetBindingExpression(TextBox.TextProperty) is { } expression)
        {
            expression.UpdateSource();
        }
    }

    /// <summary>
    /// 型号下拉选中后写回。
    ///
    /// Selector.SelectedItem 在代码路径上用 SetCurrentValue 赋值，不会把值推回绑定源，
    /// 光靠 TwoWay 双向绑定会出现「列表里明明换了、行里型号没变」。这里补上这个方向：
    /// 绑定继续负责 ViewModel → 界面（换系列、换芯数后重新对齐选中项）。
    /// </summary>
    private void OnModelSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { DataContext: CableRowViewModel row } box) return;
        if (box.SelectedItem is not string picked || picked == row.ModelChoice) return;

        row.ModelChoice = picked;
    }

    /// <summary>把键盘焦点落到某行某列的那个输入控件上，省用户一次点击。</summary>
    private void FocusCell(DataGridColumn column, CableRowViewModel row)
    {
        if (CableList.ItemContainerGenerator.ContainerFromItem(row) is not DataGridRow container) return;
        if (column.GetCellContent(container) is not { } content) return;

        var target = content as Control ?? FindFocusable(content);
        target?.Focus();
    }

    private static Control? FindFocusable(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Control control && control.Focusable) return control;
            if (FindFocusable(child) is { } found) return found;
        }

        return null;
    }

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

    private void OnOpenProjectClick(object sender, RoutedEventArgs e) => OpenProject();

    /// <summary>
    /// Ctrl+S / Ctrl+O。保存前会先把光标所在的格子写回（见 <see cref="CommitFocusedCell"/>），
    /// 所以「敲到一半直接按 Ctrl+S」也能存下刚才那个型号。
    /// </summary>
    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            if (e.Key == System.Windows.Input.Key.S)
            {
                SaveProjectAs(saveAs: false);
                e.Handled = true;
                return;
            }

            if (e.Key == System.Windows.Input.Key.O)
            {
                OpenProject();
                e.Handled = true;
                return;
            }
        }

        base.OnPreviewKeyDown(e);
    }

    private void OpenProject()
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
        LoadProjectFile(dialog.FileName);
    }

    /// <summary>
    /// 双击 .ctproj、或把工程文件拖到 exe 上时走这里。失败就照常弹出原因，
    /// 让「文件坏了」和「什么都没发生」区分得开。
    /// </summary>
    public void LoadProjectFromShell(string path) => LoadProjectFile(path);

    private bool LoadProjectFile(string path)
    {
        if (DataContext is not MainViewModel vm) return false;

        if (!ProjectFile.TryLoad(path, out var document, out var error) || document is null)
        {
            MessageBox.Show(this, error ?? "工程文件无法读取。", "打开工程",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        vm.LoadProject(document, path);
        Preview.ResetView();
        return true;
    }

    private void OnSaveProjectClick(object sender, RoutedEventArgs e) => SaveProjectAs(saveAs: false);

    private void OnSaveProjectAsClick(object sender, RoutedEventArgs e) => SaveProjectAs(saveAs: true);

    private bool SaveProjectAs(bool saveAs)
    {
        if (DataContext is not MainViewModel vm) return false;

        // 光标还在格子里时先把它写回：型号是 LostFocus 提交的，不然刚改的型号存不进去
        CommitFocusedCell();

        // Ctrl+S 不会让数量格子失焦，先把没提交的输入收口，免得存档和界面不一致
        int fixedRows = vm.CommitQuantityInputs();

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

            if (fixedRows > 0)
                vm.StatusText += $"；{fixedRows} 行输入无效（数量或外径），已按上一次有效值记录";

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

        // 导出前同理：正在编辑的型号/数量要先落进 View-Model，否则计算书用的是旧值
        CommitFocusedCell();
        vm.CommitQuantityInputs();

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
