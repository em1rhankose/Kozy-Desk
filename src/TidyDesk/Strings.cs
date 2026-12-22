using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace TidyDesk;

/// <summary>
/// Arayüz metinleri. Her dilin metinleri programa gömülü <c>Lang\&lt;kod&gt;.txt</c> dosyasındadır
/// (<c>Anahtar=metin</c> satırları). Bir dilde eksik kalan metin İngilizcesiyle gösterilir.
/// Çoğul biçimler <c>Anahtar.one</c>, <c>Anahtar.few</c>, <c>Anahtar.many</c> satırlarıyla verilir;
/// hangisinin kullanılacağına dilin kendi kuralı karar verir, yoksa <c>Anahtar</c> kullanılır.
/// </summary>
public static class Strings
{
    /// <summary>Desteklenen diller, seçim listesindeki sırayla.</summary>
    public static readonly string[] Languages = { "tr", "en", "fr", "es", "de", "zh", "ja", "ko", "ar", "ru" };

    private const string Fallback = "en";
    private static readonly Dictionary<string, Dictionary<string, string>> Loaded = new();
    private static Dictionary<string, string> _current;
    private static Dictionary<string, string> _fallback;
    private static CultureInfo _culture;

    static Strings() => SetLanguage(null);

    /// <summary>Kullanılan dilin kodu (tr, en, …).</summary>
    public static string Language { get; private set; }

    /// <summary>Arapça gibi sağdan sola yazılan bir dil mi.</summary>
    public static bool RightToLeft => Language == "ar";

    /// <summary>Tarihlerin biçimlendirildiği kültür.</summary>
    public static CultureInfo Culture => _culture;

    /// <summary>
    /// Dili ayarlar. <paramref name="code"/> boş, "system" ya da desteklenmeyen bir kodsa Windows'un dili,
    /// o da desteklenmiyorsa İngilizce kullanılır.
    /// </summary>
    public static void SetLanguage(string code)
    {
        Language = Languages.Contains(code) ? code : SystemLanguage();
        _current = Table(Language);
        _fallback = Table(Fallback);
        try { _culture = CultureInfo.GetCultureInfo(Raw("_Culture") ?? "en-US"); }
        catch (CultureNotFoundException) { _culture = CultureInfo.InvariantCulture; }
    }

    /// <summary>Windows'un arayüz dili destekleniyorsa onun kodu, değilse İngilizce.</summary>
    public static string SystemLanguage()
    {
        var code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return Languages.Contains(code) ? code : Fallback;
    }

    /// <summary>Dilin kendi dilindeki adı (Türkçe, English, Français …).</summary>
    public static string NativeName(string code) =>
        Table(code).TryGetValue("_Name", out var name) ? name : code;

