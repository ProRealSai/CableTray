using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CableTray.App.ViewModels;
using CableTray.Domain;

namespace CableTray.App.Views;

public partial class CableLibraryWindow : Window
{
    private CableLibraryViewModel Vm => (CableLibraryViewModel)DataContext;

    public CableLibraryWindow()
    {
        InitializeComponent();
        DataContext = new CableLibraryViewModel();
    }

    /// <summary>测试/冒烟用：允许注入指向临时库的视图模型。</summary>
    public CableLibraryWindow(CableLibraryViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    // 注意：XAML 里的 IsChecked="True" 会在 InitializeComponent 期间就触发 Checked，
    // 那时 DataContext 还没赋值，因此这里必须判空，不能直接取 Vm。
    private void OnCableTabChecked(object sender, RoutedEventArgs e)
    {
        if (DataContext is CableLibraryViewModel vm) vm.CurrentKind = CableKind.Cable;
    }

    private void OnWireTabChecked(object sender, RoutedEventArgs e)
    {
        if (DataContext is CableLibraryViewModel vm) vm.CurrentKind = CableKind.Wire;
    }

    /// <summary>
    /// 行编辑结束即保存。RowEditEnding 触发时单元格的值还没写回对象，
    /// 所以要等一帧（Background 优先级）再读，否则保存的是修改前的旧值。
    /// </summary>
    private void OnRowEditEnding(object? sender, DataGridRowEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit) return;
        if (e.Row.Item is not CableSpec spec) return;

        Dispatcher.BeginInvoke(() =>
        {
            if (Vm.Save(spec)) return;

            // 保存失败（型号重复、外径为 0 等）：留在原地让用户继续改
            if (!Grid.Items.Contains(spec)) return;
            Grid.SelectedItem = spec;
            Grid.CurrentCell = new DataGridCellInfo(spec, Grid.Columns[0]);
            Grid.BeginEdit();
        }, DispatcherPriority.Background);
    }
}
