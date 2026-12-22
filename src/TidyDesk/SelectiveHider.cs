using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TidyDesk;

/// <summary>
/// Yalnızca seçili masaüstü öğelerini gizler. Windows tek tek simge gizlemeyi desteklemediği için
/// öğeye "Gizli" özniteliği verilir; Explorer gizli dosyaları masaüstünde göstermez.
/// Hangi öğeleri <em>bizim</em> gizlediğimiz (ve simge konumları) bir durum dosyasına yazılır,
/// böylece kullanıcının zaten gizli olan dosyalarına asla dokunulmaz.
/// </summary>
public static class SelectiveHider
{
    /// <summary>Şu an TidyDesk tarafından gizlenmiş öğe var mı?</summary>
    public static bool IsActive(string stateFile) => ReadState(stateFile).Count > 0;

    /// <summary>TidyDesk'in gizlediği öğelerin tam yolları.</summary>
    public static HashSet<string> HiddenPaths(string stateFile) =>
        new(ReadState(stateFile).Select(s => s.Path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Verilen adlardaki masaüstü öğelerini gizler. Gizlenen yolları döndürür.</summary>
    public static List<string> Hide(string desktop, IEnumerable<string> names, string stateFile,
                                    IReadOnlyDictionary<string, IconPosition> positions = null)
    {
        var state = ReadState(stateFile);
        var known = new HashSet<string>(state.Select(s => s.Path), StringComparer.OrdinalIgnoreCase);
        IconPosition? PositionOf(string path) => positions != null && positions.TryGetValue(path, out var p) ? p : null;

        // Gizlenecekler: TidyDesk'in henüz gizlemediği, var olan ve kullanıcının kendisinin gizlemediği öğeler.
        var candidates = new List<string>();
        foreach (var name in names)
        {
            var path = Resolve(desktop, name);
            if (!known.Add(path))
                continue;
            try
            {
                if (SystemIcons.IsSystemIcon(path) && SystemIcons.CanHide
                    || !SystemIcons.IsSystemIcon(path) && (File.Exists(path) || Directory.Exists(path)) && !File.GetAttributes(path).HasFlag(FileAttributes.Hidden))
                    candidates.Add(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
        if (candidates.Count == 0)
            return new List<string>();

        // Önce kayda yazılır, sonra gizlenir: arada program kapanırsa ya da kayıt yazılamazsa hiçbir dosya
        // kaydı olmadan gizli kalmaz ("Göster" hepsini geri getirir).
        WriteState(stateFile, state.Concat(candidates.Select(c => (c, PositionOf(c)))).ToList());

        var hidden = new List<string>();
        foreach (var path in candidates)
        {
            try
            {
                if (SystemIcons.IsSystemIcon(path))
                {
                    if (SystemIcons.TrySetHidden(path, true))
                        hidden.Add(path);
                    continue;
                }
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
                hidden.Add(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        if (hidden.Count != candidates.Count)
            WriteState(stateFile, state.Concat(hidden.Select(h => (h, PositionOf(h)))).ToList());
        return hidden;
    }

    /// <summary>TidyDesk'in gizlediği her şeyi görünür yapar; yolları ve eski simge konumlarını döndürür.</summary>
    public static List<(string Path, IconPosition? Position)> Restore(string stateFile)
    {
        var restored = new List<(string, IconPosition?)>();
        var failed = new List<(string Path, IconPosition? Position)>(); // kayıtta kalır, bir sonraki "Göster"de yeniden denenir
        foreach (var (path, position) in ReadState(stateFile))
        {
            try
            {
                if (SystemIcons.IsSystemIcon(path))
                {
                    SystemIcons.TrySetHidden(path, false);
                    restored.Add((path, position));
                    continue;
                }
                if (!File.Exists(path) && !Directory.Exists(path))
                    continue; // silinmiş ya da taşınmış
                var attributes = File.GetAttributes(path);
                File.SetAttributes(path, attributes & ~FileAttributes.Hidden);
                restored.Add((path, position));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                failed.Add((path, position));
            }
        }
        WriteState(stateFile, failed);
        return restored;
    }

    /// <summary>TidyDesk'in şu an gizlediği öğeler ve gizlenmeden önceki simge konumları.</summary>
    public static List<(string Path, IconPosition? Position)> HiddenItems(string stateFile) => ReadState(stateFile);

    /// <summary><see cref="Resolve"/>'un tersi: tam yolu ayarlar dosyasındaki biçime çevirir.</summary>
    public static string ToKey(string desktop, string path) =>
        !SystemIcons.IsSystemIcon(path)
        && string.Equals(Path.GetDirectoryName(path), desktop.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(path) : path;

    /// <summary>
    /// Ayarlardaki bir kaydı tam yola çevirir: kullanıcının masaüstündeki öğeler yalnızca adıyla,
    /// ortak masaüstündeki öğeler tam yoluyla, sistem simgeleri "::{CLSID}" biçiminde saklanır.
    /// </summary>
    public static string Resolve(string desktop, string name) =>
        SystemIcons.IsSystemIcon(name) || Path.IsPathRooted(name) ? name : Path.Combine(desktop, name);

    // --- Durum dosyası: her satır "yol \t x \t y" ---

    private static List<(string Path, IconPosition? Position)> ReadState(string stateFile)
    {
        // Okunamıyorsa hata fırlatılır: kayıt boş sanılırsa gizlenmiş dosyalar unutulurdu.
        var lines = SafeFile.ReadAllLines(stateFile);
        if (lines == null)
            return new();
        return lines
            .Select(line => line.Split('\t'))
            .Where(cols => cols[0].Length > 0)
            .Select(cols => (cols[0], cols.Length >= 3
                                      && int.TryParse(cols[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
                                      && int.TryParse(cols[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)
                ? new IconPosition(x, y) : (IconPosition?)null))
            .ToList();
    }

    private static void WriteState(string stateFile, List<(string Path, IconPosition? Position)> state)
    {
        if (state.Count == 0)
        {
            if (File.Exists(stateFile))
                File.Delete(stateFile);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(stateFile));
        SafeFile.WriteAllLines(stateFile, state.Select(s => string.Join("\t", s.Path,
            s.Position?.X.ToString(CultureInfo.InvariantCulture) ?? "",
            s.Position?.Y.ToString(CultureInfo.InvariantCulture) ?? "")));
    }
}
