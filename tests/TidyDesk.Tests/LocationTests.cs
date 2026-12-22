using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using Xunit;

namespace TidyDesk.Tests;

public sealed class LocationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TidyDeskTests-" + Guid.NewGuid().ToString("N"));

    public LocationTests()
    {
        Strings.SetLanguage("tr");
        Directory.CreateDirectory(_root);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Dir(params string[] parts) => Directory.CreateDirectory(Path.Combine(new[] { _root }.Concat(parts).ToArray())).FullName;

    private string Touch(string dir, string name, DateTime? when = null)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, name);
        if (when is DateTime t)
        {
            File.SetCreationTime(path, t);
            File.SetLastWriteTime(path, t);
        }
        return path;
    }

    // ------------------------------------------------------------------ ayarlar

    [Fact]
    public void Settings_RoundTripsFoldersSchedulesAndNotify()
    {
        var file = Path.Combine(_root, "settings.txt");
        var s = new Settings { AutoNotify = false };
        s.Folders.Add(new CustomFolder { Id = "f1a2b3c4d", Path = @"D:\Okul|ödevler" }); // yol '|' içeremez ama ad kısmı ayrıştırılmalı
        s.Schedules["downloads"] = new Schedule { Mode = ScheduleMode.EveryDays, Days = 3, Time = new TimeSpan(9, 5, 0), MinAgeDays = 0 };
        s.Schedules["desktop"] = new Schedule { Mode = ScheduleMode.AtLogon, MinAgeDays = 7 };
        s.Schedules["f1a2b3c4d"] = new Schedule(); // kapalı: kaydedilmez
        s.Save(file);

        var loaded = Settings.Load(file);

        Assert.False(loaded.AutoNotify);
        Assert.Equal(@"D:\Okul|ödevler", loaded.Folders.Single().Path);
        var dl = loaded.ScheduleFor("downloads");
        Assert.Equal((ScheduleMode.EveryDays, 3, new TimeSpan(9, 5, 0), 0), (dl.Mode, dl.Days, dl.Time, dl.MinAgeDays));
        Assert.Equal(ScheduleMode.AtLogon, loaded.ScheduleFor("desktop").Mode);
        Assert.Equal(7, loaded.ScheduleFor("desktop").MinAgeDays);
        Assert.False(loaded.ScheduleFor("f1a2b3c4d").IsOn);
        Assert.False(loaded.Schedules.ContainsKey("f1a2b3c4d"));
    }

    [Theory]
    [InlineData("18:00", true, 18, 0)]
    [InlineData("9:5", true, 9, 5)]
    [InlineData("0930", true, 9, 30)]
    [InlineData("18.30", true, 18, 30)]
    [InlineData("24:00", false, 0, 0)]
    [InlineData("akşam", false, 0, 0)]
    public void Schedule_ParsesTimes(string text, bool ok, int h, int m)
    {
        Assert.Equal(ok, Schedule.TryParseTime(text, out var t));
        if (ok) Assert.Equal(new TimeSpan(h, m, 0), t);
    }

    [Fact]
    public void Schedule_ClampsBadValues()
    {
        var parsed = Schedule.Parse("downloads|days|99|25:00|-4").Value.Schedule;
        Assert.Equal(Schedule.MaxDays, parsed.Days);
        Assert.Equal(new TimeSpan(18, 0, 0), parsed.Time); // geçersiz saat: varsayılan kalır
        Assert.Equal(0, parsed.MinAgeDays);
    }

    [Fact]
    public void Location_All_HasDesktopDownloadsAndCustom_WithSeparateHistories()
    {
        var settings = new Settings();
        settings.Folders.Add(new CustomFolder { Id = "f00000001", Path = Dir("Okul") });
        var all = Location.All(settings, Dir("Desktop"), Path.Combine(_root, "Desktop", "Arşiv"), Dir("Downloads"), Path.Combine(_root, "h"));

        Assert.Equal(new[] { "desktop", "downloads", "f00000001" }, all.Select(l => l.Id));
        Assert.Equal(3, all.Select(l => l.HistoryDir).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(Path.Combine(_root, "h"), all[0].HistoryDir); // eski sürümlerle uyum
        Assert.Equal("Okul", all[2].DisplayName);
        Assert.Equal(all[2].Path, all[2].Archive); // kendi içine toplanır
    }

    // ------------------------------------------------------------------ klasör güvenliği

    private (FolderVerdict, string) Check(string path, params string[] existing) =>
        FolderSafety.Check(path, existing, new[] { (Dir("Windows"), true), (Dir("Users"), false), (Dir("Users", "ad"), false),
                                                   (Dir("Users", "ad", "AppData"), true) });

    [Fact]
    public void Safety_AllowsNormalFolders_InsideUserProfile()
    {
        Assert.Equal(FolderVerdict.Ok, Check(Dir("Users", "ad", "Belgeler")).Item1);
        Assert.Equal(FolderVerdict.Ok, Check(Dir("D", "Okul")).Item1);
    }

    [Fact]
    public void Safety_BlocksSystemFolders_DriveRoots_OverlapsAndDuplicates()
    {
        Assert.Equal(FolderVerdict.Blocked, Check(Dir("Windows")).Item1);
        Assert.Equal(FolderVerdict.Blocked, Check(Dir("Windows", "System32")).Item1);
        Assert.Equal(FolderVerdict.Blocked, Check(Dir("Users")).Item1);
        Assert.Equal(FolderVerdict.Blocked, Check(Dir("Users", "ad")).Item1);
        Assert.Equal(FolderVerdict.Blocked, Check(Dir("Users", "ad", "AppData", "Local")).Item1);
        Assert.Equal(FolderVerdict.Blocked, Check(Path.GetPathRoot(_root)).Item1);
        Assert.Equal(FolderVerdict.Blocked, Check(Path.Combine(_root, "yok")).Item1);

        var desktop = Dir("OneDrive", "Masaüstü");
        Assert.Equal(FolderVerdict.Blocked, Check(desktop, desktop).Item1);                 // zaten var
        Assert.Equal(FolderVerdict.Blocked, Check(Dir("OneDrive"), desktop).Item1);         // masaüstünü içeriyor
        Assert.Equal(FolderVerdict.Blocked, Check(Dir("OneDrive", "Masaüstü", "Proje"), desktop).Item1); // masaüstünün içinde
        Assert.Equal(FolderVerdict.Ok, Check(Dir("OneDrive", "Belgeler"), desktop).Item1);
    }

    [Theory]
    [InlineData(".git", true)]
    [InlineData("package.json", false)]
    [InlineData("Oyun.sln", false)]
    public void Safety_WarnsForProjects(string marker, bool isDir)
    {
        var dir = Dir("proje");
        if (isDir) Directory.CreateDirectory(Path.Combine(dir, marker)); else Touch(dir, marker);
        var (verdict, reason) = Check(dir);
        Assert.Equal(FolderVerdict.Warn, verdict);
        Assert.Equal(Strings.FolderLooksLikeProject, reason);
    }

    [Fact]
    public void Safety_WarnsForInstalledPrograms()
    {
        var dir = Dir("Program");
        Touch(dir, "app.exe"); Touch(dir, "lib.dll");
        Assert.Equal((FolderVerdict.Warn, Strings.FolderLooksLikeProgram), Check(dir));
    }

    // ------------------------------------------------------------------ yaş sınırı ve partiler

    [Fact]
    public void Tidy_ChangedBefore_LeavesRecentFiles()
    {
        var dir = Dir("Okul");
        Touch(dir, "eski.pdf", DateTime.Now.AddDays(-10));
        Touch(dir, "yeni.pdf", DateTime.Now.AddHours(-1));
        Touch(dir, "dun-indi.pdf", DateTime.Now.AddDays(-10));
        File.SetCreationTime(Path.Combine(dir, "dun-indi.pdf"), DateTime.Now.AddDays(-1)); // eski tarihli ama dün indi

        var result = Organizer.Tidy(dir, dir, Path.Combine(_root, "h"), changedBefore: DateTime.Now.AddDays(-3));

        Assert.Equal(new[] { "eski.pdf" }, result.Moved.Select(m => Path.GetFileName(m.Source)));
        Assert.True(File.Exists(Path.Combine(dir, "yeni.pdf")));
        Assert.True(File.Exists(Path.Combine(dir, "dun-indi.pdf")));
    }

    [Fact]
    public void Sessions_CarryBatch_AndStampsAreReadable()
    {
        var a = Dir("A"); var b = Dir("B");
        Touch(a, "1.png"); Touch(b, "2.png");
        var ha = Path.Combine(_root, "ha"); var hb = Path.Combine(_root, "hb");
        Organizer.Tidy(a, a, ha, batch: "parti1");
        Organizer.Tidy(b, b, hb, batch: "parti1");

        Assert.Equal("parti1", Organizer.LatestSessionStamp(ha).Value.Batch);
        Assert.Equal("parti1", Organizer.LatestSessionStamp(hb).Value.Batch);
        Assert.Equal(1, Organizer.LatestSessionInfo(ha).Value.Count); // #batch satırı öğe sayılmaz
        Assert.InRange(Organizer.LatestSessionStamp(ha).Value.When, DateTime.Now.AddMinutes(-1), DateTime.Now.AddSeconds(1));

        Organizer.UndoLast(ha, a);
        Assert.Null(Organizer.LatestSessionStamp(ha));
        Assert.True(File.Exists(Path.Combine(a, "1.png")));
    }

    // ------------------------------------------------------------------ zamanlayıcı ve kayıt

    [Theory]
    [InlineData(ScheduleMode.EveryDays, 3)]
    [InlineData(ScheduleMode.AtLogon, 1)]
    public void Scheduler_BuildsValidTaskXml(ScheduleMode mode, int days)
    {
        var schedule = new Schedule { Mode = mode, Days = days, Time = new TimeSpan(18, 30, 0) };
        var xml = AutoScheduler.BuildXml(schedule, @"C:\Program Files\Tidy & Desk\TidyDesk.exe", "f1a2b3c4d", new DateTime(2026, 12, 19));

        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal(@"""C:\Program Files\Tidy & Desk\TidyDesk.exe""", doc.Descendants(ns + "Command").Single().Value);
        Assert.Equal("auto f1a2b3c4d", doc.Descendants(ns + "Arguments").Single().Value);
        Assert.Equal("true", doc.Descendants(ns + "StartWhenAvailable").Single().Value);
        Assert.Equal("InteractiveToken", doc.Descendants(ns + "LogonType").Single().Value);
        if (mode == ScheduleMode.EveryDays)
        {
            Assert.Equal("2026-12-19T18:30:00", doc.Descendants(ns + "StartBoundary").Single().Value);
            Assert.Equal("3", doc.Descendants(ns + "DaysInterval").Single().Value);
        }
        else
        {
            Assert.Single(doc.Descendants(ns + "LogonTrigger"));
        }
    }

    [Fact]
    public void AutoLog_KeepsLastEntryPerLocation()
    {
        AutoLog.Write(_root, "downloads", 3, 0, null);
        AutoLog.Write(_root, "desktop", 1, 0, null);
        AutoLog.Write(_root, "downloads", 0, 2, "kilitli | dosya\nsatır");

        var last = AutoLog.Last(_root, "downloads");
        Assert.Equal((0, 2), (last.Moved, last.Failed));
        Assert.Equal("kilitli / dosya satır", last.Error);
        Assert.Equal(1, AutoLog.Last(_root, "desktop").Moved);
        Assert.Null(AutoLog.Last(_root, "f00000001"));
    }
}
