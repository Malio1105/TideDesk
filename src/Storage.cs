using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using Microsoft.VisualBasic.FileIO;
using IO = System.IO.Path;

internal sealed class PlanRow
{
    public bool Selected { get; set; }
    public string Category { get; set; }
    public string Source { get; set; }
    public string Destination { get; set; }
    public long Bytes { get; set; }

    public string Size
    {
        get
        {
            return Storage.Size(Bytes);
        }
    }

    internal long Modified, Created;
    internal string Digest;
    internal bool Cache, Undo;
}

internal sealed class Storage
{
    internal const string Archive = "TideDesk 归档";
    readonly string desktop, downloads, pictures, local, profile, journal;
    internal int Skipped;
    const FileAttributes Banned = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden | FileAttributes.Offline | FileAttributes.ReadOnly;
    static readonly Dictionary<string, string> Types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static Storage()
    {
        foreach (var rule in new[]
        {
            "文档 pdf doc docx odt rtf txt md wps",
            "演示 ppt pptx odp dps",
            "表格 xls xlsx csv ods et",
            "图片 jpg jpeg png bmp webp gif heic tif tiff",
            "音视频 wav mp3 mp4 mov mkv avi m4a flac srt",
            "压缩包 zip rar 7z gz tar bz2"
        }

        )
            foreach (var ext in rule.Split(' ').Skip(1))
                Types["." + ext] = rule.Split(' ')[0];
    }

    internal Storage(string desk, string down, string pics, string appData, string state)
    {
        desktop = desk;
        downloads = down;
        pictures = pics;
        local = appData;
        profile = state;
        journal = IO.Combine(profile, "moves.tsv");
    }

    internal static string Size(long bytes)
    {
        double n = bytes;
        int i = 0;
        while (n >= 1024 && i < 4)
        {
            n /= 1024;
            i++;
        }

        return n.ToString("0.##") + " " + new[]
        {
            "B",
            "KB",
            "MB",
            "GB",
            "TB"
        }[i];
    }

    static bool Same(string a, string b)
    {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    // Never follow a junction, a placeholder or a redirected network path.
    internal static bool Plain(string path)
    {
        if (String.IsNullOrWhiteSpace(path) || !IO.IsPathRooted(path) || path.StartsWith(@"\\") || path.Length >= 248 || !Same(IO.GetFullPath(path), path))
            return false;
        if (new DriveInfo(IO.GetPathRoot(path)).DriveType != DriveType.Fixed)
            return false;
        for (string p = path; p != null; p = IO.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                    return false;
            }
            catch (FileNotFoundException)
            {
            }
            catch (DirectoryNotFoundException)
            {
            }
        }

        return true;
    }

    static bool Eligible(FileInfo f)
    {
        return f.Exists && (f.Attributes & Banned) == 0 && !f.Name.StartsWith(".") && !f.Name.StartsWith("~") && Plain(f.FullName);
    }

