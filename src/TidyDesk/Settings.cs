using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TidyDesk;

public enum HideMode
{
    /// <summary>Tek tık bütün masaüstü simgelerini gizler (Explorer'ın kendi ayarı).</summary>
    All,
    /// <summary>Tek tık yalnızca kullanıcının seçtiği öğeleri gizler.</summary>
    Selected,
}

/// <summary>
/// Kullanıcı ayarları. Basit bir "anahtar=değer" metin dosyasında saklanır; dosya adları
/// satır sonu içeremediği için kaçış gerekmez.
/// </summary>
public sealed class Settings
{
    public HideMode HideMode { get; set; } = HideMode.All;

    /// <summary>"Sadece seçtiklerim" modunda gizlenecek masaüstü öğelerinin adları.</summary>
    public List<string> HiddenNames { get; } = new();

    /// <summary>Toplarken dokunulmayacak kategoriler (images, documents, …).</summary>
    public HashSet<string> SkippedCategories { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool TidyFolders { get; set; }
    public bool TidyShortcuts { get; set; }

    /// <summary>Kullanıcının kendi kuralları, sırasıyla (ilk uyan kazanır).</summary>
    public List<TidyRule> Rules { get; } = new();

    /// <summary>Verilen konumda geçerli, açık kurallar.</summary>
    public List<TidyRule> RulesFor(string locationId) =>
        Edition.Allows(Feature.CustomRules) ? Rules.Where(r => r.AppliesTo(locationId)).ToList() : new List<TidyRule>();

    /// <summary>Kullanıcının eklediği klasörler.</summary>
    public List<CustomFolder> Folders { get; } = new();

    /// <summary>Konum kimliğine göre otomatik toplama zamanlamaları.</summary>
    public Dictionary<string, Schedule> Schedules { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Otomatik toplama bitince bildirim gösterilsin mi.</summary>
    public bool AutoNotify { get; set; } = true;

    /// <summary>Arayüz dili (tr, en, …). Boşsa Windows'un dili kullanılır.</summary>
    public string Language { get; set; } = "";

    /// <summary>Ayarlar penceresinin görünümü: "light", "dark" ya da boş (Windows'a uyar).</summary>
    public string Theme { get; set; } = "";

    public Schedule ScheduleFor(string locationId) =>
        Schedules.TryGetValue(locationId, out var s) ? s : new Schedule();

    public static Settings Load(string file)
    {
        var settings = new Settings();
        // Dosya yoksa varsayılanlar. Okunamıyorsa (ör. o an kilitli) hata fırlatılır: boş sanıp kaydedilirse
        // kullanıcının kuralları, klasörleri ve seçimleri silinirdi.
        var lines = SafeFile.ReadAllLines(file);
        if (lines == null)
            return settings;

        foreach (var line in lines)
        {
            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = line.Substring(0, eq).Trim();
            var value = line.Substring(eq + 1);
            switch (key)
            {
                case "hideMode":
                    settings.HideMode = value.Trim().Equals("selected", StringComparison.OrdinalIgnoreCase)
                        ? HideMode.Selected : HideMode.All;
                    break;
                case "hide":
                    if (value.Length > 0 && !settings.HiddenNames.Contains(value, StringComparer.OrdinalIgnoreCase))
                        settings.HiddenNames.Add(value);
                    break;
                case "tidy.skip":
                    settings.SkippedCategories.Add(value.Trim());
                    break;
                case "tidy.folders":
                    settings.TidyFolders = IsTrue(value);
                    break;
                case "tidy.shortcuts":
                    settings.TidyShortcuts = IsTrue(value);
                    break;
                case "rule":
                    if (TidyRule.Parse(value) is { } rule)
                        settings.Rules.Add(rule);
                    break;
                case "folder":
                    var bar = value.IndexOf('|');
                    if (bar > 0 && CustomFolder.IsValidId(value.Substring(0, bar)) && value.Length > bar + 1
                        && !settings.Folders.Any(f => f.Id == value.Substring(0, bar)))
                        settings.Folders.Add(new CustomFolder { Id = value.Substring(0, bar), Path = value.Substring(bar + 1) });
                    break;
                case "auto":
                    if (Schedule.Parse(value) is { } auto)
                        settings.Schedules[auto.LocationId] = auto.Schedule;
                    break;
                case "auto.notify":
                    settings.AutoNotify = IsTrue(value);
                    break;
                case "language":
                    settings.Language = Strings.Languages.Contains(value.Trim()) ? value.Trim() : "";
                    break;
                case "theme":
                    var theme = value.Trim().ToLowerInvariant();
                    settings.Theme = theme == "light" || theme == "dark" ? theme : "";
                    break;
            }
        }
        return settings;

        static bool IsTrue(string v) => v.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Yalnızca dil satırını okur. Her komutun başında çalışır; tek tık hızlı kalsın diye bütün
    /// ayarları ayrıştırmaz.
    /// </summary>
    public static string ReadLanguage(string file)
    {
        try
        {
            foreach (var line in File.ReadLines(file))
                if (line.StartsWith("language=", StringComparison.Ordinal))
                    return line.Substring("language=".Length).Trim();
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        return null;
    }

    public void Save(string file)
    {
        var lines = new List<string>
        {
            "hideMode=" + (HideMode == HideMode.Selected ? "selected" : "all"),
            "tidy.folders=" + (TidyFolders ? "true" : "false"),
            "tidy.shortcuts=" + (TidyShortcuts ? "true" : "false"),
        };
        if (Language.Length > 0)
            lines.Add("language=" + Language);
        if (Theme.Length > 0)
            lines.Add("theme=" + Theme);
        lines.AddRange(SkippedCategories.OrderBy(c => c, StringComparer.Ordinal).Select(c => "tidy.skip=" + c));
        lines.Add("auto.notify=" + (AutoNotify ? "true" : "false"));
        lines.AddRange(Folders.Select(f => $"folder={f.Id}|{f.Path}"));
        lines.AddRange(Schedules.Where(p => p.Value.IsOn).OrderBy(p => p.Key, StringComparer.Ordinal)
                                .Select(p => "auto=" + p.Value.Serialize(p.Key)));
        lines.AddRange(Rules.Where(r => r.IsValid).Select(r => "rule=" + r.Serialize()));
        lines.AddRange(HiddenNames.Select(n => "hide=" + n));

        Directory.CreateDirectory(Path.GetDirectoryName(file));
        SafeFile.WriteAllLines(file, lines);
    }
}
