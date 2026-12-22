using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace TidyDesk;

/// <summary>Kurallar listesindeki bir satır.</summary>
public sealed class RuleRow : INotifyPropertyChanged
{
    private bool _confirmingDelete, _editing, _isFirst;

    public RuleRow(TidyRule rule) => Rule = rule;

    public TidyRule Rule { get; private set; }
    public string Title => Strings.RuleTitle(Rule.NameContains, Rule.Extensions);
    public string Details => Strings.RuleDetails(Rule, LocationName);

    /// <summary>Konum kimliğinden görünen ad (pencere kurar; eklenip kaydedilmemiş klasörler de dahil).</summary>
    public static Func<string, string> LocationName { get; set; } = id => id;

    public void RefreshDetails() => Changed(nameof(Details));
    public string DeleteText => _confirmingDelete ? Strings.ConfirmDelete : Strings.Delete;
    public Visibility UpVisibility => _isFirst ? Visibility.Hidden : Visibility.Visible;

    public bool Enabled
    {
        get => Rule.Enabled;
        set { Rule.Enabled = value; Changed(nameof(Enabled)); }
    }

    public bool ConfirmingDelete
    {
        get => _confirmingDelete;
        set { _confirmingDelete = value; Changed(nameof(DeleteText)); }
    }

    public bool Editing
    {
        get => _editing;
        set { _editing = value; Changed(nameof(Editing)); }
    }

    public bool IsFirst
    {
        set { _isFirst = value; Changed(nameof(UpVisibility)); }
    }

    public void Replace(TidyRule rule)
    {
        rule.Enabled = Rule.Enabled;
        Rule = rule;
        Changed(nameof(Title));
        Changed(nameof(Details));
    }

    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    public event PropertyChangedEventHandler PropertyChanged;
}

public partial class SettingsWindow
{
    private readonly ObservableCollection<RuleRow> _rules = new();
    private RuleRow _editingRule;

    private void LoadRules()
    {
        foreach (var rule in _settings.Rules)
            _rules.Add(new RuleRow(rule.Clone()));
        RuleList.ItemsSource = _rules;
        // Ücretsiz sürümde kartı görünmeyen klasörlerin adları da ayarlardan bulunur.
        RuleRow.LocationName = id => _locations.FirstOrDefault(l => string.Equals(l.Location.Id, id, StringComparison.OrdinalIgnoreCase))?.Name
                                     ?? (id == Location.DownloadsId ? Strings.ScopeDownloads : null)
                                     ?? _settings.Folders.Where(f => f.Id == id).Select(f => Location.FolderName(f.Path)).FirstOrDefault()
                                     ?? Strings.RemovedFolder;
        RefreshScopeChips();
        RefreshRuleList();
        UpdateRulePreview();
    }

    private void RefreshRuleList()
    {
        for (var i = 0; i < _rules.Count; i++)
            _rules[i].IsFirst = i == 0;
        NoRulesText.Visibility = _rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateTidyCount(); // kurallar Toplama sekmesindeki sayıları da değiştirir
    }

    /// <summary>Düzenleyicideki alanlardan bir kural kurar (geçerli olmayabilir).</summary>
    private TidyRule RuleFromEditor()
    {
        var rule = new TidyRule { Target = TidyRule.CleanTarget(RuleTarget.Text) };
        rule.Locations.AddRange(SelectedScope());
        rule.NameContains.AddRange(TidyRule.ParseWords(RuleWords.Text));
        rule.Extensions.AddRange(TidyRule.ParseExtensions(RuleExts.Text));
        return rule;
    }

    private void OnRuleEditorChanged(object sender, RoutedEventArgs e) => UpdateRulePreview();

