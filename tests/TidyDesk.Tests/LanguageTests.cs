using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

// Dil (Strings.Language) bütün program için tek; testler aynı anda farklı dillere geçmesin.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace TidyDesk.Tests;

public sealed class LanguageTests : IDisposable
{
    private static readonly Regex Placeholder = new(@"\{(\d+)\}");
    private static readonly string[] PluralSuffixes = { ".one", ".few", ".many" };

    /// <summary>Boş olabilen metinler (o dilde ön ek gerekmiyorsa).</summary>
    private static readonly HashSet<string> MayBeEmpty = new() { "AutoDaysPrefix", "AutoAgePrefix" };

    public void Dispose() => Strings.SetLanguage("tr");

    public static IEnumerable<object[]> Languages() => Strings.Languages.Select(l => new object[] { l });

    private static Dictionary<string, string> English => Strings.Table("en");

    private static string BaseKey(string key)
    {
        foreach (var suffix in PluralSuffixes)
            if (key.EndsWith(suffix, StringComparison.Ordinal))
                return key.Substring(0, key.Length - suffix.Length);
        return key;
    }

    private static HashSet<string> Holes(string text) =>
        new(Placeholder.Matches(text).Cast<Match>().Select(m => m.Value));

    [Theory, MemberData(nameof(Languages))]
    public void EveryLanguage_HasEveryText(string language)
    {
        var table = Strings.Table(language);
        var missing = English.Keys.Where(k => !PluralSuffixes.Any(s => k.EndsWith(s, StringComparison.Ordinal)))
                                  .Where(k => !table.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, $"{language}: eksik metinler: {string.Join(", ", missing)}");

        var unknown = table.Keys.Where(k => !English.ContainsKey(BaseKey(k))).ToList();
        Assert.True(unknown.Count == 0, $"{language}: İngilizcede olmayan anahtarlar: {string.Join(", ", unknown)}");
    }

    [Theory, MemberData(nameof(Languages))]
    public void EveryText_HasTheRightPlaceholders_AndFormats(string language)
    {
        foreach (var pair in Strings.Table(language))
        {
            if (pair.Key.StartsWith("_", StringComparison.Ordinal))
                continue;
            var expected = Holes(English[BaseKey(pair.Key)]);
            var actual = Holes(pair.Value);
            if (pair.Key == BaseKey(pair.Key))
                Assert.True(expected.SetEquals(actual), $"{language} {pair.Key}: beklenen {string.Join("", expected)}, bulunan {string.Join("", actual)}");
            else // tekil biçimde sayının kendisi ({0}) yazılmayabilir ama diğer bilgiler kaybolmamalı
                Assert.True(actual.IsSubsetOf(expected) && expected.Where(h => h != "{0}").All(actual.Contains),
                            $"{language} {pair.Key}: yer tutucular yanlış");

            var formatted = string.Format(CultureInfo.InvariantCulture, pair.Value, "a", "b", "c");
            Assert.DoesNotContain("{", formatted.Replace("{0}", ""));

            if (pair.Key != "RuleOr")
                Assert.True(pair.Value == pair.Value.Trim(), $"{language} {pair.Key}: başta/sonda boşluk var");
            if (!MayBeEmpty.Contains(pair.Key))
                Assert.False(string.IsNullOrWhiteSpace(pair.Value), $"{language} {pair.Key}: boş");
        }
    }

