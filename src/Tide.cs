using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Diagnostics;
using IO = System.IO.Path;

partial class Tide : Window
{
    static string Base = AppDomain.CurrentDomain.BaseDirectory;
    static bool testing;
    const string ink = "#193E4B", white = "#FFFFFF", aqua = "#147E82", muted = "#486672", mist = "#F9FFFDF5", glass = "#B52A4659", paper = "#FEFFFD";
    static SolidColorBrush B(string hex)
    {
        var c = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        c.Freeze();
        return c;
    }

    static T Put<T>(Canvas c, T e, double x, double y)
        where T : UIElement
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        c.Children.Add(e);
        return e;
    }

    static TextBlock Txt(string s, double size, string color, bool bold = false, string font = "Microsoft YaHei UI")
    {
        return new TextBlock
        {
            Text = s,
            FontFamily = new FontFamily(font),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            FontSize = size,
            Foreground = B(color),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center
        };
    }

    static TextBlock Sym(string code, double n, string col)
    {
        return Txt(code, n, col, false, "Segoe MDL2 Assets");
    }

    static Border Box(double w, double h, double r, string fill, UIElement child = null)
    {
        return new Border
        {
            Width = w,
            Height = h,
            CornerRadius = new CornerRadius(r),
            Background = B(fill),
            Child = child,
            SnapsToDevicePixels = true
        };
    }

    static DropShadowEffect Shade(int radius = 16, int depth = 4, double a = .24)
    {
        return new DropShadowEffect
        {
            Color = Color.FromRgb(9, 43, 62),
            Opacity = a,
            BlurRadius = radius,
            ShadowDepth = depth,
            Direction = 270
        };
    }

    static StackPanel Row(params UIElement[] children)
    {
        var s = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var c in children)
        {
            c.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 6, 0));
            s.Children.Add(c);
        }

        return s;
    }

    static void Fade(UIElement e, double from, double to, double seconds = .26)
    {
        if (testing)
        {
            e.Opacity = to;
            return;
        }

        e.BeginAnimation(OpacityProperty, new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)));
    }

    static Border Hit(Canvas c, double x, double y, double w, double h, UIElement child, Action click, string help = null, string fill = glass, string hover = "#EB153B50", double radius = 24, bool shadow = true)
    {
        var z = Put(c, Box(w, h, radius, fill, child), x, y);
        z.Cursor = Cursors.Hand;
        z.Focusable = true;
        if (shadow)
            z.Effect = Shade(12, 3, .2);
        if (help != null)
        {
            z.ToolTip = help;
            ToolTipService.SetInitialShowDelay(z, 480);
        }

        var shift = new TranslateTransform();
        z.RenderTransform = shift;
        Action<bool> over = on =>
        {
            z.Background = B(on ? hover : fill);
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(on ? -3 : 0, TimeSpan.FromSeconds(.14)));
        };
        z.MouseEnter += (s, e) => over(true);
        z.MouseLeave += (s, e) => over(false);
        z.GotKeyboardFocus += (s, e) => over(true);
        z.LostKeyboardFocus += (s, e) => over(false);
        z.MouseLeftButtonDown += (s, e) =>
        {
            e.Handled = true;
            z.CaptureMouse();
        };
        z.MouseLeftButtonUp += (s, e) =>
        {
            if (!z.IsMouseCaptured)
                return;
            z.ReleaseMouseCapture();
            e.Handled = true;
            if (z.IsMouseOver)
                click();
        };
        z.KeyDown += (s, e) =>
        {
            if (e.Key == Key.Enter || e.Key == Key.Space)
            {
                e.Handled = true;
                click();
            }
        };
        return z;
    }

    Canvas stage = new Canvas
    {
        Width = 1600,
        Height = 900,
        ClipToBounds = true
    }, ui = new Canvas(), spark = new Canvas
    {
        IsHitTestVisible = false
    };
    Canvas body, tiles, tabs;
    Grid root = new Grid();
    Image[] back = new Image[4];
    int room = 0, scene = 0, page;
    string tab = "";
    bool calm, motion;
    TextBlock clock, date, foot;
    Border toast;
    TextBox query;
    DispatcherTimer timer = new DispatcherTimer(), dismiss = new DispatcherTimer();
    string[] rooms =
    {
        "海边书桌",
        "资料室",
        "工作室",
        "娱乐室",
        "收藏夹",
        "搜索",
        "桌面设置"
    };
    string[] signs =
    {
        "",
        "\uE8F1",
        "\uE7F8",
        "\uE7FC",
        "\uE734",
        "\uE721",
        "\uE713"
    };
    string[][] groups =
    {
        null,
        new[]
        {
            "常用",
            "最近修改"
        },
        new[]
        {
            "办公",
            "创作开发",
            "其他"
        },
        new[]
        {
            "游戏",
            "影音"
        }
    };
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();
    [STAThread]
    static void Main(string[] args)
    {
        testing = args.Contains("--check");
        SetProcessDPIAware();
        if (testing)
            DataDir = IO.Combine(Base, "check");
        try
        {
            using (var mutex = new System.Threading.Mutex(false, testing ? "TideDeskPreview" : "TideDeskCommunityMain"))
            {
                if (!mutex.WaitOne(0, false))
                {
                    foreach (var other in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
                        if (other.Id != Process.GetCurrentProcess().Id && other.MainWindowTitle == "潮汐书桌 · TideDesk" && other.MainWindowHandle != IntPtr.Zero)
                        {
                            ShowWindow(other.MainWindowHandle, 9);
                            SetForegroundWindow(other.MainWindowHandle);
                        }

                    return;
                }

                Directory.CreateDirectory(DataDir);
                var a = new Application();
                a.DispatcherUnhandledException += (s, e) =>
                {
                    File.AppendAllText(StateFile("error.log"), e.Exception.ToString() + "\n");
                    e.Handled = true;
                    if (!testing)
                        MessageBox.Show(e.Exception.Message, "TideDesk");
                };
                var main = new Tide();
                if (testing)
                {
                    main.Test();
                    return;
                }

                a.Run(main);
            }
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(StateFile("error.log"), ex.ToString());
            }
            catch (IOException)
            {
            }

            if (!testing)
                MessageBox.Show("请完整解压程序与 art 文件夹后再启动。\n" + ex.Message, "TideDesk");
            Environment.ExitCode = 1;
        }
    }

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr h);
    static BitmapImage Art(string name)
    {
        var i = new BitmapImage();
        i.BeginInit();
        i.UriSource = new Uri(IO.Combine(Base, "art", name + ".png"));
        i.CacheOption = BitmapCacheOption.OnLoad;
        i.EndInit();
        i.Freeze();
        return i;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct AppBar
    {
        public int Size;
        public IntPtr Window;
        public int Callback, Edge, X, Y, R, B;
        public IntPtr Data;
    }

    [DllImport("shell32.dll")]
    static extern UIntPtr SHAppBarMessage(int message, ref AppBar bar);
    bool fitted = true;
    void Fit(bool fit)
    {
        fitted = fit;
        var w = SystemParameters.WorkArea;
        // With auto-hide, WorkArea covers the entire monitor. Keep the shell activation edge exposed.
        if (fit && w.Height >= SystemParameters.PrimaryScreenHeight - 0.5 && w.Width >= SystemParameters.PrimaryScreenWidth - 0.5)
        {
            var bar = new AppBar();
            bar.Size = Marshal.SizeOf(bar);
            bar.Edge = 3;
            SHAppBarMessage(5, ref bar);
            if (bar.Edge == 0)
            {
                w.X += 3;
                w.Width -= 3;
            }
            else if (bar.Edge == 1)
            {
                w.Y += 3;
                w.Height -= 3;
            }
            else if (bar.Edge == 2)
                w.Width -= 3;
            else
                w.Height -= 3;
        }

        Width = fit ? w.Width : Math.Min(1280, w.Width * .87);
        Height = fit ? w.Height : Math.Min(720, w.Height * .87);
        Left = w.Left + (w.Width - Width) / 2;
        Top = w.Top + (w.Height - Height) / 2;
    }

    Tide()
    {
        Title = "潮汐书桌 · TideDesk";
        Background = B("#154E68");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = Math.Min(1280, SystemParameters.WorkArea.Width * .9);
        Height = Math.Min(720, SystemParameters.WorkArea.Height * .9);
        MouseLeftButtonDown += (sender, eventArgs) =>
        {
            if (!fitted && !eventArgs.Handled && WindowState == WindowState.Normal && eventArgs.GetPosition(this).Y < 68 && eventArgs.LeftButton == MouseButtonState.Pressed)
                DragMove();
        };
        if (!testing)
        {
            Fit(true);
            System.ComponentModel.PropertyChangedEventHandler sync = (s, e) =>
            {
                if (e.PropertyName == "WorkArea" && fitted && WindowState == WindowState.Normal)
                    Fit(true);
            };
            SystemParameters.StaticPropertyChanged += sync;
            Closed += (s, e) => SystemParameters.StaticPropertyChanged -= sync;
            StateChanged += (s, e) =>
            {
                if (fitted && WindowState == WindowState.Normal)
                    Fit(true);
            };
        }

        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        var names = new[]
        {
            "hero",
            "Library",
            "Studio",
            "Dusk"
        };
        for (int i = 0; i < 4; i++)
        {
            back[i] = new Image
            {
                Source = Art(names[i]),
                Stretch = Stretch.Fill,
                Opacity = i == 0 ? 1 : 0,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(back[i], BitmapScalingMode.HighQuality);
            root.Children.Add(back[i]);
        }

        Content = root;
        var v = new Viewbox
        {
            Stretch = Stretch.Uniform,
            Child = stage
        };
        root.Children.Add(v);
        root.SizeChanged += (s, e) =>
        {
            double k = e.NewSize.Width / e.NewSize.Height;
            v.Stretch = k > 1.55 && k < 1.99 ? Stretch.Fill : Stretch.Uniform;
            foreach (var image in back)
                image.Stretch = v.Stretch == Stretch.Fill ? Stretch.Fill : Stretch.UniformToFill;
        };
        stage.Background = Brushes.Transparent;
        Put(stage, spark, 0, 0);
        Put(stage, ui, 0, 0);
        Activated += (s, e) => Lights();
        Deactivated += (s, e) => spark.Children.Clear();
        PreviewMouseDown += (s, e) =>
        {
            if (calm)
            {
                Quiet();
                e.Handled = true;
            }
        };
        Catalog();
        motion = !File.Exists(StateFile("still"));
        PreviewKeyDown += Keys;
        AllowDrop = true;
        DragOver += (s, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (s, e) =>
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null)
                Favorite(files);
        };
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += (s, e) => Tick();
        dismiss.Interval = TimeSpan.FromSeconds(3);
        dismiss.Tick += (s, e) =>
        {
            stage.Children.Remove(toast);
            dismiss.Stop();
        };
        if (!testing)
        {
            timer.Start();
            Scan();
        }

        Go(0);
    }

    void Tick()
    {
        var now = DateTime.Now;
        if (clock != null)
        {
            clock.Text = now.ToString("HH:mm");
            if (testing)
            {
                clock.Text = "08:30";
                date.Text = "6 月 21 日    星期日";
                return;
            }

            date.Text = now.ToString("M 月 d 日    dddd", new System.Globalization.CultureInfo("zh-CN"));
        }
    }

    void Toast(string msg)
    {
        if (toast != null)
            stage.Children.Remove(toast);
        var t = Txt(msg, 18, white);
        t.Padding = new Thickness(22, 0, 22, 0);
        t.MaxWidth = 1000;
        t.Measure(new Size(1000, 80));
        toast = Put(stage, Box(t.DesiredSize.Width, 52, 26, "#F016394A", t), 800 - t.DesiredSize.Width / 2, 32);
        toast.IsHitTestVisible = false;
        dismiss.Stop();
        dismiss.Start();
    }

    void Lights()
    {
        spark.Children.Clear();
        if (!motion || testing || !IsActive && IsLoaded)
            return;
        var rng = new Random(8);
        for (int i = 0; i < 32; i++)
        {
            bool star = scene == 3;
            double x = scene == 0 ? 360 + rng.Next(1000) : 310 + rng.Next(450);
            double y = star ? 80 + rng.Next(240) : scene == 0 ? 397 + rng.Next(x > 590 && x < 1005 ? 33 : 118) : 414 + rng.Next(76);
            if (scene == 1 && x < 467 || scene == 2 && x < 545)
                continue;
            var light = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M0,-6 Q0,0 8,0 Q0,0 0,6 Q0,0 -8,0 Q0,0 0,-6 Z"),
                Fill = Brushes.White,
                Opacity = 0
            };
            Put(spark, light, x, y);
            var pulse = new DoubleAnimation(0, .94, TimeSpan.FromSeconds(.6 + rng.NextDouble() * 1.7))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(rng.NextDouble() * 5),
                AccelerationRatio = .6
            };
            light.BeginAnimation(OpacityProperty, pulse);
        }
    }

    void Go(int id)
    {
        ui.Visibility = Visibility.Visible;
        room = id;
        page = 0;
        calm = false;
        query = null;
        clock = null;
        Focus();
        int b = id <= 3 ? id : 0;
        if (scene != b)
        {
            Fade(back[scene], back[scene].Opacity, 0, .38);
            Fade(back[b], back[b].Opacity, 1, .38);
            scene = b;
        }

        Lights();
        ui.Children.Clear();
        if (id == 0)
            Home();
        else
            PanelView();
        if (motion)
            Fade(ui, 0, 1, .28);
        if (id == 5)
        {
            query.Focus();
            Keyboard.Focus(query);
        }
    }

    void WindowTools()
    {
        Hit(ui, 1458, 32, 48, 48, Sym("\uE921", 17, white), () => WindowState = WindowState.Minimized, "最小化到任务栏");
        Hit(ui, 1518, 32, 48, 48, Sym("\uE8BB", 17, white), Close, "退出潮汐书桌  Alt + F4", glass, "#DFAC574C");
    }

    void Quiet()
    {
        if (room != 0)
            return;
        calm = !calm;
        ui.Visibility = calm ? Visibility.Hidden : Visibility.Visible;
        if (!calm)
            Fade(ui, 0, 1);
    }

    void Home()
    {
        clock = Txt("", 104, white, false, "Segoe UI Light");
        clock.Width = 520;
        clock.Effect = Shade(17, 4, .42);
        Put(ui, clock, 540, 40);
        date = Txt("", 22, white, true);
        date.Width = 400;
        date.Effect = Shade(7, 2, .56);
        Put(ui, date, 600, 173);
        Tick();
        Hit(ui, 34, 32, 48, 48, Sym("\uE713", 22, white), () => Go(6), "桌面设置");
        Hit(ui, 94, 32, 48, 48, Sym("\uE734", 22, white), () => Go(4), "收藏夹");
        WindowTools();
        var search = Row(Sym("\uE721", 18, white), Txt("搜索应用和文件", 18, white), Box(66, 26, 8, "#37FFFFFF", Txt("Ctrl K", 14, white, true, "Segoe UI")));
        var sr = Hit(ui, 650, 233, 300, 52, search, () => Go(5), "搜索  Ctrl + K", "#77305C77", "#C8205065", 26);
        sr.BorderBrush = B("#78FFFFFF");
        sr.BorderThickness = new Thickness(1);
        var sea = Hit(ui, 440, 312, 720, 118, null, Quiet, "静静看海 · 空格键", "#00000000", "#00000000", 0, false);
        sea.Focusable = false;
        for (int i = 1; i <= 3; i++)
        {
            int dest = i;
            double center = 800 + (i - 2) * 447;
            var pad = new Canvas
            {
                Width = 410,
                Height = 414
            };
            var label = Row(Sym(signs[i], 24, "#147B80"), Txt(rooms[i], 23, ink, true), Sym("\uE76C", 15, "#668887"));
            var tag = Put(pad, Box(196, 58, 29, "#F9FFFCF1", label), 107, 345);
            tag.BorderBrush = B("#FFFFFDFC");
            tag.BorderThickness = new Thickness(2);
            tag.Effect = Shade(14, 5, .36);
            var hit = Hit(ui, center - 205, 462, 410, 414, pad, () => Go(dest), null, "#00000000", "#00000000", 0, false);
            hit.MouseEnter += (s, e) =>
            {
                tag.Background = B("#FFFFFF");
                tag.Effect = Shade(23, 8, .5);
            };
            hit.MouseLeave += (s, e) =>
            {
                tag.Background = B("#F9FFFCF1");
                tag.Effect = Shade(14, 5, .36);
            };
        }

        Hit(ui, 34, 813, 184, 48, Row(Sym("\uE90F", 20, white), Txt("空间与清理", 17, white, true)), Maintain, "磁盘占用、清理建议和文件整理");
        Hit(ui, 1374, 813, 134, 48, Row(Sym("\uE782", 18, white), Txt("Windows", 16, white, true)), () => WindowState = WindowState.Minimized, "收起书桌，回到 Windows");
        Hit(ui, 1518, 813, 48, 48, Sym("\uE890", 22, white), Quiet, "隐藏界面，单击画面恢复  Space");
    }

    void Keys(object sender, KeyEventArgs e)
    {
        if (calm)
        {
            Quiet();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (room == 0)
                WindowState = WindowState.Minimized;
            else
                Go(0);
        }
        else if (e.Key == Key.F11)
        {
            Fit(!fitted);
            if (room == 6)
                Go(6);
        }
        else if (e.Key == Key.F5)
        {
            Catalog();
            Scan();
            DrawItems();
            Toast("正在刷新应用和文件列表");
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key == Key.K || e.Key == Key.F))
        {
            Go(5);
        }
        else if (room == 5 && query.IsKeyboardFocusWithin && e.Key == Key.Enter)
        {
            if (shown.Count > page * 12)
                Launch(shown[page * 12]);
        }
        else if (room == 5 && query.IsKeyboardFocusWithin && e.Key != Key.PageDown && e.Key != Key.PageUp)
            return;
        else if (room == 0 && e.Key >= Key.D1 && e.Key <= Key.D3)
            Go((int)e.Key - (int)Key.D0);
        else if (room == 0 && e.Key == Key.Space && !(Keyboard.FocusedElement is Border))
            Quiet();
        else if (room > 0 && room != 6 && (e.Key == Key.PageUp || e.Key == Key.PageDown))
            Turn(e.Key == Key.PageDown ? 1 : -1);
        else
            return;
        e.Handled = true;
    }
}
