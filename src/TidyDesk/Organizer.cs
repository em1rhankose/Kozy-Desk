using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TidyDesk;

/// <summary>Bir taşıma: nereden, nereye ve masaüstündeki simge konumu.</summary>
public sealed class MoveRecord
{
    public string Source { get; set; }
    public string Destination { get; set; }
    public IconPosition? Position { get; set; }
}

public readonly struct IconPosition
{
    public IconPosition(int x, int y) { X = x; Y = y; }
    public int X { get; }
    public int Y { get; }
}

public sealed class OrganizerResult
{
    public List<MoveRecord> Moved { get; } = new();
    public List<(string Path, string Error)> Failed { get; } = new();
}

/// <summary>
/// Masaüstündeki dağınık dosyaları türlerine göre bir arşiv klasörüne toplar.
/// Her toplama, geçmiş klasörüne bir oturum dosyası olarak yazılır ve geri alınabilir.
/// </summary>
public static class Organizer
{
    private const int MaxSessions = 20;

    private static readonly Dictionary<string, string> CategoryByExtension = BuildCategories(new()
    {
        ["images"] = ".jpg .jpeg .png .gif .bmp .webp .svg .heic .ico .tif .tiff .raw",
        ["documents"] = ".pdf .doc .docx .txt .rtf .odt .md .xls .xlsx .csv .ods .ppt .pptx .odp .epub",
        ["videos"] = ".mp4 .mkv .avi .mov .wmv .webm .flv .m4v",
        ["music"] = ".mp3 .wav .flac .aac .ogg .m4a .wma",
        ["archives"] = ".zip .rar .7z .tar .gz .bz2 .xz .iso",
        ["installers"] = ".exe .msi .msix .appx .appinstaller",
        ["code"] = ".py .js .ts .html .css .json .xml .yml .yaml .java .c .cpp .h .cs .go .rs .ipynb .sql .ps1 .bat .sh",
    });

    private static readonly HashSet<string> ShortcutExtensions = new(StringComparer.OrdinalIgnoreCase) { ".lnk", ".url" };
    private static readonly HashSet<string> AlwaysSkip = new(StringComparer.OrdinalIgnoreCase) { "desktop.ini", "thumbs.db" };