    [Theory, MemberData(nameof(Languages))]
    public void EveryProperty_IsTranslated(string language)
    {
        Strings.SetLanguage(language);
        Assert.Equal(language, Strings.Language);
        foreach (var property in typeof(Strings).GetProperties(BindingFlags.Public | BindingFlags.Static)
                                                .Where(p => p.PropertyType == typeof(string)))
        {
            var value = (string)property.GetValue(null);
            Assert.False(string.IsNullOrEmpty(value) && !MayBeEmpty.Contains(property.Name), $"{language} {property.Name}: boş");
            if (property.Name != nameof(Strings.Language)) // metin, dil dosyasındaki bir anahtardan gelmeli
                Assert.True(English.ContainsKey(property.Name), $"{property.Name} dil dosyasında yok");
        }
        // Parametreli metinler de biçimlenebilmeli.
        foreach (var n in new[] { 0, 1, 2, 3, 5, 11, 21, 22, 25 })
        {
            Assert.DoesNotContain("{", Strings.LocationCount(n));
            Assert.DoesNotContain("{", Strings.SomeFailed(n));
            Assert.DoesNotContain("{", Strings.RuleMatches(n));
            Assert.DoesNotContain("{", Strings.AndMore(n));
            Assert.DoesNotContain("{", Strings.LastTidy(DateTime.Now.AddDays(-5), n));
            Assert.DoesNotContain("{", Strings.AutoFailed(DateTime.Now, n, ""));
            Assert.DoesNotContain("{", Strings.AutoNotifyText("X", n));
            Assert.DoesNotContain("{", Strings.LayoutDetails(n, n, 1920, 1080));
            Assert.DoesNotContain("{", Strings.SelectedCount(n, 30));
            Assert.DoesNotContain("{", Strings.ScheduleSummary(new Schedule { Mode = ScheduleMode.EveryDays, Days = Math.Max(1, n), MinAgeDays = n }));
        }
        Assert.DoesNotContain("{", Strings.RuleTitle(new[] { "a", "b" }, new[] { "pdf" }));
        Assert.DoesNotContain("{", Strings.ScheduleBadDays);
    }

    [Fact]
    public void LanguageNames_AreWrittenInTheirOwnLanguage()
    {
        var names = Strings.Languages.ToDictionary(l => l, Strings.NativeName);
        Assert.Equal("Türkçe", names["tr"]);
        Assert.Equal("English", names["en"]);
        Assert.Equal("Français", names["fr"]);
        Assert.Equal("Español", names["es"]);
        Assert.Equal("Deutsch", names["de"]);
        Assert.Equal("简体中文", names["zh"]);
        Assert.Equal("日本語", names["ja"]);
        Assert.Equal("한국어", names["ko"]);
        Assert.Equal("العربية", names["ar"]);
        Assert.Equal("Русский", names["ru"]);
    }

    [Theory, MemberData(nameof(Languages))]
    public void Culture_IsValid_AndUsesTheGregorianCalendar(string language)
    {
        Strings.SetLanguage(language);
        Assert.IsType<GregorianCalendar>(Strings.Culture.Calendar);
        var date = Strings.AutoTitle(new DateTime(2026, 3, 9, 18, 5, 0));
        Assert.Contains("18:05", date);
    }

    [Fact]
    public void FolderNames_AreValid_AndNeverMeanTwoDifferentTypes()
    {
        var ids = new[] { "images", "documents", "videos", "music", "archives", "installers", "code", "folders", "other" };
        var owner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var language in Strings.Languages)
        {
            Strings.SetLanguage(language);
            var names = ids.Select(Strings.Category).Append(Strings.ArchiveFolder).ToList();
            Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            foreach (var name in names)
            {
                Assert.True(name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0, $"{language}: geçersiz klasör adı {name}");
                Assert.True(name == name.Trim() && !name.EndsWith("."), $"{language}: {name}");
            }
            foreach (var id in ids)
            {
                var name = Strings.Category(id);
                Assert.True(!owner.TryGetValue(name, out var other) || other == id,
                            $"“{name}” hem {other} hem {id} türünün adı");
                owner[name] = id;
            }
        }
        foreach (var archive in Strings.ArchiveFolderInAllLanguages())
            Assert.False(owner.ContainsKey(archive), $"Arşiv adı {archive} bir tür klasörüyle aynı");
    }

    [Theory]
    [InlineData(1, "one"), InlineData(21, "one"), InlineData(2, "few"), InlineData(4, "few"), InlineData(24, "few")]
    [InlineData(0, "many"), InlineData(5, "many"), InlineData(11, "many"), InlineData(12, "many"), InlineData(14, "many"), InlineData(111, "many")]
    public void RussianPlurals(int n, string form) => Assert.Equal(form, Strings.PluralForm("ru", n));

    [Fact]
    public void Plurals_PickTheRightForm()
    {
        Strings.SetLanguage("en");
        Assert.Equal("1 item to tidy right now", Strings.LocationCount(1));
        Assert.Equal("3 items to tidy right now", Strings.LocationCount(3));
        Strings.SetLanguage("ru");
        Assert.Equal("Каждые 3 дня в 18:00", Strings.ScheduleSummary(new Schedule { Mode = ScheduleMode.EveryDays, Days = 3, MinAgeDays = 0, Time = new TimeSpan(18, 0, 0) }));
        Assert.Equal("Каждые 5 дней в 18:00", Strings.ScheduleSummary(new Schedule { Mode = ScheduleMode.EveryDays, Days = 5, MinAgeDays = 0, Time = new TimeSpan(18, 0, 0) }));
        Assert.Equal("Каждый 21 день в 18:00", Strings.ScheduleSummary(new Schedule { Mode = ScheduleMode.EveryDays, Days = 21, MinAgeDays = 0, Time = new TimeSpan(18, 0, 0) }));
        Strings.SetLanguage("tr");
        Assert.Equal("Şu an 3 öğe toplanacak", Strings.LocationCount(3));
        Assert.Equal("Adında “fatura” ya da “makbuz” geçen pdf dosyaları", Strings.RuleTitle(new[] { "fatura", "makbuz" }, new[] { "pdf" }));
    }

    [Fact]
    public void UnknownLanguage_FallsBackToSystemOrEnglish()
    {
        Strings.SetLanguage("xx");
        Assert.Contains(Strings.Language, Strings.Languages);
        Strings.SetLanguage(null);
        Assert.Equal(Strings.SystemLanguage(), Strings.Language);
    }
}

