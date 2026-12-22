using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace TidyDesk.Tests;

public sealed class OrganizerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TidyDeskTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _desktop, _archive, _history;

    public OrganizerTests()
    {
        Strings.SetLanguage("tr");
        _desktop = Directory.CreateDirectory(Path.Combine(_root, "Desktop")).FullName;
        _archive = Path.Combine(_desktop, "Masaüstü Arşivi");
        _history = Path.Combine(_root, "history");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(string name, string text = "x")
    {
        var path = Path.Combine(_desktop, name);
        File.WriteAllText(path, text);
        return path;
    }

    private string Archived(string category, string name) => Path.Combine(_archive, category, name);

    [Fact]
    public void Tidy_GroupsByType_AndLeavesShortcutsFoldersAndSystemFiles()
    {
        Touch("foto.JPG"); Touch("rapor.pdf"); Touch("garip.xyz"); Touch("Chrome.lnk"); Touch("desktop.ini");
        var hidden = Touch("gizli.txt");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        Directory.CreateDirectory(Path.Combine(_desktop, "Projeler"));

        var result = Organizer.Tidy(_desktop, _archive, _history);

        Assert.Equal(3, result.Moved.Count);
        Assert.True(File.Exists(Archived("Resimler", "foto.JPG")));
        Assert.True(File.Exists(Archived("Belgeler", "rapor.pdf")));
        Assert.True(File.Exists(Archived("Diğer", "garip.xyz")));
        Assert.True(File.Exists(Path.Combine(_desktop, "Chrome.lnk")));
        Assert.True(File.Exists(Path.Combine(_desktop, "desktop.ini")));
        Assert.True(File.Exists(hidden));
        Assert.True(Directory.Exists(Path.Combine(_desktop, "Projeler")));
    }

    [Fact]
    public void Tidy_CanIncludeFolders()
    {
        Directory.CreateDirectory(Path.Combine(_desktop, "Projeler"));
        Organizer.Tidy(_desktop, _archive, _history, includeFolders: true);
        Assert.True(Directory.Exists(Archived("Klasörler", "Projeler")));
    }

    [Fact]
    public void Tidy_NeverOverwrites_AddsNumberSuffix()
    {
        Directory.CreateDirectory(Path.Combine(_archive, "Belgeler"));
        File.WriteAllText(Archived("Belgeler", "not.txt"), "eski");
        Touch("not.txt", "yeni");

        Organizer.Tidy(_desktop, _archive, _history);

        Assert.Equal("eski", File.ReadAllText(Archived("Belgeler", "not.txt")));
        Assert.Equal("yeni", File.ReadAllText(Archived("Belgeler", "not (2).txt")));
    }

    [Fact]
    public void Undo_RestoresFiles_IconPositions_AndRemovesEmptyArchive()
    {
        var a = Touch("a.png", "A");
        var b = Touch("b.docx", "B");
        var positions = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase)
        {
            [a] = new IconPosition(100, 200),
        };
        Organizer.Tidy(_desktop, _archive, _history, positions);
        Assert.True(Organizer.CanUndo(_history));

        var result = Organizer.UndoLast(_history, _archive);

        Assert.Equal(2, result.Moved.Count);
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Equal("B", File.ReadAllText(b));
        var restoredA = result.Moved.Find(m => m.Destination == a);
        Assert.Equal(100, restoredA.Position?.X);
        Assert.Equal(200, restoredA.Position?.Y);
        Assert.Null(result.Moved.Find(m => m.Destination == b).Position);
        Assert.False(Directory.Exists(_archive));
        Assert.False(Organizer.CanUndo(_history));
    }

    [Fact]
    public void Undo_DoesNotOverwriteNewFileWithSameName()
    {
        Touch("a.txt", "eski");
        Organizer.Tidy(_desktop, _archive, _history);
        Touch("a.txt", "yeni");

        Organizer.UndoLast(_history, _archive);

        Assert.Equal("yeni", File.ReadAllText(Path.Combine(_desktop, "a.txt")));
        Assert.Equal("eski", File.ReadAllText(Path.Combine(_desktop, "a (2).txt")));
    }

    [Fact]
    public void Undo_HandlesSeveralSessionsNewestFirst()
    {
        Touch("bir.txt");
        Organizer.Tidy(_desktop, _archive, _history);
        System.Threading.Thread.Sleep(5);
        Touch("iki.txt");
        Organizer.Tidy(_desktop, _archive, _history);

        Organizer.UndoLast(_history, _archive);
        Assert.True(File.Exists(Path.Combine(_desktop, "iki.txt")));
        Assert.False(File.Exists(Path.Combine(_desktop, "bir.txt")));

        Organizer.UndoLast(_history, _archive);
        Assert.True(File.Exists(Path.Combine(_desktop, "bir.txt")));
    }

    [Fact]
    public void EmptyDesktop_RecordsNoSession()
    {
        var result = Organizer.Tidy(_desktop, _archive, _history);
        Assert.Empty(result.Moved);
        Assert.False(Organizer.CanUndo(_history));
    }
}
