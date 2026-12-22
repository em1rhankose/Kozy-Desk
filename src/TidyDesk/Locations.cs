using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TidyDesk;

public enum LocationKind { Desktop, Downloads, Custom }

/// <summary>
/// Toplanabilen bir yer: masaüstü (dosyalar "Masaüstü Arşivi"ne gider, simge konumları korunur),
/// İndirilenler ya da kullanıcının eklediği bir klasör (bu ikisi kendi içindeki tür klasörlerine toplanır).
/// Her konumun kendi geçmişi vardır; birini geri almak diğerine dokunmaz.
/// </summary>
public sealed class Location
{
    public const string DesktopId = "desktop";
    public const string DownloadsId = "downloads";

    public string Id { get; set; }
    public LocationKind Kind { get; set; }
    public string Path { get; set; }
    /// <summary>Dosyaların toplanacağı klasör: masaüstünde arşiv, diğerlerinde klasörün kendisi.</summary>
    public string Archive { get; set; }
    public string HistoryDir { get; set; }

    public string DisplayName => Kind switch
    {
        LocationKind.Desktop => Strings.ScopeDesktop,
        LocationKind.Downloads => Strings.ScopeDownloads,
        _ => FolderName(Path),
    };

    public bool Exists => Path != null && Directory.Exists(Path);

    internal static string FolderName(string path)
    {
        var trimmed = (path ?? "").TrimEnd('\\', '/');
        var name = System.IO.Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }

    /// <summary>Masaüstü, İndirilenler ve ayarlardaki kullanıcı klasörleri, bu sırayla.</summary>
    public static List<Location> All(Settings settings, string desktopDir, string archiveDir,
                                     string downloadsDir, string historyRoot)
    {
        var list = new List<Location>
        {
            new() { Id = DesktopId, Kind = LocationKind.Desktop, Path = desktopDir, Archive = archiveDir,
                    HistoryDir = historyRoot }, // eski sürümlerle uyum: masaüstü geçmişi kökte
        };
        if (downloadsDir != null)
            list.Add(new() { Id = DownloadsId, Kind = LocationKind.Downloads, Path = downloadsDir, Archive = downloadsDir,
                             HistoryDir = System.IO.Path.Combine(historyRoot, DownloadsId) });
        foreach (var folder in settings.Folders)
            list.Add(new() { Id = folder.Id, Kind = LocationKind.Custom, Path = folder.Path, Archive = folder.Path,
                             HistoryDir = System.IO.Path.Combine(historyRoot, folder.Id) });
        return list;
    }
}

/// <summary>Kullanıcının eklediği, toplanabilir bir klasör.</summary>
public sealed class CustomFolder
{
    public string Id { get; set; }
    public string Path { get; set; }

    public static string NewId() => "f" + Guid.NewGuid().ToString("N").Substring(0, 8);

    public static bool IsValidId(string id) =>
        id != null && id.Length == 9 && id[0] == 'f' && id.Skip(1).All(Uri.IsHexDigit);
}

public enum ScheduleMode { Off, EveryDays, AtLogon }

/// <summary>Bir konumun otomatik toplama zamanlaması.</summary>
public sealed class Schedule
{
    public ScheduleMode Mode { get; set; } = ScheduleMode.Off;
    /// <summary>Kaç günde bir (1 = her gün, 7 = haftada bir).</summary>
    public int Days { get; set; } = 1;
    public TimeSpan Time { get; set; } = new(18, 0, 0);
    /// <summary>Yalnızca bu kadar günden eski dosyalar taşınır (0 = yaş sınırı yok).</summary>
    public int MinAgeDays { get; set; } = 3;

    public const int MaxDays = 30;
    public const int MaxAgeDays = 365;

    public bool IsOn => Mode != ScheduleMode.Off;

    /// <summary>Taşınacak dosyaların en geç bu tarihte değişmiş olması gerekir.</summary>
    public DateTime CutoffFor(DateTime now) => now.AddDays(-MinAgeDays);

    /// <summary>"auto=" satırının değeri: konum|mod|gün|saat|yaş.</summary>
    public string Serialize(string locationId) => string.Join("|",
        locationId,
        Mode switch { ScheduleMode.EveryDays => "days", ScheduleMode.AtLogon => "logon", _ => "off" },
        Days.ToString(CultureInfo.InvariantCulture),
        Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
        MinAgeDays.ToString(CultureInfo.InvariantCulture));

    public static (string LocationId, Schedule Schedule)? Parse(string value)
    {
        var parts = (value ?? "").Split('|');
        if (parts.Length < 5 || parts[0].Trim().Length == 0)
            return null;
        var schedule = new Schedule
        {
            Mode = parts[1].Trim() switch { "days" => ScheduleMode.EveryDays, "logon" => ScheduleMode.AtLogon, _ => ScheduleMode.Off },
        };
        if (int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var days))
            schedule.Days = Math.Max(1, Math.Min(MaxDays, days));
        if (TryParseTime(parts[3], out var time))
            schedule.Time = time;
        if (int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var age))
            schedule.MinAgeDays = Math.Max(0, Math.Min(MaxAgeDays, age));
        return (parts[0].Trim(), schedule);
    }

    /// <summary>"18:00", "9:5", "0930" gibi yazımları kabul eder.</summary>
    public static bool TryParseTime(string text, out TimeSpan time)
    {
        time = default;
        text = (text ?? "").Trim().Replace('.', ':');
        if (text.Length == 4 && text.All(char.IsDigit))
            text = text.Substring(0, 2) + ":" + text.Substring(2);
        var parts = text.Split(':');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            || h > 23 || m > 59)
            return false;
        time = new TimeSpan(h, m, 0);
        return true;
    }

    public Schedule Clone() => (Schedule)MemberwiseClone();
}