    /// <summary>
    /// Tarayıcıların inmekte olan dosyaları. Bunlar taşınırsa devam eden indirme bozulur.
    /// </summary>
    private static readonly HashSet<string> PartialDownloadExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload", ".part", ".partial", ".download", ".opdownload", ".tmp", ".!ut", ".aria2", ".dtapart",
    };

    private static Dictionary<string, string> BuildCategories(Dictionary<string, string> source)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in source)
            foreach (var ext in pair.Value.Split(' '))
                map[ext] = pair.Key;
        return map;
    }

    /// <summary>Ayarlar ekranında açıp kapatılabilen dosya kategorileri (klasörler ayrı bir seçenektir).</summary>
    public static readonly string[] FileCategories =
        { "images", "documents", "videos", "music", "archives", "installers", "code", "other" };

    public static string CategoryOf(string path) =>
        Directory.Exists(path) ? "folders"
        : CategoryByExtension.TryGetValue(Path.GetExtension(path), out var id) ? id
        : "other";

    /// <summary>
    /// Hangi öğenin nereye taşınacağını hesaplar; hiçbir şeyi taşımaz.
    /// <paramref name="archive"/> kaynağın içinde ya da kaynağın kendisi olabilir: masaüstü
    /// "Masaüstü Arşivi"ne, İndirilenler ise kendi içindeki tür klasörlerine toplanır.
    /// </summary>
    public static List<MoveRecord> Plan(string source, string archive,
                                        bool includeFolders = false, bool includeShortcuts = false,
                                        ICollection<string> skipCategories = null,
                                        IList<TidyRule> rules = null,
                                        DateTime? changedBefore = null)
    {
        rules ??= Array.Empty<TidyRule>();
        var sourceFull = Path.GetFullPath(source).TrimEnd('\\');
        var archiveFull = Path.GetFullPath(archive).TrimEnd('\\');
        // Toplamanın kendi oluşturduğu tür klasörleri (iki dildeki adlarıyla) hiçbir zaman yeniden toplanmaz.
        var ownFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { archiveFull };
        foreach (var id in FileCategories.Append("folders"))
            foreach (var name in Strings.CategoryInAllLanguages(id))
                ownFolders.Add(Path.Combine(archiveFull, name));
        // Kuralların hedef klasörleri de (ör. İndirilenler\Faturalar) toplanmaz.
        foreach (var rule in rules)
            ownFolders.Add(SafeFull(rule.TargetFolder(archiveFull)));

        // Arşivin içinde ve bütün dillerdeki adlarıyla; dil değişse de tür klasörü ikiye bölünmez.
        foreach (var name in Strings.ArchiveFolderInAllLanguages())
            ownFolders.Add(Path.Combine(sourceFull, name));
        var categoryFolders = new Dictionary<string, string>(StringComparer.Ordinal);

        var moves = new List<MoveRecord>();
        foreach (var item in Directory.EnumerateFileSystemEntries(source)
                                      .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var name = Path.GetFileName(item);
                var attributes = File.GetAttributes(item);
                var isDir = attributes.HasFlag(FileAttributes.Directory);
                if (ownFolders.Contains(Path.GetFullPath(item).TrimEnd('\\'))
                    || AlwaysSkip.Contains(name)
                    || name.StartsWith(".")
                    || (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0
                    || (isDir && !includeFolders)
                    || (!isDir && PartialDownloadExtensions.Contains(Path.GetExtension(name)))
                    || (changedBefore is DateTime cutoff && LastTouched(item, isDir) > cutoff))
                    continue;

                // Önce kullanıcının kuralları (yalnızca dosyalar). İlk uyan kural kazanır; kural bilerek
                // yazıldığı için türü kapalı olsa da taşınır. Kısayollar yalnızca kuralda uzantıları
                // açıkça yazılmışsa (.lnk) taşınır.
                if (!isDir)
                {
                    var ext = Path.GetExtension(name);
                    var rule = rules.FirstOrDefault(r => r.Matches(name)
                        && (!ShortcutExtensions.Contains(ext) || includeShortcuts || r.NamesExtension(ext)));
                    if (rule != null)
                    {
                        var target = rule.TargetFolder(archive);
                        // Hedef dosyanın zaten bulunduğu klasörse yerinde kalır.
                        if (!string.Equals(SafeFull(target), sourceFull, StringComparison.OrdinalIgnoreCase))
                            moves.Add(new MoveRecord { Source = item, Destination = Path.Combine(target, name) });
                        continue;
                    }
                }

                if (!isDir && !includeShortcuts && ShortcutExtensions.Contains(Path.GetExtension(name)))
                    continue;

                var category = CategoryOf(item);
                if (skipCategories != null && skipCategories.Contains(category))
                    continue;
                var folder = CategoryFolder(archive, category, categoryFolders);
                moves.Add(new MoveRecord { Source = item, Destination = Path.Combine(folder, name) });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return moves;
    }

    /// <summary>
    /// Türün klasörü: arşivde bu türün herhangi bir dildeki klasörü zaten varsa o, yoksa şu anki dildeki ad.
    /// Böylece dil değiştirildiğinde "Resimler" ile "Images" yan yana açılmaz.
    /// </summary>
    private static string CategoryFolder(string archive, string category, Dictionary<string, string> cache)
    {
        if (cache.TryGetValue(category, out var known))
            return known;
        var folder = Path.Combine(archive, Strings.Category(category));
        if (!Directory.Exists(folder))
            foreach (var name in Strings.CategoryInAllLanguages(category))
            {
                var other = Path.Combine(archive, name);
                if (Directory.Exists(other)) { folder = other; break; }
            }
        return cache[category] = folder;
    }

    /// <summary>
    /// Dosyanın en son ne zaman oluşturulduğu ya da değiştirildiği. İndirilen bir dosyanın "değiştirilme"
    /// tarihi sunucudaki tarih olabilir; oluşturulma tarihi ise bu bilgisayara indiği andır.
    /// </summary>
    private static DateTime LastTouched(string path, bool isDir) => isDir
        ? Max(Directory.GetCreationTime(path), Directory.GetLastWriteTime(path))
        : Max(File.GetCreationTime(path), File.GetLastWriteTime(path));

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static string SafeFull(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\'); }
        catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return path; }
    }

    /// <summary>Masaüstünü toplar ve yapılanları (simge konumlarıyla birlikte) geçmişe yazar.</summary>
    public static OrganizerResult Tidy(string desktop, string archive, string historyDir,
                                       IReadOnlyDictionary<string, IconPosition> positions = null,
                                       bool includeFolders = false, bool includeShortcuts = false,
                                       ICollection<string> skipCategories = null,
                                       IList<TidyRule> rules = null,
                                       DateTime? changedBefore = null,
                                       string batch = null)
    {
        var result = new OrganizerResult();
        var created = new List<string>(); // bu toplamanın oluşturduğu klasörler; geri alırken yalnızca bunlar silinir
        string journal = null;
        foreach (var move in Plan(desktop, archive, includeFolders, includeShortcuts, skipCategories, rules, changedBefore))
        {
            try
            {
                var dirsBefore = created.Count;
                CreateDirectoryRecorded(Path.GetDirectoryName(move.Destination), created);
                var target = UniquePath(move.Destination);
                // Taşımadan ÖNCE geçmişe yazılır: toplama yarıda kalırsa (elektrik kesintisi, kapanma) taşınmış
                // dosyalar yine "Geri al" ile geri gelir. Taşınamayanlar geri alırken "bulunamadı" sayılıp atlanır.
                journal ??= NewSession(historyDir, batch);
                File.AppendAllLines(journal, created.Skip(dirsBefore).Select(d => DirPrefix + d)
                    .Append(FormatMove(new MoveRecord { Source = move.Source, Destination = target })));
                MovePath(move.Source, target);
                result.Moved.Add(new MoveRecord
                {
                    Source = move.Source,
                    Destination = target,
                    Position = positions != null && positions.TryGetValue(move.Source, out var p) ? p : null,
                });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                result.Failed.Add((move.Source, ex.Message));
            }
        }
        if (result.Moved.Count > 0)
        {
            // Kesin kayıt (simge konumlarıyla ve yalnızca gerçekten taşınanlarla) geçici kaydın yerine geçer.
            SafeFile.WriteAllLines(journal, SessionLines(result.Moved, created, batch));
            TrimSessions(historyDir);
        }
        else
        {
            if (journal != null)
                File.Delete(journal);
            foreach (var dir in created.AsEnumerable().Reverse())
                TryDeleteIfEmpty(dir);
        }
        return result;
    }

    /// <summary>Klasörü (eksik üst klasörleriyle) oluşturur ve yeni oluşanları kaydeder.</summary>
    private static void CreateDirectoryRecorded(string dir, List<string> created)
    {
        var missing = new Stack<string>();
        for (var d = dir; d != null && !Directory.Exists(d); d = Path.GetDirectoryName(d))
            missing.Push(d);
        Directory.CreateDirectory(dir);
        foreach (var d in missing)
            if (!created.Contains(d, StringComparer.OrdinalIgnoreCase))
                created.Add(d);
    }

    public static bool CanUndo(string historyDir) => LatestSession(historyDir) != null;

    /// <summary>Geri alınabilecek son toplamanın zamanı ve taşınan öğe sayısı; yoksa null.</summary>
    public static (DateTime When, int Count)? LatestSessionInfo(string historyDir)
    {
        var session = LatestSession(historyDir);
        if (session == null)
            return null;
        try
        {
            return (SessionTime(session), ReadSession(session, out _, out _).Count);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Son toplamayı geri alır. Dönen kayıtlarda Destination = dosyanın masaüstündeki yeni (eski) yeri,
    /// Position = toplamadan önceki simge konumu.
    /// </summary>
    /// <summary>Geri alırken: dosya artık arşivde yok (kullanıcı silmiş ya da taşımış).</summary>
    public const string GoneError = "gone";
    /// <summary>Geri alırken: dosyanın ya da eski yerinin sürücüsü şu an takılı değil.</summary>
    public const string DriveError = "drive";

    public static OrganizerResult UndoLast(string historyDir, string archive)
    {
        var result = new OrganizerResult();
        var session = LatestSession(historyDir);
        if (session == null)
            return result;

        var moves = ReadSession(session, out var createdDirs, out var recordsDirs);
        var retry = new List<MoveRecord>(); // geri getirilemeyen ama hâlâ yerinde duranlar (ör. o an açık bir dosya)
        var waiting = new List<MoveRecord>(); // sürücüsü takılı olmayanlar
        foreach (var move in moves.AsEnumerable().Reverse())
        {
            if (!File.Exists(move.Destination) && !Directory.Exists(move.Destination))
            {
                // Hiç taşınmamış (toplama tam o anda kesildi; kayıt taşımadan önce yazılır): dosya zaten yerinde.
                if ((File.Exists(move.Source) || Directory.Exists(move.Source)) && DriveReady(move.Destination))
                    continue;
                // Sürücü takılı değilse (ör. kurala hedef olan USB bellek) kayıt silinmez; takılınca geri alınabilir.
                if (!DriveReady(move.Destination) || !DriveReady(move.Source))
                {
                    result.Failed.Add((move.Destination, DriveError));
                    waiting.Insert(0, move);
                }
                else
                    result.Failed.Add((move.Destination, GoneError));
                continue;
            }
            try
            {
                var target = UniquePath(move.Source);
                MovePath(move.Destination, target);
                result.Moved.Add(new MoveRecord { Source = move.Destination, Destination = target, Position = move.Position });
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                result.Failed.Add((move.Destination, ex.Message));
                retry.Insert(0, move); // oturumdaki sırası korunsun
            }
        }

        // Geri getirilemeyenler kayıtta kalır: "Geri al"a yeniden basılınca tekrar denenir.
        if (retry.Count > 0)
            RewriteSession(session, moves.Where(m => retry.Contains(m) || waiting.Contains(m)));
        else if (waiting.Count > 0)
        {
            // Yalnızca takılı olmayan sürücüdekiler kaldı: kayıt kenara alınır (.usb). Böylece daha eski toplamalar
            // geri alınabilir; sürücü takılınca kayıt kendiliğinden geri gelir (bkz. ReviveParked).
            RewriteSession(session, waiting);
            var parked = Path.ChangeExtension(session, ParkedExtension);
            if (File.Exists(parked))
                File.Delete(parked);
            File.Move(session, parked);
        }
        else
            File.Delete(session);

        // Boş kalan klasörler: yeni oturumlar hangi klasörleri kendisinin oluşturduğunu kaydeder ve yalnızca
        // onlar silinir (kullanıcının seçtiği D:\Okul gibi bir klasöre asla dokunulmaz). Eski oturumlarda bu
        // kayıt yoktur; onlarda dosyaların konduğu klasörler silinir. Kaynak klasör (İndirilenler) hiçbir
        // durumda silinmez. Masaüstü Arşivi tamamen boşaldıysa o da kaldırılır.
        var sources = new HashSet<string>(moves.Select(m => Path.GetDirectoryName(m.Source)), StringComparer.OrdinalIgnoreCase);
        var candidates = recordsDirs
            ? createdDirs.AsEnumerable().Reverse()
            : moves.Select(m => Path.GetDirectoryName(m.Destination)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in candidates)
            if (!sources.Contains(dir))
                TryDeleteIfEmpty(dir);
        if (!sources.Contains(archive))
            TryDeleteIfEmpty(archive);
        return result;
    }

    private static bool DriveReady(string path)
    {
        try { return Directory.Exists(Path.GetPathRoot(path)); }
        catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException) { return false; }
    }

    private static void TryDeleteIfEmpty(string dir)
    {
        try
        {
            if (dir != null && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static string UniquePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            return path;
        var dir = Path.GetDirectoryName(path);
        var isDir = Directory.Exists(path);
        var stem = isDir ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
        var ext = isDir ? "" : Path.GetExtension(path);
        for (var n = 2; ; n++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({n}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
                return candidate;
        }
    }

    private static void MovePath(string from, string to)
    {
        if (Directory.Exists(from))
            Directory.Move(from, to);
        else
            File.Move(from, to);
    }

    // --- Geçmiş: her oturum bir .tsv dosyası (kaynak \t hedef \t x \t y) ---

    private const string ParkedExtension = ".usb";

    private static string LatestSession(string historyDir)
    {
        if (!Directory.Exists(historyDir))
            return null;
        ReviveParked(historyDir);
        return Directory.GetFiles(historyDir, "*.tsv").OrderBy(f => f, StringComparer.Ordinal).LastOrDefault();
    }

    /// <summary>Kenara alınmış kayıtlardan sürücüsü artık takılı olanları yeniden geri alınabilir yapar.</summary>
    private static void ReviveParked(string historyDir)
    {
        foreach (var parked in Directory.GetFiles(historyDir, "*" + ParkedExtension))
        {
            try
            {
                var session = Path.ChangeExtension(parked, ".tsv");
                if (!File.Exists(session) && ReadSession(parked, out _, out _).All(m => DriveReady(m.Destination) && DriveReady(m.Source)))
                    File.Move(parked, session);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }

    // "#v2" satırı oturumun oluşturduğu klasörleri ("#dir\t<yol>") kaydettiğini belirtir.
    private const string FormatLine = "#v2";
    private const string DirPrefix = "#dir\t";
    // Aynı anda yapılan toplamalar ("Her yeri topla") aynı parti kimliğini taşır ve birlikte geri alınır.
    private const string BatchPrefix = "#batch\t";

    /// <summary>Geri alınabilecek son toplamanın zamanı ve parti kimliği (yoksa null).</summary>
    public static (DateTime When, string Batch)? LatestSessionStamp(string historyDir)
    {
        var session = LatestSession(historyDir);
        if (session == null)
            return null;
        try
        {
            var batch = File.ReadLines(session).Take(4).FirstOrDefault(l => l.StartsWith(BatchPrefix, StringComparison.Ordinal))
                            ?.Substring(BatchPrefix.Length);
            return (SessionTime(session), batch);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
    }

    private static DateTime SessionTime(string session) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(session).Substring(0, Math.Min(19, Path.GetFileNameWithoutExtension(session).Length)),
                               "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed : File.GetLastWriteTime(session);

    /// <summary>Yeni bir oturum dosyası açar (yalnızca başlık satırlarıyla) ve yolunu döndürür.</summary>
    private static string NewSession(string historyDir, string batch)
    {
        Directory.CreateDirectory(historyDir);
        var name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".tsv";
        // Aynı milisaniyede iki toplama olursa (testlerde) öncekinin üzerine yazılmasın.
        while (File.Exists(Path.Combine(historyDir, name)))
            name = Path.GetFileNameWithoutExtension(name) + "0.tsv";
        var path = Path.Combine(historyDir, name);
        File.WriteAllLines(path, SessionLines(Array.Empty<MoveRecord>(), Array.Empty<string>(), batch));
        return path;
    }

    private static List<string> SessionLines(IEnumerable<MoveRecord> moves, IEnumerable<string> createdDirs, string batch)
    {
        var lines = new List<string> { FormatLine };
        if (!string.IsNullOrEmpty(batch))
            lines.Add(BatchPrefix + batch);
        lines.AddRange(createdDirs.Select(d => DirPrefix + d));
        lines.AddRange(moves.Select(FormatMove));
        return lines;
    }

    /// <summary>Oturumu yalnızca kalan taşımalarla yeniden yazar; baştaki #v2, #batch ve #dir satırları korunur.</summary>
    private static void RewriteSession(string session, IEnumerable<MoveRecord> remaining)
    {
        var lines = File.ReadAllLines(session).Where(l => l.StartsWith("#", StringComparison.Ordinal)).ToList();
        lines.AddRange(remaining.Select(FormatMove));
        SafeFile.WriteAllLines(session, lines);
    }

    private static string FormatMove(MoveRecord m) => string.Join("\t", m.Source, m.Destination,
        m.Position?.X.ToString(CultureInfo.InvariantCulture) ?? "",
        m.Position?.Y.ToString(CultureInfo.InvariantCulture) ?? "");

    private static void TrimSessions(string historyDir)
    {
        foreach (var old in Directory.GetFiles(historyDir, "*.tsv").OrderByDescending(f => f, StringComparer.Ordinal).Skip(MaxSessions))
            File.Delete(old);
    }

    private static List<MoveRecord> ReadSession(string file, out List<string> createdDirs, out bool recordsDirs)
    {
        var lines = File.ReadAllLines(file);
        recordsDirs = lines.Contains(FormatLine);
        createdDirs = lines.Where(l => l.StartsWith(DirPrefix, StringComparison.Ordinal))
                           .Select(l => l.Substring(DirPrefix.Length)).ToList();
        return lines
            .Where(line => !line.StartsWith("#", StringComparison.Ordinal))
            .Select(line => line.Split('\t'))
            .Where(cols => cols.Length >= 2)
            .Select(cols => new MoveRecord
            {
                Source = cols[0],
                Destination = cols[1],
                Position = cols.Length >= 4
                           && int.TryParse(cols[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
                           && int.TryParse(cols[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)
                    ? new IconPosition(x, y) : null,
            })
            .ToList();
    }
}