    /// <summary>Yazılan kurala şu an kaç dosyanın uyduğunu gösterir.</summary>
    private void UpdateRulePreview()
    {
        if (RulePreview == null || RuleTarget == null || ScopeChips == null || _scopeAll == null)
            return; // pencere henüz kuruluyor
        var rule = RuleFromEditor();
        if (!rule.HasCondition)
        {
            RulePreview.Text = RuleWords.Text.Length + RuleExts.Text.Length == 0 ? "" : Strings.RuleNeedsCondition;
            return;
        }
        var count = 0;
        foreach (var row in _locations.Where(l => rule.Everywhere || rule.Locations.Contains(l.Location.Id)))
        {
            if (!row.Location.Exists)
                continue;
            try
            {
                count += Directory.EnumerateFiles(row.Location.Path)
                    .Count(f => rule.Matches(Path.GetFileName(f))
                                && (File.GetAttributes(f) & (FileAttributes.Hidden | FileAttributes.System)) == 0);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
        RulePreview.Text = Strings.RuleMatches(count);
    }

    private void OnAddRule(object sender, RoutedEventArgs e)
    {
        var rule = RuleFromEditor();
        if (!rule.HasCondition)
        {
            RulePreview.Text = Strings.RuleNeedsCondition;
            (RuleWords.Text.Length == 0 ? RuleWords : RuleExts).Focus();
            return;
        }
        if (!rule.IsValid)
        {
            RulePreview.Text = Strings.RuleNeedsTarget;
            RuleTarget.Focus();
            return;
        }

        if (_editingRule != null)
            _editingRule.Replace(rule);
        else
            _rules.Add(new RuleRow(rule));
        ResetRuleEditor();
        RefreshRuleList();
    }

    private void OnEditRule(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not RuleRow row)
            return;
        ResetRuleEditor();
        _editingRule = row;
        row.Editing = true;
        RuleWords.Text = string.Join(", ", row.Rule.NameContains);
        RuleExts.Text = string.Join(", ", row.Rule.Extensions.Select(x => x.TrimStart('.')));
        RuleTarget.Text = row.Rule.Target;
        SelectScope(row.Rule.Locations);
        RuleEditorTitle.Text = Strings.EditRule;
        AddRuleText.Text = Strings.SaveRule;
        AddRuleGlyph.Text = "\uE73E";
        CancelRuleEdit.Visibility = Visibility.Visible;
        RuleEditor.BringIntoView();
        RuleWords.Focus();
    }

    private void OnCancelRuleEdit(object sender, RoutedEventArgs e) => ResetRuleEditor();

    private void ResetRuleEditor()
    {
        if (_editingRule != null)
            _editingRule.Editing = false;
        _editingRule = null;
        RuleWords.Text = RuleExts.Text = RuleTarget.Text = "";
        SelectScope(Array.Empty<string>());
        RuleEditorTitle.Text = Strings.NewRule;
        AddRuleText.Text = Strings.AddRule;
        AddRuleGlyph.Text = "\uE710";
        CancelRuleEdit.Visibility = Visibility.Collapsed;
        UpdateRulePreview();
    }

    private void OnDeleteRule(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not RuleRow row)
            return;
        if (!row.ConfirmingDelete)
        {
            foreach (var other in _rules)
                other.ConfirmingDelete = false;
            row.ConfirmingDelete = true;
            return;
        }
        if (row == _editingRule)
            ResetRuleEditor();
        _rules.Remove(row);
        RefreshRuleList();
    }