    /// <summary>Gömülü dil dosyasını okur. Testler bütün dillerin eksiksiz olduğunu buradan denetler.</summary>
    internal static Dictionary<string, string> Table(string code)
    {
        lock (Loaded)
        {
            if (Loaded.TryGetValue(code, out var table))
                return table;
            table = new Dictionary<string, string>(StringComparer.Ordinal);
            using var stream = typeof(Strings).Assembly.GetManifestResourceStream($"TidyDesk.Lang.{code}.txt");
            if (stream != null)
            {
                using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0 || line[0] == '#')
                        continue;
                    var eq = line.IndexOf('=');
                    if (eq <= 0)
                        continue;
                    // Baştaki/sondaki boşluklar düzenleyicilerde kaybolur; gereken yerde \\s ile yazılır (" ya da ").
                    table[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim()
                        .Replace("\\n", "\n").Replace("\\s", " ");
                }
            }
            Loaded[code] = table;
            return table;
        }
    }

    private static string Raw(string key) =>
        _current.TryGetValue(key, out var text) || _fallback.TryGetValue(key, out text) ? text : null;

    private static string L([CallerMemberName] string key = null) => Raw(key) ?? key;

    private static string F(string key, params object[] args)
    {
        var format = Raw(key) ?? key;
        try { return string.Format(_culture, format, args); }
        catch (FormatException) { return format; }
    }

    /// <summary>Sayıya göre doğru çoğul biçimiyle biçimlendirir; {0} sayının kendisidir.</summary>
    private static string P(string key, int n, params object[] rest)
    {
        var args = new object[rest.Length + 1];
        args[0] = n;
        rest.CopyTo(args, 1);
        var form = PluralForm(Language, n);
        var chosen = form != "other" && _current.ContainsKey(key + "." + form) ? key + "." + form : key;
        return F(chosen, args);
    }

    /// <summary>CLDR çoğul kurallarının bu dillere yeten sade hali.</summary>
    internal static string PluralForm(string language, int n)
    {
        switch (language)
        {
            case "en": case "de": case "es":
                return n == 1 ? "one" : "other";
            case "fr":
                return n == 0 || n == 1 ? "one" : "other";
            case "ru":
                if (n % 10 == 1 && n % 100 != 11) return "one";
                if (n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 12 || n % 100 > 14)) return "few";
                return "many";
            default: // tr, zh, ja, ko, ar: tek biçim (Arapça metinler sayıdan bağımsız yazıldı)
                return "other";
        }
    }

    // --- Klasör adları ---
    public static string ArchiveFolder => L();

    /// <summary>Arşiv klasörünün bütün dillerdeki adları (dil değişince eski arşiv kullanılmaya devam etsin).</summary>
    public static string[] ArchiveFolderInAllLanguages() =>
        Languages.Select(c => Table(c).TryGetValue(nameof(ArchiveFolder), out var n) ? n : null)
                 .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    // --- Görev çubuğu menüsü ---
    public static string TaskTidy => L();
    public static string TaskTidyHint => L();
    public static string TaskTidyAll => L();
    public static string TaskTidyAllHint => L();
    public static string TaskUndo => L();
    public static string TaskUndoHint => L();
    public static string TaskSettings => L();
    public static string TaskSettingsHint => L();
    public static string TaskRecover => L();
    public static string TaskRecoverHint => L();
    public static string LayoutTaskHint(string name) => F(nameof(LayoutTaskHint), name);

    // --- Mesajlar ---
    public static string LayoutNotFound => L();
    public static string NothingToRecover => L();
    public static string NothingToUndo => L();
    public static string SomeFailed(int n) => P(nameof(SomeFailed), n);
    public static string UndoGone(int n) => P(nameof(UndoGone), n);
    public static string UndoDriveMissing(int n) => P(nameof(UndoDriveMissing), n);
    public static string Busy => L();
    public static string Error => L();
    public static string TaskHide => L();
    public static string TaskHideHint => L();
    public static string TaskShow => L();
    public static string TaskShowHint => L();

    // --- Ayarlar penceresi ---
    public static string SettingsTitle => L();
    public static string SettingsSubtitle => L();
    public static string TabHide => L();
    public static string TabTidy => L();
    public static string TabRules => L();
    public static string TabLayouts => L();

    // --- Görünüm ve dil ---
    public static string AppearanceHeader => L();
    public static string ThemeLight => L();
    public static string ThemeDark => L();
    public static string LanguageHeader => L();
    public static string LanguageSystem => L();

    // --- Pro ---
    public static string BuyPro => L();
    public static string ProOwned => L();
    public static string ProTitle => L();
    public static string ProTidyText => L();
    public static string ProTidyCount(int n) => P(nameof(ProTidyCount), n);
    public static string ProRulesText => L();
    public static string ProLayoutsText => L();
    public static string ProSelectiveText => L();
    public static string BuyOnlyInStore => L();
    public static string BuyFailed => L();

    // --- Kurallar sekmesi ---
    public static string RulesHeader => L();
    public static string RulesHint => L();
    public static string NewRule => L();
    public static string EditRule => L();
    public static string RuleNameLabel => L();
    public static string RuleNamePlaceholder => L();
    public static string RuleExtLabel => L();
    public static string RuleExtPlaceholder => L();
    public static string RuleConditionHint => L();
    public static string RuleTargetLabel => L();
    public static string RuleTargetPlaceholder => L();
    public static string PickFolder => L();
    public static string RuleTargetHint => L();
    public static string RuleScopeLabel => L();
    public static string ScopeDesktop => L();
    public static string ScopeDownloads => L();
    public static string AddRule => L();
    public static string SaveRule => L();
    public static string Edit => L();
    public static string MoveUp => L();
    public static string NoRules => L();
    public static string RulesSaveNote => L();
    public static string RuleNeedsCondition => L();
    public static string RuleNeedsTarget => L();

    public static string RuleTitle(IList<string> words, IList<string> exts)
    {
        var quoted = string.Join(L("RuleOr"), words.Select(w => F("Quote", w)));
        var ext = string.Join(", ", exts);
        if (words.Count > 0 && exts.Count > 0)
            return F("RuleTitleBoth", quoted, ext);
        if (words.Count > 0)
            return F("RuleTitleWords", quoted);
        return F("RuleTitleExts", ext);
    }

    public static string RuleDetails(TidyRule rule, Func<string, string> locationName)
    {
        var where = rule.Everywhere ? Everywhere : string.Join(", ", rule.Locations.Select(locationName));
        var target = rule.TargetIsPath ? rule.Target : F("RuleTargetFolder", rule.Target);
        return $"{where} → {target}";
    }

    public static string RuleMatches(int n) => n == 0 ? L("RuleMatchesNone") : P(nameof(RuleMatches), n);
    public static string Everywhere => L();
    public static string RemovedFolder => L();

    // --- Gizleme sekmesi ---
    public static string HideHeader => L();
    public static string ModeAllTitle => L();
    public static string ModeAllHint => L();
    public static string ModeSelectedTitle => L();
    public static string ModeSelectedHint => L();
    public static string SearchPlaceholder => L();
    public static string SelectAll => L();
    public static string ClearSelection => L();
    public static string SelectedCount(int n, int total) => P(nameof(SelectedCount), n, total);
    public static string EmptyDesktop => L();
    public static string HiddenNow => L();
    public static string ShowHiddenWarning => L();
    public static string HideSafeNote => L();

    // --- Toplama sekmesi ---
    public static string TidyHeader => L();
    public static string TidyHint => L();
    public static string MoreOptions => L();
    public static string TidyFoldersTitle => L();
    public static string TidyFoldersHint => L();
    public static string TidyShortcutsTitle => L();
    public static string TidyShortcutsHint => L();

    public static string TidyNow => L();
    public static string LastTidy(DateTime when, int count) => P(nameof(LastTidy), count, AutoTitle(when));
    public static string NoTidyYet => L();
    public static string UndoButton => L();
    public static string OpenArchiveLink => L();
    public static string OpenDownloadsLink => L();

    // --- Konumlar ve otomatik toplama ---
    public static string LocationsHeader => L();
    public static string LocationsHint => L();
    public static string LocationCount(int n) => n == 0 ? L("LocationCountNone") : P(nameof(LocationCount), n);
    public static string ConfirmTidy => L();
    public static string PreviewHeader => L();
    public static string AndMore(int n) => P(nameof(AndMore), n);
    public static string AddFolder => L();
    public static string AddAnyway => L();
    public static string RemoveFolder => L();
    public static string FolderMissing(string path) => F(nameof(FolderMissing), path);

    public static string FolderInvalid => L();
    public static string FolderNoAccess => L();
    public static string FolderIsDriveRoot => L();
    public static string FolderAlreadyAdded => L();
    public static string FolderOverlaps(string other) => F(nameof(FolderOverlaps), other);
    public static string FolderIsSystem => L();
    public static string FolderWarnPrefix(string name) => F(nameof(FolderWarnPrefix), name);
    public static string FolderLooksLikeProject => L();
    public static string FolderLooksLikeProgram => L();

    public static string AutoOff => L();
    public static string AutoEveryDays => L();
    public static string AutoAtLogon => L();
    public static string AutoDaysPrefix => L();
    public static string AutoDaysAt => L();
    public static string AutoAgePrefix => L();
    public static string AutoAgeSuffix => L();
    public static string Change => L();
    public static string Done => L();
    public static string ScheduleHint => L();
    public static string ScheduleBadDays => F(nameof(ScheduleBadDays), Schedule.MaxDays);
    public static string ScheduleBadTime => L();
    public static string ScheduleBadAge => F(nameof(ScheduleBadAge), Schedule.MaxAgeDays);

    public static string ScheduleSummary(Schedule s)
    {
        if (!s.IsOn)
            return L("ScheduleOff");
        var age = s.MinAgeDays > 0 ? " · " + P("ScheduleAge", s.MinAgeDays) : "";
        if (s.Mode == ScheduleMode.AtLogon)
            return AutoAtLogon + age;
        var time = s.Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        var every = s.Days == 1 ? F("ScheduleDaily", time)
                  : s.Days == 7 ? F("ScheduleWeekly", time)
                  : P("ScheduleEveryDays", s.Days, time);
        return every + age;
    }

    public static string AutoFailed(DateTime when, int n, string error) =>
        P(nameof(AutoFailed), n, AutoTitle(when)) + (string.IsNullOrWhiteSpace(error) ? L("SentenceEnd") : ": " + error);
    public static string ScheduleFailed => L();
    public static string AutoNotifyOption => L();
    public static string AutoNotifyOptionHint => L();
    public static string AutoNotifyTitle => L();
    public static string AutoNotifyText(string where, int n) => P(nameof(AutoNotifyText), n, where);
    public static string TaskDescription => L();

    // --- Düzenler sekmesi ---
    public static string LayoutsHeader => L();
    public static string LayoutsHint => L();
    public static string LayoutNamePlaceholder => L();
    public static string SaveLayout => L();
    public static string DefaultLayoutName(int n) => F(nameof(DefaultLayoutName), n);
    public static string Apply => L();
    public static string UpdateLayout => L();
    public static string UpdateLayoutHint => L();
    public static string Delete => L();
    public static string ConfirmDelete => L();
    public static string NoLayouts => L();

    public static string LayoutDetails(int icons, int hidden, int width, int height)
    {
        var text = P("LayoutIcons", icons);
        if (hidden > 0)
            text += " · " + P("LayoutHidden", hidden);
        if (width > 0 && height > 0)
            text += $" · {width}×{height}";
        return text;
    }

    public static string AutoHeader => L();
    public static string AutoHint => L();
    public static string NoAutos => L();
    public static string RestoreBackup => L();

    public static string AutoTitle(DateTime when)
    {
        var time = when.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (when.Date == DateTime.Today) return F("Today", time);
        if (when.Date == DateTime.Today.AddDays(-1)) return F("Yesterday", time);
        return when.ToString(Raw("_DateFormat") ?? "MMM d, HH:mm", _culture);
    }

    public static string Save => L();
    public static string Cancel => L();
    public static string Folder => L();
    public static string Shortcut => L();
    public static string SystemIcon => L();
    public static string SystemIconsNote => L();
    public static string SystemIconsLink => L();

    private static readonly string[] CategoryIds =
        { "images", "documents", "videos", "music", "archives", "installers", "code", "folders", "other" };

    private static string CategoryKey(string id) =>
        "Category." + (CategoryIds.Contains(id) ? id : "other");

    /// <summary>Tür klasörünün adı (ör. "images" → "Resimler").</summary>
    public static string Category(string id) => L(CategoryKey(id));

    /// <summary>
    /// Tür klasörünün bütün dillerdeki adları. Dil değiştirildikten sonra eski dilde oluşmuş klasörlerin
    /// de "toplamanın kendi klasörü" olarak tanınması ve kullanılmaya devam etmesi için.
    /// </summary>
    public static string[] CategoryInAllLanguages(string id)
    {
        var key = CategoryKey(id);
        return Languages.Select(c => Table(c).TryGetValue(key, out var n) ? n : null)
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
