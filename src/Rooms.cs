using System;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using IO = System.IO.Path;

partial class Tide
{
    List<Entry> shown = new List<Entry>();
    string tint, accent;
    void PanelView()
    {
        tint = room == 3 ? "#ECEAF8" : room == 1 ? "#F7EFDF" : "#E4F2F1";
        accent = room == 3 ? "#505285" : room == 1 ? "#906235" : aqua;
        Put(ui, Box(1600, 900, 0, "#2512374F"), 0, 0);
        WindowTools();
        Hit(ui, 34, 32, 154, 49, Row(Sym("\uE72B", 19, white), Txt("回到书桌", 18, white, true)), () => Go(0), "返回  Esc");
        Hit(ui, 200, 32, 48, 48, Sym("\uE734", 20, white), () => Go(4), "收藏夹");
        Hit(ui, 260, 32, 48, 48, Sym("\uE721", 20, white), () => Go(5), "搜索  Ctrl + K");
        if (room < 5)
            Hit(ui, 320, 32, 164, 48, Row(Sym("\uE90F", 18, white), Txt("空间与清理", 17, white, true)), Maintain, "磁盘占用、清理建议和文件整理");
        if (room < 4)
        {
            for (int i = 1; i <= 3; i++)
            {
                int n = i;
                string col = i == room ? ink : white;
                Hit(ui, 38 + (i - 1) * 169, 799, 155, 55, Row(Sym(signs[i], 20, col), Txt(rooms[i], 19, col, true)), () => Go(n), null, n == room ? mist : glass, n == room ? white : "#DD173A51", 28);
            }
        }

        body = new Canvas
        {
            Width = 827,
            Height = 700
        };
        var sheet = Box(827, 700, 35, room == 3 ? "#F5F4F4FF" : room == 1 ? "#F8FFFCF1" : "#F6F5FFFE", body);
        sheet.Effect = Shade(36, 10, .31);
        sheet.BorderBrush = B("#DFFFFFFF");
        sheet.BorderThickness = new Thickness(1.5);
        Put(ui, sheet, room > 3 ? 386 : 680, 104);
        if (motion && !testing)
        {
            var tr = new TranslateTransform();
            sheet.RenderTransform = tr;
            tr.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(22, 0, TimeSpan.FromSeconds(.34)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        Put(body, Box(51, 51, 17, tint, Sym(signs[room], 26, accent)), 38, 31);
        Put(body, Txt(rooms[room], 32, ink, true), 106, 33);
        if (room == 6)
        {
            Settings();
            return;
        }

        tiles = new Canvas
        {
            Width = 760,
            Height = 444
        };
        Put(body, tiles, 33, 166);
        foot = Put(body, Txt("", 16, muted), 40, 640);
        foot.Width = 552;
        foot.TextAlignment = TextAlignment.Left;
        if (room < 4)
        {
            tab = groups[room][0];
            tabs = Put(body, new Canvas(), 38, 104);
            Tabs();
            Hit(body, 641, 34, 144, 45, Row(Sym("\uE721", 18, ink), Txt("搜索全部", 17, ink)), () => Go(5), "搜索全部应用和文件", tint, white, 22, false);
        }
        else if (room == 4)
        {
            Put(body, Txt("右键收藏常用入口，也可以把文件、文件夹或快捷方式拖到这里。", 18, muted), 40, 110);
            Hit(body, 615, 34, 167, 45, Row(Sym("\uE710", 17, white), Txt("添加收藏", 17, white, true)), Pick, null, accent, ink, 22, false);
        }
        else
        {
            Hit(body, 575, 34, 208, 45, Row(Sym("\uE8B7", 18, ink), Txt("空间与清理", 17, ink)), Maintain, "打开空间与清理", tint, white, 22, false);
            query = new TextBox
            {
                FontSize = 21,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                Foreground = B(ink),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(17, 8, 46, 8),
                VerticalContentAlignment = VerticalAlignment.Center,
                MaxLength = 180
            };
            Put(body, Box(746, 53, 18, white, query), 39, 97);
            var hint = Put(body, Txt("输入名称或关键词，例如  AI、PPT、简历、加速器", 18, "#637F88"), 59, 110);
            hint.IsHitTestVisible = false;
            query.TextChanged += (s, e) =>
            {
                hint.Visibility = query.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
                page = 0;
                DrawItems();
            };
            Hit(body, 735, 101, 42, 43, Sym("\uE894", 18, muted), () =>
            {
                query.Clear();
                query.Focus();
            }, "清空", "#00FFFFFF", tint, 20, false);
        }

        body.MouseWheel += (s, e) =>
        {
            Turn(e.Delta < 0 ? 1 : -1);
            e.Handled = true;
        };
        DrawItems();
    }

    void Tabs()
    {
        tabs.Children.Clear();
        double x = 0;
        foreach (string group in groups[room])
        {
            string g = group;
            bool on = g == tab;
            double w = g.Length > 2 ? 140 : 110;
            Hit(tabs, x, 0, w, 43, Txt(g, 18, on ? white : muted, on), () =>
            {
                tab = g;
                page = 0;
                Tabs();
                DrawItems();
            }, null, on ? accent : "#00FFFFFF", on ? accent : tint, 21, false);
            x += w + 10;
        }
    }

    void Turn(int n)
    {
        if (page + n < 0 || (page + n) * 12 >= shown.Count)
            return;
        page += n;
        DrawItems();
    }

    List<Entry> Results()
    {
        if (room == 4)
            return pins;
        if (room == 5)
        {
            string[] keys = query.Text.ToLowerInvariant().Split(new[] { ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            if (keys.Length == 0)
                return pins.Concat(entries.Where(e => e.Group == "办公" && e.Room == 2)).GroupBy(e => e.Path).Select(g => g.First()).Take(12).ToList();
            return pins.Concat(entries).Concat(documents).Where(e => keys.All(k => e.Words.Contains(k))).GroupBy(e => e.Path).Select(g => g.First()).OrderByDescending(e => keys.All(k => e.Name.ToLowerInvariant().Contains(k))).ToList();
        }

        if (room == 1 && tab == "最近修改")
            return documents;
        return entries.Where(e => e.Room == room && e.Group == tab).ToList();
    }

    void DrawItems()
    {
        if (tiles == null || room == 0 || room == 6)
            return;
        tiles.Children.Clear();
        shown = Results();
        int pages = Math.Max(1, (shown.Count + 11) / 12);
        page = Math.Min(page, pages - 1);
        if (shown.Count == 0)
        {
            Put(tiles, Box(88, 88, 44, tint, Sym(room == 4 ? "\uE734" : "\uE721", 40, accent)), 336, 91);
            var empty = Txt(room == 4 ? "把喜欢的入口收在这里" : scanning ? "正在读取本机目录…" : "没有找到匹配项", 25, ink, true);
            empty.Width = 760;
            Put(tiles, empty, 0, 206);
            if (room == 4)
                Hit(tiles, 274, 276, 212, 52, Txt("选择文件或应用", 19, white), Pick, null, accent, ink, 26, false);
            else
                Hit(tiles, 274, 276, 212, 52, Txt("添加到收藏夹", 19, white), Pick, null, accent, ink, 26, false);
        }

        int a = 0;
        foreach (var e in shown.Skip(page * 12).Take(12))
        {
            Tile(e, a % 4 * 190 + 5, a / 4 * 148 + 3);
            a++;
        }

        string caption = room == 5 && query.Text.Trim().Length == 0 ? "常用入口" : shown.Count + " 项";
        foot.Text = caption + "     ·     " + (room == 4 ? "右键取消收藏，原文件会保留" : tab == "最近修改" && room == 1 ? "按修改时间排序，悬停查看路径" : "右键收藏     /     悬停查看位置");
        if (pages > 1)
        {
            Hit(tiles, 584, 461, 42, 44, Sym("\uE76B", 17, page == 0 ? muted : ink), () => Turn(-1), "上一页", tint, white, 22, false);
            var p = Txt((page + 1) + " / " + pages, 16, ink, true);
            p.Width = 80;
            Put(tiles, p, 627, 472);
            Hit(tiles, 707, 461, 42, 44, Sym("\uE76C", 17, page == pages - 1 ? muted : ink), () => Turn(1), "下一页", tint, white, 22, false);
        }
        else
        {
            var decoration = Txt("✦   ·   ✦", 18, accent);
            Put(tiles, decoration, 664, 469);
        }
    }

    void Tile(Entry e, int x, int y)
    {
        var card = new Canvas
        {
            Width = 178,
            Height = 134
        };
        ImageSource logo = Logo(e);
        if (logo != null)
            Put(card, new Image { Source = logo, Width = 49, Height = 49, Stretch = Stretch.Uniform }, 65, 22);
        else if (Packaged(e.Path))
            Put(card, Box(51, 51, 16, accent, Txt(e.Name.Substring(0, 1), 24, white, true)), 64, 21);
        else if (Directory.Exists(e.Path))
        {
            var f = new Canvas
            {
                Width = 59,
                Height = 50
            };
            Put(f, Box(29, 17, 5, "#DB9942"), 1, 4);
            Put(f, Box(57, 35, 6, "#EDA849"), 1, 10);
            Put(f, Box(49, 15, 4, "#FFF8E1"), 5, 14);
            Put(f, Box(59, 30, 6, "#FFD173"), 0, 18);
            Put(f, Box(20, 4, 2, "#FFFFE9"), 19, 26);
            Put(card, f, 60, 22);
        }
        else
            Put(card, Box(52, 52, 16, tint, Sym(e.Room == 3 ? "\uE7FC" : "\uE8A5", 28, accent)), 63, 19);
        var name = Txt(e.Name, e.Document ? 16 : 18, ink, true);
        name.Width = 162;
        Put(card, name, 8, 82);
        if (e.Document)
        {
            var d = Txt(IO.GetFileName(IO.GetDirectoryName(e.Path)), 13, muted);
            d.Width = 160;
            Put(card, d, 9, 107);
        }

        if (Pinned(e))
            Put(card, Sym("\uE735", 16, "#CD8521"), 147, 13);
        var tile = Hit(tiles, x, y, 178, 134, card, () => Launch(e), e.Name + "\n" + e.Hint, "#DFFFFFFF", tint, 20, false);
        tile.BorderThickness = new Thickness(1);
        tile.BorderBrush = B("#15025768");
        tile.MouseRightButtonUp += (s, ev) =>
        {
            ev.Handled = true;
            Pin(e);
        };
    }

    void Pick()
    {
        var d = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = "添加收藏",
            DereferenceLinks = false,
            Filter = "所有文件与快捷方式|*.*"
        };
        if (d.ShowDialog(this) == true)
            Favorite(d.FileNames);
    }

    void Favorite(string[] list)
    {
        int count = 0;
        foreach (var p in list)
            if (Exists(p) && !pins.Any(e => e.Path == p))
            {
                pins.Add(Find(p));
                count++;
            }

        SavePins();
        Go(4);
        Toast("已新增 " + count + " 个收藏");
    }

    string Startup
    {
        get
        {
            return IO.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "TideDesk Community.lnk");
        }
    }

    void SetLogin()
    {
        try
        {
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = sh.CreateShortcut(Startup);
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            if (File.Exists(Startup))
            {
                if (!String.Equals((string)link.TargetPath, exe, StringComparison.OrdinalIgnoreCase))
                {
                    Toast("同名启动项属于其他应用，已保留");
                    return;
                }

                File.Delete(Startup);
            }
            else
            {
                link.TargetPath = exe;
                link.WorkingDirectory = Base;
                link.Save();
            }

            Go(6);
        }
        catch (Exception e)
        {
            Toast(e.Message);
        }
    }

    void Settings()
    {
        Action<int, string, string, string, Action> line = (i, title, desc, val, click) =>
        {
            int y = 109 + i * 102;
            Put(body, Box(748, 89, 20, "#D9FFFFFF"), 39, y);
            Put(body, Txt(title, 20, ink, true), 64, y + 14);
            Put(body, Txt(desc, 16, muted), 64, y + 49);
            Hit(body, 628, y + 21, 133, 46, Txt(val, 18, white, true), click, null, accent, ink, 23, false);
        };
        line(0, "海面微光", "切到其他应用时自动暂停。", motion ? "已开启" : "已关闭", () =>
        {
            if (motion)
                File.WriteAllText(StateFile("still"), "1");
            else
                File.Delete(StateFile("still"));
            motion = !motion;
            Go(6);
        });
        line(1, "登录时打开", "登录 Windows 后显示潮汐书桌，保留系统桌面。", File.Exists(Startup) ? "已开启" : "已关闭", SetLogin);
        line(2, "窗口模式", "F11 切换工作区和小窗口，保留任务栏。", fitted ? "改用窗口" : "铺满工作区", () =>
        {
            Fit(!fitted);
            Go(6);
        });
        line(3, "静静看海", "隐藏时钟与入口，单击或按任意键回到书桌。", "去看海", () =>
        {
            Go(0);
            Quiet();
        });
        line(4, "空间与清理", "查看磁盘占用、清理建议与归档记录。", "打开", Maintain);
        Put(body, Txt("1 / 2 / 3  进入房间       Ctrl + K  搜索       空格  看海       Esc  返回或最小化", 17, muted), 53, 641);
    }

    void Snap(string name)
    {
        root.Width = 1600;
        root.Height = 900;
        root.Measure(new Size(1600, 900));
        root.Arrange(new Rect(0, 0, 1600, 900));
        root.UpdateLayout();
        var img = new RenderTargetBitmap(1600, 900, 96, 96, PixelFormats.Pbgra32);
        img.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(img));
        using (var f = File.Create(StateFile(name + ".png")))
            png.Save(f);
    }

    void Test()
    {
        Go(0);
        Snap("home");
        for (int i = 1; i <= 6; i++)
            Go(i);
        Go(5);
        entries.Add(new Entry(2, "办公", "Demo Writer", IO.Combine(DataDir, "demo.lnk"), "演示"));
        query.Text = "demo 演示";
        if (shown.Count != 1)
            throw new Exception("Search");
        Go(0);
        Quiet();
        Quiet();
        if (ui.Visibility != Visibility.Visible)
            throw new Exception("View");
        var care = new CareWindow(new Storage(DataDir, DataDir, DataDir, DataDir, DataDir));
        care.Close();
        var space = new SpaceWindow(() => new Storage(DataDir, DataDir, DataDir, DataDir, DataDir), DataDir);
        space.Close();
        Fit(true);
        if (WindowState != WindowState.Normal || Top + Height > SystemParameters.WorkArea.Bottom + 1)
            throw new Exception("Work area");
        File.WriteAllText(StateFile("interface.ok"), "PASS");
    }
}
