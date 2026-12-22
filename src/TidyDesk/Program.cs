using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Shell;

namespace TidyDesk;

/// <summary>
/// TidyDesk görev çubuğuna sabitlenmek için tasarlandı:
///   tek tık                        → masaüstü simgelerini (ya da yalnızca seçilenleri) gizle / göster
///   sağ tık → Masaüstünü topla     → dağınık dosyaları türlerine göre arşivle
///   sağ tık → Geri al              → dosyaları eski yerlerine (aynı simge konumlarına) geri koy
///   sağ tık → (düzen adı)          → kaydedilmiş bir masaüstü düzenine geç
///   sağ tık → Düzenimi kurtar      → simgeler karıştıysa son düzgün düzeni geri getir
///   sağ tık → Ayarlar              → neyin gizlenip neyin toplanacağını seç, düzenleri yönet
/// Program işini yapıp hemen kapanır; arka planda hiçbir şey çalışmaz.
/// </summary>
internal static class Program
{
    internal static readonly string DataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KozyDesk");
    // Her yerin kendi toplama geçmişi var: masaüstünü geri almak İndirilenler'e dokunmaz, tersi de.
    // Masaüstü geçmişi eski sürümlerle uyum için "history" klasörünün kendisinde durur.
    internal static readonly string HistoryDir = Path.Combine(DataDir, "history");
    internal static readonly string SettingsFile = Path.Combine(DataDir, "settings.txt");
    internal static readonly string HiddenStateFile = Path.Combine(DataDir, "hidden.txt");
    internal static readonly string LayoutsDir = Path.Combine(DataDir, "layouts");
    internal static readonly string AutoLayoutsDir = Path.Combine(LayoutsDir, "auto");
    internal static readonly string DesktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    internal static readonly string PublicDesktopDir = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
    /// <summary>
    /// Masaüstü arşivi. Dil değiştirilmişse eski dildeki arşiv kullanılmaya devam eder; masaüstünde
    /// ikinci bir arşiv klasörü açılmaz.
    /// </summary>
    internal static string ArchiveDir => ArchiveIn(DesktopDir);

    internal static string ArchiveIn(string desktop)
    {
        var current = Path.Combine(desktop, Strings.ArchiveFolder);
        if (Directory.Exists(current))
            return current;
        foreach (var name in Strings.ArchiveFolderInAllLanguages())
        {
            var other = Path.Combine(desktop, name);
            if (Directory.Exists(other))
                return other;
        }
        return current;
    }
    internal static string ExePath => Assembly.GetExecutingAssembly().Location;

    /// <summary>Store paketinde komut satırından çağrılan ad (AppxManifest.xml'deki AppExecutionAlias).</summary>
    internal const string AliasName = "KozyDesk.exe";

