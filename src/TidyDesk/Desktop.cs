using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace TidyDesk;

/// <summary>
/// Explorer'ın masaüstü görünümüyle konuşur: simgeleri gizler/gösterir, simge konumlarını
/// okur/yazar ve görünümü yeniler (F5'e gerek kalmaz).
/// </summary>
internal static class Desktop
{
    // ---------------------------------------------------------------- Simge görünürlüğü

    private const uint WM_COMMAND = 0x0111;
    private const int ToggleDesktopIconsCommand = 0x7402; // Görünüm > Masaüstü simgelerini göster

    public static bool IconsVisible
    {
        get
        {
            var listView = FindListView();
            return listView != IntPtr.Zero && IsWindowVisible(listView);
        }
    }

    public static void ToggleIcons() => SetIconsVisible(!IconsVisible);

    public static void SetIconsVisible(bool visible)
    {
        if (IconsVisible == visible)
            return;
        var defView = FindDefView();
        if (defView == IntPtr.Zero)
            throw new InvalidOperationException("Desktop window not found (is Explorer running?)");
        SendMessage(defView, WM_COMMAND, (IntPtr)ToggleDesktopIconsCommand, IntPtr.Zero);

        if (IconsVisible != visible) // yedek yol
        {
            var listView = FindListView();
            if (listView != IntPtr.Zero)
                ShowWindow(listView, visible ? 5 : 0);
        }
    }

    private static IntPtr FindDefView()
    {
        var progman = FindWindow("Progman", null);
        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero)
            return defView;

