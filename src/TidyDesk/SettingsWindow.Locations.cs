using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace TidyDesk;

/// <summary>Toplama sekmesindeki bir konum kartı: sayım, son toplama, zamanlama ve ön izleme.</summary>
public sealed class LocationRow : INotifyPropertyChanged
{
    private string _countText = "", _lastText = "", _autoError = "", _daysText, _timeText, _ageText;
    private bool _canTidy, _canUndo, _editing, _confirmingRemove, _previewShown;
    private ScheduleMode _mode;
    private List<string> _previewLines = new();

    public LocationRow(Location location, Schedule schedule)
    {
        Location = location;
        Schedule = schedule.Clone();
        LoadEditor();
    }

    public Location Location { get; }
    public Schedule Schedule { get; private set; }
    /// <summary>Bu konum hiç toplanmadıysa (kullanıcı klasörü) ilk "Şimdi topla" önce ön izleme gösterir.</summary>
    public bool NeedsPreview { get; set; }

    public string Name => Location.DisplayName;
    public string PathText => Location.Path;
    public string Glyph => Location.Kind switch
    {
        LocationKind.Desktop => "\uE7F4",
        LocationKind.Downloads => "\uE896",
        _ => "\uE8B7",
    };
    public string OpenText => Location.Kind == LocationKind.Desktop ? Strings.OpenArchiveLink : Strings.OpenDownloadsLink;
    public Visibility RemoveVisibility => Location.Kind == LocationKind.Custom ? Visibility.Visible : Visibility.Collapsed;
    public string RemoveText => _confirmingRemove ? Strings.ConfirmDelete : Strings.RemoveFolder;
    public Visibility AutoVisibility => Edition.Allows(Feature.AutoTidy) ? Visibility.Visible : Visibility.Collapsed;
    public string GroupName => "sched-" + Location.Id;

    public string CountText { get => _countText; set => Set(ref _countText, value, nameof(CountText)); }
    public string LastText { get => _lastText; set => Set(ref _lastText, value, nameof(LastText)); }

    public bool CanTidy
    {
        get => _canTidy;
        set { _canTidy = value; Changed(nameof(CanTidy)); Changed(nameof(TidyOpacity)); }
    }
    public double TidyOpacity => _canTidy ? 1 : 0.5;
    public string TidyButtonText => _previewShown ? Strings.ConfirmTidy : Strings.TidyNow;

    public bool CanUndo
    {
        get => _canUndo;
        set { _canUndo = value; Changed(nameof(CanUndo)); Changed(nameof(UndoOpacity)); }
    }
    public double UndoOpacity => _canUndo ? 1 : 0.5;

    public string AutoErrorText
    {
        get => _autoError;
        set { _autoError = value ?? ""; Changed(nameof(AutoErrorText)); Changed(nameof(AutoErrorVisibility)); }
    }
    public Visibility AutoErrorVisibility => _autoError.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public bool ConfirmingRemove
    {
        get => _confirmingRemove;
        set { _confirmingRemove = value; Changed(nameof(RemoveText)); }
    }

    // --- ön izleme

    public bool PreviewShown
    {
        get => _previewShown;
        set { _previewShown = value; Changed(nameof(PreviewVisibility)); Changed(nameof(TidyButtonText)); }
    }
    public Visibility PreviewVisibility => _previewShown ? Visibility.Visible : Visibility.Collapsed;
    public List<string> PreviewLines { get => _previewLines; set { _previewLines = value; Changed(nameof(PreviewLines)); } }

    // --- zamanlama özeti ve düzenleyici

    public string ScheduleText => Strings.ScheduleSummary(Schedule);
    public string ScheduleButtonText => _editing ? Strings.Done : Strings.Change;

    public bool Editing
    {
        get => _editing;
        set { _editing = value; Changed(nameof(EditorVisibility)); Changed(nameof(ScheduleButtonText)); }
    }
    public Visibility EditorVisibility => _editing ? Visibility.Visible : Visibility.Collapsed;

