using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TidyDesk;

/// <summary>Ayarlar listesindeki bir masaüstü öğesi.</summary>
public sealed class DesktopItem : INotifyPropertyChanged
{
    private bool _isChecked;
    private ImageSource _icon;

    public string Name { get; set; }
    public string FileName { get; set; }
    /// <summary>Ayarlar dosyasına yazılan kimlik (ad, tam yol ya da "::{CLSID}").</summary>
    public string Key { get; set; }
    public string Path { get; set; }
    public string Kind { get; set; }
    public bool IsHiddenNow { get; set; }
    public Visibility HiddenNowVisibility => IsHiddenNow ? Visibility.Visible : Visibility.Collapsed;

    public bool IsChecked
    {
        get => _isChecked;
        set { if (_isChecked != value) { _isChecked = value; Changed(nameof(IsChecked)); } }
    }

    public ImageSource Icon
    {
        get => _icon;
        set { _icon = value; Changed(nameof(Icon)); }
    }

    public event PropertyChangedEventHandler PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Düzenler sekmesindeki bir satır (kayıtlı düzen ya da otomatik yedek).</summary>
public sealed class LayoutRow : INotifyPropertyChanged
{
    private bool _confirmingDelete;

    public LayoutRow(Layout layout, string title)
    {
        Layout = layout;
        Name = title;
        Details = Strings.LayoutDetails(layout.Positions.Count, layout.HiddenNames.Count,
                                        layout.ScreenWidth, layout.ScreenHeight);
    }

    public Layout Layout { get; }
    public string Name { get; }
    public string Details { get; }
    public string DeleteText => _confirmingDelete ? Strings.ConfirmDelete : Strings.Delete;

    public bool ConfirmingDelete
    {
        get => _confirmingDelete;
        set { _confirmingDelete = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DeleteText))); }
    }

    public event PropertyChangedEventHandler PropertyChanged;
}

/// <summary>Yan menüde bir sayfanın Pro etiketi taşıyıp taşımadığı (şablondaki "PRO" rozetini gösterir).</summary>
public static class ProLock
{
    public static readonly DependencyProperty IsLockedProperty =
        DependencyProperty.RegisterAttached("IsLocked", typeof(bool), typeof(ProLock), new PropertyMetadata(false));

    public static bool GetIsLocked(DependencyObject o) => (bool)o.GetValue(IsLockedProperty);
    public static void SetIsLocked(DependencyObject o, bool value) => o.SetValue(IsLockedProperty, value);
}

public partial class SettingsWindow : Window
{
    private static readonly Dictionary<string, string> CategoryGlyphs = new()
    {
        ["images"] = "\uEB9F", ["documents"] = "\uE8A5", ["videos"] = "\uE714", ["music"] = "\uE8D6",
        ["archives"] = "\uF012", ["installers"] = "\uE896", ["code"] = "\uE943", ["other"] = "\uE7C3",
    };

    /// <summary>Pencerenin açıldığı durum (dil değiştirilince kaydedilmemiş değişiklikler de buradadır).</summary>
    private readonly Settings _settings;
    /// <summary>Diskteki, son kaydedilmiş ayarlar: kaydederken neyin değiştiğine bakmak için.</summary>
    private readonly Settings _saved;
    private string _theme;
    private bool _dark;
    /// <summary>Pencere kurulurken yapılan seçimler kullanıcı seçimi sayılmasın.</summary>
    private bool _ready;
    private readonly ObservableCollection<DesktopItem> _items = new();
    private readonly ICollectionView _view;
    private readonly Dictionary<string, ToggleButton> _chips = new();
    private readonly List<string> _missingNames;
    private readonly bool _windowsShowsHiddenFiles;

    /// <summary>Pencereyi açar; zaten açıksa yenisini açmak yerine öne getirir.</summary>
    /// <param name="tab">Açılacak sayfa (TabHide, TabTidy …) ya da null.</param>
    internal static void ShowSingle(string tab)
    {
        using var mutex = new Mutex(true, @"Local\KozyDesk.Settings", out var isFirst);
        if (!isFirst)
        {
            var existing = FindWindow(null, Strings.SettingsTitle);
            if (existing != IntPtr.Zero)
            {
                ShowWindow(existing, 9 /* SW_RESTORE */);
                SetForegroundWindow(existing);
            }
            return;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        // Son güvenlik ağı: bir düğmenin işinde beklenmeyen bir hata olursa (ör. ayar dosyası o an okunamıyor)
        // pencere kapanıp gitmesin; hata gösterilir, kullanıcı yeniden deneyebilir.
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            Program.ShowMessage($"{Strings.Error}\n\n{e.Exception.Message}", 0x10);
        };
        app.Run(new SettingsWindow(null, null, tab));
    }