public enum FolderVerdict { Ok, Warn, Blocked }

/// <summary>
/// Kullanıcının eklemek istediği klasörün güvenli olup olmadığına karar verir. Sistem ve program
/// klasörleri hiç eklenemez; proje ya da program klasörüne benzeyenler için uyarı verilir.
/// </summary>
public static class FolderSafety
{
    private static readonly string[] ProjectMarkers =
    {
        ".git", ".svn", ".hg", "package.json", "node_modules", "pom.xml", "build.gradle", "Cargo.toml", "go.mod",
        "pyproject.toml", "requirements.txt", "CMakeLists.txt", "Makefile", ".vs", ".idea", ".vscode",
        "steam_appid.txt", "Assets", "ProjectSettings", // Unity
    };
    private static readonly string[] ProjectExtensions = { ".sln", ".csproj", ".vcxproj", ".uproject", ".xcodeproj" };

    /// <param name="protectedRoots">
    /// Korunan klasörler. WholeTree = true ise içleri de eklenemez (Windows, Program Files, AppData);
    /// false ise yalnızca kendisi (C:\Users, C:\Users\ad: içindeki Belgeler eklenebilir).
    /// </param>
    public static (FolderVerdict Verdict, string Reason) Check(string path, IEnumerable<string> existingLocations,
                                                                IEnumerable<(string Path, bool WholeTree)> protectedRoots)
    {
        string full;
        try { full = System.IO.Path.GetFullPath(path).TrimEnd('\\'); }
        catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
        {
            return (FolderVerdict.Blocked, Strings.FolderInvalid);
        }
        if (!Directory.Exists(full))
            return (FolderVerdict.Blocked, Strings.FolderInvalid);

        // Sürücü kökü (C:\) ya da ağ paylaşımının kökü.
        var root = System.IO.Path.GetPathRoot(full)?.TrimEnd('\\');
        if (string.Equals(root, full, StringComparison.OrdinalIgnoreCase))
            return (FolderVerdict.Blocked, Strings.FolderIsDriveRoot);

        foreach (var existing in existingLocations.Where(e => e != null))
        {
            var other = Normalize(existing);
            if (string.Equals(other, full, StringComparison.OrdinalIgnoreCase))
                return (FolderVerdict.Blocked, Strings.FolderAlreadyAdded);
            if (IsInside(full, other) || IsInside(other, full))
                return (FolderVerdict.Blocked, Strings.FolderOverlaps(Location.FolderName(other)));
        }

        // Windows, Program Files, AppData, kullanıcı klasörünün kendisi…: bu klasörler ya da içleri.
        foreach (var (rootPath, wholeTree) in protectedRoots.Where(p => !string.IsNullOrEmpty(p.Path)))
        {
            var p = Normalize(rootPath);
            if (string.Equals(p, full, StringComparison.OrdinalIgnoreCase) || (wholeTree && IsInside(full, p)))
                return (FolderVerdict.Blocked, Strings.FolderIsSystem);
        }

        try
        {
            var names = Directory.EnumerateFileSystemEntries(full).Select(System.IO.Path.GetFileName).ToList();
            if (names.Any(n => ProjectMarkers.Contains(n, StringComparer.OrdinalIgnoreCase)
                               || ProjectExtensions.Contains(System.IO.Path.GetExtension(n), StringComparer.OrdinalIgnoreCase)))
                return (FolderVerdict.Warn, Strings.FolderLooksLikeProject);
            var exes = names.Count(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            var dlls = names.Count(n => n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
            if (exes > 0 && dlls > 0)
                return (FolderVerdict.Warn, Strings.FolderLooksLikeProgram);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return (FolderVerdict.Blocked, Strings.FolderNoAccess);
        }
        return (FolderVerdict.Ok, null);
    }

    /// <summary>Windows'un korunması gereken klasörleri.</summary>
    public static IEnumerable<(string Path, bool WholeTree)> DefaultProtectedRoots()
    {
        foreach (var f in new[]
        {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
        })
            yield return (Environment.GetFolderPath(f), true);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            yield return (profile, false);
            yield return (System.IO.Path.GetDirectoryName(profile), false); // C:\Users
            yield return (System.IO.Path.Combine(profile, "AppData"), true);
        }
    }

    private static string Normalize(string p)
    {
        try { return System.IO.Path.GetFullPath(p).TrimEnd('\\'); }
        catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { return p; }
    }

    private static bool IsInside(string path, string parent) =>
        path.StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase);
}
