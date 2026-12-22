using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TidyDesk;

/// <summary>
/// Kullanıcının kendi toplama kuralı: "adında fatura geçen .pdf dosyalarını Faturalar'a taşı" gibi.
/// Koşullar (ad ve uzantı) birlikte verilirse ikisinin de tutması gerekir; her birinin kendi içindeki
/// seçenekler ise "ya da" ile bağlanır (fatura, makbuz → ikisinden biri geçsin).
/// </summary>
public sealed class TidyRule
{
    public bool Enabled { get; set; } = true;

    /// <summary>Kuralın geçerli olduğu konumların kimlikleri (desktop, downloads, f1a2b3c4d). Boş = her yerde.</summary>
    public List<string> Locations { get; } = new();

    public bool Everywhere => Locations.Count == 0;

    /// <summary>Dosya adında geçmesi gereken kelimelerden biri (boşsa ada bakılmaz).</summary>
    public List<string> NameContains { get; } = new();

    /// <summary>Uzantılardan biri, noktalı ve küçük harfle (".pdf"). Boşsa uzantıya bakılmaz.</summary>
    public List<string> Extensions { get; } = new();

    /// <summary>
    /// Hedef: tam bir yol (D:\Okul\Ödevler) ya da arşivin içindeki bir klasör adı (Faturalar).
    /// </summary>
    public string Target { get; set; } = "";

    public bool HasCondition => NameContains.Count > 0 || Extensions.Count > 0;
    public bool IsValid => HasCondition && TargetFolderName(Target).Length > 0;
    public bool TargetIsPath => IsFullPath(Target);

    public bool AppliesTo(string locationId) =>
        Enabled && (Everywhere || Locations.Contains(locationId, StringComparer.OrdinalIgnoreCase));

    /// <summary>Kuralın, verilen arşivde dosyaları koyacağı klasör.</summary>
    public string TargetFolder(string archive) =>
        TargetIsPath ? Path.GetFullPath(Target) : Path.Combine(archive, TargetFolderName(Target));

    /// <summary>Kuralda bu uzantı açıkça yazılmış mı (kısayollar ancak böyle taşınır).</summary>
    public bool NamesExtension(string extension) => Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    public bool Matches(string fileName)
    {
        if (!HasCondition)
            return false;
        if (Extensions.Count > 0 && !NamesExtension(Path.GetExtension(fileName)))
            return false;
        if (NameContains.Count > 0)
        {
            // Büyük/küçük harf ve Türkçe karakter farkı gözetilmez: "odev" → "Ödev_3.pdf".
            var name = Fold(fileName);
            if (!NameContains.Any(word => name.IndexOf(Fold(word), StringComparison.Ordinal) >= 0))
                return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ yardımcılar

    /// <summary>
    /// Karşılaştırma için sadeleştirir: küçük harf, Türkçe harfler (ç ğ ı İ ö ş ü) ve diğer aksanlı harfler
    /// (é, ñ…) temel harfe indirgenir. .NET Türkçede ö/o'yu ayrı harf saydığı için elle yapılır.
    /// </summary>
    internal static string Fold(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var c in text.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue; // ayrışmış aksan işaretleri (ö = o + ¨, İ = I + ˙)
            sb.Append(c switch
            {
                'ı' or 'I' => 'i',
                _ => char.ToLowerInvariant(c),
            });
        }
        return sb.ToString();
    }

    /// <summary>"fatura, makbuz" → ["fatura", "makbuz"]. Dosya adında olamayan karakterler atılır.</summary>
    public static List<string> ParseWords(string text) =>
        (text ?? "").Split(',', ';')
            .Select(w => new string(w.Trim().Where(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0).ToArray()))
            .Where(w => w.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>"psd, .AI  jpg" → [".psd", ".ai", ".jpg"].</summary>
    public static List<string> ParseExtensions(string text) =>
        (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim().TrimStart('*').TrimStart('.').ToLowerInvariant())
            .Where(e => e.Length > 0 && e.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !e.Contains('.'))
            .Select(e => "." + e)
            .Distinct()
            .ToList();

    /// <summary>Arşiv içi klasör adı için geçersiz karakterleri temizler; tam yolu olduğu gibi bırakır.</summary>
    public static string CleanTarget(string text)
    {
        text = (text ?? "").Trim();
        if (IsFullPath(text))
            return text.TrimEnd('\\', '/').Length <= 3 ? text : text.TrimEnd('\\', '/');
        return TargetFolderName(text);
    }

    private static string TargetFolderName(string text)
    {
        if (IsFullPath(text))
            return text;
        var clean = new string((text ?? "").Where(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) < 0).ToArray());
        return clean.Trim().TrimEnd('.').Trim();
    }

    private static bool IsFullPath(string text) =>
        !string.IsNullOrWhiteSpace(text) && text.Length >= 3
        && ((char.IsLetter(text[0]) && text[1] == ':' && (text[2] == '\\' || text[2] == '/'))
            || text.StartsWith(@"\\", StringComparison.Ordinal));

    // ------------------------------------------------------------------ ayar dosyası satırı

    /// <summary>
    /// "rule=" satırının değeri: açık|konumlar|kelimeler|uzantılar|hedef. Konumlar "all" ya da virgüllü
    /// kimliklerdir. Dosya adı ve yol '|' içeremez.
    /// </summary>
    public string Serialize() => string.Join("|",
        Enabled ? "on" : "off",
        Everywhere ? "all" : string.Join(",", Locations),
        string.Join(",", NameContains),
        string.Join(",", Extensions),
        Target);

    public static TidyRule Parse(string value)
    {
        var parts = (value ?? "").Split('|');
        if (parts.Length < 5)
            return null;
        var rule = new TidyRule
        {
            Enabled = !parts[0].Trim().Equals("off", StringComparison.OrdinalIgnoreCase),
            Target = CleanTarget(parts[4]),
        };
        var scope = parts[1].Trim().ToLowerInvariant();
        if (scope != "all" && scope != "both") // "both": önceki sürümün "ikisinde de" kaydı = her yerde
            rule.Locations.AddRange(scope.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                         .Select(x => x.Trim()).Where(x => x.Length > 0).Distinct());
        rule.NameContains.AddRange(ParseWords(parts[2]));
        rule.Extensions.AddRange(ParseExtensions(parts[3]));
        return rule.IsValid ? rule : null;
    }

    public TidyRule Clone() => Parse(Serialize()) ?? new TidyRule();
}