    public SettingsWindow() : this(null, null, null) { }

    /// <param name="draft">Gösterilecek ayarlar; boşsa diskten okunur.</param>
    /// <param name="saved">Diskteki ayarlar; boşsa diskten okunur.</param>
    /// <param name="tab">Açılacak sekmenin adı (TabHide, TabTidy …).</param>
    private SettingsWindow(Settings draft, Settings saved, string tab)
    {
        _saved = saved ?? Settings.Load(Program.SettingsFile);
        _settings = draft ?? _saved;
        _theme = _settings.Theme;
        _dark = _theme == "dark" || (_theme != "light" && IsDarkTheme());

        // Dile uygun yazı tipi ve yön; metinler InitializeComponent sırasında okunur.
        FontFamily = new FontFamily(UiFont(Strings.Language));
        FlowDirection = Strings.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(Strings.Culture.IetfLanguageTag);

        InitializeComponent();
        ApplyTheme(_dark);
        SourceInitialized += (_, _) => UseDarkTitleBar(_dark);
        (_dark ? ThemeDark : ThemeLight).IsChecked = true;
        BuildLanguageList();
        if (tab != null && FindName(tab) is RadioButton page)
            page.IsChecked = true;

        _windowsShowsHiddenFiles = WindowsShowsHiddenFiles();

        LoadDesktopItems();
        _missingNames = _settings.HiddenNames
            .Where(n => !_items.Any(i => string.Equals(i.Key, n, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        _view = CollectionViewSource.GetDefaultView(_items);
        _view.Filter = MatchesSearch;
        FileList.ItemsSource = _view;
        foreach (var item in _items)
            item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DesktopItem.IsChecked)) UpdateCount(); };

        BuildChips();
        FoldersSwitch.IsChecked = _settings.TidyFolders;
        ShortcutsSwitch.IsChecked = _settings.TidyShortcuts;
        LoadLocations();
        LoadLayouts();
        LoadRules();

        // Pro değilse "Sadece seçtiklerim" seçilemez (iade sonrası kayıtlı kalmış olabilir): kaydedince TidyDesk'in
        // gizledikleri geri getirilir, tek tık bütün simgeleri gizler.
        var selective = _settings.HideMode == HideMode.Selected && Edition.Allows(Feature.SelectiveHide);
        (selective ? ModeSelected : ModeAll).IsChecked = true;
        UpdateModeUi();
        UpdateCount();
        ApplyEdition();

        _ready = true;

        // Simgeler pencere göründükten sonra tek tek yüklenir; pencere anında açılır.
        Loaded += (_, _) => LoadIconsLazily();
        SystemIconsNote.Visibility = SystemIcons.CanHide ? Visibility.Collapsed : Visibility.Visible;
    }

    // ------------------------------------------------------------------ Liste