    static string Hash(string p)
    {
        using (var s = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var h = SHA256.Create())
            return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "");
    }

    string Expected(string path, out string kind)
    {
        kind = null;
        string dir = IO.GetDirectoryName(path), n = IO.GetFileName(path);
        if (n.IndexOfAny(IO.GetInvalidFileNameChars()) >= 0 || n.StartsWith(".") || n.StartsWith("~") || !Types.TryGetValue(IO.GetExtension(n), out kind))
            return null;
        if (Same(dir, desktop) || Same(dir, downloads))
            return IO.Combine(dir, Archive, kind, n);
        if (!String.IsNullOrEmpty(pictures) && Same(dir, IO.Combine(pictures, "Screenshots")) && kind == "图片")
            return IO.Combine(dir, Archive, kind, n);
        return null;
    }

    internal List<PlanRow> Organize(bool desk, bool down, bool shots)
    {
        Skipped = 0;
        var result = new List<PlanRow>();
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (desk)
            dirs.Add(desktop);
        if (down)
            dirs.Add(downloads);
        if (shots && !String.IsNullOrWhiteSpace(pictures))
            dirs.Add(IO.Combine(pictures, "Screenshots"));
        foreach (var dir in dirs)
            Visit(dir, false, f =>
            {
                string kind;
                var target = Expected(f.FullName, out kind);
                if (target == null)
                    return;
                if (!Plain(target) || File.Exists(target) || Directory.Exists(target))
                {
                    Skipped++;
                    return;
                }

                result.Add(Row(f, kind, target));
            });
        return result;
    }

    static PlanRow Row(FileInfo f, string kind, string target)
    {
        return new PlanRow
        {
            Source = f.FullName,
            Destination = target,
            Category = kind,
            Bytes = f.Length,
            Modified = f.LastWriteTimeUtc.Ticks,
            Created = f.CreationTimeUtc.Ticks
        };
    }

    void Visit(string dir, bool deep, Action<FileInfo> accept)
    {
        if (String.IsNullOrWhiteSpace(dir))
            return;
        try
        {
            if (!Plain(dir))
            {
                Skipped++;
                return;
            }

            var d = new DirectoryInfo(dir);
            if (!d.Exists)
                return;
            foreach (var f in d.EnumerateFiles())
            {
                try
                {
                    if (Eligible(f))
                        accept(f);
                }
                catch (IOException)
                {
                    Skipped++;
                }
                catch (UnauthorizedAccessException)
                {
                    Skipped++;
                }
            }

            if (deep)
                foreach (var sub in d.EnumerateDirectories())
                    Visit(sub.FullName, true, accept);
        }
        catch (UnauthorizedAccessException)
        {
            Skipped++;
        }
        catch (IOException)
        {
            Skipped++;
        }
        catch (ArgumentException)
        {
            Skipped++;
        }
    }

    static readonly string[] Roots =
    {
        @"Temp",
        @"CrashDumps",
        @"npm-cache\_logs",
        @"Microsoft\vscode-cpptools\ipch"
    };
    static readonly string[] Labels =
    {
        "临时文件",
        "崩溃转储",
        "npm 日志",
        "C++ 预编译缓存"
    };
    static readonly string[] Suffixes =
    {
        ".tmp",
        ".dmp",
        ".log",
        ".ipch"
    };
    int Policy(FileInfo f)
    {
        if (string.IsNullOrEmpty(local))
            return -1;
        DateTime cut = DateTime.UtcNow.AddDays(-14);
        if (f.LastWriteTimeUtc >= cut || f.CreationTimeUtc >= cut || f.LastAccessTimeUtc >= cut)
            return -1;
        for (int i = 0; i < Roots.Length; i++)
        {
            var root = IO.Combine(local, Roots[i]);
            if (Same(f.Extension, Suffixes[i]) && (Same(f.DirectoryName, root) || (i == 3 && f.FullName.StartsWith(root + @"\", StringComparison.OrdinalIgnoreCase))))
                return i;
        }

        return -1;
    }

    internal List<PlanRow> Clean()
    {
        Skipped = 0;
        var rows = new List<PlanRow>();
        if (!String.IsNullOrEmpty(local))
            for (int i = 0; i < Roots.Length; i++)
                Visit(IO.Combine(local, Roots[i]), i == 3, f =>
                {
                    int which = Policy(f);
                    if (which < 0)
                        return;
                    var row = Row(f, Labels[which], "Windows 回收站");
                    row.Cache = true;
                    rows.Add(row);
                });
        return rows.OrderByDescending(r => r.Bytes).ToList();
    }

    // Log the intended move before renaming. An interrupted move is recoverable
    // only when the original is absent and the destination still matches.
    internal List<PlanRow> Restore()
    {
        var result = new List<PlanRow>();
        Skipped = 0;
        if (!Plain(journal) || !File.Exists(journal))
            return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadAllLines(journal).Reverse())
        {
            try
            {
                var a = line.Split('\t');
                if (a.Length != 4)
                    continue;
                string kind;
                var dest = Expected(a[0], out kind);
                if (dest == null || !Same(dest, a[1]) || !Plain(dest) || !Plain(a[0]) || !seen.Add(dest))
                    continue;
                var f = new FileInfo(dest);
                if (!Eligible(f) || File.Exists(a[0]) || Directory.Exists(a[0]) || f.LastWriteTimeUtc.Ticks.ToString() != a[2] || Hash(dest) != a[3])
                {
                    Skipped++;
                    continue;
                }

                var row = Row(f, kind, a[0]);
                row.Undo = true;
                row.Digest = a[3];
                result.Add(row);
            }
            catch (IOException)
            {
                Skipped++;
            }
            catch (UnauthorizedAccessException)
            {
                Skipped++;
            }
            catch (ArgumentException)
            {
                Skipped++;
            }
        }

        return result;
    }

    internal bool Apply(PlanRow row)
    {
        if (!row.Selected || !Plain(row.Source))
            return false;
        var f = new FileInfo(row.Source);
        if (!Eligible(f) || f.Length != row.Bytes || f.LastWriteTimeUtc.Ticks != row.Modified || f.CreationTimeUtc.Ticks != row.Created)
            return false;
        if (row.Cache)
        {
            if (Policy(f) < 0 || row.Undo)
                return false;
            using (File.Open(row.Source, FileMode.Open, FileAccess.Read, FileShare.None))
            {
            }

            FileSystem.DeleteFile(row.Source, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
            return !File.Exists(row.Source);
        }

        string kind;
        string original = row.Undo ? row.Destination : row.Source;
        string archive = row.Undo ? row.Source : row.Destination;
        if (!Same(Expected(original, out kind), archive) || !Plain(row.Destination) || File.Exists(row.Destination) || Directory.Exists(row.Destination))
            return false;
        string hash = Hash(row.Source);
        if (row.Undo)
        {
            if (hash != row.Digest)
                return false;
        }
        else
        {
            if (!Plain(journal))
                return false;
            Directory.CreateDirectory(IO.GetDirectoryName(archive));
            Directory.CreateDirectory(profile);
            File.AppendAllText(journal, String.Join("\t", original, archive, row.Modified.ToString(), hash) + Environment.NewLine, Encoding.UTF8);
        }

        f.Refresh();
        if (!Eligible(f) || !Plain(row.Destination) || f.Length != row.Bytes || f.LastWriteTimeUtc.Ticks != row.Modified || f.CreationTimeUtc.Ticks != row.Created)
            return false;
        File.Move(row.Source, row.Destination);
        return true;
    }
}
