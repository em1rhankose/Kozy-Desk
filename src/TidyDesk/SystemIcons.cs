using System;
using Microsoft.Win32;

namespace TidyDesk;

/// <summary>
/// Geri Dönüşüm Kutusu, Bu Bilgisayar gibi masaüstü sistem simgeleri dosya değildir; Windows bunları
/// kullanıcı başına bir kayıt defteri değeriyle gizler (Ayarlar → Kişiselleştirme → Masaüstü simgeleri).
/// Masaüstü görünümünde "::{CLSID}" adıyla görünürler.
/// </summary>
internal static class SystemIcons
{
    private const string HideKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel";

    public static bool IsSystemIcon(string path) => path.StartsWith("::{", StringComparison.Ordinal);

    /// <summary>
    /// Store paketinde kayıt defterine yazılanlar paketin kendi kopyasına gider (sanallaştırma) ve Explorer onları
    /// görmez; bu yüzden pakette sistem simgeleri TidyDesk'ten gizlenemez, Windows ayarlarına yönlendirilir.
    /// Daha önce gizlenmiş olanları geri getirmek her zaman denenir.
    /// </summary>
    public static bool CanHide => !Edition.IsPackaged;

    /// <summary>Windows'un "Masaüstü simgesi ayarları"nın bulunduğu Temalar sayfasını açar (paketin dışında çalışır).</summary>
    public static void OpenWindowsSettings()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:themes") { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { }
    }

    /// <summary>Durumu değiştirdiyse true; zaten istenen durumdaysa ya da yazılamadıysa false.</summary>
    public static bool TrySetHidden(string path, bool hidden)
    {
        var clsid = path.Substring(2); // "{...}"
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(HideKey);
            var current = key.GetValue(clsid) is int v && v == 1;
            if (current == hidden)
                return false;
            key.SetValue(clsid, hidden ? 1 : 0, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException
                                   || ex is System.IO.IOException)
        {
            return false;
        }
    }
}