        // Duvar kağıdı slayt gösterisi vb. durumlarda masaüstü bir WorkerW penceresinin altındadır.
        EnumWindows((hwnd, _) =>
        {
            defView = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            return defView == IntPtr.Zero;
        }, IntPtr.Zero);
        return defView;
    }

    private static IntPtr FindListView()
    {
        var defView = FindDefView();
        return defView == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }

    // ---------------------------------------------------------------- Simge konumları

    /// <summary>Masaüstündeki her öğenin tam yolu → simge konumu.</summary>
    public static Dictionary<string, IconPosition> GetIconPositions()
    {
        var result = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase);
        var view = TryGetFolderView();
        if (view == null)
            return result;
        try
        {
            foreach (var (path, pidl) in EnumerateItems(view))
            {
                if (view.GetItemPosition(pidl, out var pt) == 0)
                    result[path] = new IconPosition(pt.X, pt.Y);
                Marshal.FreeCoTaskMem(pidl);
            }
        }
        finally { Marshal.ReleaseComObject(view); }
        return result;
    }

    /// <summary>
    /// Simgeleri verilen konumlara <em>tek seferde</em> yerleştirir. Tek tek taşımak, "kılavuza hizala"
    /// açıkken zincirleme kaymaya yol açar (dolu kareye konan simge yan kareye itilir). Bu yüzden
    /// hizalama kısa süreliğine kapatılır, hepsi birlikte taşınır, hizalama geri açılır.
    /// Hedef kareyi başka bir simge işgal ediyorsa o simge ilk boş kareye alınır (<see cref="Placement"/>).
    /// </summary>
    /// <param name="wanted">Kesin olarak bu konumlara gidecek öğeler.</param>
    /// <param name="keep">Diğer öğelerin kalması gereken yer; verilmezse bulundukları yerde kalırlar.</param>
    public static void PlaceIcons(IReadOnlyDictionary<string, IconPosition> wanted,
                                  IReadOnlyDictionary<string, IconPosition> keep = null)
    {
        if (wanted.Count == 0 && (keep == null || keep.Count == 0))
            return;
        var view = TryGetFolderView();
        if (view == null)
            return;
        var allPidls = new List<IntPtr>();
        try
        {
            if (view.GetAutoArrange() == 0) // "Simgeleri otomatik düzenle" açıksa konum verilemez
                return;

            var snap = view.GetCurrentFolderFlags(out var flags) == 0 && (flags & FWF_SNAPTOGRID) != 0;
            var current = new List<KeyValuePair<string, IconPosition>>();
            var pidlByPath = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, pidl) in EnumerateItems(view))
            {
                allPidls.Add(pidl);
                if (view.GetItemPosition(pidl, out var pt) != 0 || pidlByPath.ContainsKey(path))
                    continue;
                current.Add(new KeyValuePair<string, IconPosition>(path, new IconPosition(pt.X, pt.Y)));
                pidlByPath[path] = pidl;
            }

            var changes = Placement.Plan(current, wanted, keep, GetGrid(view, current, snap));
            if (changes.Count == 0)
                return;
            var pidls = changes.Keys.Select(p => pidlByPath[p]).ToArray();
            var points = changes.Values.Select(p => new POINT { X = p.X, Y = p.Y }).ToArray();

            if (snap)
                view.SetCurrentFolderFlags(FWF_SNAPTOGRID, 0);
            try
            {
                view.SelectAndPositionItems((uint)pidls.Length, pidls, points, SVSI_POSITIONITEM);
            }
            finally
            {
                if (snap)
                    view.SetCurrentFolderFlags(FWF_SNAPTOGRID, FWF_SNAPTOGRID);
            }
        }
        finally
        {
            foreach (var pidl in allPidls)
                Marshal.FreeCoTaskMem(pidl);
            Marshal.ReleaseComObject(view);
        }
    }

    /// <summary>Masaüstü görünümünün piksel boyutu (düzenler farklı çözünürlükte uygulanırken ölçeklenir).</summary>
    public static (int Width, int Height) GetViewSize()
    {
        var listView = FindListView();
        return listView != IntPtr.Zero && GetClientRect(listView, out var r) ? (r.Right - r.Left, r.Bottom - r.Top) : (0, 0);
    }

    private static IconGrid GetGrid(IFolderView2 view, List<KeyValuePair<string, IconPosition>> items, bool snap)
    {
        if (view.GetSpacing(out var spacing) != 0 || spacing.X <= 0 || spacing.Y <= 0)
            spacing = new POINT { X = 76, Y = 100 };
        // Izgaranın başlangıcı: simgelerin ızgara aralığına göre en sık görülen kalanı.
        int Origin(Func<IconPosition, int> axis, int step) =>
            items.Count == 0 ? 0
            : items.GroupBy(i => ((axis(i.Value) % step) + step) % step).OrderByDescending(g => g.Count()).First().Key;
        var ox = Origin(p => p.X, spacing.X);
        var oy = Origin(p => p.Y, spacing.Y);
        var (width, height) = GetViewSize();
        return new IconGrid(ox, oy, spacing.X, spacing.Y,
                            width > 0 ? (width - ox) / spacing.X : 30, height > 0 ? (height - oy) / spacing.Y : 12, snap);
    }

    /// <summary>
    /// Verilen öğeler masaüstünde görünür (ya da görünmez) olana kadar bekler.
    /// Explorer değişiklikleri birkaç yüz milisaniye içinde yansıtır.
    /// </summary>
    public static void WaitForItems(ICollection<string> paths, bool visible, TimeSpan timeout)
    {
        if (paths.Count == 0)
            return;
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var shown = GetIconPositions();
            if (paths.All(p => shown.ContainsKey(p) == visible) || DateTime.UtcNow > deadline)
                return;
            Thread.Sleep(40);
        }
    }

    /// <summary>
    /// Explorer'a yalnızca değişen öğeleri bildirir. Tam yenileme (F5) yapılmaz; tam yenileme
    /// yavaştır ve simgelerin yerlerini karıştırabilir.
    /// </summary>
    public static void NotifyChanged(IEnumerable<string> paths)
    {
        var systemIconChanged = false;
        foreach (var path in paths)
        {
            if (path.StartsWith("::", StringComparison.Ordinal))
                systemIconChanged = true;
            else
                SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, path, IntPtr.Zero);
        }
        // Geri Dönüşüm Kutusu gibi sistem simgeleri kayıt defterinden okunur. "İlişkilendirmeler değişti"
        // bildirimi masaüstünün bunu yeniden okumasına yeter; tam yenileme (IShellView.Refresh) ise
        // bütün simgelerin yerini karıştırır.
        if (systemIconChanged)
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST | SHCNF_FLUSH, null, IntPtr.Zero);
    }

    /// <summary>
    /// Explorer'a taşınan her öğeyi "yeniden adlandırıldı" olarak bildirir. Masaüstü yalnızca o öğeleri
    /// ekler/çıkarır; tam yenileme (F5) yapılmadığı için diğer simgeler yerinden oynamaz.
    /// </summary>
    public static void NotifyMoved(IEnumerable<MoveRecord> moves)
    {
        foreach (var move in moves)
        {
            var isDir = Directory.Exists(move.Destination);
            SHChangeNotify(isDir ? SHCNE_RENAMEFOLDER : SHCNE_RENAMEITEM, SHCNF_PATHW | SHCNF_FLUSHNOWAIT,
                           move.Source, move.Destination);
        }
    }

    private static IEnumerable<(string Path, IntPtr Pidl)> EnumerateItems(IFolderView2 view)
    {
        if (view.ItemCount(SVGIO_ALLVIEW, out var count) != 0)
            yield break;
        SHGetDesktopFolder(out var desktopFolder);
        try
        {
            var strret = Marshal.AllocCoTaskMem(1024);
            try
            {
                for (var i = 0; i < count; i++)
                {
                    if (view.Item(i, out var pidl) != 0 || pidl == IntPtr.Zero)
                        continue;
                    var name = new StringBuilder(1024);
                    if (desktopFolder.GetDisplayNameOf(pidl, SHGDN_FORPARSING, strret) == 0
                        && StrRetToBufW(strret, pidl, name, (uint)name.Capacity) == 0)
                        yield return (name.ToString(), pidl);
                    else
                        Marshal.FreeCoTaskMem(pidl);
                }
            }
            finally { Marshal.FreeCoTaskMem(strret); }
        }
        finally { Marshal.ReleaseComObject(desktopFolder); }
    }

    // Raymond Chen'in "masaüstü görünümüne dışarıdan erişme" yöntemi:
    // ShellWindows → masaüstü → IShellBrowser → IShellView → IFolderView
    private static IShellView TryGetShellView()
    {
        try
        {
            var shellWindows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_ShellWindows));
            try
            {
                object loc = CSIDL_DESKTOP, root = null;
                if (shellWindows.FindWindowSW(ref loc, ref root, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH, out var dispatch) != 0
                    || dispatch == null)
                    return null;
                var sid = SID_STopLevelBrowser;
                var iid = typeof(IShellBrowser).GUID;
                if (((IComServiceProvider)dispatch).QueryService(ref sid, ref iid, out var browserObj) != 0)
                    return null;
                var browser = (IShellBrowser)browserObj;
                return browser.QueryActiveShellView(out var view) == 0 ? view : null;
            }
            finally { Marshal.ReleaseComObject(shellWindows); }
        }
        catch (COMException) { return null; }
        catch (InvalidCastException) { return null; }
    }

    private static IFolderView2 TryGetFolderView() => TryGetShellView() as IFolderView2;

    // ---------------------------------------------------------------- Win32 / COM bildirimleri

    private const int CSIDL_DESKTOP = 0;
    private const int SWC_DESKTOP = 8;
    private const int SWFO_NEEDDISPATCH = 1;
    private const uint SVGIO_ALLVIEW = 2;
    private const uint SVSI_POSITIONITEM = 0x80;
    private const uint SHGDN_FORPARSING = 0x8000;
    private const int SHCNE_RENAMEITEM = 0x00000001;
    private const int SHCNE_RENAMEFOLDER = 0x00020000;
    private const int SHCNE_UPDATEITEM = 0x00002000;
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const uint SHCNF_PATHW = 0x0005;
    private const uint SHCNF_FLUSH = 0x1000;
    private const uint SHCNF_FLUSHNOWAIT = 0x3000;
    private const uint FWF_SNAPTOGRID = 0x4;
    private static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(int eventId, uint flags, string path, IntPtr item2);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern void SHChangeNotify(int eventId, uint flags, string path, string path2);
    [DllImport("shell32.dll")] private static extern int SHGetDesktopFolder(out IShellFolder folder);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int StrRetToBufW(IntPtr strret, IntPtr pidl, StringBuilder buf, uint cch);

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellWindows
    {
        void _GetTypeInfoCount(); void _GetTypeInfo(); void _GetIDsOfNames(); void _Invoke(); // IDispatch
        void _Count(); void _Item(); void _NewEnum(); void _Register(); void _RegisterPending();
        void _Revoke(); void _OnNavigate(); void _OnActivated();
        [PreserveSig]
        int FindWindowSW(ref object loc, ref object locRoot, int swClass, out int hwnd, int options,
                         [MarshalAs(UnmanagedType.IDispatch)] out object dispatch);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IComServiceProvider
    {
        [PreserveSig]
        int QueryService(ref Guid service, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void _GetWindow(); void _ContextSensitiveHelp(); void _InsertMenusSB(); void _SetMenuSB();
        void _RemoveMenusSB(); void _SetStatusTextSB(); void _EnableModelessSB(); void _TranslateAcceleratorSB();
        void _BrowseObject(); void _GetViewStateStream(); void _GetControlWindow(); void _SendControlMsg();
        [PreserveSig] int QueryActiveShellView(out IShellView view);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        void _GetWindow(); void _ContextSensitiveHelp(); void _TranslateAccelerator(); void _EnableModeless(); void _UIActivate();
        void Refresh();
    }

    // IFolderView2 = IFolderView + ek yöntemler; COM arayüz kalıtımı desteklenmediği için hepsi sırayla yazılır.
    [ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView2
    {
        // --- IFolderView
        void _GetCurrentViewMode(); void _SetCurrentViewMode(); void _GetFolder();
        [PreserveSig] int Item(int index, out IntPtr pidl);
        [PreserveSig] int ItemCount(uint flags, out int count);
        void _Items(); void _GetSelectionMarkedItem(); void _GetFocusedItem();
        [PreserveSig] int GetItemPosition(IntPtr pidl, out POINT pt);
        [PreserveSig] int GetSpacing(out POINT pt);
        void _GetDefaultSpacing();
        [PreserveSig] int GetAutoArrange();
        void _SelectItem();
        [PreserveSig] int SelectAndPositionItems(uint count,
            [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls,
            [MarshalAs(UnmanagedType.LPArray)] POINT[] points, uint flags);
        // --- IFolderView2
        void _SetGroupBy(); void _GetGroupBy(); void _SetViewProperty(); void _GetViewProperty();
        void _SetTileViewProperties(); void _SetExtendedTileViewProperties(); void _SetText();
        [PreserveSig] int SetCurrentFolderFlags(uint mask, uint flags);
        [PreserveSig] int GetCurrentFolderFlags(out uint flags);
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        void _ParseDisplayName(); void _EnumObjects(); void _BindToObject(); void _BindToStorage();
        void _CompareIDs(); void _CreateViewObject(); void _GetAttributesOf(); void _GetUIObjectOf();
        [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr strret);
    }
}