    private void OnRuleUp(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is RuleRow row && _rules.IndexOf(row) is var i and > 0)
        {
            _rules.Move(i, i - 1);
            RefreshRuleList();
        }
    }

    private void OnRuleToggled(object sender, RoutedEventArgs e) => UpdateTidyCount();

    private void OnPickRuleFolder(object sender, RoutedEventArgs e)
    {
        var start = TidyRule.CleanTarget(RuleTarget.Text);
        var picked = FolderPicker.Pick(new WindowInteropHelper(this).Handle, Strings.PickFolder,
                                       Directory.Exists(start) ? start : null);
        if (picked != null)
            RuleTarget.Text = picked;
    }

    // ------------------------------------------------------------------ "Nerede" çipleri

    private System.Windows.Controls.Primitives.ToggleButton _scopeAll;
    private readonly System.Collections.Generic.Dictionary<string, System.Windows.Controls.Primitives.ToggleButton> _scopeChips =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"Her yerde" ve her konum için bir çip; konum eklenip çıkarılınca yeniden kurulur.</summary>
    private void RefreshScopeChips()
    {
        if (ScopeChips == null)
            return;
        var selected = _scopeAll == null ? Array.Empty<string>() : SelectedScope().ToArray();
        ScopeChips.Children.Clear();
        _scopeChips.Clear();

        _scopeAll = NewChip(Strings.Everywhere, "\uE8A9");
        _scopeAll.Click += (_, _) => SelectScope(Array.Empty<string>());
        foreach (var row in _locations)
        {
            var chip = NewChip(row.Name, row.Glyph);
            chip.ToolTip = row.Location.Path;
            chip.Click += (_, _) =>
            {
                if (!_scopeChips.Values.Any(c => c.IsChecked == true))
                    _scopeAll.IsChecked = true; // hiçbiri seçili değilse "her yerde"
                else
                    _scopeAll.IsChecked = false;
                UpdateRulePreview();
            };
            _scopeChips[row.Location.Id] = chip;
        }
        SelectScope(selected.Where(_scopeChips.ContainsKey));
        foreach (var rule in _rules)
            rule.RefreshDetails();

        System.Windows.Controls.Primitives.ToggleButton NewChip(string text, string glyph)
        {
            var chip = new System.Windows.Controls.Primitives.ToggleButton
            {
                Style = (Style)FindResource("Chip"),
                Content = text,
                Tag = glyph,
            };
            ScopeChips.Children.Add(chip);
            return chip;
        }
    }

    private System.Collections.Generic.IEnumerable<string> SelectedScope() =>
        _scopeChips.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToList();

    private void SelectScope(System.Collections.Generic.IEnumerable<string> ids)
    {
        if (_scopeAll == null)
            return;
        var set = new System.Collections.Generic.HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        foreach (var chip in _scopeChips)
            chip.Value.IsChecked = set.Contains(chip.Key);
        _scopeAll.IsChecked = set.Count == 0;
        UpdateRulePreview();
    }

    /// <summary>Ayarlara kaydedilecek kurallar, ekrandaki sırayla.</summary>
    private void AddRulesTo(Settings settings)
    {
        foreach (var row in _rules)
            settings.Rules.Add(row.Rule);
    }
}

/// <summary>Windows'un modern klasör seçme penceresi (IFileOpenDialog, FOS_PICKFOLDERS).</summary>
internal static class FolderPicker
{
    public static string Pick(IntPtr owner, string title, string startFolder)
    {
        IFileOpenDialog dialog = null;
        try
        {
            dialog = (IFileOpenDialog)new FileOpenDialogCom();
            dialog.GetOptions(out var options);
            dialog.SetOptions(options | 0x20 /* FOS_PICKFOLDERS */ | 0x40 /* FOS_FORCEFILESYSTEM */);
            dialog.SetTitle(title);
            if (startFolder != null
                && SHCreateItemFromParsingName(startFolder, IntPtr.Zero, typeof(IShellItem).GUID, out IShellItem folder) == 0)
                dialog.SetFolder(folder);
            if (dialog.Show(owner) != 0)
                return null; // vazgeçildi
            dialog.GetResult(out var item);
            item.GetDisplayName(0x80058000 /* SIGDN_FILESYSPATH */, out var path);
            return path;
        }
        catch (COMException) { return null; }
        finally
        {
            if (dialog != null)
                Marshal.ReleaseComObject(dialog);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindCtx, [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
                                                          out IShellItem item);

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    private class FileOpenDialogCom { }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, int fdap);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
        void GetResults(out IntPtr ppenum);
        void GetSelectedItems(out IntPtr ppsai);
    }
}