    public bool ModeOff { get => _mode == ScheduleMode.Off; set { if (value) SetMode(ScheduleMode.Off); } }
    public bool ModeDays { get => _mode == ScheduleMode.EveryDays; set { if (value) SetMode(ScheduleMode.EveryDays); } }
    public bool ModeLogon { get => _mode == ScheduleMode.AtLogon; set { if (value) SetMode(ScheduleMode.AtLogon); } }
    public Visibility DaysVisibility => _mode == ScheduleMode.EveryDays ? Visibility.Visible : Visibility.Collapsed;
    public Visibility AgeVisibility => _mode == ScheduleMode.Off ? Visibility.Collapsed : Visibility.Visible;

    public string DaysText { get => _daysText; set { _daysText = value; Commit(); } }
    public string TimeText { get => _timeText; set { _timeText = value; Commit(); } }
    public string AgeText { get => _ageText; set { _ageText = value; Commit(); } }

    /// <summary>Düzenleyicinin altındaki açıklama ya da hata.</summary>
    public string EditorHint { get; private set; } = "";

    private void SetMode(ScheduleMode mode)
    {
        _mode = mode;
        Changed(nameof(ModeOff)); Changed(nameof(ModeDays)); Changed(nameof(ModeLogon));
        Changed(nameof(DaysVisibility)); Changed(nameof(AgeVisibility));
        Commit();
    }

    private void LoadEditor()
    {
        _mode = Schedule.Mode;
        _daysText = Schedule.Days.ToString(CultureInfo.InvariantCulture);
        _timeText = Schedule.Time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        _ageText = Schedule.MinAgeDays.ToString(CultureInfo.InvariantCulture);
        EditorHint = Strings.ScheduleHint;
    }

    /// <summary>Düzenleyicideki değerler geçerliyse zamanlamaya yazar; değilse nedenini gösterir.</summary>
    private void Commit()
    {
        string error = null;
        var next = Schedule.Clone();
        next.Mode = _mode;
        if (_mode == ScheduleMode.EveryDays)
        {
            if (!int.TryParse(_daysText, NumberStyles.None, CultureInfo.InvariantCulture, out var days) || days < 1 || days > Schedule.MaxDays)
                error = Strings.ScheduleBadDays;
            else
                next.Days = days;
            if (!Schedule.TryParseTime(_timeText, out var time))
                error ??= Strings.ScheduleBadTime;
            else
                next.Time = time;
        }
        if (_mode != ScheduleMode.Off)
        {
            if (!int.TryParse(_ageText, NumberStyles.None, CultureInfo.InvariantCulture, out var age) || age > Schedule.MaxAgeDays)
                error ??= Strings.ScheduleBadAge;
            else
                next.MinAgeDays = age;
        }
        if (error == null)
            Schedule = next;
        EditorHint = error ?? Strings.ScheduleHint;
        Changed(nameof(EditorHint));
        Changed(nameof(ScheduleText));
    }

    private void Set(ref string field, string value, string name)
    {
        field = value;
        Changed(name);
    }

    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    public event PropertyChangedEventHandler PropertyChanged;
}

public partial class SettingsWindow
{
    private readonly ObservableCollection<LocationRow> _locations = new();
    private string _pendingFolder;

    private void LoadLocations()
    {
        foreach (var location in Program.AllLocations(_settings))
            _locations.Add(NewRow(location));
        LocationList.ItemsSource = _locations;
        NotifySwitch.IsChecked = _settings.AutoNotify;
        var auto = Edition.Allows(Feature.AutoTidy);
        NotifySwitch.Visibility = NotifySeparator.Visibility = auto ? Visibility.Visible : Visibility.Collapsed;
        // Ücretsiz sürümde görünür ama kilitli (Pro kutusu ne işe yaradığını anlatır).
        AddFolderButton.IsEnabled = Edition.Allows(Feature.CustomFolders);
        AddFolderButton.Opacity = AddFolderButton.IsEnabled ? 1 : 0.5;
    }

    private LocationRow NewRow(Location location) => new(location, _settings.ScheduleFor(location.Id))
    {
        NeedsPreview = location.Kind == LocationKind.Custom && !Organizer.CanUndo(location.HistoryDir)
                       && AutoLog.Last(Program.DataDir, location.Id) == null,
    };

