using System;
using System.IO;
using System.Linq;
using Xunit;

namespace TidyDesk.Tests;

/// <summary>İndirilenler kendi içine toplanır: kaynak klasör ile arşiv aynıdır.</summary>
public sealed class DownloadsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TidyDeskTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _downloads, _history, _desktopArchive;

    public DownloadsTests()
    {
        Strings.SetLanguage("tr");
        _downloads = Directory.CreateDirectory(Path.Combine(_root, "Downloads")).FullName;
        _history = Path.Combine(_root, "history");
        _desktopArchive = Path.Combine(_root, "Desktop", "Masaüstü Arşivi");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(string name, string text = "x")
    {
        var path = Path.Combine(_downloads, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
        return path;
    }

    private string In(string category, string name) => Path.Combine(_downloads, category, name);

    [Fact]
    public void Tidy_SortsIntoTypeFoldersInsideDownloads()
    {
        Touch("foto.png"); Touch("fatura.pdf"); Touch("kurulum.exe");

        var result = Organizer.Tidy(_downloads, _downloads, _history);

        Assert.Equal(3, result.Moved.Count);
        Assert.True(File.Exists(In("Resimler", "foto.png")));
        Assert.True(File.Exists(In("Belgeler", "fatura.pdf")));
        Assert.True(File.Exists(In("Kurulum Dosyaları", "kurulum.exe")));
    }

    [Fact]
    public void Tidy_NeverTouchesFilesStillDownloading()
    {
        var chrome = Touch("film.mp4.crdownload");
        var firefox = Touch("oyun.zip.part");
        var edgeTemp = Touch("abc.tmp");

        var result = Organizer.Tidy(_downloads, _downloads, _history);

        Assert.Empty(result.Moved);
        Assert.True(File.Exists(chrome));
        Assert.True(File.Exists(firefox));
        Assert.True(File.Exists(edgeTemp));
    }

    [Fact]
    public void Tidy_WithFolders_NeverMovesItsOwnTypeFolders_InEitherLanguage()
    {
        Touch(Path.Combine("Resimler", "eski.png"));
        Touch(Path.Combine("Images", "old.png")); // dil İngilizceyken oluşmuş klasör
        Touch(Path.Combine("proje-v2", "readme.txt")); // açılmış bir zip klasörü

        var result = Organizer.Tidy(_downloads, _downloads, _history, includeFolders: true);

        Assert.Single(result.Moved);
        Assert.True(Directory.Exists(In("Klasörler", "proje-v2")));
        Assert.True(File.Exists(In("Resimler", "eski.png")));
        Assert.True(File.Exists(Path.Combine(_downloads, "Images", "old.png")));
    }

    [Fact]
    public void Tidy_Twice_DoesNotNestTypeFolders()
    {
        Touch("a.png");
        Organizer.Tidy(_downloads, _downloads, _history, includeFolders: true);
        Touch("b.png");
        Organizer.Tidy(_downloads, _downloads, _history, includeFolders: true);

        Assert.True(File.Exists(In("Resimler", "a.png")));
        Assert.True(File.Exists(In("Resimler", "b.png")));
        Assert.False(Directory.Exists(Path.Combine(_downloads, "Klasörler", "Resimler")));
    }

    [Fact]
    public void Undo_PutsFilesBack_RemovesEmptyTypeFolders_KeepsDownloadsItself()
    {
        var a = Touch("a.png", "A");
        var b = Touch("b.pdf", "B");
        Organizer.Tidy(_downloads, _downloads, _history);

        var result = Organizer.UndoLast(_history, _desktopArchive);

        Assert.Equal(2, result.Moved.Count);
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Equal("B", File.ReadAllText(b));
        Assert.False(Directory.Exists(Path.Combine(_downloads, "Resimler")));
        Assert.False(Directory.Exists(Path.Combine(_downloads, "Belgeler")));
        Assert.True(Directory.Exists(_downloads));
    }

    [Fact]
    public void Undo_KeepsTypeFolderThatStillHasOtherFiles()
    {
        Touch(Path.Combine("Resimler", "zaten-vardi.png"));
        var a = Touch("a.png");
        Organizer.Tidy(_downloads, _downloads, _history);

        Organizer.UndoLast(_history, _desktopArchive);

        Assert.True(File.Exists(a));
        Assert.True(File.Exists(In("Resimler", "zaten-vardi.png")));
    }

    [Fact]
    public void Undo_EmptyDownloads_IsNeverDeleted()
    {
        // Yalnızca bir klasör taşınıp geri alınınca İndirilenler bir an boş kalır; yine de silinmemeli.
        Directory.CreateDirectory(Path.Combine(_downloads, "proje"));
        Organizer.Tidy(_downloads, _downloads, _history, includeFolders: true);
        Organizer.UndoLast(_history, _downloads); // en kötü durum: arşiv olarak İndirilenler'in kendisi verilse bile

        Assert.True(Directory.Exists(_downloads));
        Assert.True(Directory.Exists(Path.Combine(_downloads, "proje")));
    }

    [Fact]
    public void LatestSessionInfo_ReportsTimeAndCount_AndNullWhenNothingToUndo()
    {
        Assert.Null(Organizer.LatestSessionInfo(_history));
        Touch("a.png"); Touch("b.pdf");
        var before = DateTime.Now.AddSeconds(-1);
        Organizer.Tidy(_downloads, _downloads, _history);

        var info = Organizer.LatestSessionInfo(_history);

        Assert.NotNull(info);
        Assert.Equal(2, info.Value.Count);
        Assert.InRange(info.Value.When, before, DateTime.Now.AddSeconds(1));
        Organizer.UndoLast(_history, _downloads);
        Assert.Null(Organizer.LatestSessionInfo(_history));
    }

    [Fact]
    public void SeparateHistories_UndoDesktop_LeavesDownloadsTidyAlone()
    {
        var desktop = Directory.CreateDirectory(Path.Combine(_root, "Desktop")).FullName;
        var desktopHistory = Path.Combine(_root, "history-desktop");
        var onDesktop = Path.Combine(desktop, "masaustu.png");
        File.WriteAllText(onDesktop, "D");
        Organizer.Tidy(desktop, _desktopArchive, desktopHistory);
        Touch("indirilen.png");
        Organizer.Tidy(_downloads, _downloads, _history); // daha yeni olan İndirilenler toplaması

        Organizer.UndoLast(desktopHistory, _desktopArchive);

        Assert.True(File.Exists(onDesktop));                         // masaüstü geri alındı
        Assert.True(File.Exists(In("Resimler", "indirilen.png")));   // İndirilenler toplaması yerinde
        Assert.False(Directory.Exists(_desktopArchive));             // boşalan arşiv kaldırıldı
        Assert.NotNull(Organizer.LatestSessionInfo(_history));
    }

    [Fact]
    public void Undo_NeverDeletesTheSourceFolder_EvenWhenItEndsUpEmpty()
    {
        // Dosya geri alınamazsa (ör. bu arada silindi) İndirilenler boş kalabilir; yine de silinmemeli.
        var a = Touch("a.png");
        Organizer.Tidy(_downloads, _downloads, _history);
        File.Delete(In("Resimler", "a.png"));

        Organizer.UndoLast(_history, _downloads);

        Assert.False(File.Exists(a));
        Assert.True(Directory.Exists(_downloads));
    }

    [Fact]
    public void Undo_UndoesOnlyTheLatestSession_DesktopAndDownloadsAreSeparate()
    {
        var desktop = Directory.CreateDirectory(Path.Combine(_root, "Desktop")).FullName;
        var onDesktop = Path.Combine(desktop, "masaustu.png");
        File.WriteAllText(onDesktop, "D");
        Organizer.Tidy(desktop, _desktopArchive, _history);
        System.Threading.Thread.Sleep(5);
        var inDownloads = Touch("indirilen.png");
        Organizer.Tidy(_downloads, _downloads, _history);

        Organizer.UndoLast(_history, _desktopArchive);

        Assert.True(File.Exists(inDownloads));                       // son toplama geri alındı
        Assert.False(File.Exists(onDesktop));                         // önceki toplama yerinde
        Assert.True(File.Exists(Path.Combine(_desktopArchive, "Resimler", "masaustu.png")));
    }
}
