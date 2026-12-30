using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Diagnostics;
using IO = System.IO.Path;

sealed class Entry
{
    public int Room;
    public string Group, Name, Path, Words;
    public bool Document;
    public Entry(int room, string group, string name, string path, string tags)
    {
        Room = room;
        Group = group;
        Name = name;
        Path = path;
        Words = (name + " " + group + " " + tags + " " + path).ToLowerInvariant();
    }

    public string Hint
    {
        get
        {
            return Path;
        }
    }
}

partial class Tide
{
    static string Folder(Environment.SpecialFolder f)
    {
        return Environment.GetFolderPath(f);
    }

    static string Local = Folder(Environment.SpecialFolder.LocalApplicationData);
    static string Desk = Folder(Environment.SpecialFolder.DesktopDirectory);
    static string Pics = Folder(Environment.SpecialFolder.MyPictures);
    static string Docs = Folder(Environment.SpecialFolder.MyDocuments);
    static string Down = Downloads();
    static string DataDir = IO.Combine(Local, "TideDeskCommunity");
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
    static string Downloads()
    {
        Guid id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        IntPtr p;
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out p) == 0)
        {
            try
            {
                return Marshal.PtrToStringUni(p);
            }
            finally
            {
                Marshal.FreeCoTaskMem(p);
            }
        }

        return IO.Combine(Folder(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    List<Entry> entries = new List<Entry>(), documents = new List<Entry>(), pins = new List<Entry>();
    static string StateFile(string name)
    {
        return IO.Combine(DataDir, name);
    }

    string[] Read(string name)
    {
        return File.Exists(StateFile(name)) ? File.ReadAllLines(StateFile(name)) : new string[0];
    }

    const string Apps = @"shell:AppsFolder\";
    static bool Packaged(string p)
    {
        return p.StartsWith(Apps, StringComparison.Ordinal) && Match(p.Substring(Apps.Length), @"^[a-zA-Z0-9._-]+![a-zA-Z0-9._-]+$");
    }

    bool Exists(string path)
    {
        return Packaged(path) || File.Exists(path) || Directory.Exists(path);
    }

    void Place(string name, string dir)
    {
        if (!String.IsNullOrEmpty(dir) && Directory.Exists(dir))
            entries.Add(new Entry(1, "常用", name, dir, "文件夹"));
    }

    static bool Match(string name, string pattern)
    {
        return System.Text.RegularExpressions.Regex.IsMatch(name, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    // Enumerate only local shortcuts. Never run a shortcut as part of discovery.
    static void Shortcuts(string root, int depth, List<string> results)
    {
        if (String.IsNullOrWhiteSpace(root) || root.StartsWith(@"\\") || results.Count >= 2000)
            return;
        try
        {
            var folder = new DirectoryInfo(root);
            if (!folder.Exists || (folder.Attributes & (FileAttributes.Offline | FileAttributes.ReparsePoint | FileAttributes.Hidden)) != 0)
                return;
            foreach (var f in folder.GetFiles())
            {
                if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                    continue;
                if (f.Extension.ToLowerInvariant() == ".lnk")
                    results.Add(f.FullName);
                if (f.Extension.ToLowerInvariant() == ".url" && f.Length < 16384 && File.ReadLines(f.FullName).Any(s => Match(s, @"^URL=steam://rungameid/\d+$")))
                    results.Add(f.FullName);
            }

            if (depth > 0)
                foreach (var d in folder.GetDirectories())
                    if (!d.Name.StartsWith("."))
                        Shortcuts(d.FullName, depth - 1, results);
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (IOException)
        {
        }
    }

    void Catalog()
    {
        if (testing)
            return;
        entries.Clear();
        Place("桌面", Desk);
        Place("下载", Down);
        Place("文档", Docs);
        Place("图片", Pics);
        Place("视频", Folder(Environment.SpecialFolder.MyVideos));
        Place("音乐", Folder(Environment.SpecialFolder.MyMusic));
        if (!String.IsNullOrEmpty(Pics))
            Place("屏幕截图", IO.Combine(Pics, "Screenshots"));
        foreach (var pair in new[]
        {
            new[]
            {
                "桌面归档",
                Desk
            },
            new[]
            {
                "下载归档",
                Down
            }
        }

        )
            if (!String.IsNullOrEmpty(pair[1]))
                Place(pair[0], IO.Combine(pair[1], Storage.Archive));
        foreach (var d in DriveInfo.GetDrives())
            if (d.DriveType == DriveType.Fixed && d.IsReady)
                Place(d.Name.Substring(0, 1) + " 盘", d.Name);
        var links = new List<string>();
        Shortcuts(Desk, 2, links);
        Shortcuts(Folder(Environment.SpecialFolder.CommonDesktopDirectory), 1, links);
        Shortcuts(Folder(Environment.SpecialFolder.Programs), 4, links);
        Shortcuts(Folder(Environment.SpecialFolder.CommonPrograms), 4, links);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in links.OrderBy(x => IO.GetFileName(x), StringComparer.CurrentCultureIgnoreCase))
        {
            var n = IO.GetFileNameWithoutExtension(p);
            if (Match(n, @"uninstall|remove |卸载|解除安装|安装程序|readme|潮汐书桌|TideDesk|^setup\b") || !seen.Add(n))
                continue;
            int id = 2;
            string group = "其他", tags = "";
            if (Match(n, "加速器|steam|wegame|游戏|xbox|竞技平台|对战平台|epic games|battle.net|riot client|ubisoft|minecraft|valorant") || p.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || Match(IO.GetFileName(IO.GetDirectoryName(p)), @"^(games?|游戏|steam)$"))
            {
                id = 3;
                group = "游戏";
                tags = "娱乐 游戏";
            }
            else if (Match(n, "音乐|视频|爱奇艺|哔哩哔哩|bilibili|抖音|spotify|netflix|vlc|影音|播客|酷狗|potplayer"))
            {
                id = 3;
                group = "影音";
                tags = "娱乐";
            }
            else if (Match(n, "chatgpt|copilot|claude|豆包|通义|元宝|deepseek|workbuddy|codebuddy|opencode|codex|gemini|cursor"))
            {
                group = "办公";
                tags = "AI";
            }
            else if (Match(n, @"word|excel|powerpoint|office|wps|onenote|notion|typora|obsidian|飞书|微信|会议|钉钉|chrome|edge|腾讯QQ|outlook|zoom|teams|firefox"))
            {
                group = "办公";
                tags = Match(n, "powerpoint") ? "PPT 演示 幻灯片" : Match(n, "word") ? "文档" : Match(n, "excel") ? "表格" : "";
            }
            else if (Match(n, "剪映|photoshop|illustrator|figma|premiere|blender|visual studio|pycharm|intellij|matlab|postman|apifox|vscode|android studio|studio code|git bash|code.exe|rider|webstorm|unity"))
                group = "创作开发";
            entries.Add(new Entry(id, group, n, p, tags));
        }

        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            var apps = shell.NameSpace("shell:AppsFolder");
            if (apps != null)
                foreach (dynamic item in apps.Items())
                {
                    string title = item.Name, id = item.Path;
                    if (string.IsNullOrWhiteSpace(title) || !Packaged(Apps + id) || !Match(title, "chatgpt|copilot|claude|豆包|通义|元宝|deepseek|workbuddy|codex|gemini|onenote|teams|outlook|spotify|xbox|网易云音乐|哔哩哔哩") || !seen.Add(title))
                        continue;
                    bool fun = Match(title, "spotify|xbox|网易云音乐|哔哩哔哩");
                    entries.Add(new Entry(fun ? 3 : 2, fun ? (Match(title, "xbox") ? "游戏" : "影音") : "办公", title, Apps + id, fun ? "娱乐" : Match(title, "onenote|teams|outlook") ? "办公" : "AI"));
                }
        }
        catch (COMException)
        {
        }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
        }

        entries = entries.OrderBy(e => e.Words.Contains(" ai ") ? 0 : Match(e.Name, "^Word$|^Excel$|^PowerPoint$|^WPS|^Steam$|^WeGame$|加速器") ? 1 : 2).ToList();
        pins.Clear();
        foreach (var p in Read("stars.txt"))
            if (!String.IsNullOrWhiteSpace(p) && (Packaged(p) || IO.IsPathRooted(p)))
                pins.Add(Find(p));
    }

    Entry Find(string p)
    {
        return entries.FirstOrDefault(e => e.Path == p) ?? new Entry(4, "收藏", Packaged(p) ? "应用" : Directory.Exists(p) ? IO.GetFileName(p.TrimEnd('\\')) : IO.GetFileNameWithoutExtension(p), p, "");
    }

    bool Pinned(Entry e)
    {
        return pins.Any(i => i.Path == e.Path);
    }

    void SavePins()
    {
        File.WriteAllLines(StateFile("stars.txt"), pins.Select(e => e.Path));
    }

    void Pin(Entry e)
    {
        bool remove = Pinned(e);
        if (remove)
            pins.RemoveAll(i => i.Path == e.Path);
        else
            pins.Insert(0, e);
        SavePins();
        DrawItems();
        Toast(remove ? "已取消收藏" : "已放入收藏夹");
    }

    static HashSet<string> formats = new HashSet<string>(".pdf .doc .docx .xls .xlsx .ppt .pptx .txt .md .csv .jpg .jpeg .png .mp4 .zip .rar .7z .wav .mp3 .mov .html .xmind .wps".Split(' '));
    static void Walk(string path, int level, List<FileInfo> found)
    {
        try
        {
            var di = new DirectoryInfo(path);
            if (found.Count >= 25000 || !di.Exists || (di.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.Hidden | FileAttributes.System)) != 0)
                return;
            foreach (FileInfo f in di.EnumerateFiles())
            {
                if (found.Count >= 25000)
                    return;
                if (f.Name.StartsWith("~") || (f.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.System | FileAttributes.Hidden)) != 0)
                    continue;
                if (formats.Contains(f.Extension.ToLowerInvariant()))
                    found.Add(f);
            }

            if (level < 1)
                return;
            foreach (var d in di.EnumerateDirectories())
                if (!d.Name.StartsWith(".") && !d.Name.StartsWith("_") && !new[]
                {
                    "node_modules",
                    "dist",
                    "build",
                    "venv",
                    "target",
                    "微信文件",
                    "xwechat_files",
                    "Tencent Files",
                    "WeChat Files",
                    "WPSDrive",
                    "BaiduSyncdisk"
                }.Contains(d.Name))
                    Walk(d.FullName, level - 1, found);
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (IOException)
        {
        }
    }

    List<Entry> Index()
    {
        List<FileInfo> f = new List<FileInfo>();
        foreach (var dir in new[]
        {
            Desk,
            Down,
            Docs,
            Pics
        }.Where(d => !String.IsNullOrEmpty(d) && !d.StartsWith(@"\\")).Distinct(StringComparer.OrdinalIgnoreCase))
            Walk(dir, 4, f);
        return f.OrderByDescending(i => i.LastWriteTimeUtc).GroupBy(i => i.FullName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).Select(i => new Entry(1, "最近修改", Uri.UnescapeDataString(i.Name), i.FullName, i.Extension.StartsWith(".ppt") ? "演示 幻灯片 ppt" : i.Extension.StartsWith(".doc") ? "word 文档" : i.Extension.StartsWith(".xls") ? "excel 表格" : "") { Document = true }).ToList();
    }

    bool scanning;
    void Scan()
    {
        if (scanning)
            return;
        scanning = true;
        Task.Run(() => Index()).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
        {
            scanning = false;
            if (t.Status == TaskStatus.RanToCompletion)
                documents = t.Result;
            if (room == 5 || tab == "最近修改")
                DrawItems();
        })));
    }

    void Launch(Entry e)
    {
        try
        {
            if (!Exists(e.Path))
            {
                Toast("找不到该项目，请检查原位置");
                return;
            }

            if (testing)
            {
                Console.WriteLine("target OK " + e.Name);
                return;
            }

            var info = Packaged(e.Path) ? new ProcessStartInfo(IO.Combine(Folder(Environment.SpecialFolder.Windows), "explorer.exe"), e.Path) : new ProcessStartInfo(e.Path);
            info.UseShellExecute = true;
            if (File.Exists(e.Path))
                info.WorkingDirectory = IO.GetDirectoryName(e.Path);
            WindowState = WindowState.Minimized;
            Process.Start(info);
        }
        catch (Exception ex)
        {
            WindowState = WindowState.Normal;
            Activate();
            Toast("未能打开  " + e.Name + "  ·  " + ex.Message);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileMeta
    {
        public IntPtr h;
        public int n;
        public uint attr;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string type;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attr, ref FileMeta data, uint size, uint flags);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr h);
    Dictionary<string, ImageSource> logos = new Dictionary<string, ImageSource>();
    ImageSource Logo(Entry e)
    {
        if (Packaged(e.Path) || Directory.Exists(e.Path))
            return null;
        string key = e.Document ? IO.GetExtension(e.Path) : e.Path;
        if (logos.ContainsKey(key))
            return logos[key];
        var data = new FileMeta();
        try
        {
            if (e.Path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string source = e.Path;
            if (source.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                string exe = shell.CreateShortcut(source).TargetPath;
                if (!String.IsNullOrEmpty(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(exe))
                    source = exe;
            }

            SHGetFileInfo(source, 0, ref data, (uint)Marshal.SizeOf(data), 0x100);
            if (data.h != IntPtr.Zero)
            {
                var img = Imaging.CreateBitmapSourceFromHIcon(data.h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                img.Freeze();
                return logos[key] = img;
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            if (data.h != IntPtr.Zero)
                DestroyIcon(data.h);
        }

        return null;
    }
}
