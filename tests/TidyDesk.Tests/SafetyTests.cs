using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Xunit;

namespace TidyDesk.Tests;

/// <summary>Yarım kalan geri alma ve aynı anda çalışan TidyDesk işleri.</summary>
public sealed class SafetyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TidyDeskTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _desktop, _archive, _history;

    public SafetyTests()
    {
        Strings.SetLanguage("tr");
        _desktop = Directory.CreateDirectory(Path.Combine(_root, "Desktop")).FullName;
        _archive = Path.Combine(_desktop, "Masaüstü Arşivi");
        _history = Path.Combine(_root, "history");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Undo_KeepsWhatCouldNotBeMovedBack_AndCanBeRetried()
    {
        File.WriteAllText(Path.Combine(_desktop, "acik.pdf"), "x");
        File.WriteAllText(Path.Combine(_desktop, "foto.jpg"), "x");
        Organizer.Tidy(_desktop, _archive, _history, batch: "b1");
        var archived = Path.Combine(_archive, "Belgeler", "acik.pdf");

        OrganizerResult first;
        using (new FileStream(archived, FileMode.Open, FileAccess.Read, FileShare.None)) // dosya o an açık
            first = Organizer.UndoLast(_history, _archive);

        Assert.Single(first.Moved);
        Assert.Single(first.Failed);
        Assert.True(File.Exists(Path.Combine(_desktop, "foto.jpg")));
        Assert.True(File.Exists(archived));
        Assert.True(Organizer.CanUndo(_history)); // kayıt kaybolmadı
        Assert.Equal(1, Organizer.LatestSessionInfo(_history)?.Count);
        Assert.Equal("b1", Organizer.LatestSessionStamp(_history)?.Batch); // parti bilgisi korundu

        var second = Organizer.UndoLast(_history, _archive);
        Assert.Single(second.Moved);
        Assert.Empty(second.Failed);
        Assert.True(File.Exists(Path.Combine(_desktop, "acik.pdf")));
        Assert.False(Organizer.CanUndo(_history));
        Assert.False(Directory.Exists(_archive)); // her şey geri gelince TidyDesk'in açtığı klasörler silinir
    }

    [Fact]
    public void Undo_ForgetsFilesTheUserRemoved()
    {
        File.WriteAllText(Path.Combine(_desktop, "silinecek.pdf"), "x");
        Organizer.Tidy(_desktop, _archive, _history);
        File.Delete(Path.Combine(_archive, "Belgeler", "silinecek.pdf"));

        var result = Organizer.UndoLast(_history, _archive);

        Assert.Single(result.Failed);
        Assert.False(Organizer.CanUndo(_history)); // tekrar denenecek bir şey yok
    }

    [Fact]
    public void CommandLock_AnotherProcessWaits_UntilReleased()
    {
        bool otherGotIt = true;
        using (var mine = CommandLock.Take())
        {
            Assert.True(mine.Owned);
            using (var nested = CommandLock.Take()) // aynı işlem iç içe alabilir
                Assert.True(nested.Owned);
            Assert.True(CommandLock.Held);

            var other = new Thread(() =>
            {
                using var l = CommandLock.Take(TimeSpan.FromMilliseconds(200));
                otherGotIt = l.Owned;
            });
            other.Start();
            other.Join();
        }
        Assert.False(otherGotIt);
        Assert.False(CommandLock.Held);

        var after = new Thread(() =>
        {
            using var l = CommandLock.Take(TimeSpan.FromMilliseconds(200));
            otherGotIt = l.Owned;
        });
        after.Start();
        after.Join();
        Assert.True(otherGotIt);
    }

    [Fact]
    public void CommandLock_DefersMessages_UntilWorkIsDone()
    {
        var shown = new List<string>();
        using (CommandLock.Take())
        {
            CommandLock.WhenFree(() => shown.Add("a"));
            using (CommandLock.Take())
                CommandLock.WhenFree(() => shown.Add("b"));
            Assert.Empty(shown); // iç içe kilit bırakılınca değil, iş tamamen bitince
        }
        Assert.Equal(new[] { "a", "b" }, shown);

        CommandLock.WhenFree(() => shown.Add("c")); // kilit yokken hemen
        Assert.Equal(3, shown.Count);
    }
}
