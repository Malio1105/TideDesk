using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

internal sealed class FolderSize
{
    internal string Name;
    internal long Bytes, Files;
    internal int Skipped;
    internal List<FolderSize> Children;
    internal void Add(FolderSize f)
    {
        if (Children == null)
            Children = new List<FolderSize>();
        Children.Add(f);
        Bytes += f.Bytes;
        Files += f.Files;
        Skipped += f.Skipped;
    }
}

internal sealed class SpaceRow
{
    internal FolderSize Folder;
    internal bool Cache { get; set; }
    internal bool Bin { get; set; }
    internal bool Apps { get; set; }
    public string Path { get; set; }
    public string Name { get; set; }
    public string Detail { get; set; }
    public string Kind { get; set; }
    public long Bytes { get; set; }

    public string Size
    {
        get
        {
            return Storage.Size(Bytes);
        }
    }

    public double Share { get; set; }

    public string Ratio
    {
        get
        {
            return Share > 0 && Share < .1 ? "<0.1%" : Share.ToString("0.#") + "%";
        }
    }

    public string Hint
    {
        get
        {
            return Path + "\n" + Detail;
        }
    }
}

internal sealed class DriveScan
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Data
    {
        public uint Attr, Cl, Ch, Al, Ah, Wl, Wh, Hi, Lo, Flag, Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string Short;
        public long Size
        {
            get
            {
                return ((long)Hi << 32) + Lo;
            }
        }

        public long Modified
        {
            get
            {
                return ((long)Wh << 32) + Wl;
            }
        }

        public bool Dir
        {
            get
            {
                return (Attr & 16) != 0;
            }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr FindFirstFileExW(string path, int level, out Data data, int search, IntPtr filter, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool FindNextFileW(IntPtr handle, out Data data);
    [DllImport("kernel32.dll")]
    static extern bool FindClose(IntPtr h);
    static readonly IntPtr Bad = new IntPtr(-1);
    static bool Read(string path, CancellationToken token, Action<Data> add)
    {
        token.ThrowIfCancellationRequested();
        Data d;
        string pattern = @"\\?\" + path.TrimEnd('\\') + @"\*";
        var h = FindFirstFileExW(pattern, 1, out d, 0, IntPtr.Zero, 0);
        if (h == Bad)
            return Marshal.GetLastWin32Error() == 2;
        try
        {
            do
            {
                token.ThrowIfCancellationRequested();
                if (d.Name != "." && d.Name != "..")
                    add(d);
            }
            while (FindNextFileW(h, out d));
            return Marshal.GetLastWin32Error() == 18;
        }
        finally
        {
            FindClose(h);
        }
    }

    internal readonly string Root;
    readonly string[] personal;
    internal readonly FolderSize Tree = new FolderSize();
    internal readonly List<SpaceRow> Largest = new List<SpaceRow>(), Advice = new List<SpaceRow>(), TopFiles = new List<SpaceRow>();
    internal long Seen, Count;
    internal int Skipped;
    internal volatile bool Done;
    internal volatile string Current = "", Error = "", Stamp = "";
    internal volatile int Revision;
    long limit, reviewLimit;
    readonly long cut = DateTime.UtcNow.AddDays(-14).ToFileTimeUtc();
    internal DriveScan(string root, params string[] userDirs)
    {
        Root = root;
        Tree.Name = root;
        personal = userDirs.Where(x => !String.IsNullOrEmpty(x)).Select(x => x.TrimEnd('\\')).ToArray();
    }

    static string Join(string path, string name)
    {
        return path.TrimEnd('\\') + @"\" + name;
    }

    static bool Same(string a, string b)
    {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    static string When(long filetime)
    {
        try
        {
            return DateTime.FromFileTimeUtc(filetime).ToLocalTime().ToString("yyyy-MM-dd");
        }
        catch
        {
            return "未知日期";
        }
    }

    static SpaceRow FileRow(string dir, Data f, string reason = null)
    {
        string p = Join(dir, f.Name);
        return new SpaceRow
        {
            Name = f.Name,
            Path = p,
            Bytes = f.Size,
            Kind = reason == null ? "文件" : "待核实",
            Detail = reason == null ? p : reason + "  ·  " + When(f.Modified)
        };
    }

    static void Keep(List<SpaceRow> items, SpaceRow item, ref long floor)
    {
        lock (items)
        {
            items.Add(item);
            if (items.Count < 300)
                return;
            items.Sort((x, y) => y.Bytes.CompareTo(x.Bytes));
            items.RemoveRange(150, items.Count - 150);
            floor = items[149].Bytes;
        }
    }

    void Review(string dir, Data d)
    {
        if (d.Size <= reviewLimit || d.Modified > cut || d.Modified <= 0)
            return;
        string name = d.Name.ToLowerInvariant();
        if (name.EndsWith(".crdownload") || name.EndsWith(".part") || name.EndsWith(".download") || name.EndsWith(".td"))
            Keep(Advice, FileRow(dir, d, "下载残片，先核对下载任务"), ref reviewLimit);
        else if (name.EndsWith(".msi") || name.EndsWith(".msix") || name.EndsWith(".exe") && (name.Contains("setup") || name.Contains("install") || name.Contains("安装")))
            Keep(Advice, FileRow(dir, d, "旧安装包，已装好且无需重装时再处理"), ref reviewLimit);
        else if (d.Size >= 104857600 && (name.EndsWith(".zip") || name.EndsWith(".rar") || name.EndsWith(".7z") || name.EndsWith(".iso")))
            Keep(Advice, FileRow(dir, d, "大型压缩包或镜像，核实是否有备份"), ref reviewLimit);
    }

    static bool Ignore(Data f)
    {
        return (f.Attr & (1024 | 4096 | 0x40000 | 0x400000)) != 0;
    }

    void Skip(FolderSize parent)
    {
        parent.Skipped++;
        Skipped++;
    }

    void Walk(string dir, FolderSize node, int depth, bool bin, CancellationToken token)
    {
        if (depth >= 180 || dir.Length > 32760)
        {
            Skip(node);
            return;
        }

        bool check = depth == 0 || personal.Any(p => Same(dir, p) || dir.StartsWith(p + @"\", StringComparison.OrdinalIgnoreCase));
        bool ok = Read(dir, token, f =>
        {
            if (Ignore(f))
            {
                Skip(node);
                return;
            }

            if (f.Dir)
            {
                var sub = new FolderSize
                {
                    Name = f.Name
                };
                string child = Join(dir, f.Name);
                if (depth < 2)
                    Current = child;
                Walk(child, sub, depth + 1, bin || Same(f.Name, "$Recycle.Bin"), token);
                if (!bin && sub.Bytes >= 1073741824L && depth <= 5)
                {
                    string label = null;
                    switch (f.Name.ToLowerInvariant())
                    {
                        case "steamapps":
                        case "wegameapps":
                        case "xboxgames":
                        case "epic games":
                            label = "游戏库，建议从对应平台迁移或卸载闲置游戏";
                            break;
                        case "npm-cache":
                        case ".npm":
                        case "pip":
                        case ".gradle":
                        case ".nuget":
                            label = "开发工具数据，先在工具中核对缓存，勿整目录删除";
                            break;
                        case "downloads":
                        case "下载":
                            label = "下载目录，查看大文件后再决定是否保留";
                            break;
                        case "program files":
                        case "program files (x86)":
                            if (depth == 0)
                                label = "已安装软件，请在系统设置中按大小排序卸载";
                            break;
                    }

                    if (label != null)
                        lock (Advice)
                            Advice.Add(new SpaceRow { Name = f.Name, Path = child, Bytes = sub.Bytes, Kind = "建议查看", Apps = depth == 0 && f.Name.StartsWith("Program Files", StringComparison.OrdinalIgnoreCase), Detail = label });
                }

                if (depth == 0)
                {
                    lock (Tree)
                    {
                        node.Add(sub);
                        Revision++;
                    }
                }
                else
                    node.Add(sub);
            }
            else
            {
                Count++;
                Seen += f.Size;
                if (depth == 0)
                {
                    lock (Tree)
                    {
                        TopFiles.Add(FileRow(dir, f));
                        node.Bytes += f.Size;
                        node.Files++;
                        Revision++;
                    }
                }
                else
                {
                    node.Bytes += f.Size;
                    node.Files++;
                }

                if (!bin && f.Size > limit)
                    Keep(Largest, FileRow(dir, f), ref limit);
                if (check && !bin)
                    Review(dir, f);
            }
        });
        if (!ok)
            Skip(node);
    }

    internal void Scan(CancellationToken token)
    {
        try
        {
            Walk(Root, Tree, 0, false, token);
        }
        catch (OperationCanceledException)
        {
            Error = "已停止，结果不完整";
        }
        catch (Exception ex)
        {
            Error = "部分目录未完成 · " + ex.Message;
        }
        finally
        {
            Stamp = DateTime.Now.ToString("HH:mm");
            Done = true;
            Revision++;
        }
    }

    static string Describe(FolderSize f)
    {
        string label = "";
        switch (f.Name.ToLowerInvariant())
        {
            case "$recycle.bin":
                label = "回收站";
                break;
            case "windows":
            case "system volume information":
            case "programdata":
                label = "系统管理，勿手删";
                break;
            case "program files":
            case "program files (x86)":
            case "windowsapps":
                label = "通过系统卸载软件";
                break;
            case "users":
                label = "用户文件和应用数据";
                break;
            case "appdata":
                label = "应用数据，勿整目录删除";
                break;
        }

        return (label == "" ? "" : label + "  ·  ") + f.Files.ToString("N0") + " 个文件" + (f.Skipped > 0 ? "  ·  跳过 " + f.Skipped + " 项" : "");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFileAttributesW(string fileName);

    // Recheck each component before reopening a folder from a cached snapshot.
    static bool StillLocal(string path)
    {
        string p = path.TrimEnd('\\');
        while (p.Length > 2)
        {
            uint attr = GetFileAttributesW(@"\\?\" + p);
            if (attr == uint.MaxValue || (attr & 16) == 0 || (attr & (1024 | 4096 | 0x40000 | 0x400000)) != 0)
                return false;
            int end = p.LastIndexOf('\\');
            if (end < 2)
                return false;
            p = p.Substring(0, end);
        }

        return true;
    }

    internal List<SpaceRow> Contents(FolderSize folder, string dir, CancellationToken token)
    {
        var result = new List<SpaceRow>();
        lock (Tree)
        {
            if (folder == Tree)
                result.AddRange(TopFiles);
            if (folder.Children != null)
                foreach (var sub in folder.Children)
                {
                    result.Add(new SpaceRow { Path = Join(dir, sub.Name), Name = sub.Name, Folder = sub, Kind = "文件夹", Bytes = sub.Bytes, Detail = Describe(sub) });
                }
        }

        if (folder != Tree && !StillLocal(dir))
            throw new IOException("目录已变更或无法安全读取，请重新扫描。");
        if (folder != Tree && !Read(dir, token, f =>
        {
            if (!f.Dir && !Ignore(f))
            {
                var row = FileRow(dir, f);
                row.Detail = "修改于 " + When(f.Modified);
                result.Add(row);
            }
        }))
            throw new IOException("无法读取当前目录，请返回上一级。");
        return result;
    }
}
