using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace TidyDesk.Tests;

public sealed class LayoutTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TidyDeskTests-" + Guid.NewGuid().ToString("N"));
    private string Dir => Path.Combine(_root, "layouts");
    private string AutoDir => Path.Combine(_root, "layouts", "auto");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static Layout Make(string name, params (string Path, int X, int Y)[] icons)
    {
        var layout = new Layout { Name = name, ScreenWidth = 1920, ScreenHeight = 1080 };
        foreach (var (path, x, y) in icons)
            layout.Positions[path] = new IconPosition(x, y);
        return layout;
    }

    private static Dictionary<string, IconPosition> Positions(params (string Path, int X, int Y)[] icons) =>
        icons.ToDictionary(i => i.Path, i => new IconPosition(i.X, i.Y), StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------ LayoutStore

    [Fact]
    public void SaveAndLoad_RoundTrip()
    {
        var layout = Make("Öğrenci düzeni: Şık ığüç", (@"C:\Masaüstü\ödev.txt", 14, 2), ("::{645FF040-5081-101B-9F08-00AA002F954E}", 90, 102));
        layout.HiddenNames.Add("ödev.txt");
        LayoutStore.Save(Dir, layout);

        var loaded = LayoutStore.Find(Dir, layout.Id);

        Assert.Equal("Öğrenci düzeni: Şık ığüç", loaded.Name);
        Assert.True(loaded.Positions.ContainsKey(@"C:\Masaüstü\ödev.txt"));
        Assert.Equal(1920, loaded.ScreenWidth);
        Assert.Equal(1080, loaded.ScreenHeight);
        Assert.Equal(90, loaded.Positions["::{645FF040-5081-101B-9F08-00AA002F954E}"].X);
        Assert.Equal(new[] { "ödev.txt" }, loaded.HiddenNames);
        Assert.True(layout.SameArrangement(loaded));
    }

    [Fact]
    public void Find_RejectsIdsThatLookLikePaths()
    {
        Assert.Null(LayoutStore.Find(Dir, @"..\..\settings"));
        Assert.Null(LayoutStore.Find(Dir, "C:\\x"));
    }

    [Fact]
    public void Delete_RemovesLayout()
    {
        var layout = Make("Oyun", ("a", 1, 1));
        LayoutStore.Save(Dir, layout);
        LayoutStore.Delete(Dir, layout.Id);
        Assert.Empty(LayoutStore.List(Dir));
    }

    [Fact]
    public void AutoSnapshot_SkipsIdenticalAndKeepsAtMostTen()
    {
        Assert.True(LayoutStore.SaveAutoSnapshot(AutoDir, Make(null, ("a", 14, 2))));
        Assert.False(LayoutStore.SaveAutoSnapshot(AutoDir, Make(null, ("a", 14, 2)))); // aynısı yazılmaz

        for (var i = 1; i <= 15; i++)
            LayoutStore.SaveAutoSnapshot(AutoDir, Make(null, ("a", 14 + i, 2)));

        var all = LayoutStore.ListNewestFirst(AutoDir);
        Assert.Equal(LayoutStore.MaxAutoSnapshots, all.Count);
        Assert.Equal(29, all[0].Positions["a"].X); // en yeni en başta
    }

    [Fact]
    public void PickRecovery_SkipsSnapshotsIdenticalToTheCurrentMess()
    {
        var good = Make(null, ("a", 14, 2), ("b", 14, 102));
        var messy = Make(null, ("a", 500, 2), ("b", 14, 102));
        var current = Positions(("a", 500, 2), ("b", 14, 102));

        // Simgeler karıştıktan sonra TidyDesk bir kez çalıştı: karışık düzen de yedeklendi.
        var pick = LayoutStore.PickRecovery(new[] { messy, good }, current);

        Assert.Same(good, pick);
    }

    [Fact]
    public void PickRecovery_ReturnsNullWhenNothingDiffers()
    {
        var current = Positions(("a", 14, 2));
        Assert.Null(LayoutStore.PickRecovery(new[] { Make(null, ("a", 14, 2)) }, current));
    }

    [Fact]
    public void PositionsFor_ScalesToAnotherScreenSize()
    {
        var layout = Make("x", ("a", 1000, 500));
        var scaled = layout.PositionsFor(960, 540);
        Assert.Equal(500, scaled["a"].X);
        Assert.Equal(250, scaled["a"].Y);
        Assert.Equal(1000, layout.PositionsFor(1920, 1080)["a"].X); // aynı ekranda dokunulmaz
    }

    // ------------------------------------------------------------ Placement

    private static readonly IconGrid Grid = new(14, 2, 76, 100, columns: 5, rows: 4, snap: true);

    private static List<KeyValuePair<string, IconPosition>> Current(params (string Path, int X, int Y)[] icons) =>
        icons.Select(i => new KeyValuePair<string, IconPosition>(i.Path, new IconPosition(i.X, i.Y))).ToList();

    [Fact]
    public void Placement_MovesOnlyWhatIsNeeded()
    {
        var current = Current(("a", 14, 2), ("b", 14, 102));
        var changes = Placement.Plan(current, Positions(("a", 90, 2)), null, Grid);

        Assert.Single(changes);
        Assert.Equal(90, changes["a"].X);
    }

    [Fact]
    public void Placement_PushesAnIntruderToTheFirstFreeCell()
    {
        // "b" geri dönüyor ama eski karesine (14,2) sonradan "yeni" konmuş.
        var current = Current(("yeni", 14, 2), ("b", 90, 2), ("c", 14, 102));
        var changes = Placement.Plan(current, Positions(("b", 14, 2)), keep: null, Grid);

        Assert.Equal(new IconPosition(14, 2).X, changes["b"].X);
        Assert.Equal(2, changes["b"].Y);
        // İlk boş kare: 1. sütun 3. satır (14,202); "c" 2. satırda duruyor.
        Assert.Equal(14, changes["yeni"].X);
        Assert.Equal(202, changes["yeni"].Y);
        Assert.False(changes.ContainsKey("c"));
    }

    [Fact]
    public void Placement_SnapsScaledPositionsToTheGrid()
    {
        var current = Current(("a", 14, 2));
        var changes = Placement.Plan(current, Positions(("a", 170, 190)), null, Grid);

        Assert.Equal(166, changes["a"].X); // 14 + 2*76
        Assert.Equal(202, changes["a"].Y); // 2 + 2*100
    }

    [Fact]
    public void Placement_TwoWantedOnSameCell_SecondGoesToAFreeCell()
    {
        var current = Current(("a", 14, 2), ("b", 90, 2));
        var changes = Placement.Plan(current, Positions(("a", 166, 2), ("b", 166, 2)), null, Grid);

        var a = changes["a"];
        var b = changes["b"];
        Assert.False(a.X == b.X && a.Y == b.Y);
    }

    [Fact]
    public void Placement_KeepPutsOthersBackWhereTheyWere()
    {
        var current = Current(("a", 14, 2), ("drifted", 242, 2));
        var changes = Placement.Plan(current, Positions(), Positions(("drifted", 90, 2)), Grid);

        Assert.Equal(90, changes["drifted"].X);
        Assert.False(changes.ContainsKey("a"));
    }
}
