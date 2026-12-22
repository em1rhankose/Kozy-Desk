using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace TidyDesk;

/// <summary>
/// Ayar ve kayıt dosyalarını yarım kalmayacak biçimde yazar ve okur. Yazma sırasında elektrik
/// kesilir ya da program kapanırsa eski dosya olduğu gibi kalır (önce yanına yazılır, sonra yer değiştirilir).
/// </summary>
public static class SafeFile
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public static void WriteAllLines(string path, IEnumerable<string> lines) =>
        Write(path, tmp => File.WriteAllLines(tmp, lines, Utf8));

    public static void WriteAllText(string path, string text) =>
        Write(path, tmp => File.WriteAllText(tmp, text, Utf8));

    private static void Write(string path, Action<string> writeTemp)
    {
        var tmp = path + ".tmp";
        writeTemp(tmp);
        // Diske gerçekten yazılsın; yoksa kesintide yeni dosya boş kalabilir.
        using (var fs = new FileStream(tmp, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            fs.Flush(true);
        Retry(() =>
        {
            if (File.Exists(path))
                File.Replace(tmp, path, null, ignoreMetadataErrors: true);
            else
                File.Move(tmp, path);
        });
    }

    /// <summary>
    /// Satırları okur; dosya yoksa null. Dosya o an başka bir program tarafından (ör. virüs tarayıcısı)
    /// tutuluyorsa kısa bir süre yeniden dener, yine olmazsa hata fırlatır: "okunamadı" asla "boş" sayılmaz.
    /// </summary>
    public static string[] ReadAllLines(string path)
    {
        string[] lines = null;
        try { Retry(() => lines = File.ReadAllLines(path)); }
        catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException) { return null; }
        return lines;
    }

    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (Exception ex) when ((ex is IOException && !(ex is FileNotFoundException) && !(ex is DirectoryNotFoundException)
                                        || ex is UnauthorizedAccessException) && attempt < 10)
            {
                Thread.Sleep(50 * attempt);
            }
        }
    }
}