    /// <summary>
    /// Masaüstünde Explorer'ın gösterdiği her şeyi listeler: kullanıcının masaüstü klasörü, tüm
    /// kullanıcıların ortak masaüstü klasörü (çoğu uygulama kısayolu oradadır) ve Geri Dönüşüm Kutusu
    /// gibi sistem simgeleri. Şu an TidyDesk'in gizlediği öğeler de listede kalır.
    /// </summary>
    private void LoadDesktopItems()
    {
        var hiddenByUs = SelectiveHider.HiddenPaths(Program.HiddenStateFile);
        var selected = new HashSet<string>(
            _settings.HiddenNames.Select(n => SelectiveHider.Resolve(Program.DesktopDir, n)), StringComparer.OrdinalIgnoreCase);

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try { paths.UnionWith(Desktop.GetIconPositions().Keys); }
        catch (Exception ex) when (ex is COMException || ex is InvalidCastException) { }
        if (paths.Count == 0) // Explorer'a ulaşılamadıysa klasörlerden oku
            foreach (var dir in new[] { Program.DesktopDir, Program.PublicDesktopDir })
                try { paths.UnionWith(Directory.EnumerateFileSystemEntries(dir)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        paths.UnionWith(hiddenByUs);

        var entries = new List<DesktopItem>();
        foreach (var path in paths)
        {
            var item = CreateItem(path, hiddenByUs.Contains(path));
            if (item == null)
                continue;
            item.IsChecked = selected.Contains(path);
            entries.Add(item);
        }

        var compare = StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);
        foreach (var item in entries.OrderBy(i => i.Kind == Strings.SystemIcon ? 0 : i.Kind == Strings.Folder ? 1 : 2)
                                    .ThenBy(i => i.Name, compare))
            _items.Add(item);
    }

    private void OnOpenSystemIconSettings(object sender, RoutedEventArgs e) => SystemIcons.OpenWindowsSettings();

    private static DesktopItem CreateItem(string path, bool hiddenNow)
    {
        if (SystemIcons.IsSystemIcon(path))
        {
            if (!SystemIcons.CanHide && !hiddenNow)
                return null; // Store paketinde gizlenemez: liste altındaki bağlantı Windows ayarlarına götürür
            var display = ShellImage.GetDisplayName(path);
            return display == null ? null : new DesktopItem
            {
                Name = display, FileName = display, Key = path, Path = path,
                Kind = Strings.SystemIcon, IsHiddenNow = hiddenNow,
            };
        }

        try
        {
            var name = System.IO.Path.GetFileName(path);
            var parent = System.IO.Path.GetDirectoryName(path);
            var inUserDesktop = string.Equals(parent, Program.DesktopDir, StringComparison.OrdinalIgnoreCase);
            if (!inUserDesktop && !string.Equals(parent, Program.PublicDesktopDir, StringComparison.OrdinalIgnoreCase))
                return null;
            var attributes = File.GetAttributes(path);
            if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)
                || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase)
                || ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 && !hiddenNow))
                return null; // kullanıcının kendi gizli dosyaları listede yer almaz

            var isDir = attributes.HasFlag(FileAttributes.Directory);
            var ext = System.IO.Path.GetExtension(name);
            var isShortcut = !isDir && (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                                        || ext.Equals(".url", StringComparison.OrdinalIgnoreCase));
            return new DesktopItem
            {
                Name = isShortcut ? System.IO.Path.GetFileNameWithoutExtension(name) : name,
                FileName = name,
                // Kullanıcının masaüstündekiler adıyla, ortak masaüstündekiler tam yoluyla saklanır.
                Key = inUserDesktop ? name : path,
                Path = path,
                Kind = isDir ? Strings.Folder : isShortcut ? Strings.Shortcut : Strings.Category(Organizer.CategoryOf(path)),
                IsHiddenNow = hiddenNow,
            };
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            return null;
        }
    }

    private bool _closing;

    private void LoadIconsLazily()
    {
        Closing += (_, _) => _closing = true; // kapanırken kalan simgeleri yüklemeye uğraşma
        foreach (var item in _items)
        {
            var target = item;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!_closing)
                    target.Icon = ShellImage.Get(target.Path, 48);
            }));
        }
    }

    private bool MatchesSearch(object o)
    {
        var text = Search.Text.Trim();
        return text.Length == 0
               || CultureInfo.CurrentCulture.CompareInfo.IndexOf(((DesktopItem)o).Name, text, CompareOptions.IgnoreCase) >= 0;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _view?.Refresh();
        UpdateEmptyState();
    }

    private void OnSelectAll(object sender, RoutedEventArgs e) => SetVisibleChecked(true);
    private void OnClearSelection(object sender, RoutedEventArgs e) => SetVisibleChecked(false);

    private void SetVisibleChecked(bool value)
    {
        foreach (DesktopItem item in _view)
            item.IsChecked = value;
    }

    private void UpdateCount()
    {
        CountText.Text = Strings.SelectedCount(_items.Count(i => i.IsChecked), _items.Count);
        UpdateEmptyState();
    }

    private void UpdateEmptyState() =>
        EmptyText.Visibility = _view != null && _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;

    // ------------------------------------------------------------------ Sekmeler ve mod

    private void OnTabChanged(object sender, RoutedEventArgs e)
    {
        if (HidePanel == null || TidyPanel == null || LayoutsPanel == null || RulesPanel == null)
            return; // InitializeComponent sırasında
        RulesPanel.Visibility = TabRules.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        HidePanel.Visibility = TabHide.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TidyPanel.Visibility = TabTidy.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        LayoutsPanel.Visibility = TabLayouts.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (PageTitle != null && sender is RadioButton { IsChecked: true } tab)
            PageTitle.Text = tab.Content as string;
        UpdateProBanner();
    }

    private string CurrentTab =>
        new[] { TabHide, TabTidy, TabRules, TabLayouts }.First(t => t.IsChecked == true).Name;

    // ------------------------------------------------------------------ Görünüm ve dil

    /// <summary>Dilin yazısını iyi gösteren yazı tipleri; Latin harfleri yine Segoe UI ile çizilir.</summary>
    private static string UiFont(string language) => language switch
    {
        "zh" => "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI",
        "ja" => "Segoe UI Variable Text, Segoe UI, Yu Gothic UI",
        "ko" => "Segoe UI Variable Text, Segoe UI, Malgun Gothic",
        "ar" => "Segoe UI",
        _ => "Segoe UI Variable Text, Segoe UI",
    };

    // Checked: fareyle, klavyeyle ya da erişilebilirlik araçlarıyla yapılan seçimlerin hepsinde çalışır.
    private void OnThemeChecked(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        var dark = ThemeDark.IsChecked == true;
        _theme = dark ? "dark" : "light";
        SavePreference(s => s.Theme = _theme);
        if (dark == _dark)
            return;
        _dark = dark;
        ApplyTheme(dark);
        UseDarkTitleBar(dark);
    }

    private void BuildLanguageList()
    {
        var chosen = _settings.Language;
        LanguageButton.Content = chosen.Length == 0 ? Strings.LanguageSystem : Strings.NativeName(chosen);

        var system = Strings.SystemLanguage();
        var choices = new[] { "" }.Concat(Strings.Languages);
        foreach (var code in choices)
        {
            var name = code.Length == 0 ? $"{Strings.LanguageSystem} ({Strings.NativeName(system)})" : Strings.NativeName(code);
            var item = new RadioButton
            {
                Style = (Style)FindResource("MenuChoice"),
                GroupName = "language",
                Content = new TextBlock { Text = name, FontFamily = new FontFamily(UiFont(code.Length == 0 ? system : code)) },
                IsChecked = code == chosen,
                Tag = code,
            };
            item.Checked += OnLanguagePicked;
            LanguageList.Children.Add(item);
        }

        LanguageButton.Checked += (_, _) => LanguagePopup.IsOpen = true;
        // Açıkken düğmeye tekrar tıklamak listeyi kapatıp yeniden açmasın.
        LanguagePopup.Opened += (_, _) => LanguageButton.IsHitTestVisible = false;
        LanguagePopup.Closed += (_, _) =>
        {
            LanguageButton.IsChecked = false;
            LanguageButton.IsHitTestVisible = true;
        };
    }

    private void OnLanguagePicked(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        LanguagePopup.IsOpen = false;
        var code = (string)((FrameworkElement)sender).Tag;
        if (code == _settings.Language)
            return;
        SavePreference(s => s.Language = code);

        // Pencere yeni dilde yeniden kurulur; kaydedilmemiş değişiklikler ve açık sekme korunur.
        var draft = CurrentSettings();
        draft.Language = code;
        Strings.SetLanguage(code);
        Reopen(draft);
    }

    /// <summary>
    /// Görünüm ve dil seçimi hemen kaydedilir (Kaydet'e basmak gerekmez); diskteki diğer ayarlara dokunulmaz.
    /// </summary>
    private void SavePreference(Action<Settings> change)
    {
        using var _ = CommandLock.TakeOrThrow(); // o an çalışan bir TidyDesk işiyle aynı anda yazılmasın
        change(_saved);
        var onDisk = Settings.Load(Program.SettingsFile);
        change(onDisk);
        try { onDisk.Save(Program.SettingsFile); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
    }

    // ------------------------------------------------------------------ Düzenler

    private void LoadLayouts()
    {
        var rows = LayoutStore.List(Program.LayoutsDir).Select(l => new LayoutRow(l, l.Name)).ToList();
        LayoutList.ItemsSource = rows;
        NoLayoutsText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var autos = LayoutStore.ListNewestFirst(Program.AutoLayoutsDir)
            .Select(l => new LayoutRow(l, Strings.AutoTitle(l.Created))).ToList();
        AutoList.ItemsSource = autos;
        NoAutosText.Visibility = autos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnLayoutNameKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
            return;
        e.Handled = true; // pencerenin varsayılan "Kaydet" düğmesi tetiklenmesin
        OnSaveLayout(sender, e);
    }

    private void OnSaveLayout(object sender, RoutedEventArgs e)
    {
        var existing = LayoutStore.List(Program.LayoutsDir);
        var name = LayoutStore.CleanName(LayoutName.Text);
        if (name.Length == 0)
        {
            var n = existing.Count + 1;
            while (existing.Any(l => l.Name == Strings.DefaultLayoutName(n)))
                n++;
            name = Strings.DefaultLayoutName(n);
        }

        // Aynı adda bir düzen varsa yenisi onun yerine geçer.
        var layout = Program.CaptureLayout(name);
        var same = existing.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (same != null)
        {
            layout.Id = same.Id;
            layout.Created = same.Created;
        }
        if (!TryWrite(() => LayoutStore.Save(Program.LayoutsDir, layout)))
            return;
        LayoutName.Text = "";
        LoadLayouts();
    }

    private void OnUpdateLayout(object sender, RoutedEventArgs e)
    {
        var row = (LayoutRow)((FrameworkElement)sender).DataContext;
        var layout = Program.CaptureLayout(row.Layout.Name);
        layout.Id = row.Layout.Id;
        layout.Created = row.Layout.Created;
        if (TryWrite(() => LayoutStore.Save(Program.LayoutsDir, layout)))
            LoadLayouts();
    }

    private void OnDeleteLayout(object sender, RoutedEventArgs e)
    {
        var row = (LayoutRow)((FrameworkElement)sender).DataContext;
        if (!row.ConfirmingDelete)
        {
            row.ConfirmingDelete = true; // ilk tık "Emin misin?" sorar
            return;
        }
        if (TryWrite(() => LayoutStore.Delete(Program.LayoutsDir, row.Layout.Id)))
            LoadLayouts();
    }

    private void OnApplyLayout(object sender, RoutedEventArgs e)
    {
        var row = (LayoutRow)((FrameworkElement)sender).DataContext;
        RunOnDesktopAndClose(() => Program.ApplyLayout(row.Layout));
    }

    private void OnRestoreBackup(object sender, RoutedEventArgs e)
    {
        var row = (LayoutRow)((FrameworkElement)sender).DataContext;
        RunOnDesktopAndClose(() => Program.RestorePositions(row.Layout));
    }

    /// <summary>Pencereyi gizler, masaüstünde işlemi yapar ve pencereyi kapatır (sonucu görebilmek için).</summary>
    private void RunOnDesktopAndClose(Action action)
    {
        Hide();
        try
        {
            using var _ = CommandLock.TakeOrThrow();
            action();
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                                   || ex is InvalidOperationException || ex is COMException)
        {
            Program.ShowMessage($"{Strings.Error}\n\n{ex.Message}", 0x10);
        }
        Close();
    }

    private static bool TryWrite(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Program.ShowMessage($"{Strings.Error}\n\n{ex.Message}", 0x10);
            return false;
        }
    }

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (_ready && ModeSelected.IsChecked == true && !Edition.Allows(Feature.SelectiveHide))
        {
            // Ücretsiz sürüm: seçim geri alınır, Pro kutusu ne işe yaradığını anlatır.
            _selectiveAsked = true;
            ModeAll.IsChecked = true;
            UpdateProBanner();
            return;
        }
        UpdateModeUi();
    }

    // ------------------------------------------------------------------ Pro

    private bool _selectiveAsked;
    private int _desktopLoose;

    /// <summary>Sürüme göre Pro etiketlerini, kilitli bölümleri ve satın alma düğmesini ayarlar.</summary>
    private void ApplyEdition()
    {
        var pro = Edition.IsPro;
        ProLock.SetIsLocked(TabTidy, !pro);
        ProLock.SetIsLocked(TabRules, !pro);
        ProLock.SetIsLocked(TabLayouts, !pro);
        SelectiveProTag.Visibility = pro ? Visibility.Collapsed : Visibility.Visible;
        SidebarBuy.Visibility = pro ? Visibility.Collapsed : Visibility.Visible;
        // Uygulama ücretsiz: herkes her özelliğe sahip, "Pro etkin" yazısı anlamsız olur.
        SidebarOwned.Visibility = Visibility.Collapsed;
        // Kilitli bölümler görünür kalır ama değiştirilemez. Geri al ve otomatik yedekler (Düzenimi kurtar) açık kalır.
        foreach (var part in new UIElement[] { TidyOptions, RuleEditor, RuleList, LayoutSaveCard, LayoutList })
        {
            part.IsEnabled = pro;
            part.Opacity = pro ? 1 : 0.5;
        }
        UpdateProBanner();
    }

    /// <summary>Açık sayfa bir Pro özelliğiyse üstteki Pro kutusunu o özelliğin anlatımıyla gösterir.</summary>
    private void UpdateProBanner()
    {
        if (ProBanner == null)
            return;
        string text = null;
        if (!Edition.IsPro)
        {
            if (TabTidy.IsChecked == true) text = Strings.ProTidyText;
            else if (TabRules.IsChecked == true) text = Strings.ProRulesText;
            else if (TabLayouts.IsChecked == true) text = Strings.ProLayoutsText;
            else if (TabHide.IsChecked == true && _selectiveAsked) text = Strings.ProSelectiveText;
        }
        ProBanner.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        ProBannerText.Text = text ?? "";
        // Satışa yardım eden ipucu: kullanıcının kendi masaüstündeki dağınıklık.
        var showCount = text != null && TabTidy.IsChecked == true && _desktopLoose > 0;
        ProBannerCount.Visibility = showCount ? Visibility.Visible : Visibility.Collapsed;
        ProBannerCount.Text = showCount ? Strings.ProTidyCount(_desktopLoose) : "";
    }

    private async void OnBuyPro(object sender, RoutedEventArgs e)
    {
        var result = await StoreLicense.PurchaseAsync(new WindowInteropHelper(this).Handle);
        switch (result)
        {
            case StoreLicense.PurchaseResult.Purchased:
            case StoreLicense.PurchaseResult.AlreadyOwned:
                Edition.Override(null); // Store'a yeniden sorulsun
                if (Edition.IsPro)
                    Reopen(CurrentSettings()); // pencere Pro olarak yeniden kurulur, değişiklikler korunur
                break;
            case StoreLicense.PurchaseResult.NotAvailable:
                Program.ShowMessage(Strings.BuyOnlyInStore, 0x40);
                break;
            case StoreLicense.PurchaseResult.Failed:
                Program.ShowMessage(Strings.BuyFailed, 0x30);
                break;
        }
    }

    /// <summary>Pencereyi aynı yerde, aynı sayfada ve kaydedilmemiş değişikliklerle yeniden kurar.</summary>
    private void Reopen(Settings draft)
    {
        var next = new SettingsWindow(draft, _saved, CurrentTab)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = Left, Top = Top, Width = Width, Height = Height,
        };
        if (WindowState == WindowState.Maximized)
            next.WindowState = WindowState.Maximized;
        Application.Current.MainWindow = next;
        next.Show();
        Close();
    }

    private void UpdateModeUi()
    {
        if (PickCard == null)
            return;
        var selected = ModeSelected.IsChecked == true;
        PickCard.IsEnabled = selected;
        PickCard.Opacity = selected ? 1 : 0.45;
        Warning.Visibility = selected && _windowsShowsHiddenFiles ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildChips()
    {
        foreach (var id in Organizer.FileCategories)
        {
            var chip = new ToggleButton
            {
                Style = (Style)FindResource("Chip"),
                Content = Strings.Category(id),
                Tag = CategoryGlyphs[id],
                IsChecked = !_settings.SkippedCategories.Contains(id),
            };
            chip.Click += (_, _) => UpdateTidyCount();
            _chips[id] = chip;
            Chips.Children.Add(chip);
        }
    }

    // ------------------------------------------------------------------ Kaydet / İptal

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var updated = CurrentSettings();
        if (!TrySave(updated))
            return;
        Hide(); // değişiklikler uygulanırken pencere beklemesin
        ApplyToDesktop(updated);
        Close();
    }

    /// <summary>Ayarları kaydeder, pencereyi gizler, işi kaydedilen ayarlarla yapar ve pencereyi kapatır.</summary>
    private void SaveAndRun(Action action)
    {
        var updated = CurrentSettings();
        if (!TrySave(updated))
            return;
        Hide(); // değişiklikler uygulanırken pencere beklemesin
        ApplyToDesktop(updated);
        Run(action);
        Close();
    }

    private static void Run(Action action)
    {
        try
        {
            using var _ = CommandLock.TakeOrThrow();
            action(); // sorun olursa kendi mesajını gösterir
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                                   || ex is InvalidOperationException || ex is COMException
                                   || ex is System.ComponentModel.Win32Exception)
        {
            Program.ShowMessage($"{Strings.Error}\n\n{ex.Message}", 0x10);
        }
    }

    private void OnTidyOptionChanged(object sender, RoutedEventArgs e) => UpdateTidyCount();

    private Settings CurrentSettings()
    {
        var settings = new Settings
        {
            HideMode = ModeSelected.IsChecked == true ? HideMode.Selected : HideMode.All,
            TidyFolders = FoldersSwitch.IsChecked == true,
            TidyShortcuts = ShortcutsSwitch.IsChecked == true,
            Language = _settings.Language,
            Theme = _theme,
        };
        // Şu an masaüstünde olmayan ama daha önce seçilmiş öğeler (ör. geçici olarak taşınmış) korunur.
        settings.HiddenNames.AddRange(_items.Where(i => i.IsChecked).Select(i => i.Key).Concat(_missingNames));
        foreach (var chip in _chips.Where(c => c.Value.IsChecked != true))
            settings.SkippedCategories.Add(chip.Key);
        AddRulesTo(settings);
        AddLocationsTo(settings);
        return settings;
    }

    private static bool TrySave(Settings settings)
    {
        try
        {
            using var _ = CommandLock.TakeOrThrow();
            settings.Save(Program.SettingsFile);
            SyncSchedules(settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Program.ShowMessage($"{Strings.Error}\n\n{ex.Message}", 0x10);
            return false;
        }
    }

    /// <summary>Seçili öğeler şu an gizliyse yeni seçime göre hemen günceller.</summary>
    private void ApplyToDesktop(Settings updated)
    {
        try
        {
            using var _ = CommandLock.TakeOrThrow();
            if (SelectiveHider.IsActive(Program.HiddenStateFile))
            {
                Program.RestoreSelected();
                if (updated.HideMode == HideMode.Selected && updated.HiddenNames.Count > 0)
                    Program.HideSelected(updated.HiddenNames);
            }
            else if (updated.HideMode == HideMode.Selected && _saved.HideMode == HideMode.All)
            {
                // "Tümünü gizle" modundan çıkarken simgeler gizli kalmasın.
                Desktop.SetIconsVisible(true);
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                                   || ex is InvalidOperationException || ex is COMException)
        {
            Program.ShowMessage($"{Strings.Error}\n\n{ex.Message}", 0x10);
        }
    }

    // ------------------------------------------------------------------ Tema

    private void ApplyTheme(bool dark)
    {
        var palette = dark
            ? new Dictionary<string, string>
            {
                ["Bg"] = "#202020", ["Footer"] = "#1C1C1C", ["Sidebar"] = "#1A1A1A", ["Card"] = "#2B2B2B", ["Subtle"] = "#3A3A3A",
                ["Segment"] = "#151515", ["TabOn"] = "#383838",
                ["Input"] = "#1F1F1F", ["Hover"] = "#363636", ["Stroke"] = "#3A3A3A", ["StrokeStrong"] = "#5A5A5A",
                ["Fg"] = "#F3F3F3", ["SubFg"] = "#A9A9A9", ["ScrollThumb"] = "#5C5C5C",
                ["Accent"] = "#6CA6FF", ["AccentHover"] = "#86B6FF", ["AccentSoft"] = "#1E2C45",
                ["AccentText"] = "#8DBBFF", ["OnAccent"] = "#0A1830",
                ["WarnBg"] = "#3D3214", ["WarnFg"] = "#F4D27A",
            }
            : new Dictionary<string, string>
            {
                ["Bg"] = "#F7F7F7", ["Footer"] = "#EFEFEF", ["Sidebar"] = "#EBEBEB", ["Card"] = "#FFFFFF", ["Subtle"] = "#ECECEC",
                ["Segment"] = "#E3E3E3", ["TabOn"] = "#FFFFFF",
                ["Input"] = "#FAFAFA", ["Hover"] = "#F0F3F8", ["Stroke"] = "#E1E1E1", ["StrokeStrong"] = "#BDBDBD",
                ["Fg"] = "#1B1B1B", ["SubFg"] = "#616161", ["ScrollThumb"] = "#C2C2C2",
                ["Accent"] = "#2F6FEB", ["AccentHover"] = "#255FD1", ["AccentSoft"] = "#EAF1FE",
                ["AccentText"] = "#1F5BD1", ["OnAccent"] = "#FFFFFF",
                ["WarnBg"] = "#FFF4CE", ["WarnFg"] = "#5C4400",
            };
        foreach (var pair in palette)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(pair.Value));
            brush.Freeze();
            Resources[pair.Key] = brush;
        }
    }

    private static bool IsDarkTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    private static bool WindowsShowsHiddenFiles()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
        return key?.GetValue("Hidden") is int hidden && hidden == 1;
    }

    private void UseDarkTitleBar(bool dark)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var value = dark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
}

