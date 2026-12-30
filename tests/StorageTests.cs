using System;
using System.IO;
using System.Linq;

class StorageTests
{
    static int passed;
    static void Check(bool ok, string n)
    {
        if (!ok)
            throw new Exception(n);
        Console.WriteLine("OK " + n);
        passed++;
    }

    static string Make(string p, string text = "demo")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(p));
        File.WriteAllText(p, text);
        return p;
    }

    static void Old(string path)
    {
        var d = DateTime.UtcNow.AddDays(-32);
        File.SetCreationTimeUtc(path, d);
        File.SetLastWriteTimeUtc(path, d);
        File.SetLastAccessTimeUtc(path, d);
    }

    static int Main()
    {
        var test = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(test);
        try
        {
            var desk = Path.Combine(test, "Desktop");
            var down = Path.Combine(test, "Downloads");
            var pics = Path.Combine(test, "Pictures");
            var local = Path.Combine(test, "Local");
            var state = Path.Combine(test, "State");
            var engine = new Storage(desk, down, pics, local, state);
            var file = Make(Path.Combine(desk, "report.docx"));
            Make(Path.Combine(desk, "App.lnk"));
            Make(Path.Combine(desk, "~$owner.docx"));
            Make(Path.Combine(desk, "folder", "inner.pdf"));
            Make(Path.Combine(desk, "script.exe"));
            var pic = Make(Path.Combine(pics, "Screenshots", "shot.png"));
            Make(Path.Combine(down, "slides.pptx"));
            var data = engine.Organize(true, false, false);
            Check(data.Count == 1 && data[0].Source == file, "top level only; skip shortcuts, executables and locks");
            var row = data[0];
            Check(!row.Selected && !engine.Apply(row) && File.Exists(file) && !Directory.Exists(state), "preview has no effects");
            Check(engine.Organize(true, true, true).Count == 3, "independent roots");
            row.Selected = true;
            Make(row.Destination, "already here");
            Check(!engine.Apply(row) && File.ReadAllText(row.Destination) == "already here", "never overwrite");
            File.Delete(row.Destination);
            Check(engine.Apply(row) && File.Exists(row.Destination) && !File.Exists(file), "archive");
            var undo = engine.Restore().Single();
            undo.Selected = true;
            Make(file, "later");
            Check(!engine.Apply(undo) && File.ReadAllText(file) == "later", "undo collision");
            File.Delete(file);
            Check(engine.Apply(undo) && File.ReadAllText(file) == "demo", "undo original");
            Check(engine.Restore().Count == 0, "repeated undo");
            var screen = engine.Organize(false, false, true).Single();
            screen.Selected = true;
            Check(screen.Source == pic && engine.Apply(screen), "screenshots");
            var changed = engine.Restore().Single();
            changed.Selected = true;
            var time = File.GetLastWriteTimeUtc(changed.Source);
            File.WriteAllText(changed.Source, "evil");
            File.SetLastWriteTimeUtc(changed.Source, time);
            Check(!engine.Apply(changed) && !File.Exists(pic), "same length changed hash");
            var r = engine.Organize(false, true, false).Single();
            r.Selected = true;
            r.Destination = Path.Combine(test, "escape.pptx");
            Check(!engine.Apply(r), "forged destination");
            var expired = Make(Path.Combine(local, "Temp", "old.tmp"));
            Old(expired);
            var fresh = Make(Path.Combine(local, "Temp", "fresh.tmp"));
            Old(Make(Path.Combine(local, "Temp", "report.pdf")));
            Old(Make(Path.Combine(local, "Temp", "inner", "data.tmp")));
            Old(Make(Path.Combine(local, "CrashDumps", "sample.dmp")));
            var items = engine.Clean();
            Check(items.Count == 2 && items.All(x => !x.Selected), "age, suffix, folder boundaries");
            var cache = items.First(x => x.Source == expired);
            cache.Selected = true;
            File.WriteAllText(expired, "changed after preview");
            Check(!engine.Apply(cache) && File.Exists(fresh), "changed cache skipped");
            var fake = engine.Organize(true, false, false).First();
            fake.Selected = true;
            fake.Cache = true;
            Check(!engine.Apply(fake) && File.Exists(file), "a document never becomes cache");
            Check(!Storage.Plain(@"\\server\share\thing.tmp"), "skip network roots");
            var drive = Path.Combine(test, "drive");
            var setup = Make(Path.Combine(drive, "DemoSetup.exe"), "123456");
            Old(setup);
            Make(Path.Combine(drive, "child", "sample.bin"), "1234");
            Make(Path.Combine(drive, "current.msi"), "12");
            var scan = new DriveScan(drive);
            var token = System.Threading.CancellationToken.None;
            scan.Scan(token);
            Check(scan.Done && scan.Error == "" && scan.Count == 3 && scan.Seen == 12, "disk totals");
            var top = scan.Contents(scan.Tree, drive, token);
            Check(top.Count == 3 && top.Sum(item => item.Bytes) == scan.Seen, "root with direct files");
            var child = top.Single(item => item.Folder != null);
            Check(scan.Contents(child.Folder, child.Path, token).Single().Bytes == 4, "folder navigation");
            Check(scan.Advice.Count == 1 && scan.Advice[0].Path == setup && File.Exists(setup), "review only old installer");
            Check(scan.Largest.Max(item => item.Bytes) == 6, "largest file");
            Directory.Move(child.Path, Path.Combine(drive, "moved"));
            bool rejected = false;
            try
            {
                scan.Contents(child.Folder, child.Path, token);
            }
            catch (IOException)
            {
                rejected = true;
            }
            Check(rejected, "stale folder rejected");
            var stopped = new DriveScan(drive);
            stopped.Scan(new System.Threading.CancellationToken(true));
            Check(stopped.Done && stopped.Error != "" && stopped.Count == 0, "scan cancellation");
            Console.WriteLine(passed + " checks passed");
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            return 1;
        }
        finally
        {
            if (Path.GetDirectoryName(test) == AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\') && Path.GetFileName(test).StartsWith("fixture-") && Storage.Plain(test))
                Directory.Delete(test, true);
        }
    }
}