    /// <summary>Kartlardaki sayıları, son toplama satırını ve hataları yeniler.</summary>
    private void UpdateTidyCount()
    {
        if (_chips.Count == 0 || RuleList?.ItemsSource == null || LocationList?.ItemsSource == null)
            return; // pencere henüz kuruluyor
        var settings = CurrentSettings();
        foreach (var row in _locations)
        {
            var location = row.Location;
            if (!location.Exists)
            {
                row.CountText = Strings.FolderMissing(location.Path);
                row.CanTidy = false;
            }
            else
            {
                var plan = Plan(location, settings);
                row.CountText = Strings.LocationCount(plan.Count);
                row.CanTidy = plan.Count > 0 && Edition.Allows(Feature.Tidy);
                if (location.Kind == LocationKind.Desktop)
                    _desktopLoose = plan.Count;
                if (row.PreviewShown)
                    row.PreviewLines = PreviewLines(location, plan);
            }

            var last = Organizer.LatestSessionInfo(location.HistoryDir);
            row.LastText = last is { } l ? Strings.LastTidy(l.When, l.Count) : Strings.NoTidyYet;
            row.CanUndo = last != null;

            var auto = AutoLog.Last(Program.DataDir, location.Id);
            row.AutoErrorText = auto != null && auto.Failed > 0 && row.Schedule.IsOn
                ? Strings.AutoFailed(auto.When, auto.Failed, auto.Error) : "";
        }
        UpdateProBanner();
    }

    private static List<MoveRecord> Plan(Location location, Settings settings)
    {
        try
        {
            return Organizer.Plan(location.Path, location.Archive, settings.TidyFolders, settings.TidyShortcuts,
                                  settings.SkippedCategories, settings.RulesFor(location.Id));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return new List<MoveRecord>(); }
    }

    /// <summary>"fatura.pdf → Belgeler" satırları; en fazla 12 tane.</summary>
    private static List<string> PreviewLines(Location location, List<MoveRecord> plan)
    {
        var lines = plan.Take(12).Select(m =>
        {
            var folder = Path.GetDirectoryName(m.Destination);
            var shown = folder.StartsWith(location.Archive, StringComparison.OrdinalIgnoreCase)
                ? folder.Substring(location.Archive.Length).TrimStart('\\')
                : folder;
            return $"{Path.GetFileName(m.Source)}  →  {shown}";
        }).ToList();
        if (plan.Count > 12)
            lines.Add(Strings.AndMore(plan.Count - 12));
        return lines;
    }

    private static LocationRow RowOf(object sender) => (sender as FrameworkElement)?.DataContext as LocationRow;