public sealed class LanguageSwitchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "TidyDeskLang-" + Guid.NewGuid().ToString("N"));

    public LanguageSwitchTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        Strings.SetLanguage("tr");
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Archive_KeepsUsingTheOldLanguagesFolder()
    {
        Strings.SetLanguage("tr");
        Assert.Equal(Path.Combine(_root, "Masaüstü Arşivi"), Program.ArchiveIn(_root)); // henüz yok: şu anki dil
        Directory.CreateDirectory(Path.Combine(_root, "Masaüstü Arşivi"));
        Strings.SetLanguage("de");
        Assert.Equal(Path.Combine(_root, "Masaüstü Arşivi"), Program.ArchiveIn(_root));
    }

    [Fact]
    public void Tidy_PutsFilesIntoTheExistingTypeFolder_AfterALanguageChange()
    {
        var desktop = Directory.CreateDirectory(Path.Combine(_root, "Desktop")).FullName;
        var archive = Path.Combine(desktop, "Masaüstü Arşivi");
        Directory.CreateDirectory(Path.Combine(archive, "Resimler"));
        File.WriteAllText(Path.Combine(desktop, "photo.png"), "x");
        File.WriteAllText(Path.Combine(desktop, "song.mp3"), "x");

        Strings.SetLanguage("en");
        var moves = Organizer.Plan(desktop, archive);

        Assert.Contains(moves, m => m.Destination == Path.Combine(archive, "Resimler", "photo.png")); // eski klasör
        Assert.Contains(moves, m => m.Destination == Path.Combine(archive, "Music", "song.mp3"));     // yeni tür: yeni dil
    }

    [Fact]
    public void Tidy_NeverMovesAnArchiveFolderNamedInAnotherLanguage()
    {
        var desktop = Directory.CreateDirectory(Path.Combine(_root, "Desktop")).FullName;
        Directory.CreateDirectory(Path.Combine(desktop, "Desktop Archive"));
        Strings.SetLanguage("tr");
        var moves = Organizer.Plan(desktop, Path.Combine(desktop, "Masaüstü Arşivi"), includeFolders: true);
        Assert.Empty(moves);
    }

    [Fact]
    public void Settings_RememberLanguageAndTheme()
    {
        var file = Path.Combine(_root, "settings.txt");
        new Settings { Language = "ja", Theme = "dark" }.Save(file);
        var loaded = Settings.Load(file);
        Assert.Equal("ja", loaded.Language);
        Assert.Equal("dark", loaded.Theme);
        Assert.Equal("ja", Settings.ReadLanguage(file));

        new Settings().Save(file); // boşsa yazılmaz: Windows'a uyar
        Assert.Equal("", Settings.Load(file).Language);
        Assert.Equal("", Settings.Load(file).Theme);
        Assert.Null(Settings.ReadLanguage(file));

        File.WriteAllText(file, "language=xx\ntheme=blue\n");
        Assert.Equal("", Settings.Load(file).Language);
        Assert.Equal("", Settings.Load(file).Theme);
    }
}