    /// <summary>
    /// Görev çubuğu menüsünün ve zamanlanmış otomatik toplamanın programı başlattığı yol. Store paketinde exe'nin
    /// klasörü her güncellemede değişir ve exe doğrudan başlatılırsa paket kimliği (dolayısıyla Store lisansı) olmaz;
    /// bu yüzden değişmeyen "uygulama takma adı" kullanılır. Paket dışında exe'nin kendisi.
    /// </summary>
    internal static string LaunchPath
    {
        get
        {
            if (Edition.IsPackaged)
            {
                var alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                         "Microsoft", "WindowsApps", AliasName);
                if (File.Exists(alias))
                    return alias;
            }
            return ExePath;
        }
    }

    /// <summary>
    /// İndirilenler klasörü. Kullanıcı onu başka bir yere (ör. D:\) taşımış olabileceği için Windows'a sorulur.
    /// </summary>
    internal static string DownloadsDir
    {
        get
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B"); // FOLDERID_Downloads
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var ptr) != 0)
                return null;
            try { return Marshal.PtrToStringUni(ptr); }
            finally { Marshal.FreeCoTaskMem(ptr); }
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>Görev çubuğu menüsünde gösterilecek en fazla düzen sayısı.</summary>
    private const int MaxLayoutsInMenu = 8;

    [STAThread]
    private static int Main(string[] args)
    {
        var command = args.FirstOrDefault()?.TrimStart('-', '/').ToLowerInvariant() ?? "toggle";
        // Zamanlanmış görev sessiz çalışır: hiçbir durumda ekrana uyarı kutusu açmaz.
        _quiet = command == "auto";
        try
        {
            Strings.SetLanguage(Settings.ReadLanguage(SettingsFile));
            if (command == "settings")
            {
                using (var l = CommandLock.Take())
                    if (l.Owned) EnsureJumpList();
                OpenSettings(); // pencere açıkken kilit tutulmaz; tek tık çalışmaya devam eder
                using (var l = CommandLock.Take())
                    if (l.Owned) EnsureJumpList(); // düzen listesi değişmiş olabilir
                return 0;
            }

            // Komut kilit altında yapılır; kilit bırakıldıktan sonra yapılacak iş (pencere, bildirim) "after"dadır.
            Action after = null;
            using (var l = CommandLock.Take())
            {
                if (!l.Owned)
                    return 3; // başka bir TidyDesk işi çok uzun sürdü; bu tıklama yok sayılır
                if (command != "archive")
                    SaveAutoSnapshot(); // "Düzenimi kurtar" için: değişiklik yapmadan önceki düzen
                EnsureJumpList(); // komuttan önce: hata yüzünden yarıda kalsa bile menü güncel olsun

                switch (command)
                {
                    case "toggle": after = SetHidden(null); EnsureJumpList(); break;
                    case "show": after = SetHidden(false); EnsureJumpList(); break;
                    case "hide": after = SetHidden(true); EnsureJumpList(); break;
                    case "tidy": after = ProOnly(Feature.Tidy, "TabTidy") ?? Do(Tidy); break;
                    case "tidy-all": after = ProOnly(Feature.Tidy, "TabTidy") ?? Do(TidyEverywhere); break;
                    case "undo": UndoLatest(); break;
                    // Belirli bir konum: desktop, downloads ya da eklenen klasörün kimliği.
                    case "tidy-folder": after = ProOnly(Feature.Tidy, "TabTidy") ?? Do(() => TidyLocationById(args.ElementAtOrDefault(1))); break;
                    case "undo-folder": UndoLocationById(args.ElementAtOrDefault(1)); break;
                    case "auto": after = AutoTidy(args.ElementAtOrDefault(1)); break;
                    // Önceki sürümlerin komutları (eski kısayollar ve betikler çalışmaya devam etsin).
                    case "tidy-downloads": after = ProOnly(Feature.TidyDownloads, "TabTidy") ?? Do(() => TidyLocationById(Location.DownloadsId)); break;
                    case "undo-downloads": UndoLocationById(Location.DownloadsId); break;
                    case "archive": OpenArchive(); break;
                    case "layout": after = ProOnly(Feature.Layouts, "TabLayouts") ?? Do(() => ApplyLayoutById(args.ElementAtOrDefault(1))); EnsureJumpList(); break;
                    case "recover": Recover(); EnsureJumpList(); break;
                    default:
                        ShowMessage("KozyDesk [toggle | show | hide | tidy | tidy-all | undo | tidy-folder <id> | undo-folder <id> | auto <id> | archive | settings | layout <id> | recover]",
                                    MB_ICONINFORMATION);
                        return 2;
                }
            }
            after?.Invoke();
            return 0;
        }
        catch (Exception ex)
        {
            if (_quiet)
                AutoLog.Write(DataDir, args.ElementAtOrDefault(1) ?? "", 0, 1, ex.Message);
            else
                ShowMessage($"{Strings.Error}\n\n{ex.Message}", MB_ICONERROR);
            return 1;
        }
    }

    private static bool _quiet;

    /// <summary>
    /// Özellik bu sürümde kapalıysa, kilit bırakıldıktan sonra Ayarlar'ı o özelliğin sayfasında açacak işi döndürür
    /// (orada ne işe yaradığı ve "Pro'ya geç" görünür). Açıksa null: komut normal yapılır.
    /// </summary>
    private static Action ProOnly(Feature feature, string tab) =>
        Edition.Allows(feature) ? null : () => OpenSettings(tab);

    /// <summary>İşi hemen yapar; switch içinde "?? Do(...)" ile kullanılır.</summary>
    private static Action Do(Action action)
    {
        action();
        return null;
    }

    // ------------------------------------------------------------------ Gizleme

    /// <param name="hide">true = gizle, false = göster, null = tersine çevir.</param>
    /// <returns>Kilit bırakıldıktan sonra yapılacak iş (henüz seçim yoksa Ayarlar'ı açmak) ya da null.</returns>
    private static Action SetHidden(bool? hide)
    {
        var settings = Settings.Load(SettingsFile);
        if (settings.HideMode == HideMode.Selected && !Edition.Allows(Feature.SelectiveHide))
        {
            // Pro değil (ör. iade edildi): TidyDesk'in gizlediklerini geri getirmek her zaman serbest; sonra tek tık
            // ücretsiz sürümdeki gibi bütün simgeleri gizler/gösterir.
            if (SelectiveHider.IsActive(HiddenStateFile))
            {
                Desktop.SetIconsVisible(true);
                RestoreSelected();
                if (hide != true)
                    return null;
            }
            settings.HideMode = HideMode.All;
        }
        if (settings.HideMode == HideMode.All)
        {
            if (hide is bool h) Desktop.SetIconsVisible(!h);
            else Desktop.ToggleIcons();
            return null;
        }

        var wantHide = hide ?? !SelectiveHider.IsActive(HiddenStateFile);
        if (wantHide && settings.HiddenNames.Count == 0)
            return () => OpenSettings("TabHide"); // henüz bir şey seçilmemiş: seçim ekranına götür
        Desktop.SetIconsVisible(true);
        if (wantHide) HideSelected(settings.HiddenNames);
        else RestoreSelected();
        return null;
    }

    // Simge düzeni her işlemde aynı yoldan korunur: önce konumlar kaydedilir, işlem yapılır,
    // Explorer değişikliği yansıtınca simgeler tek seferde doğru yerlerine konur.

    internal static void HideSelected(IEnumerable<string> names)
    {
        var before = Desktop.GetIconPositions();
        var hidden = SelectiveHider.Hide(DesktopDir, names, HiddenStateFile, before);
        Desktop.NotifyChanged(hidden);
        Desktop.WaitForItems(hidden, visible: false, TimeSpan.FromSeconds(2));
        foreach (var path in hidden)
            before.Remove(path);
        Desktop.PlaceIcons(before);
    }

    internal static void RestoreSelected()
    {
        var keep = Desktop.GetIconPositions();
        var restored = SelectiveHider.Restore(HiddenStateFile);
        var wanted = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, position) in restored)
            if (position is IconPosition pos)
                wanted[path] = pos;

        var paths = restored.Select(r => r.Path).ToList();
        Desktop.NotifyChanged(paths);
        Desktop.WaitForItems(paths, visible: true, TimeSpan.FromSeconds(2));
        Desktop.PlaceIcons(wanted, keep);
    }

    // ------------------------------------------------------------------ Toplama

    /// <summary>
    /// Geri alınabilecek bütün konumlar, sürümden bağımsız: Pro iade edilse bile İndirilenler'deki ya da bir
    /// klasördeki son toplama geri alınabilir.
    /// </summary>
    internal static List<Location> UndoableLocations(Settings settings) =>
        Location.All(settings, DesktopDir, ArchiveDir, DownloadsDir, HistoryDir);

    /// <summary>Bu sürümde toplanabilen konumlar.</summary>
    internal static List<Location> AllLocations(Settings settings) =>
        Location.All(settings, DesktopDir, ArchiveDir, DownloadsDir, HistoryDir)
                .Where(l => l.Kind == LocationKind.Desktop
                            || (l.Kind == LocationKind.Downloads && Edition.Allows(Feature.TidyDownloads))
                            || (l.Kind == LocationKind.Custom && Edition.Allows(Feature.CustomFolders)))
                .ToList();

    internal static Location FindLocation(Settings settings, string id) =>
        AllLocations(settings).FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Masaüstünü toplar (sağ tık → Masaüstünü topla).</summary>
    internal static void Tidy()
    {
        if (!Edition.Allows(Feature.Tidy))
            return;
        var settings = Settings.Load(SettingsFile);
        var result = TidyLocation(settings, FindLocation(settings, Location.DesktopId), NewBatch());
        ReportFailures(result);
    }

    /// <summary>Bütün konumları tek seferde toplar; hepsi aynı partidedir ve birlikte geri alınır.</summary>
    internal static void TidyEverywhere()
    {
        if (!Edition.Allows(Feature.Tidy))
            return;
        var settings = Settings.Load(SettingsFile);
        var batch = NewBatch();
        var all = new OrganizerResult();
        foreach (var location in AllLocations(settings).Where(l => l.Exists))
        {
            var result = TidyLocation(settings, location, batch);
            all.Moved.AddRange(result.Moved);
            all.Failed.AddRange(result.Failed);
        }
        ReportFailures(all);
    }

    /// <summary>Tek bir konumu toplar (Ayarlar'daki "Şimdi topla").</summary>
    internal static void TidyLocationById(string id)
    {
        if (!Edition.Allows(Feature.Tidy))
            return;
        var settings = Settings.Load(SettingsFile);
        var location = FindLocation(settings, id);
        if (location == null || !location.Exists)
        {
            ShowMessage(Strings.FolderMissing(location?.Path ?? id), MB_ICONWARNING);
            return;
        }
        ReportFailures(TidyLocation(settings, location, NewBatch()));
    }

    private static string NewBatch() => Guid.NewGuid().ToString("N").Substring(0, 12);

    /// <param name="changedBefore">Otomatik toplamada: yalnızca bu tarihten önce değişmiş dosyalar.</param>
    /// <param name="quiet">Otomatik toplamada: simgeleri görünür yapma.</param>
    private static OrganizerResult TidyLocation(Settings settings, Location location, string batch,
                                                DateTime? changedBefore = null, bool quiet = false)
    {
        if (location == null || !location.Exists)
            return new OrganizerResult();
        var rules = settings.RulesFor(location.Id);

        if (location.Kind != LocationKind.Desktop)
        {
            var result = Organizer.Tidy(location.Path, location.Archive, location.HistoryDir, positions: null,
                                        settings.TidyFolders, settings.TidyShortcuts, settings.SkippedCategories,
                                        rules, changedBefore, batch);
            Desktop.NotifyMoved(result.Moved); // açık bir Dosya Gezgini penceresi hemen güncellensin
            return result;
        }

        if (!quiet)
            Desktop.SetIconsVisible(true); // toplanırken sonucu görmek güzel
        var positions = Desktop.GetIconPositions();
        var desktopResult = Organizer.Tidy(location.Path, location.Archive, location.HistoryDir, positions,
                                           settings.TidyFolders, settings.TidyShortcuts, settings.SkippedCategories,
                                           rules, changedBefore, batch);
        Desktop.NotifyMoved(desktopResult.Moved);

        // Masaüstünde kalan simgeler yerinden oynamasın.
        var moved = desktopResult.Moved.Select(m => m.Source).ToList();
        if (moved.Count > 0)
        {
            Desktop.WaitForItems(moved, visible: false, TimeSpan.FromSeconds(2));
            foreach (var path in moved)
                positions.Remove(path);
            Desktop.PlaceIcons(positions);
        }
        return desktopResult;
    }

    /// <summary>
    /// En son toplamayı geri alır. "Her yeri topla" ile yapıldıysa o partideki bütün konumlar birlikte geri alınır.
    /// </summary>
    internal static void UndoLatest()
    {
        var settings = Settings.Load(SettingsFile);
        var stamps = UndoableLocations(settings)
            .Select(l => (Location: l, Stamp: Organizer.LatestSessionStamp(l.HistoryDir)))
            .Where(x => x.Stamp != null)
            .ToList();
        if (stamps.Count == 0)
        {
            ShowMessage(Strings.NothingToUndo, MB_ICONINFORMATION);
            return;
        }
        var newest = stamps.OrderByDescending(x => x.Stamp.Value.When).First();
        var batch = newest.Stamp.Value.Batch;
        var targets = batch == null
            ? new List<Location> { newest.Location }
            : stamps.Where(x => x.Stamp.Value.Batch == batch).Select(x => x.Location).ToList();

        var all = new OrganizerResult();
        foreach (var location in targets)
        {
            var result = UndoLocation(location);
            all.Moved.AddRange(result.Moved);
            all.Failed.AddRange(result.Failed);
        }
        ReportFailures(all);
    }

    /// <summary>Tek bir konumun son toplamasını geri alır (Ayarlar'daki ve bildirimdeki "Geri al").</summary>
    internal static void UndoLocationById(string id)
    {
        var settings = Settings.Load(SettingsFile);
        var location = UndoableLocations(settings)
            .FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase));
        if (location == null || !Organizer.CanUndo(location.HistoryDir))
        {
            ShowMessage(Strings.NothingToUndo, MB_ICONINFORMATION);
            return;
        }
        ReportFailures(UndoLocation(location));
    }

    private static OrganizerResult UndoLocation(Location location)
    {
        if (location.Kind != LocationKind.Desktop)
        {
            var result = Organizer.UndoLast(location.HistoryDir, location.Archive);
            Desktop.NotifyMoved(result.Moved);
            return result;
        }

        var keep = Desktop.GetIconPositions();
        var desktopResult = Organizer.UndoLast(location.HistoryDir, location.Archive);
        Desktop.NotifyMoved(desktopResult.Moved);

        // Geri gelen dosyalar eski karelerine; o kareye sonradan konmuş bir şey varsa boş kareye kayar.
        var toDesktop = desktopResult.Moved.Where(m => IsOnDesktop(m.Destination)).ToList();
        if (toDesktop.Count == 0)
            return desktopResult;
        Desktop.SetIconsVisible(true); // geri gelen dosyalar görünsün
        var wanted = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase);
        foreach (var move in toDesktop)
            if (move.Position is IconPosition pos)
                wanted[move.Destination] = pos;
        Desktop.WaitForItems(toDesktop.Select(m => m.Destination).ToList(), visible: true, TimeSpan.FromSeconds(3));
        Desktop.PlaceIcons(wanted, keep);
        return desktopResult;
    }

    private static bool IsOnDesktop(string path) =>
        string.Equals(Path.GetDirectoryName(path), DesktopDir, StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ Otomatik toplama

    /// <summary>
    /// Zamanlanmış görevin çağırdığı komut. Sessiz çalışır: pencere ya da uyarı kutusu açmaz. Bir şey
    /// taşındıysa (ve kullanıcı kapatmadıysa) "Geri al"a basılabilen bir bildirim gösterir.
    /// </summary>
    /// <returns>Kilit bırakıldıktan sonra gösterilecek bildirim ya da null.</returns>
    private static Action AutoTidy(string id)
    {
        if (!Edition.Allows(Feature.AutoTidy))
            return null;
        var settings = Settings.Load(SettingsFile);
        var location = FindLocation(settings, id);
        var schedule = settings.ScheduleFor(id ?? "");
        if (location == null || !schedule.IsOn || !location.Exists)
            return null; // ayar değişmiş ya da klasör kaldırılmış: görev bir sonraki kayıtta temizlenir

        // Yaş sınırı 0 olsa bile son birkaç dakikada değişen dosyalara dokunulmaz (ör. kaydedilmekte olan belge).
        var now = DateTime.Now;
        var cutoff = schedule.CutoffFor(now);
        if (cutoff > now.AddMinutes(-10))
            cutoff = now.AddMinutes(-10);

        OrganizerResult result;
        try
        {
            result = TidyLocation(settings, location, NewBatch(), cutoff, quiet: true);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                                   || ex is InvalidOperationException || ex is COMException)
        {
            AutoLog.Write(DataDir, location.Id, 0, 1, ex.Message);
            return null;
        }
        AutoLog.Write(DataDir, location.Id, result.Moved.Count, result.Failed.Count, result.Failed.FirstOrDefault().Error);

        if (result.Moved.Count == 0 || !settings.AutoNotify)
            return null;
        // Bildirim 20 saniyeye kadar açık kalır; bu sırada kilit tutulmaz, tek tık beklemez.
        return () => Notifier.ShowAndWait(Strings.AutoNotifyTitle, Strings.AutoNotifyText(location.DisplayName, result.Moved.Count),
            onClick: () =>
            {
                using var l = CommandLock.Take();
                if (l.Owned)
                    UndoLocation(location);
            });
    }

    internal static void OpenArchive()
    {
        Directory.CreateDirectory(ArchiveDir);
        Process.Start(new ProcessStartInfo(ArchiveDir) { UseShellExecute = true });
    }

    // ------------------------------------------------------------------ Düzenler

    /// <summary>Masaüstünün şu anki hali: görünen simgeler, TidyDesk'in gizledikleri ve ekran boyutu.</summary>
    internal static Layout CaptureLayout(string name = null)
    {
        var layout = new Layout { Name = name, Created = DateTime.Now };
        foreach (var pair in Desktop.GetIconPositions())
            layout.Positions[pair.Key] = pair.Value;
        foreach (var (path, position) in SelectiveHider.HiddenItems(HiddenStateFile))
        {
            if (position is IconPosition pos && !layout.Positions.ContainsKey(path))
                layout.Positions[path] = pos;
            layout.HiddenNames.Add(SelectiveHider.ToKey(DesktopDir, path));
        }
        (layout.ScreenWidth, layout.ScreenHeight) = Desktop.GetViewSize();
        return layout;
    }

    private static void SaveAutoSnapshot()
    {
        if (!Edition.Allows(Feature.LayoutRecovery))
            return;
        try { LayoutStore.SaveAutoSnapshot(AutoLayoutsDir, CaptureLayout()); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is COMException) { }
    }

    private static void ApplyLayoutById(string id)
    {
        var layout = LayoutStore.Find(LayoutsDir, id);
        if (layout == null)
        {
            ShowMessage(Strings.LayoutNotFound, MB_ICONINFORMATION);
            return;
        }
        ApplyLayout(layout);
    }

    /// <summary>
    /// Bir düzeni uygular: simgeleri düzendeki yerlerine koyar ve düzende gizli olan öğeleri gizler.
    /// Düzende gizli öğe varsa, tek tıkla gizlenecek öğeler de onlar olur.
    /// </summary>
    internal static void ApplyLayout(Layout layout)
    {
        if (!Edition.Allows(Feature.Layouts))
            return;
        Desktop.SetIconsVisible(true);
        if (SelectiveHider.IsActive(HiddenStateFile))
            RestoreSelected();

        var (width, height) = Desktop.GetViewSize();
        Desktop.PlaceIcons(layout.PositionsFor(width, height));

        if (layout.HiddenNames.Count > 0)
        {
            var settings = Settings.Load(SettingsFile);
            settings.HideMode = HideMode.Selected;
            settings.HiddenNames.Clear();
            settings.HiddenNames.AddRange(layout.HiddenNames);
            settings.Save(SettingsFile);
            HideSelected(layout.HiddenNames);
        }
    }

    /// <summary>Simgeler karıştıysa şu anki düzenden farklı olan en yeni otomatik yedeği geri getirir.</summary>
    private static void Recover()
    {
        if (!Edition.Allows(Feature.LayoutRecovery))
            return;
        var pick = LayoutStore.PickRecovery(LayoutStore.ListNewestFirst(AutoLayoutsDir), Desktop.GetIconPositions());
        if (pick == null)
        {
            ShowMessage(Strings.NothingToRecover, MB_ICONINFORMATION);
            return;
        }
        RestorePositions(pick);
    }

    /// <summary>Yalnızca simge yerlerini geri getirir; neyin gizli olduğuna dokunmaz.</summary>
    internal static void RestorePositions(Layout layout)
    {
        Desktop.SetIconsVisible(true);
        var (width, height) = Desktop.GetViewSize();
        Desktop.PlaceIcons(layout.PositionsFor(width, height));
    }

    // ------------------------------------------------------------------ Yardımcılar

    // Ayrı ve inline edilmeyen bir metot: WPF yalnızca ayarlar penceresi açılırken yüklenir,
    // tek tık hızlı kalır.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void OpenSettings() => SettingsWindow.ShowSingle(null);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void OpenSettings(string tab) => SettingsWindow.ShowSingle(tab);

    private static void ReportFailures(OrganizerResult result)
    {
        if (result.Failed.Count == 0)
            return;
        // Nedenine göre ayrı ayrı: kullanımda olanlar, artık var olmayanlar, sürücüsü takılı olmayanlar.
        var parts = new List<string>();
        foreach (var group in result.Failed.GroupBy(f => f.Error == Organizer.GoneError || f.Error == Organizer.DriveError ? f.Error : ""))
        {
            var title = group.Key == Organizer.GoneError ? Strings.UndoGone(group.Count())
                      : group.Key == Organizer.DriveError ? Strings.UndoDriveMissing(group.Count())
                      : Strings.SomeFailed(group.Count());
            var list = string.Join("\n", group.Take(10).Select(f => "• " + Path.GetFileName(f.Path)));
            if (group.Count() > 10)
                list += "\n…";
            parts.Add($"{title}\n\n{list}");
        }
        ShowMessage(string.Join("\n\n", parts), MB_ICONWARNING);
    }

    /// <summary>
    /// Görev çubuğu sağ tık menüsünü (Jump List) kurar. Yalnızca menü içeriği değiştiğinde (ilk çalıştırma,
    /// exe taşındı/güncellendi, dil ya da düzen listesi değişti) yeniden kurulur; tek tık hızlı kalır.
    /// </summary>
    /// <summary>Son kurulan menünün sürümü (damgadaki "pro"/"free"), yoksa null.</summary>
    private static bool? PreviousStampEdition(string marker)
    {
        try
        {
            if (!File.Exists(marker))
                return null;
            var parts = File.ReadAllText(marker).Split('|');
            return parts.Length > 4 && parts[3] == "pro" ? true : parts.Length > 4 && parts[3] == "free" ? false : (bool?)null;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
    }

    private static void EnsureJumpList()
    {
        var exe = LaunchPath;
        // Sürüm numarası aynı kalsa bile exe her güncellendiğinde menü yeniden kurulsun.
        var version = Assembly.GetExecutingAssembly().GetName().Version + "@"
                      + File.GetLastWriteTimeUtc(ExePath).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var marker = Path.Combine(DataDir, "jumplist.txt");
        // Sürüm (Pro/ücretsiz) menüyü değiştirir. Tek tık hızlı kalsın diye Store'a yalnızca bu işlemde zaten
        // sorulduysa bakılır; değilse son kurulan menünün sürümü kullanılır (satın alınca Ayarlar kapanırken güncellenir).
        var pro = Edition.IsKnown ? Edition.IsPro : PreviousStampEdition(marker) ?? Edition.IsPro;
        var layouts = pro
            ? LayoutStore.List(LayoutsDir).Take(MaxLayoutsInMenu).ToList()
            : new List<Layout>();
        // Menünün ilk satırı simgelerin şu anki durumuna göre "Simgeleri gizle" ya da "Simgeleri göster"dir;
        // durum değişince menü yeniden kurulur (gizle/göster bittikten sonra, simgeler beklemez).
        var hidden = IconsHiddenNow();
        var stamp = $"{exe}|{version}|{Strings.Language}|{(pro ? "pro" : "free")}|{(hidden ? "hidden" : "shown")}|"
                    + string.Join(";", layouts.Select(l => l.Id + "=" + l.Name));
        try
        {
            if (File.Exists(marker) && File.ReadAllText(marker) == stamp)
                return;

            ApplyJumpList(exe, layouts, pro, hidden);
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(marker, stamp);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is COMException)
        {
            // Jump List kurulamazsa tek tıklık işlev yine de çalışır.
        }
    }

    // Ayrı ve inline edilmeyen bir metot: WPF kütüphaneleri yalnızca menü gerçekten kurulurken yüklenir.
    // Düzenler "Görevler" bölümüne konur: özel kategoriler, Windows'ta "son açılan öğeleri göster"
    // kapalıysa görünmez; görevler her zaman görünür.
    [MethodImpl(MethodImplOptions.NoInlining)]
    /// <summary>Masaüstü şu an gizli mi: bütün simgeler kapalı ya da TidyDesk seçili öğeleri gizlemiş.</summary>
    private static bool IconsHiddenNow()
    {
        try { return !Desktop.IconsVisible || SelectiveHider.IsActive(HiddenStateFile); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
    }

    private static void ApplyJumpList(string exe, List<Layout> layouts, bool pro, bool hidden)
    {
        JumpTask Task(string title, string hint, string arg, string icon, int index) => new()
        {
            Title = title, Description = hint, Arguments = arg,
            ApplicationPath = exe, IconResourcePath = icon, IconResourceIndex = index,
        };
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var shell32 = Path.Combine(system, "shell32.dll");
        var imageres = Path.Combine(system, "imageres.dll");

        var jumpList = new JumpList { ShowFrequentCategory = false, ShowRecentCategory = false };
        jumpList.JumpItems.Add(hidden
            ? Task(Strings.TaskShow, Strings.TaskShowHint, "show", exe, 0)
            : Task(Strings.TaskHide, Strings.TaskHideHint, "hide", exe, 0));
        jumpList.JumpItems.Add(new JumpTask());
        jumpList.JumpItems.Add(Task(Strings.TaskTidy, Strings.TaskTidyHint, "tidy", exe, 0));
        if (pro)
            jumpList.JumpItems.Add(Task(Strings.TaskTidyAll, Strings.TaskTidyAllHint, "tidy-all", imageres, 175));
        jumpList.JumpItems.Add(Task(Strings.TaskUndo, Strings.TaskUndoHint, "undo", shell32, 238));
        jumpList.JumpItems.Add(new JumpTask()); // ayırıcı çizgi
        foreach (var layout in layouts)
            jumpList.JumpItems.Add(Task(layout.Name, Strings.LayoutTaskHint(layout.Name), "layout " + layout.Id, imageres, 104));
        if (Edition.Allows(Feature.LayoutRecovery))
            jumpList.JumpItems.Add(Task(Strings.TaskRecover, Strings.TaskRecoverHint, "recover", shell32, 46));
        jumpList.JumpItems.Add(new JumpTask());
        jumpList.JumpItems.Add(Task(Strings.TaskSettings, Strings.TaskSettingsHint, "settings", shell32, 314));
        jumpList.Apply();
    }

    private const uint MB_ICONERROR = 0x10, MB_ICONWARNING = 0x30, MB_ICONINFORMATION = 0x40;
    private const uint MB_RIGHT = 0x80000, MB_RTLREADING = 0x100000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    /// <summary>
    /// Uyarı kutusu. Otomatik toplamada hiç gösterilmez; bir iş sürerken (kilit tutulurken) iş bitene kadar
    /// ertelenir, böylece açık kalan bir kutu diğer tıklamaları bekletmez. Arapçada sağdan sola yazılır.
    /// </summary>
    internal static void ShowMessage(string text, uint icon)
    {
        if (_quiet)
            return;
        var flags = icon | (Strings.RightToLeft ? MB_RIGHT | MB_RTLREADING : 0);
        CommandLock.WhenFree(() => MessageBoxW(IntPtr.Zero, text, "Kozy Desk", flags));
    }
}
