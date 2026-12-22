using System;
using System.Collections.Generic;
using System.Threading;

namespace TidyDesk;

/// <summary>
/// Aynı anda yalnızca bir TidyDesk işinin masaüstüne ve kayıt dosyalarına dokunmasını sağlar.
/// Görev çubuğu düğmesine çift tıklanınca ya da otomatik toplama tam o anda başlayınca iki işlem
/// birbirinin kaydını bozmasın diye işler sırayla yapılır. Kilit tutulurken uyarı kutusu açılmaz:
/// mesajlar kilit bırakılınca gösterilir, böylece açık kalan bir kutu diğer tıklamaları bekletmez.
/// Aynı iş parçacığı kilidi iç içe alabilir.
/// </summary>
internal sealed class CommandLock : IDisposable
{
    private static readonly Mutex Mutex = new(false, @"Local\KozyDesk.Command");
    private static readonly List<Action> Deferred = new();
    [ThreadStatic] private static int _depth;
    private bool _owned;

    /// <summary>Bu iş parçacığı şu an kilidi tutuyor mu.</summary>
    public static bool Held => _depth > 0;

    /// <summary>Kilidi alır; başka bir TidyDesk işi sürüyorsa en fazla <paramref name="wait"/> kadar bekler.</summary>
    public static CommandLock Take(TimeSpan wait)
    {
        var l = new CommandLock();
        try { l._owned = Mutex.WaitOne(wait); }
        catch (AbandonedMutexException) { l._owned = true; } // önceki işlem yarıda kapanmış: kilit artık bizim
        if (l._owned)
            _depth++;
        return l;
    }

    public static CommandLock Take() => Take(TimeSpan.FromMinutes(2));

    /// <summary>
    /// Ayarlar penceresi için: kilidi alır, alınamazsa (başka bir iş 2 dakikadır sürüyor) işi yapmadan
    /// "biraz sonra yeniden dene" hatası verir. Kilitsiz devam edip aynı dosyaya aynı anda yazmaz.
    /// </summary>
    public static CommandLock TakeOrThrow()
    {
        var l = Take();
        if (!l.Owned)
            throw new System.IO.IOException(Strings.Busy);
        return l;
    }

    /// <summary>Kilit alınabildi mi (alınamadıysa iş yapılmamalı).</summary>
    public bool Owned => _owned;

    /// <summary>Kilit tutuluyorsa işi kilit bırakılana kadar erteler, değilse hemen yapar.</summary>
    public static void WhenFree(Action action)
    {
        if (!Held) { action(); return; }
        lock (Deferred) Deferred.Add(action);
    }

    public void Dispose()
    {
        if (!_owned)
            return;
        _owned = false;
        _depth--;
        Mutex.ReleaseMutex();
        if (_depth > 0)
            return;
        List<Action> pending;
        lock (Deferred) { pending = new List<Action>(Deferred); Deferred.Clear(); }
        foreach (var action in pending)
            action();
    }
}
