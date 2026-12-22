using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace TidyDesk.Tests;

public sealed class SettingsAndHiderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TidyDeskTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _desktop, _state, _settingsFile;

    public SettingsAndHiderTests()
    {
        Strings.SetLanguage("tr");
        _desktop = Directory.CreateDirectory(Path.Combine(_root, "Desktop")).FullName;
        _state = Path.Combine(_root, "data", "hidden.txt");
        _settingsFile = Path.Combine(_root, "data", "settings.txt");
    }

    public void Dispose()
    {
        foreach (var path in Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Hidden);
        Directory.Delete(_root, recursive: true);
    }

    private string Touch(string name)
    {
        var path = Path.Combine(_desktop, name);
        File.WriteAllText(path, "x");
        return path;
    }

    private static bool IsHidden(string path) => File.GetAttributes(path).HasFlag(FileAttributes.Hidden);

    // ------------------------------------------------------------ Settings

    [Fact]
    public void Settings_MissingFile_GivesDefaults()
    {
        var s = Settings.Load(_settingsFile);
        Assert.Equal(HideMode.All, s.HideMode);
        Assert.Empty(s.HiddenNames);
        Assert.Empty(s.SkippedCategories);
        Assert.False(s.TidyFolders);
        Assert.False(s.TidyShortcuts);
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var s = new Settings { HideMode = HideMode.Selected, TidyFolders = true, TidyShortcuts = true };
        s.HiddenNames.AddRange(new[] { "rapor.pdf", "Oyunlar", "a=b.txt" });
        s.SkippedCategories.Add("videos");
        s.Save(_settingsFile);

        var loaded = Settings.Load(_settingsFile);

        Assert.Equal(HideMode.Selected, loaded.HideMode);
        Assert.Equal(new[] { "rapor.pdf", "Oyunlar", "a=b.txt" }, loaded.HiddenNames);
        Assert.Contains("videos", loaded.SkippedCategories);
        Assert.True(loaded.TidyFolders);
        Assert.True(loaded.TidyShortcuts);
    }

    // ------------------------------------------------------------ SelectiveHider

    [Fact]
    public void Hide_HidesOnlyPickedItems_AndRestoreBringsThemBack()
    {
        var a = Touch("a.txt");
        var b = Touch("b.txt");
        var folder = Directory.CreateDirectory(Path.Combine(_desktop, "Klasör")).FullName;
        var positions = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase) { [a] = new IconPosition(40, 80) };

        var hidden = SelectiveHider.Hide(_desktop, new[] { "a.txt", "Klasör", "yok.txt" }, _state, positions);

        Assert.Equal(2, hidden.Count);
        Assert.True(IsHidden(a));
        Assert.True(IsHidden(folder));
        Assert.False(IsHidden(b));
        Assert.True(SelectiveHider.IsActive(_state));

        var restored = SelectiveHider.Restore(_state);

        Assert.False(IsHidden(a));
        Assert.False(IsHidden(folder));
        Assert.False(SelectiveHider.IsActive(_state));
        var restoredA = restored.Find(r => r.Path == a);
        Assert.Equal(40, restoredA.Position?.X);
        Assert.Equal(80, restoredA.Position?.Y);
    }

    [Fact]
    public void Restore_NeverUnhidesFilesTheUserHidThemselves()
    {
        var own = Touch("benim-gizlim.txt");
        File.SetAttributes(own, FileAttributes.Hidden);
        Touch("a.txt");

        SelectiveHider.Hide(_desktop, new[] { "benim-gizlim.txt", "a.txt" }, _state);
        SelectiveHider.Restore(_state);

        Assert.True(IsHidden(own));
    }

    [Fact]
    public void Hide_Twice_DoesNotDuplicateState()
    {
        Touch("a.txt");
        SelectiveHider.Hide(_desktop, new[] { "a.txt" }, _state);
        var second = SelectiveHider.Hide(_desktop, new[] { "a.txt" }, _state);

        Assert.Empty(second);
        Assert.Single(SelectiveHider.HiddenPaths(_state));
    }

    [Fact]
    public void Restore_SkipsItemsThatWereDeletedMeanwhile()
    {
        var a = Touch("a.txt");
        SelectiveHider.Hide(_desktop, new[] { "a.txt" }, _state);
        File.SetAttributes(a, FileAttributes.Normal);
        File.Delete(a);

        Assert.Empty(SelectiveHider.Restore(_state));
        Assert.False(SelectiveHider.IsActive(_state));
    }

    [Fact]
    public void Resolve_HandlesNamesFullPathsAndSystemIcons()
    {
        Assert.Equal(Path.Combine(_desktop, "a.txt"), SelectiveHider.Resolve(_desktop, "a.txt"));
        Assert.Equal(@"C:\Users\Public\Desktop\Chrome.lnk", SelectiveHider.Resolve(_desktop, @"C:\Users\Public\Desktop\Chrome.lnk"));
        Assert.Equal("::{645FF040-5081-101B-9F08-00AA002F954E}",
                     SelectiveHider.Resolve(_desktop, "::{645FF040-5081-101B-9F08-00AA002F954E}"));
    }

    [Fact]
    public void Hide_AcceptsFullPathsOutsideTheUserDesktop()
    {
        var other = Directory.CreateDirectory(Path.Combine(_root, "Public")).FullName;
        var shortcut = Path.Combine(other, "Oyun.lnk");
        File.WriteAllText(shortcut, "x");

        SelectiveHider.Hide(_desktop, new[] { shortcut }, _state);
        Assert.True(IsHidden(shortcut));
        SelectiveHider.Restore(_state);
        Assert.False(IsHidden(shortcut));
    }

    // ------------------------------------------------------------ Organizer + kategori ayarı

    [Fact]
    public void Tidy_SkipsDisabledCategories()
    {
        var archive = Path.Combine(_desktop, "Masaüstü Arşivi");
        Touch("foto.png");
        var video = Touch("film.mp4");

        Organizer.Tidy(_desktop, archive, Path.Combine(_root, "history"), skipCategories: new[] { "videos" });

        Assert.True(File.Exists(Path.Combine(archive, "Resimler", "foto.png")));
        Assert.True(File.Exists(video));
    }

    [Fact]
    public void Tidy_LeavesItemsHiddenBySelectiveHiderAlone()
    {
        var archive = Path.Combine(_desktop, "Masaüstü Arşivi");
        var secret = Touch("gizli.pdf");
        SelectiveHider.Hide(_desktop, new[] { "gizli.pdf" }, _state);

        Organizer.Tidy(_desktop, archive, Path.Combine(_root, "history"));

        Assert.True(File.Exists(secret));
    }
}
