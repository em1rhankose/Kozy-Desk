using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace TidyDesk;

/// <summary>Ücretsiz ve Pro sürümler arasında ayrılan özellikler.</summary>
public enum Feature
{
    /// <summary>Sadece seçtiklerimi gizleme.</summary>
    SelectiveHide,
    /// <summary>Kayıtlı düzenler.</summary>
    Layouts,
    /// <summary>Düzenimi kurtar (ücretsiz).</summary>
    LayoutRecovery,
    /// <summary>Masaüstünü toplama.</summary>
    Tidy,
    TidyDownloads,
    CustomRules,
    CustomFolders,
    AutoTidy,
}

/// <summary>
/// Hangi özelliğin açık olduğuna karar veren tek yer.
/// <list type="bullet">
/// <item>Ücretsiz: tek tıkla bütün simgeleri gizle/göster ve Düzenimi kurtar. Geri alma ve TidyDesk'in gizlediklerini
/// geri getirme hiçbir zaman kilitlenmez (bunlar <see cref="Feature"/> değildir): Pro iade edilse bile dosyalar mahsur kalmaz.</item>
/// <item>Pro: toplama, kurallar, klasörler, otomatik toplama, seçerek gizleme, kayıtlı düzenler.</item>
/// </list>
/// Uygulama ücretsiz yayınlandığı için şu an her derleme Pro'dur; TIDYDESK_EDITION=free ile kilitli sürüm denenebilir.
/// </summary>
public static class Edition
{
    private static bool? _isPro;

    public static bool Allows(Feature feature) => feature == Feature.LayoutRecovery || IsPro;

    /// <summary>Pro açık mı. İlk soruda bir kez belirlenir (Store'a sorma ~25 ms).</summary>
    public static bool IsPro => _isPro ??= Detect();

    /// <summary>Bu işlemde sürüm zaten belirlendi mi (Store'a soruldu mu).</summary>
    public static bool IsKnown => _isPro.HasValue;

    /// <summary>Testler ve satın almadan sonra: değeri verir ya da (null) yeniden belirlenmesini sağlar.</summary>
    internal static void Override(bool? isPro) => _isPro = isPro;

    /// <summary>Program Store paketinden mi çalışıyor (paket kimliği var mı).</summary>
    public static bool IsPackaged
    {
        get
        {
            try
            {
                var length = 0;
                return GetCurrentPackageFullName(ref length, null) != AppModelErrorNoPackage;
            }
            catch (EntryPointNotFoundException) { return false; }
        }
    }

    private static bool Detect()
    {
        // Kozy Desk ücretsiz yayınlanıyor (Aralık 2026): her derlemede bütün özellikler açık, Store lisansına bakılmaz.
        // Kilitli sürüm testleri için TIDYDESK_EDITION=free kullanılabilir. İleride ücretli sürüme dönülürse
        // Store derlemesi yeniden StoreLicense.IsFullLicense() sonucunu kullanmalı (git geçmişinde: 1acec78).
        var env = Environment.GetEnvironmentVariable("TIDYDESK_EDITION");
        return !string.Equals(env, "free", StringComparison.OrdinalIgnoreCase);
    }

    private const int AppModelErrorNoPackage = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref int length, char[] name);
}

/// <summary>
/// Store lisansı ve satın alma. Windows.Services.Store yalnızca gerektiğinde yüklenir (NoInlining);
/// tek tıkla gizle/göster bu koda hiç girmez.
/// </summary>
internal static class StoreLicense
{
    public enum PurchaseResult { Purchased, AlreadyOwned, Cancelled, NotAvailable, Failed }

    /// <summary>Uygulama satın alınmış mı (deneme değil). Store'a ulaşılamazsa ücretsiz kabul edilir.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool IsFullLicense()
    {
        try
        {
            var task = Windows.Services.Store.StoreContext.GetDefault().GetAppLicenseAsync().AsTask();
            if (!task.Wait(TimeSpan.FromSeconds(5)))
                return false;
            var license = task.Result;
            return license != null && license.IsActive && !license.IsTrial;
        }
        catch (Exception ex) when (ex is COMException || ex is InvalidOperationException || ex is AggregateException
                                   || ex is UnauthorizedAccessException || ex is TypeLoadException)
        {
            return false;
        }
    }

    /// <summary>Store'un satın alma penceresini açar (uygulamanın kendisi: denemeden tam sürüme geçiş).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<PurchaseResult> PurchaseAsync(IntPtr owner)
    {
        if (!Edition.IsPackaged)
            return PurchaseResult.NotAvailable;
        try
        {
            var context = Windows.Services.Store.StoreContext.GetDefault();
            // Masaüstü uygulamasında Store penceresinin hangi pencereye ait olduğu söylenmelidir.
            ((IInitializeWithWindow)(object)context).Initialize(owner);
            var product = await context.GetStoreProductForCurrentAppAsync();
            if (product.ExtendedError != null || product.Product == null)
                return PurchaseResult.Failed;
            var purchase = await product.Product.RequestPurchaseAsync();
            return purchase.Status switch
            {
                Windows.Services.Store.StorePurchaseStatus.Succeeded => PurchaseResult.Purchased,
                Windows.Services.Store.StorePurchaseStatus.AlreadyPurchased => PurchaseResult.AlreadyOwned,
                Windows.Services.Store.StorePurchaseStatus.NotPurchased => PurchaseResult.Cancelled,
                _ => PurchaseResult.Failed,
            };
        }
        catch (Exception ex) when (ex is COMException || ex is InvalidOperationException || ex is InvalidCastException
                                   || ex is UnauthorizedAccessException)
        {
            return PurchaseResult.Failed;
        }
    }

    [ComImport, Guid("3E68D4BD-7135-4D10-8018-9FB6D9F33FA1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithWindow
    {
        void Initialize(IntPtr hwnd);
    }
}
