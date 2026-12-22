using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Xunit;

namespace TidyDesk.Tests;

public sealed class RuleTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TidyDeskTests-" + Guid.NewGuid().ToString("N"));
    private readonly string _desktop, _archive, _history;
    private readonly CultureInfo _culture = Thread.CurrentThread.CurrentCulture;

    public RuleTests()
    {
        Strings.SetLanguage("tr");
        Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        _desktop = Directory.CreateDirectory(Path.Combine(_root, "Desktop")).FullName;
        _archive = Path.Combine(_desktop, "Masaüstü Arşivi");
        _history = Path.Combine(_root, "history");
    }

    public void Dispose()
    {
        Thread.CurrentThread.CurrentCulture = _culture;
        Directory.Delete(_root, recursive: true);
    }

    private string Touch(string name, string dir = null)
    {
        var path = Path.Combine(dir ?? _desktop, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, name);
        return path;
    }

    private static TidyRule Rule(string words = "", string exts = "", string target = "Faturalar",
                                 params string[] locations)
    {
        var rule = new TidyRule { Target = TidyRule.CleanTarget(target) };
        rule.Locations.AddRange(locations);
        rule.NameContains.AddRange(TidyRule.ParseWords(words));
        rule.Extensions.AddRange(TidyRule.ParseExtensions(exts));
        return rule;
    }

    // ------------------------------------------------------------------ eşleştirme

    [Theory]
    [InlineData("fatura", "", "Ocak FATURA.pdf", true)]
    [InlineData("odev", "", "Ödev_3.docx", true)]            // Türkçe karakter farkı gözetilmez
    [InlineData("ödev", "", "ODEV final.docx", true)]
    [InlineData("istanbul", "", "İSTANBUL gezisi.jpg", true)] // Türkçe İ/i
    [InlineData("ISIK", "", "ışık-ayarı.txt", true)]
    [InlineData("cagri", "", "ÇAĞRI_Şubat.xlsx", true)]
    [InlineData("rapor", "", "raporlar.pdf", true)]
    [InlineData("rapor", "", "rap-or.pdf", false)]
    [InlineData("fatura, makbuz", "", "makbuz-12.png", true)] // virgül = ya da
    [InlineData("fatura", "pdf", "fatura.png", false)]        // ad + uzantı = ikisi de
    [InlineData("fatura", "pdf", "fatura.PDF", true)]
    [InlineData("", "psd, .AI", "logo.ai", true)]
    [InlineData("", "psd", "psd-notlari.txt", false)]
    public void Matches(string words, string exts, string file, bool expected) =>
        Assert.Equal(expected, Rule(words, exts).Matches(file));

    [Theory]
    [InlineData("on|both|fatura||Faturalar", 0)]      // 2.1 sürümünün "ikisinde de" kaydı
    [InlineData("on|all|fatura||Faturalar", 0)]
    [InlineData("on|desktop|fatura||Faturalar", 1)]
    [InlineData("on|downloads,f1a2b3c4d|fatura||Faturalar", 2)]
    public void Parse_ReadsOldAndNewScopes(string line, int locations)
    {
        var rule = TidyRule.Parse(line);
        Assert.Equal(locations, rule.Locations.Count);
        Assert.True(rule.AppliesTo("desktop") == (locations == 0 || rule.Locations.Contains("desktop")));
        Assert.Equal(line.Replace("|both|", "|all|"), rule.Serialize());
    }

    [Fact]
    public void Parse_Normalizes()
    {
        Assert.Equal(new[] { ".psd", ".ai", ".jpg" }, TidyRule.ParseExtensions("psd, .AI  *.jpg ,"));
        Assert.Equal(new[] { "fatura", "makbuz" }, TidyRule.ParseWords(" fatura ,makbuz, ,FATURA"));
        Assert.Equal("Faturalar", TidyRule.CleanTarget("  Fatura<>lar. "));
        Assert.Equal(@"D:\Okul\Ödevler", TidyRule.CleanTarget(@"D:\Okul\Ödevler\"));
        Assert.False(Rule(target: "").IsValid);
        Assert.False(new TidyRule { Target = "X" }.IsValid); // koşulsuz kural geçersiz
    }

    [Fact]
    public void Settings_RoundTripsRules()
    {
        var file = Path.Combine(_root, "settings.txt");
        var s = new Settings();
        s.Rules.Add(Rule("fatura, makbuz", "pdf", "Faturalar", "downloads", "f12345678"));
        var off = Rule("", "psd", @"D:\Tasarım\PSD", "desktop");
        off.Enabled = false;
        s.Rules.Add(off);
        s.Save(file);

        var loaded = Settings.Load(file);

        Assert.Equal(2, loaded.Rules.Count);
        Assert.Equal(new[] { "fatura", "makbuz" }, loaded.Rules[0].NameContains);
        Assert.Equal(new[] { "downloads", "f12345678" }, loaded.Rules[0].Locations);
        Assert.False(loaded.Rules[1].Enabled);
        Assert.Equal(@"D:\Tasarım\PSD", loaded.Rules[1].Target);
        Assert.True(loaded.Rules[1].TargetIsPath);
        Assert.Single(loaded.RulesFor("downloads"));
        Assert.Single(loaded.RulesFor("f12345678"));
        Assert.Empty(loaded.RulesFor("desktop")); // kapalı kural uygulanmaz
        Assert.Empty(loaded.RulesFor("f99999999"));
    }

    // ------------------------------------------------------------------ toplama

    [Fact]
    public void Tidy_RuleWinsOverCategory_AndRunsEvenIfCategoryIsOff()
    {
        Touch("Ocak fatura.pdf");
        Touch("rapor.pdf");

        Organizer.Tidy(_desktop, _archive, _history, skipCategories: new[] { "documents" },
                       rules: new[] { Rule("fatura") });

        Assert.True(File.Exists(Path.Combine(_archive, "Faturalar", "Ocak fatura.pdf")));
        Assert.True(File.Exists(Path.Combine(_desktop, "rapor.pdf"))); // belgeler kapalı, kurala da uymuyor
    }

    [Fact]
    public void Tidy_FirstMatchingRuleWins()
    {
        Touch("fatura.pdf");
        Organizer.Tidy(_desktop, _archive, _history,
                       rules: new[] { Rule("fatura", target: "Birinci"), Rule("", "pdf", "İkinci") });
        Assert.True(File.Exists(Path.Combine(_archive, "Birinci", "fatura.pdf")));
    }

    [Fact]
    public void Tidy_ToFullPath_AndUndoNeverDeletesUsersFolder()
    {
        var mine = Directory.CreateDirectory(Path.Combine(_root, "D", "Okul", "Ödevler")).FullName;
        var file = Touch("ödev1.docx");

        Organizer.Tidy(_desktop, _archive, _history, rules: new[] { Rule("odev", target: mine) });
        Assert.True(File.Exists(Path.Combine(mine, "ödev1.docx")));

        Organizer.UndoLast(_history, _archive);
        Assert.True(File.Exists(file));
        Assert.True(Directory.Exists(mine)); // geri alma sonrası boş kaldı ama kullanıcının klasörü: silinmez
    }

    [Fact]
    public void Undo_RemovesFoldersTidyDeskCreated_EvenNested()
    {
        Directory.CreateDirectory(Path.Combine(_root, "D"));
        var target = Path.Combine(_root, "D", "Yeni", "Alt"); // Yeni ve Alt yok
        Touch("ödev1.docx");

        Organizer.Tidy(_desktop, _archive, _history, rules: new[] { Rule("odev", target: target) });
        Organizer.UndoLast(_history, _archive);

        Assert.False(Directory.Exists(Path.Combine(_root, "D", "Yeni")));
        Assert.True(Directory.Exists(Path.Combine(_root, "D"))); // önceden vardı
    }

    [Fact]
    public void Undo_ExistingArchiveTypeFolder_IsKeptWithItsFiles()
    {
        Touch("eski.png", Path.Combine(_archive, "Resimler"));
        var a = Touch("a.png");
        Organizer.Tidy(_desktop, _archive, _history);
        Organizer.UndoLast(_history, _archive);
        Assert.True(File.Exists(a));
        Assert.True(File.Exists(Path.Combine(_archive, "Resimler", "eski.png")));
    }

    [Fact]
    public void Undo_OldSessionFormat_StillCleansUp()
    {
        // 2.0 sürümünün yazdığı oturum (#v2 satırı yok).
        var dest = Touch("a.png", Path.Combine(_archive, "Resimler"));
        var source = Path.Combine(_desktop, "a.png");
        Directory.CreateDirectory(_history);
        File.WriteAllLines(Path.Combine(_history, "20260101-120000-000.tsv"), new[] { $"{source}\t{dest}\t10\t20" });

        var result = Organizer.UndoLast(_history, _archive);

        Assert.Equal(new IconPosition(10, 20).X, result.Moved.Single().Position?.X);
        Assert.True(File.Exists(source));
        Assert.False(Directory.Exists(_archive));
    }

    [Fact]
    public void Tidy_RuleTargetFolderInsideDownloads_IsNotSweptIntoFolders()
    {
        var downloads = Directory.CreateDirectory(Path.Combine(_root, "Downloads")).FullName;
        Touch("fatura1.pdf", downloads);
        var rules = new[] { Rule("fatura") };
        Organizer.Tidy(downloads, downloads, _history, includeFolders: true, rules: rules);
        Touch("fatura2.pdf", downloads);
        Organizer.Tidy(downloads, downloads, _history, includeFolders: true, rules: rules);

        Assert.True(File.Exists(Path.Combine(downloads, "Faturalar", "fatura1.pdf")));
        Assert.True(File.Exists(Path.Combine(downloads, "Faturalar", "fatura2.pdf")));
        Assert.False(Directory.Exists(Path.Combine(downloads, "Klasörler")));
    }

    [Fact]
    public void Tidy_RuleTargetIsTheSourceItself_FileStays()
    {
        var file = Touch("fatura.pdf");
        var result = Organizer.Tidy(_desktop, _archive, _history, rules: new[] { Rule("fatura", target: _desktop) });
        Assert.Empty(result.Moved);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Tidy_Shortcuts_OnlyWhenRuleNamesLnkOrShortcutsAreOn()
    {
        Touch("oyun.lnk");
        Organizer.Tidy(_desktop, _archive, _history, rules: new[] { Rule("oyun", target: "Oyunlar") });
        Assert.True(File.Exists(Path.Combine(_desktop, "oyun.lnk"))); // ad uydu ama kısayollar kapalı

        Organizer.Tidy(_desktop, _archive, _history, rules: new[] { Rule("", "lnk", "Oyunlar") });
        Assert.True(File.Exists(Path.Combine(_archive, "Oyunlar", "oyun.lnk")));
    }

    [Fact]
    public void Tidy_NothingMoved_LeavesNoEmptyFolders()
    {
        var target = Path.Combine(_root, "Hedef");
        // Kaynak dosya kilitli: taşınamaz, oluşturulan klasör de kalmamalı.
        var file = Touch("fatura.pdf");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Organizer.Tidy(_desktop, _archive, _history, rules: new[] { Rule("fatura", target: target) });
        Assert.False(Directory.Exists(target));
        Assert.False(Organizer.CanUndo(_history));
    }
}