    private void OnTidyLocation(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row)
            return;
        // Hiç toplanmamış bir klasörde önce neyin nereye gideceği gösterilir; ikinci tık toplar.
        if (row.NeedsPreview && !row.PreviewShown)
        {
            row.PreviewLines = PreviewLines(row.Location, Plan(row.Location, CurrentSettings()));
            row.PreviewShown = true;
            return;
        }
        var id = row.Location.Id;
        SaveAndRun(() => Program.TidyLocationById(id));
    }

    // Geri alma ayarlara dokunmaz; pencere açık kalır ve kartlar yenilenir.
    private void OnUndoLocation(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row)
            return;
        Run(() => Program.UndoLocationById(row.Location.Id));
        UpdateTidyCount();
    }

    private void OnOpenLocation(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row)
            return;
        if (row.Location.Kind == LocationKind.Desktop)
            Run(Program.OpenArchive);
        else if (row.Location.Exists)
            Run(() => System.Diagnostics.Process.Start("explorer.exe", $"\"{row.Location.Path}\""));
    }

    private void OnRemoveLocation(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is not { } row || row.Location.Kind != LocationKind.Custom)
            return;
        if (!row.ConfirmingRemove)
        {
            foreach (var other in _locations)
                other.ConfirmingRemove = false;
            row.ConfirmingRemove = true;
            return;
        }
        _locations.Remove(row);
        RefreshScopeChips();
        UpdateTidyCount();
    }

    private void OnToggleScheduleEditor(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row)
            row.Editing = !row.Editing;
    }

    // ------------------------------------------------------------------ klasör ekleme

    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var picked = FolderPicker.Pick(new WindowInteropHelper(this).Handle, Strings.AddFolder, null);
        if (picked == null)
            return;
        var (verdict, reason) = FolderSafety.Check(picked, _locations.Select(l => l.Location.Path),
                                                   FolderSafety.DefaultProtectedRoots());
        switch (verdict)
        {
            case FolderVerdict.Blocked:
                ShowFolderNotice(reason, confirm: false);
                _pendingFolder = null;
                break;
            case FolderVerdict.Warn:
                ShowFolderNotice(Strings.FolderWarnPrefix(Location.FolderName(picked)) + " " + reason, confirm: true);
                _pendingFolder = picked;
                break;
            default:
                AddFolder(picked);
                break;
        }
    }

    private void OnAddFolderAnyway(object sender, RoutedEventArgs e)
    {
        if (_pendingFolder != null)
            AddFolder(_pendingFolder);
    }

    private void OnAddFolderCancel(object sender, RoutedEventArgs e)
    {
        _pendingFolder = null;
        AddFolderNotice.Visibility = Visibility.Collapsed;
    }

    private void ShowFolderNotice(string text, bool confirm)
    {
        AddFolderNoticeText.Text = text;
        AddFolderConfirm.Visibility = confirm ? Visibility.Visible : Visibility.Collapsed;
        AddFolderNotice.Visibility = Visibility.Visible;
    }

    private void AddFolder(string path)
    {
        _pendingFolder = null;
        AddFolderNotice.Visibility = Visibility.Collapsed;
        var full = Path.GetFullPath(path).TrimEnd('\\');
        var id = CustomFolder.NewId();
        var location = new Location
        {
            Id = id, Kind = LocationKind.Custom, Path = full, Archive = full,
            HistoryDir = Path.Combine(Program.HistoryDir, id),
        };
        var row = new LocationRow(location, new Schedule()) { NeedsPreview = true };
        _locations.Add(row);
        RefreshScopeChips();
        UpdateTidyCount();
        // Yeni klasörün neyin nereye gideceği hemen görünsün.
        row.PreviewLines = PreviewLines(location, Plan(location, CurrentSettings()));
        row.PreviewShown = true;
    }

    /// <summary>Kartlardaki klasörleri, zamanlamaları ve bildirim seçimini ayarlara ekler.</summary>
    private void AddLocationsTo(Settings settings)
    {
        foreach (var row in _locations)
        {
            if (row.Location.Kind == LocationKind.Custom)
                settings.Folders.Add(new CustomFolder { Id = row.Location.Id, Path = row.Location.Path });
            if (row.Schedule.IsOn)
                settings.Schedules[row.Location.Id] = row.Schedule;
        }
        settings.AutoNotify = NotifySwitch.IsChecked == true;

        // Pro değilse İndirilenler'in ve klasörlerin kartı gösterilmez; kayıtlı klasörler ve zamanlamaları
        // silinmeden saklanır (Pro yeniden alınınca olduğu gibi geri gelir).
        foreach (var folder in _settings.Folders.Where(f => !settings.Folders.Any(x => x.Id == f.Id)
                                                            && !_locations.Any(r => r.Location.Id == f.Id)
                                                            && !Edition.Allows(Feature.CustomFolders)))
            settings.Folders.Add(folder);
        foreach (var pair in _settings.Schedules.Where(p => !_locations.Any(r => string.Equals(r.Location.Id, p.Key, StringComparison.OrdinalIgnoreCase))
                                                            && !settings.Schedules.ContainsKey(p.Key) && !Edition.IsPro))
            settings.Schedules[pair.Key] = pair.Value;
    }

    /// <summary>Kaydedilen zamanlamaları Windows Görev Zamanlayıcısı'na yansıtır.</summary>
    private static void SyncSchedules(Settings settings)
    {
        var wanted = Edition.Allows(Feature.AutoTidy)
            ? Program.AllLocations(settings).Select(l => (l.Id, settings.ScheduleFor(l.Id))).ToList()
            : new List<(string, Schedule)>();
        var errors = AutoScheduler.Sync(wanted, Program.LaunchPath, Program.DataDir);
        if (errors.Count > 0)
            Program.ShowMessage(Strings.ScheduleFailed + "\n\n" + string.Join("\n", errors.Select(e => "• " + e.Error)), 0x30);
    }
}
