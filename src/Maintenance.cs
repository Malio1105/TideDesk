using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Collections.Generic;

partial class Tide
{
    void Maintain()
    {
        if (testing)
            return;
        new SpaceWindow(() => new Storage(Desk, Down, Pics, Local, DataDir), Desk, Down)
        {
            Owner = this
        }.ShowDialog();
        Catalog();
        Scan();
        DrawItems();
    }
}

internal sealed class CareWindow : Window
{
    readonly Storage store;
    readonly StackPanel panel = new StackPanel();
    readonly DataGrid list = new DataGrid();
    readonly TextBlock summary = new TextBlock(), note = new TextBlock();
    readonly Button apply = new Button();
    readonly ComboBox mode = new ComboBox();
    readonly CheckBox desk = Check("桌面", true), down = Check("下载", false), shots = Check("截图", false);
    List<PlanRow> rows = new List<PlanRow>();
    bool busy;
    static CheckBox Check(string name, bool value)
    {
        return new CheckBox
        {
            Content = name,
            IsChecked = value,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 6, 0, 6)
        };
    }

    static Button ButtonFor(string name, Action action)
    {
        var b = new Button
        {
            Content = name,
            Padding = new Thickness(15, 7, 15, 7),
            Margin = new Thickness(0, 0, 8, 0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        b.Click += (s, e) => action();
        return b;
    }

    static StackPanel Line(params UIElement[] elements)
    {
        var line = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 6, 0, 6)
        };
        foreach (var item in elements)
            line.Children.Add(item);
        return line;
    }

    static TextBlock Label(string s)
    {
        return new TextBlock
        {
            Text = s,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    internal bool Changed;
    internal CareWindow(Storage storage, int initial = 0)
    {
        store = storage;
        Title = "TideDesk  ·  整理与清理";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(1100, SystemParameters.WorkArea.Width * .96);
        Height = Math.Min(730, SystemParameters.WorkArea.Height * .96);
        MinWidth = 760;
        MinHeight = 510;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        FontSize = 14;
        Foreground = new SolidColorBrush(Color.FromRgb(21, 61, 75));
        Background = new SolidColorBrush(Color.FromRgb(243, 249, 248));
        var content = new DockPanel
        {
            Margin = new Thickness(22)
        };
        Content = content;
        var header = Label(new[] { "整理文件", "撤销归档", "检查过期缓存" }[initial]);
        header.FontSize = 26;
        header.FontWeight = FontWeights.Bold;
        panel.Children.Add(header);
        string usage = "";
        foreach (var d in DriveInfo.GetDrives().Where(v => v.DriveType == DriveType.Fixed && v.IsReady).Take(5))
            usage += d.Name + "  可用 " + Storage.Size(d.AvailableFreeSpace) + " / " + Storage.Size(d.TotalSize) + "     ";
        panel.Children.Add(Label(usage));
        mode.ItemsSource = new[]
        {
            "文件归档",
            "撤销归档",
            "过期缓存"
        };
        mode.MinWidth = 135;
        mode.Padding = new Thickness(6);
        panel.Children.Add(Line(mode, desk, down, shots));
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(0, 5, 0, 8);
        panel.Children.Add(note);
        panel.Children.Add(Line(ButtonFor("扫描预览", Preview), ButtonFor("全选", () => Mark(true)), ButtonFor("取消全选", () => Mark(false)), summary));
        DockPanel.SetDock(panel, Dock.Top);
        content.Children.Add(panel);
        apply = ButtonFor("处理所选项", Run);
        apply.Background = new SolidColorBrush(Color.FromRgb(18, 107, 112));
        apply.Foreground = Brushes.White;
        var bottom = Line(apply, ButtonFor("返回", () => Close()), Label("勾选左侧复选框，再点左下角按钮。执行前还会确认。"));
        DockPanel.SetDock(bottom, Dock.Bottom);
        content.Children.Add(bottom);
        list.AutoGenerateColumns = false;
        list.CanUserAddRows = false;
        list.CanUserDeleteRows = false;
        list.HeadersVisibility = DataGridHeadersVisibility.Column;
        list.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        list.HorizontalGridLinesBrush = Brushes.WhiteSmoke;
        list.RowHeight = 35;
        list.Background = Brushes.White;
        var template = new FrameworkElementFactory(typeof(CheckBox));
        template.SetBinding(CheckBox.IsCheckedProperty, new Binding("Selected") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        template.SetValue(CheckBox.VerticalAlignmentProperty, VerticalAlignment.Center);
        template.SetValue(CheckBox.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        list.Columns.Add(new DataGridTemplateColumn { Header = "选择", Width = 50, CellTemplate = new DataTemplate { VisualTree = template } });
        foreach (string spec in new[]
        {
            "类型|Category|134",
            "大小|Size|90",
            "原位置|Source|0",
            "目标位置|Destination|0"
        }

        )
        {
            var tokens = spec.Split('|');
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(tokens[1]));
            text.SetBinding(ToolTipProperty, new Binding(tokens[1]));
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            list.Columns.Add(new DataGridTemplateColumn { Header = tokens[0], Width = tokens[2] == "0" ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(Int32.Parse(tokens[2])), CellTemplate = new DataTemplate { VisualTree = text }, SortMemberPath = tokens[1] == "Size" ? "Bytes" : tokens[1] });
        }

        content.Children.Add(list);
        foreach (var box in new[]
        {
            desk,
            down,
            shots
        }

        )
            box.Click += (s, e) => Preview();
        mode.SelectionChanged += (s, e) =>
        {
            header.Text = new[]
            {
                "整理文件",
                "撤销归档",
                "检查过期缓存"
            }[mode.SelectedIndex];
            if (IsLoaded)
                Preview();
            else
                Reset();
        };
        mode.SelectedIndex = initial;
        Loaded += (s, e) => Preview();
        Closing += (s, e) =>
        {
            if (busy)
                e.Cancel = true;
        };
    }

    void Reset()
    {
        list.ItemsSource = null;
        rows.Clear();
        summary.Text = "勾选要处理的文件，再点左下角按钮。";
        int n = mode.SelectedIndex;
        foreach (var c in new[]
        {
            desk,
            down,
            shots
        }

        )
            c.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        note.Text = new[]
        {
            "按类型移到各目录下的「TideDesk 归档」。只整理顶层散文件，保留原名、快捷方式和已有文件夹。同步盘上的移动可能同步到其他设备。",
            "只恢复由本应用归档、内容校验通过且原位置空闲的文件。清理缓存不能在这里撤销。",
            "仅列出超过 14 天未使用的临时文件、崩溃转储、npm 日志和 C++ 缓存。移入回收站后仍占空间，清空前请核实。"
        }[n];
        apply.Content = new[]
        {
            "归档所选",
            "恢复所选",
            "移入回收站"
        }[n];
        list.Columns[4].Visibility = n == 2 ? Visibility.Collapsed : Visibility.Visible;
        apply.IsEnabled = false;
    }

    void Busy(bool value)
    {
        busy = value;
        panel.IsEnabled = !value;
        list.IsEnabled = !value;
        apply.IsEnabled = !value && rows.Count > 0;
    }

    void Mark(bool value)
    {
        foreach (var r in rows)
            r.Selected = value;
        list.Items.Refresh();
    }

    async void Preview()
    {
        Reset();
        Busy(true);
        summary.Text = "正在检查…";
        int n = mode.SelectedIndex;
        bool a = desk.IsChecked == true, b = down.IsChecked == true, c = shots.IsChecked == true;
        try
        {
            rows = await Task.Run(() => n == 0 ? store.Organize(a, b, c) : n == 1 ? store.Restore() : store.Clean());
            list.ItemsSource = rows;
            if (rows.Count == 0)
            {
                summary.Text = new[]
                {
                    "当前范围没有可归档的散文件",
                    "暂无可恢复记录",
                    "未找到符合条件的过期缓存"
                }[n];
                return;
            }

            summary.Text = String.Format("候选 {0} 项 · {1}    跳过 {2} 项", rows.Count, Storage.Size(rows.Sum(r => r.Bytes)), store.Skipped);
        }
        catch (Exception ex)
        {
            summary.Text = "扫描未完成";
            MessageBox.Show(this, ex.Message);
        }
        finally
        {
            Busy(false);
        }
    }

    async void Run()
    {
        var chosen = rows.Where(r => r.Selected).ToArray();
        if (chosen.Length == 0)
        {
            summary.Text = "请先勾选文件。";
            return;
        }

        string question = apply.Content + " " + chosen.Length + " 项，共 " + Storage.Size(chosen.Sum(r => r.Bytes)) + "。是否继续？";
        if (mode.SelectedIndex == 2)
            question += "\n请确认不再需要这些缓存。系统可能无法回收超大文件。";
        if (MessageBox.Show(this, question, "确认操作", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        Busy(true);
        summary.Text = "正在处理…";
        var failed = new List<PlanRow>();
        try
        {
            // Run shell recycle operations on the UI apartment. Hashing stays off the UI thread.
            foreach (var row in chosen)
            {
                try
                {
                    bool ok = row.Cache ? store.Apply(row) : await Task.Run(() => store.Apply(row));
                    if (!ok)
                        failed.Add(row);
                }
                catch (Exception)
                {
                    failed.Add(row);
                }

                if (row.Cache)
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }

            Changed |= chosen.Length > failed.Count;
            rows = failed;
            list.ItemsSource = rows;
            Mark(false);
            summary.Text = String.Format("完成 {0} 项，跳过 {1} 项。请重新扫描。", chosen.Length - failed.Count, failed.Count);
        }
        finally
        {
            Busy(false);
            apply.IsEnabled = false;
        }
    }
}
