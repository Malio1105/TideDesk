using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IO = System.IO.Path;

internal sealed class SpaceWindow : Window
{
    static SolidColorBrush ColorOf(string s)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));
        b.Freeze();
        return b;
    }

    static readonly Brush Ink = ColorOf("#153E50"), Sea = ColorOf("#076F72"), Pale = ColorOf("#E2F2F0"), Slate = ColorOf("#486976"), Orange = ColorOf("#BD5729");
    static TextBlock Label(string s, double size = 13, Brush col = null, bool bold = false)
    {
        return new TextBlock
        {
            Text = s,
            FontSize = size,
            Foreground = col ?? Ink,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
    }

    static void DockIt(DockPanel host, UIElement child, Dock dock)
    {
        DockPanel.SetDock(child, dock);
        host.Children.Add(child);
    }

    static StackPanel Line(params UIElement[] items)
    {
        var p = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var x in items)
            p.Children.Add(x);
        return p;
    }

    static Button Act(object title, Action handler, bool active = false)
    {
        var b = new Button
        {
            Content = title,
            Margin = new Thickness(0, 0, 7, 0),
            Padding = new Thickness(14, 7, 14, 7),
            Cursor = Cursors.Hand,
            FontWeight = FontWeights.SemiBold
        };
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        frame.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(cp);
        b.Template = new ControlTemplate(typeof(Button))
        {
            VisualTree = frame
        };
        b.MouseEnter += (s, e) => b.Opacity = .78;
        b.MouseLeave += (s, e) => b.Opacity = 1;
        b.IsEnabledChanged += (s, e) => b.Opacity = b.IsEnabled ? 1 : .4;
        b.Click += (s, e) => handler();
        Tint(b, active);
        return b;
    }

    static void Tint(Button b, bool on)
    {
        b.Background = on ? Sea : Pale;
        b.Foreground = on ? Brushes.White : Sea;
    }

    sealed class Volume
    {
        internal DriveScan Scan;
        internal long Used;
        internal double Load;
        internal Button Card;
        internal Border Outline;
    }

    static readonly Dictionary<string, DriveScan> snapshots = new Dictionary<string, DriveScan>();
    readonly Func<Storage> make;
    readonly string[] dirs;
    readonly StackPanel drives = Line();
    readonly TextBlock progress = Label("", 13, Slate), guide = Label("", 13, Slate), crumb = Label("", 14, Ink, true), info = Label("", 12, Slate), empty = Label("", 15, Slate);
    readonly Button refresh, stop, back, home, show, go, clean;
    readonly Button[] tabs = new Button[3];
    readonly List<Volume> volumes = new List<Volume>();
    readonly Stack<SpaceRow> route = new Stack<SpaceRow>();
    readonly DispatcherTimer timer = new DispatcherTimer
    {
        Interval = TimeSpan.FromMilliseconds(600)
    };
    readonly DataGrid list = new DataGrid();
    List<PlanRow> caches = new List<PlanRow>();
    Volume vol;
    CancellationTokenSource job, listing;
    int view, version, revision, iteration;
    bool closed, fetching;
    internal SpaceWindow(Func<Storage> storage, params string[] userDirs)
    {
        make = storage;
        dirs = userDirs;
        Title = "潮汐书桌   ·   空间与清理";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(1170, SystemParameters.WorkArea.Width * .96);
        Height = Math.Min(800, SystemParameters.WorkArea.Height * .96);
        MinWidth = Math.Min(920, Width);
        MinHeight = Math.Min(560, Height);
        FontFamily = new FontFamily("Microsoft YaHei UI");
        FontSize = 14;
        Foreground = Ink;
        Background = ColorOf("#F4F9F9");
        var panel = new DockPanel
        {
            Margin = new Thickness(22, 15, 15, 12)
        };
        Content = panel;
        var head = new DockPanel();
        clean = Act("检查过期缓存", () => Care(2), true);
        DockIt(head, Line(clean, Act("整理文件", () => Care(0)), Act("撤销归档", () => Care(1))), Dock.Right);
        head.Children.Add(Label("空间与清理", 25, Ink, true));
        DockIt(panel, head, Dock.Top);
        var scroll = new ScrollViewer
        {
            Content = drives,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 12, 0, 8)
        };
        DockIt(panel, scroll, Dock.Top);
        var status = new DockPanel
        {
            Margin = new Thickness(0, 0, 0, 9)
        };
        stop = Act("停止扫描", () =>
        {
            job.Cancel();
            stop.IsEnabled = false;
        });
        refresh = Act("重新扫描", Start);
        DockIt(status, Line(stop, refresh), Dock.Right);
        status.Children.Add(progress);
        DockIt(panel, status, Dock.Top);
        var modes = new DockPanel();
        for (int n = 0; n < 3; n++)
        {
            int i = n;
            tabs[n] = Act(new[] { "文件夹占用", "大文件排行", "清理建议" }[n], () => Switch(i), n == 0);
        }

        DockIt(modes, Line(Act("系统存储", () => External("ms-settings:storagesense")), Act("管理已装应用", () => External("ms-settings:appsfeatures")), Act("查看回收站", () => External(IO.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "shell:RecycleBinFolder"))), Dock.Right);
        modes.Children.Add(Line(tabs));
        DockIt(panel, modes, Dock.Top);
        var pathline = new DockPanel
        {
            Margin = new Thickness(0, 9, 0, 6)
        };
        back = Act("上一级", Up);
        home = Act("盘符根目录", () => Switch(0));
        DockIt(pathline, Line(back, home), Dock.Left);
        pathline.Children.Add(crumb);
        DockIt(panel, pathline, Dock.Top);
        guide.Margin = new Thickness(0, 0, 0, 9);
        DockIt(panel, guide, Dock.Top);
        var foot = new DockPanel
        {
            Margin = new Thickness(0, 10, 0, 0)
        };
        go = Act("进入文件夹", Open, true);
        show = Act("在资源管理器中定位", Reveal);
        DockIt(foot, Line(go, show), Dock.Right);
        foot.Children.Add(info);
        DockIt(panel, foot, Dock.Bottom);
        ConfigureGrid();
        var grid = new Grid();
        grid.Children.Add(list);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.IsHitTestVisible = false;
        grid.Children.Add(empty);
        panel.Children.Add(grid);
        SizeChanged += (s, e) => ResizeCards();
        timer.Tick += (s, e) => Update();
        Loaded += (s, e) => LoadDrives(true);
        Closed += (s, e) =>
        {
            foreach (var v in volumes)
                if (v.Scan.Done && v.Scan.Error == "")
                    snapshots[v.Scan.Root] = v.Scan;
            closed = true;
            if (listing != null)
                listing.Cancel();
            version++;
            timer.Stop();
            if (job != null)
                job.Cancel();
        };
        PreviewKeyDown += (s, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (route.Count > 0)
                    Up();
                else
                    Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Back)
            {
                Up();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && list.IsKeyboardFocusWithin)
            {
                Open();
                e.Handled = true;
            }
        };
    }

    void ConfigureGrid()
    {
        list.IsReadOnly = true;
        list.AutoGenerateColumns = false;
        list.HeadersVisibility = DataGridHeadersVisibility.Column;
        list.SelectionMode = DataGridSelectionMode.Single;
        list.CanUserReorderColumns = false;
        list.RowHeight = 35;
        list.ColumnHeaderHeight = 32;
        list.BorderThickness = new Thickness(0);
        list.GridLinesVisibility = DataGridGridLinesVisibility.None;
        list.Background = Brushes.White;
        list.AlternatingRowBackground = ColorOf("#EDF5F6");
        list.Foreground = Ink;
        var header = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        header.Setters.Add(new Setter(BackgroundProperty, ColorOf("#DDEBEF")));
        header.Setters.Add(new Setter(ForegroundProperty, Ink));
        header.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 0, 0, 0)));
        list.ColumnHeaderStyle = header;
        foreach (string col in new[]
        {
            "名称|Name|2",
            "类型|Kind|85",
            "大小|Size|115",
            "占比|Ratio|122",
            "说明|Detail|3"
        }

        )
        {
            var p = col.Split('|');
            var width = int.Parse(p[2]);
            var cell = new FrameworkElementFactory(typeof(Grid));
            if (p[1] == "Ratio")
            {
                var bar = new FrameworkElementFactory(typeof(ProgressBar));
                bar.SetBinding(ProgressBar.ValueProperty, new Binding("Share"));
                bar.SetValue(BackgroundProperty, ColorOf("#DDEDEB"));
                bar.SetValue(ForegroundProperty, ColorOf("#7BD2C0"));
                bar.SetValue(BorderThicknessProperty, new Thickness(0));
                bar.SetValue(HeightProperty, 6.0);
                bar.SetValue(MarginProperty, new Thickness(5, 0, 59, 0));
                cell.AppendChild(bar);
            }

            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(p[1]));
            text.SetBinding(ToolTipProperty, new Binding("Hint"));
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(MarginProperty, new Thickness(p[1] == "Ratio" ? 68 : 8, 0, 4, 0));
            if (p[1] == "Size")
                text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            cell.AppendChild(text);
            list.Columns.Add(new DataGridTemplateColumn { Header = p[0], CellTemplate = new DataTemplate { VisualTree = cell }, Width = width < 5 ? new DataGridLength(width, DataGridLengthUnitType.Star) : new DataGridLength(width), SortMemberPath = p[1] == "Size" ? "Bytes" : p[1] == "Ratio" ? "Share" : p[1] });
        }

        list.SelectionChanged += (s, e) => Actions();
        list.MouseDoubleClick += (s, e) =>
        {
            if (ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) is DataGridRow)
                Open();
        };
        Actions();
    }

    Volume Card(DriveInfo d)
    {
        return Card(d.Name, d.TotalSize, d.TotalFreeSpace);
    }

    Volume Card(string name, long total, long free)
    {
        long used = total - free;
        double pct = Math.Min(100, Math.Max(0, used * 100.0 / Math.Max(1, total)));
        var col = pct >= 90 ? Orange : Sea;
        var v = new Volume
        {
            Scan = new DriveScan(name, dirs),
            Used = used,
            Load = pct
        };
        var box = new StackPanel();
        var title = new DockPanel();
        DockIt(title, Label((pct >= 90 ? "空间紧张   " : "") + "已用 " + pct.ToString("0.#") + "%", 14, col, true), Dock.Right);
        title.Children.Add(Label(name.Substring(0, 2) + "   " + (name == IO.GetPathRoot(Environment.SystemDirectory) ? "系统盘" : "本地磁盘"), 16, Ink, true));
        box.Children.Add(title);
        var meter = new Grid
        {
            Height = 8,
            Margin = new Thickness(0, 8, 0, 7)
        };
        meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pct, GridUnitType.Star) });
        meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - pct, GridUnitType.Star) });
        var track = new Border
        {
            Background = Pale,
            CornerRadius = new CornerRadius(4)
        };
        Grid.SetColumnSpan(track, 2);
        meter.Children.Add(track);
        meter.Children.Add(new Border { Background = col, CornerRadius = new CornerRadius(4) });
        box.Children.Add(meter);
        box.Children.Add(Label("可用 " + Storage.Size(free) + "    已用 " + Storage.Size(used) + "  /  " + Storage.Size(total), 13, Slate));
        v.Outline = new Border
        {
            Child = box,
            Background = Brushes.White,
            BorderBrush = Pale,
            BorderThickness = new Thickness(2),
            Padding = new Thickness(14, 9, 14, 9),
            CornerRadius = new CornerRadius(12)
        };
        v.Card = Act(v.Outline, () => Choose(v));
        v.Card.Padding = new Thickness(0);
        v.Card.Background = Brushes.Transparent;
        v.Card.ToolTip = "查看 " + name + " 目录与清理建议";
        drives.Children.Add(v.Card);
        return v;
    }

    void ResizeCards()
    {
        foreach (var v in volumes)
            v.Outline.Width = Math.Max(335, Math.Floor((ActualWidth - 62) / Math.Max(1, Math.Min(3, volumes.Count))) - 8);
    }

    void Start()
    {
        LoadDrives(false);
    }

    async void LoadDrives(bool reuse)
    {
        if (!reuse)
            snapshots.Clear();
        if (job != null)
            job.Cancel();
        job = new CancellationTokenSource();
        var token = job.Token;
        var keep = vol == null ? null : vol.Scan.Root;
        version++;
        timer.Stop();
        route.Clear();
        volumes.Clear();
        drives.Children.Clear();
        vol = null;
        list.ItemsSource = null;
        caches.Clear();
        clean.Content = "正在检查缓存…";
        clean.IsEnabled = false;
        var all = DriveInfo.GetDrives();
        foreach (var d in all)
        {
            try
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > 0)
                    volumes.Add(Card(d));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        ResizeCards();
        stop.IsEnabled = volumes.Count > 0;
        if (volumes.Count > 0)
        {
            if (reuse)
                foreach (var item in volumes)
                {
                    DriveScan old;
                    if (snapshots.TryGetValue(item.Scan.Root, out old))
                        item.Scan = old;
                }

            Choose(volumes.FirstOrDefault(v => v.Scan.Root == keep) ?? volumes.OrderByDescending(v => v.Load).First());
            if (!vol.Scan.Done)
                progress.Text = "正在扫描本地磁盘，可先切换盘符或查看过期缓存…";
            foreach (var item in volumes)
            {
                var scan = item.Scan;
                if (!scan.Done)
                    RunScan(scan, token);
            }

            timer.Start();
        }
        else
            progress.Text = "未找到可读取的固定磁盘。";
        try
        {
            var found = await Task.Run(() => make().Clean());
            if (closed || token != job.Token)
                return;
            caches = found;
            clean.Content = "检查过期缓存  " + Storage.Size(found.Sum(x => x.Bytes));
            if (view == 2 && vol != null)
                RefreshRows();
        }
        catch
        {
            if (token == job.Token)
                clean.Content = "重新检查缓存";
        }
        finally
        {
            if (token == job.Token)
                clean.IsEnabled = true;
        }
    }

    static void RunScan(DriveScan scan, CancellationToken token)
    {
        Task.Run(() => scan.Scan(token));
    }

    void Choose(Volume v)
    {
        vol = v;
        foreach (var x in volumes)
            x.Outline.BorderBrush = x == v ? Sea : ColorOf("#D6E7E8");
        Switch(view);
    }

    void Update()
    {
        if (vol == null)
            return;
        var scan = vol.Scan;
        int done = volumes.Count(x => x.Scan.Done);
        bool finished = done == volumes.Count;
        string state = scan.Done ? (scan.Error == "" ? "已扫描 " + scan.Stamp + "  ·  可重新扫描" : scan.Error) : "正在扫描";
        progress.Text = string.Format("{0} {1}   ·   {2:N0} 个文件   ·   {3}   ·   跳过 {4:N0} 项    {5}", scan.Root, state, scan.Count, Storage.Size(scan.Seen), scan.Skipped, scan.Done ? (finished ? "" : "其他磁盘扫描中") : scan.Current);
        progress.ToolTip = progress.Text + "\n跳过无权限、离线和链接项目。文件逻辑大小可能因硬链接、压缩及系统保留空间与磁盘实际占用不同。";
        if (finished)
        {
            timer.Stop();
            stop.IsEnabled = false;
        }

        iteration++;
        if (route.Count == 0 && !fetching && ((scan.Revision != revision && (view == 0 || scan.Done)) || (view != 0 && iteration % 5 == 0 && !scan.Done)))
            RefreshRows();
    }

    void Switch(int n)
    {
        view = n;
        route.Clear();
        list.ItemsSource = null;
        empty.Visibility = Visibility.Collapsed;
        for (int i = 0; i < 3; i++)
            Tint(tabs[i], i == n);
        home.Visibility = back.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        guide.Text = new[]
        {
            "双击文件夹逐层查看，双击文件定位原件。占比按当前目录计算，根目录按全盘已用空间计算。",
            "按大小列出此盘前 100 个文件。双击定位原件，应用和系统文件请通过系统设置管理。",
            "优先核对过期缓存和旧下载。软件与游戏请通过设置或游戏平台管理，不要直接删文件夹。"
        }[n];
        guide.ToolTip = guide.Text;
        RefreshRows();
        if (vol != null)
            Update();
    }

    void Up()
    {
        if (route.Count > 0)
        {
            route.Pop();
            RefreshRows();
        }
    }

    List<SpaceRow> Suggestions(DriveScan scan)
    {
        var rows = new List<SpaceRow>();
        foreach (var g in caches.Where(x => x.Source.StartsWith(scan.Root, StringComparison.OrdinalIgnoreCase)).GroupBy(x => x.Category))
        {
            rows.Add(new SpaceRow { Kind = "过期缓存", Cache = true, Name = g.Key, Path = IO.GetDirectoryName(g.First().Source), Bytes = g.Sum(x => x.Bytes), Detail = g.Count() + " 项超过 14 天未使用，双击核对明细" });
        }

        lock (scan.Tree)
        {
            if (scan.Tree.Children != null)
            {
                var bin = scan.Tree.Children.FirstOrDefault(x => string.Equals(x.Name, "$Recycle.Bin", StringComparison.OrdinalIgnoreCase));
                if (bin != null && bin.Bytes > 1048576)
                    rows.Add(new SpaceRow { Name = "回收站", Path = scan.Root + bin.Name, Kind = "待核实", Bytes = bin.Bytes, Bin = true, Detail = "先核对能否丢弃，再自行清空回收站" });
            }
        }

        lock (scan.Advice)
            rows.AddRange(scan.Advice.OrderByDescending(x => x.Bytes).Take(100));
        return rows;
    }

    async void RefreshRows()
    {
        if (vol == null || closed)
            return;
        var scan = vol.Scan;
        int gen = ++version;
        if (listing != null)
            listing.Cancel();
        listing = new CancellationTokenSource();
        var readToken = listing.Token;
        revision = scan.Revision;
        fetching = true;
        int mode = view;
        var here = route.Count == 0 ? null : route.Peek();
        string path = here == null ? scan.Root : here.Path;
        long parent = here == null ? vol.Used : here.Bytes;
        var folder = here == null ? scan.Tree : here.Folder;
        back.IsEnabled = home.IsEnabled = here != null;
        crumb.Text = mode == 0 ? path : scan.Root + (mode == 1 ? "    大文件排行" : "    建议先检查以下项目");
        crumb.ToolTip = crumb.Text;
        var active = list.SelectedItem as SpaceRow;
        if (active != null && active.Folder != null && here == active)
            active = null;
        try
        {
            List<SpaceRow> rows;
            if (mode == 0)
            {
                if (here != null)
                {
                    list.ItemsSource = null;
                    empty.Text = "正在读取目录…";
                    empty.Visibility = Visibility.Visible;
                }

                rows = await Task.Run(() => scan.Contents(folder, path, readToken).OrderByDescending(x => x.Bytes).ToList());
            }
            else if (mode == 1)
            {
                lock (scan.Largest)
                    rows = scan.Largest.OrderByDescending(x => x.Bytes).Take(100).ToList();
            }
            else
                rows = Suggestions(scan).OrderByDescending(x => x.Cache).ThenByDescending(x => x.Bytes).ToList();
            if (gen != version || closed)
                return;
            foreach (var r in rows)
                r.Share = 100.0 * r.Bytes / Math.Max(1, parent);
            list.ItemsSource = rows;
            if (active != null)
                list.SelectedItem = rows.FirstOrDefault(x => x.Path == active.Path);
            empty.Text = !scan.Done && here == null ? "扫描中，结果会陆续出现…" : mode == 2 ? "本盘暂无符合条件的建议，可查看大文件排行" : mode == 0 ? "此目录没有可显示的项目" : "没有可显示的文件";
            empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            info.Text = mode == 2 ? rows.Count + " 条建议  ·  仅缓存支持勾选清理，目录大小不代表可释放空间" : string.Format("{0:N0} 项  ·  {1}    {2}", rows.Count, Storage.Size(rows.Sum(x => x.Bytes)), !scan.Done && here == null ? "扫描中，仅显示已统计项目" : "按文件逻辑大小统计，可能与已用空间不同");
            info.ToolTip = info.Text;
            Actions();
        }
        catch (Exception ex)
        {
            if (gen == version)
            {
                list.ItemsSource = null;
                empty.Text = ex.Message;
                empty.Visibility = Visibility.Visible;
                info.Text = "目录读取失败";
            }
        }
        finally
        {
            if (gen == version)
            {
                fetching = false;
                if (!closed && scan.Done && route.Count == 0 && revision != scan.Revision)
                    RefreshRows();
            }
        }
    }

    void Actions()
    {
        var row = list.SelectedItem as SpaceRow;
        go.Visibility = row != null && (row.Folder != null || row.Cache || row.Bin || row.Apps) ? Visibility.Visible : Visibility.Collapsed;
        go.Content = row != null && row.Apps ? "管理已装应用" : row != null && row.Cache ? "核对缓存" : row != null && row.Bin ? "查看回收站" : "进入文件夹";
        show.IsEnabled = row != null && !row.Cache && !row.Bin;
    }

    void Open()
    {
        var r = list.SelectedItem as SpaceRow;
        if (r == null)
            return;
        if (r.Apps)
        {
            External("ms-settings:appsfeatures");
            return;
        }

        if (r.Cache)
        {
            Care(2);
            return;
        }

        if (r.Bin)
        {
            External(IO.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "shell:RecycleBinFolder");
            return;
        }

        if (r.Folder != null && view == 0)
        {
            route.Push(r);
            RefreshRows();
            return;
        }

        Reveal();
    }

    void Reveal()
    {
        var r = list.SelectedItem as SpaceRow;
        if (r == null || r.Cache || r.Bin)
            return;
        if (!File.Exists(r.Path) && !Directory.Exists(r.Path))
        {
            MessageBox.Show(this, "位置已变更或无权访问。请重新扫描或从上一级查看。");
            return;
        }

        External(IO.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + r.Path + "\"");
    }

    void External(string app, string args = "")
    {
        try
        {
            WindowState = WindowState.Minimized;
            Process.Start(new ProcessStartInfo(app, args) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            WindowState = WindowState.Normal;
            Activate();
            MessageBox.Show(this, ex.Message);
        }
    }

    void Care(int n)
    {
        var dialog = new CareWindow(make(), n)
        {
            Owner = this
        };
        dialog.ShowDialog();
        if (dialog.Changed)
            Start();
    }
}
