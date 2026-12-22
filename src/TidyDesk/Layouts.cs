using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TidyDesk;

/// <summary>
/// Bir masaüstü düzeni: her simgenin yeri, hangi öğelerin gizli olduğu ve kaydedildiği ekran boyutu.
/// </summary>
public sealed class Layout
{
    public string Id { get; set; }
    public string Name { get; set; }
    public DateTime Created { get; set; }
    public int ScreenWidth { get; set; }
    public int ScreenHeight { get; set; }

    /// <summary>Tam yol (ya da "::{CLSID}") → simge konumu.</summary>
    public Dictionary<string, IconPosition> Positions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gizli öğeler, ayarlar dosyasındaki biçimiyle (ad, tam yol ya da "::{CLSID}").</summary>
    public List<string> HiddenNames { get; } = new();

    /// <summary>İki düzen simge yerleri ve gizli öğeler bakımından aynı mı?</summary>
    public bool SameArrangement(Layout other) =>
        other != null
        && Positions.Count == other.Positions.Count
        && Positions.All(p => other.Positions.TryGetValue(p.Key, out var q) && q.X == p.Value.X && q.Y == p.Value.Y)
        && new HashSet<string>(HiddenNames, StringComparer.OrdinalIgnoreCase).SetEquals(other.HiddenNames);

    /// <summary>Ortak öğelerden en az birinin yeri verilen konumlardan farklı mı?</summary>
    public bool DiffersFrom(IReadOnlyDictionary<string, IconPosition> current) =>
        Positions.Any(p => current.TryGetValue(p.Key, out var q) && (q.X != p.Value.X || q.Y != p.Value.Y));

    /// <summary>Konumları başka bir ekran boyutuna orantılı olarak uyarlar.</summary>
    public Dictionary<string, IconPosition> PositionsFor(int width, int height)
    {
        var result = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase);
        var scale = ScreenWidth > 0 && ScreenHeight > 0 && width > 0 && height > 0
                    && (width != ScreenWidth || height != ScreenHeight);
        foreach (var pair in Positions)
            result[pair.Key] = scale
                ? new IconPosition((int)Math.Round(pair.Value.X * (double)width / ScreenWidth),
                                   (int)Math.Round(pair.Value.Y * (double)height / ScreenHeight))
                : pair.Value;
        return result;
    }
}

/// <summary>
/// Düzenleri "anahtar=değer" satırlı küçük metin dosyalarında saklar:
///   layouts\&lt;id&gt;.txt        kullanıcının adlandırdığı düzenler
///   layouts\auto\&lt;id&gt;.txt   her çalıştırmada alınan otomatik yedekler
/// </summary>
public static class LayoutStore
{
    public const int MaxAutoSnapshots = 10;

    public static List<Layout> List(string dir)
    {
        if (!Directory.Exists(dir))
            return new();
        return Directory.GetFiles(dir, "*.txt")
            .Select(Load)
            .Where(l => l != null)
            .OrderBy(l => l.Created)
            .ToList();
    }

    public static Layout Find(string dir, string id) =>
        IsSafeId(id) ? Load(Path.Combine(dir, id + ".txt")) : null;

    public static Layout Load(string file)
    {
        string[] lines;
        try { lines = File.ReadAllLines(file); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }

        var layout = new Layout { Id = Path.GetFileNameWithoutExtension(file) };
        foreach (var line in lines)
        {
            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            var value = line.Substring(eq + 1);
            switch (line.Substring(0, eq))
            {
                case "name":
                    layout.Name = value;
                    break;
                case "created":
                    if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var created))
                        layout.Created = created;
                    break;
                case "screen":
                    var size = value.Split('x');
                    if (size.Length == 2 && int.TryParse(size[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)
                                         && int.TryParse(size[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
                    {
                        layout.ScreenWidth = w;
                        layout.ScreenHeight = h;
                    }
                    break;
                case "hide":
                    if (value.Length > 0)
                        layout.HiddenNames.Add(value);
                    break;
                case "pos":
                    var cols = value.Split('\t');
                    if (cols.Length == 3
                        && int.TryParse(cols[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
                        && int.TryParse(cols[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
                        layout.Positions[cols[0]] = new IconPosition(x, y);
                    break;
            }
        }
        return layout;
    }

    public static void Save(string dir, Layout layout)
    {
        if (string.IsNullOrEmpty(layout.Id))
            layout.Id = NewId();
        if (layout.Created == default)
            layout.Created = DateTime.Now;

        var lines = new List<string>
        {
            "name=" + CleanName(layout.Name),
            "created=" + layout.Created.ToString("o", CultureInfo.InvariantCulture),
            "screen=" + layout.ScreenWidth.ToString(CultureInfo.InvariantCulture) + "x"
                      + layout.ScreenHeight.ToString(CultureInfo.InvariantCulture),
        };
        lines.AddRange(layout.HiddenNames.Select(n => "hide=" + n));
        lines.AddRange(layout.Positions.Select(p => "pos=" + p.Key + "\t"
            + p.Value.X.ToString(CultureInfo.InvariantCulture) + "\t" + p.Value.Y.ToString(CultureInfo.InvariantCulture)));

        Directory.CreateDirectory(dir);
        SafeFile.WriteAllLines(Path.Combine(dir, layout.Id + ".txt"), lines);
    }

    public static void Delete(string dir, string id)
    {
        if (!IsSafeId(id))
            return;
        var file = Path.Combine(dir, id + ".txt");
        if (File.Exists(file))
            File.Delete(file);
    }

    /// <summary>
    /// Otomatik yedek alır. En yeni yedekle aynıysa yazmaz; en fazla <see cref="MaxAutoSnapshots"/> yedek tutar.
    /// Yazdıysa true döner.
    /// </summary>
    public static bool SaveAutoSnapshot(string autoDir, Layout snapshot)
    {
        if (snapshot.Positions.Count == 0)
            return false;
        var newest = ListNewestFirst(autoDir).FirstOrDefault();
        if (snapshot.SameArrangement(newest))
            return false;

        snapshot.Id = NewId();
        Save(autoDir, snapshot);
        foreach (var old in ListNewestFirst(autoDir).Skip(MaxAutoSnapshots))
            Delete(autoDir, old.Id);
        return true;
    }

    public static List<Layout> ListNewestFirst(string dir) =>
        List(dir).OrderByDescending(l => l.Created).ThenByDescending(l => l.Id, StringComparer.Ordinal).ToList();

    /// <summary>
    /// "Düzenimi kurtar" için yedek seçer: şu anki düzenden farklı olan en yeni yedek. Simgeler karıştıktan
    /// sonra TidyDesk bir kez çalışmış olsa bile (karışık düzen de yedeklenmiş olur) iyi düzen bulunur.
    /// </summary>
    public static Layout PickRecovery(IEnumerable<Layout> newestFirst, IReadOnlyDictionary<string, IconPosition> current) =>
        newestFirst.FirstOrDefault(l => l.DiffersFrom(current));

    public static string CleanName(string name) =>
        string.IsNullOrWhiteSpace(name) ? "" : name.Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static int _counter;

    private static string NewId() =>
        DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + (++_counter % 1000).ToString("000", CultureInfo.InvariantCulture);

    // Komut satırından gelen kimlik bir dosya yoluna dönüştürülmeden önce denetlenir.
    private static bool IsSafeId(string id) =>
        !string.IsNullOrEmpty(id) && id.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_');
}
