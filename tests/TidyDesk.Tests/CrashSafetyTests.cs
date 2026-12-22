using System;
using System.IO;
using System.Linq;
using Xunit;

namespace TidyDesk.Tests;

/// <summary>Kayıt dosyaları yarım kalmaz, okunamayınca "boş" sanılmaz, kaydı olmayan gizli dosya kalmaz.</summary>
public sealed class CrashSafetyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TidyDeskTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _desktop, _archive, _history;

    public CrashSafetyTests()
    {
        Strings.SetLanguage("tr");
        _desktop = Directory.CreateDirectory(Path.Combine(_root, "Desktop")).FullName;
        _archive = Path.Combine(_desktop, "Masaüstü Arşivi");
        _history = Path.Combine(_root, "history");
    }

    public void Dispose()
    {
        foreach (var f in Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(f, File.GetAttributes(f) & ~FileAttributes.Hidden);
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void SafeFile_ReplacesWithoutLeavingTempFiles()
    {
        var file = Path.Combine(_root, "settings.txt");
        SafeFile.WriteAllLines(file, new[] { "a=1" });
        SafeFile.WriteAllLines(file, new[] { "a=2", "b=3" });
        Assert.Equal(new[] { "a=2", "b=3" }, File.ReadAllLines(file));
        Assert.False(File.Exists(file + ".tmp"));
        Assert.Null(SafeFile.ReadAllLines(Path.Combine(_root, "yok.txt")));
    }

    [Fact]
    public void Settings_LockedFileIsNotMistakenForEmpty()
    {
        var file = Path.Combine(_root, "settings.txt");
        var settings = new Settings();
        settings.Rules.Add(TidyRule.Parse("on|all|fatura||Faturalar"));
        settings.Save(file);

        // Okunamayan ayar dosyası varsayılan ayar sayılırsa bir sonraki kayıt kuralları silerdi.
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Settings.Load(file));
        Assert.Single(Settings.Load(file).Rules);
    }

    [Fact]
    public void Hide_RecordIsWrittenBeforeHiding_NoUnrecordedHiddenFile()
    {
        var item = Path.Combine(_desktop, "gizli.pdf");
        File.WriteAllText(item, "x");
        var state = Path.Combine(_root, "hidden.txt");
        File.WriteAllText(state, "");

        // Kayıt yazılamıyorsa (dosya kilitli) hiçbir şey gizlenmez.
        using (new FileStream(state, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => SelectiveHider.Hide(_desktop, new[] { "gizli.pdf" }, state));
        Assert.False(File.GetAttributes(item).HasFlag(FileAttributes.Hidden));

        SelectiveHider.Hide(_desktop, new[] { "gizli.pdf" }, state);
        Assert.True(File.GetAttributes(item).HasFlag(FileAttributes.Hidden));
        Assert.Contains(item, SelectiveHider.HiddenPaths(state));

        SelectiveHider.Restore(state);
        Assert.False(File.GetAttributes(item).HasFlag(FileAttributes.Hidden));
        Assert.False(File.Exists(state));
    }

    [Fact]
    public void Hide_NeverTouchesFilesTheUserHidThemselves()
    {
        var own = Path.Combine(_desktop, "benim.txt");
        File.WriteAllText(own, "x");
        File.SetAttributes(own, FileAttributes.Hidden);
        var state = Path.Combine(_root, "hidden.txt");

        Assert.Empty(SelectiveHider.Hide(_desktop, new[] { "benim.txt" }, state));
        Assert.False(File.Exists(state));
        SelectiveHider.Restore(state);
        Assert.True(File.GetAttributes(own).HasFlag(FileAttributes.Hidden)); // kullanıcınınki gizli kalır
    }

    [Fact]
    public void Tidy_RecordsOnlyWhatReallyMoved()
    {
        File.WriteAllText(Path.Combine(_desktop, "acik.pdf"), "x");
        File.WriteAllText(Path.Combine(_desktop, "foto.jpg"), "x");
        OrganizerResult result;
        using (new FileStream(Path.Combine(_desktop, "acik.pdf"), FileMode.Open, FileAccess.Read, FileShare.None))
            result = Organizer.Tidy(_desktop, _archive, _history);

        Assert.Single(result.Moved);
        Assert.Single(result.Failed);
        Assert.Equal(1, Organizer.LatestSessionInfo(_history)?.Count);
        Assert.Single(Directory.GetFiles(_history));
        Assert.Empty(Organizer.UndoLast(_history, _archive).Failed);
        Assert.True(File.Exists(Path.Combine(_desktop, "foto.jpg")));
    }

    [Fact]
    public void Tidy_NothingMoved_LeavesNoHistory()
    {
        File.WriteAllText(Path.Combine(_desktop, "acik.pdf"), "x");
        using (new FileStream(Path.Combine(_desktop, "acik.pdf"), FileMode.Open, FileAccess.Read, FileShare.None))
            Organizer.Tidy(_desktop, _archive, _history);
        Assert.False(Organizer.CanUndo(_history));
        Assert.False(Directory.Exists(_archive));
    }

    [Fact]
    public void Undo_InterruptedTidy_FileThatWasNeverMovedIsNotAnError()
    {
        // Toplama, kaydı yazıp dosyayı taşıyamadan kesildi: dosya yerinde, arşivde yok.
        var kept = Path.Combine(_desktop, "yerinde.zip");
        File.WriteAllText(kept, "x");
        Directory.CreateDirectory(_history);
        File.WriteAllLines(Path.Combine(_history, "20260101-000000-000.tsv"),
            new[] { "#v2", kept + "\t" + Path.Combine(_archive, "Sıkıştırılmış", "yerinde.zip") + "\t\t" });

        var result = Organizer.UndoLast(_history, _archive);
        Assert.Empty(result.Failed); // "taşınamadı" diye yanlış uyarı çıkmaz
        Assert.True(File.Exists(kept));
        Assert.False(Organizer.CanUndo(_history));
    }

    private static string MissingDrive() =>
        Enumerable.Range('D', 23).Select(c => (char)c + ":\\")
                  .First(d => !DriveInfo.GetDrives().Any(x => x.Name.Equals(d, StringComparison.OrdinalIgnoreCase)));

    [Fact]
    public void Undo_DriveNotPluggedIn_RecordIsParked_OlderTidyCanStillBeUndone()
    {
        // Eski toplama: masaüstünde, geri alınabilir.
        File.WriteAllText(Path.Combine(_desktop, "eski.pdf"), "x");
        Organizer.Tidy(_desktop, _archive, _history);
        // Yeni toplama: bir kural dosyayı şu an takılı olmayan USB'ye taşımıştı.
        File.WriteAllLines(Path.Combine(_history, "29990101-000000-000.tsv"),
            new[] { "#v2", Path.Combine(_desktop, "rapor.pdf") + "\t" + MissingDrive() + @"Yedek\rapor.pdf\t\t" });

        var first = Organizer.UndoLast(_history, _archive);
        Assert.Equal(Organizer.DriveError, Assert.Single(first.Failed).Error);
        Assert.Single(Directory.GetFiles(_history, "*.usb")); // kayıt silinmedi, kenara alındı

        var second = Organizer.UndoLast(_history, _archive); // sıradaki (daha eski) toplama engellenmez
        Assert.Empty(second.Failed);
        Assert.True(File.Exists(Path.Combine(_desktop, "eski.pdf")));
        Assert.False(Organizer.CanUndo(_history));
    }

    [Fact]
    public void Undo_ParkedRecordComesBackWhenTheDriveIsPluggedIn()
    {
        var item = Path.Combine(_archive, "Belgeler", "rapor.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(item));
        File.WriteAllText(item, "x");
        Directory.CreateDirectory(_history);
        File.WriteAllLines(Path.Combine(_history, "20260101-000000-000.usb"),
            new[] { "#v2", Path.Combine(_desktop, "rapor.pdf") + "\t" + item + "\t\t" });

        Assert.True(Organizer.CanUndo(_history)); // sürücü artık takılı
        Assert.Empty(Organizer.UndoLast(_history, _archive).Failed);
        Assert.True(File.Exists(Path.Combine(_desktop, "rapor.pdf")));
    }

    [Fact]
    public void Undo_FileTheUserDeleted_IsReportedAsGone()
    {
        File.WriteAllText(Path.Combine(_desktop, "silinecek.pdf"), "x");
        Organizer.Tidy(_desktop, _archive, _history);
        File.Delete(Path.Combine(_archive, "Belgeler", "silinecek.pdf"));
        Assert.Equal(Organizer.GoneError, Assert.Single(Organizer.UndoLast(_history, _archive).Failed).Error);
    }

    [Fact]
    public void Busy_And_UndoMessages_AreTranslated()
    {
        foreach (var lang in Strings.Languages)
        {
            Strings.SetLanguage(lang);
            Assert.False(string.IsNullOrWhiteSpace(Strings.Busy));
            Assert.Contains("3", Strings.UndoGone(3));
            Assert.Contains("3", Strings.UndoDriveMissing(3));
        }
        Strings.SetLanguage("tr");
    }
}