/// <summary>Explorer'ın gösterdiği simgeyi (resimler için küçük resmi) alır.</summary>
internal static class ShellImage
{
    public static ImageSource Get(string path, int size)
    {
        IntPtr hbitmap = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out IShellItemImageFactory factory) != 0 || factory == null)
                return null;
            try
            {
                if (factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF_BIGGERSIZEOK, out hbitmap) != 0)
                    return null;
            }
            finally { Marshal.ReleaseComObject(factory); }
            return FromHBitmap(hbitmap);
        }
        catch (Exception ex) when (ex is COMException || ex is ArgumentException || ex is InvalidCastException)
        {
            return null;
        }
        finally
        {
            if (hbitmap != IntPtr.Zero)
                DeleteObject(hbitmap);
        }
    }

    // Imaging.CreateBitmapSourceFromHBitmap saydamlığı kaybeder; pikselleri kendimiz kopyalıyoruz.
    private static ImageSource FromHBitmap(IntPtr hbitmap)
    {
        var dib = new DIBSECTION();
        if (GetObject(hbitmap, Marshal.SizeOf(typeof(DIBSECTION)), ref dib) == 0
            || dib.dsBm.bmBitsPixel != 32 || dib.dsBm.bmBits == IntPtr.Zero)
        {
            var fallback = Imaging.CreateBitmapSourceFromHBitmap(hbitmap, IntPtr.Zero, Int32Rect.Empty,
                                                                 BitmapSizeOptions.FromEmptyOptions());
            fallback.Freeze();
            return fallback;
        }

        var width = dib.dsBm.bmWidth;
        var height = dib.dsBm.bmHeight;
        var stride = dib.dsBm.bmWidthBytes;
        BitmapSource source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null,
                                                  dib.dsBm.bmBits, stride * height, stride);
        if (dib.dsBmih.biHeight > 0) // alttan yukarı saklanmış DIB: dikey çevir
            source = new TransformedBitmap(source, new ScaleTransform(1, -1));
        source.Freeze();
        return source;
    }

    /// <summary>Explorer'da görünen ad (ör. "::{645FF040-…}" → "Geri Dönüşüm Kutusu").</summary>
    public static string GetDisplayName(string path)
    {
        try
        {
            var iid = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out IShellItem item) != 0 || item == null)
                return null;
            try
            {
                if (item.GetDisplayName(0 /* SIGDN_NORMALDISPLAY */, out var name) != 0 || name == IntPtr.Zero)
                    return null;
                try { return Marshal.PtrToStringUni(name); }
                finally { Marshal.FreeCoTaskMem(name); }
            }
            finally { Marshal.ReleaseComObject(item); }
        }
        catch (Exception ex) when (ex is COMException || ex is ArgumentException || ex is InvalidCastException)
        {
            return null;
        }
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void _BindToHandler(); void _GetParent();
        [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid,
                                                          [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    private const int SIIGBF_BIGGERSIZEOK = 0x1;

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter;
        public uint biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DIBSECTION
    {
        public BITMAP dsBm;
        public BITMAPINFOHEADER dsBmih;
        public uint dsBitfields0, dsBitfields1, dsBitfields2;
        public IntPtr dshSection;
        public uint dsOffset;
    }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid,
                                                          [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr h, int size, ref DIBSECTION obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);
}
