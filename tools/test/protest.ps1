param([string]$Exe = "$env:LOCALAPPDATA\Programs\KozyDesk\KozyDesk.exe")
# Ücretsiz/Pro uçtan uca: yalnızca .tdtest deneme dosyalarıyla çalışır, ayarları yedekler ve geri yükler.
# Pro'da yapılan gizleme ve toplamanın ücretsiz sürümde geri alınabildiğini, toplamanın kilitli olduğunu,
# panelde Pro kutusunun ve "dağınık dosya" ipucunun göründüğünü denetler.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class PtN { [DllImport("shell32.dll", CharSet=CharSet.Unicode)] public static extern void SHChangeNotify(int e, uint f, string a, IntPtr b); }
'@
$data = "$env:LOCALAPPDATA\KozyDesk"; $settings = "$data\settings.txt"; $state = "$data\hidden.txt"
$desk = [Environment]::GetFolderPath('DesktopDirectory')
$a = Join-Path $desk 'zz-pro-a.tdtest'; $b = Join-Path $desk 'zz-pro-b.tdtest'
$archiveTest = $null
$backup = "$env:TEMP\tidydesk-protest-settings-yedek.txt"; Copy-Item $settings $backup -Force
$fails = 0
function Check($ok, $text) { if ($ok) { "  OK   $text" } else { "  HATA $text"; $script:fails++ } }
function Run1($arg, [switch]$Free) {
    $psi = New-Object Diagnostics.ProcessStartInfo $Exe, $arg
    $psi.UseShellExecute = $false
    if ($Free) { $psi.EnvironmentVariables['TIDYDESK_EDITION'] = 'free' } else { $psi.EnvironmentVariables.Remove('TIDYDESK_EDITION') }
    [Diagnostics.Process]::Start($psi)
}
function IsHidden($p) { ([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::Hidden) -ne 0 }
function Find($root, $id) {
    $c = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty), $id
    $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $c)
}
function WaitWindow($p) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($p.MainWindowHandle -eq 0 -and -not $p.HasExited -and $sw.ElapsedMilliseconds -lt 10000) { Start-Sleep -Milliseconds 100; $p.Refresh() }
    Start-Sleep -Milliseconds 1200
    if ($p.HasExited -or $p.MainWindowHandle -eq 0) { return $null }
    [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
}
$lang = @(Get-Content $settings | Where-Object { $_ -like 'language=*' })
$skip = 'images','documents','videos','music','archives','installers','code','other' | ForEach-Object { "tidy.skip=$_" }
try {
    'x' | Set-Content -LiteralPath $a -Encoding ascii; 'x' | Set-Content -LiteralPath $b -Encoding ascii
    # Yalnızca .tdtest dosyalarını taşıyan ayar; "Sadece seçtiklerim" modunda a gizlenecek.
    @('hideMode=selected', 'hide=zz-pro-a.tdtest', 'rule=on|all||tdtest|TidyDeskDeneme') + $skip + $lang |
        Set-Content $settings -Encoding utf8

    "1) Pro: seçerek gizle"
    (Run1 'hide').WaitForExit()
    Check ((IsHidden $a) -and (Test-Path $state)) 'Pro sürümde dosya gizlendi ve kaydedildi'

    "2) Ücretsiz: tek tık TidyDesk'in gizlediğini geri getirir"
    (Run1 'toggle' -Free).WaitForExit()
    Check (-not (IsHidden $a)) 'gizlenen dosya geri geldi'
    Check (-not (Test-Path $state)) 'gizleme kaydı temizlendi'

    "3) Pro: toplama (yalnızca .tdtest)"
    (Run1 'tidy').WaitForExit()
    $archive = Get-ChildItem $desk -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'TidyDeskDeneme\zz-pro-b.tdtest') } | Select-Object -First 1
    Check ((-not (Test-Path $b)) -and $archive) 'deneme dosyaları arşive taşındı'
    if ($archive) { $archiveTest = Join-Path $archive.FullName 'TidyDeskDeneme' }

    "4) Ücretsiz: geri alma her zaman serbest"
    (Run1 'undo' -Free).WaitForExit()
    Check ((Test-Path $a) -and (Test-Path $b)) 'dosyalar masaüstüne geri geldi'

    "5) Ücretsiz: toplama kilitli, Ayarlar Toplama sayfasında Pro kutusuyla açılır"
    # Varsayılan türler açık: ipucu deneme dosyalarını "dağınık" sayar (ücretsiz sürüm hiçbir şey taşımaz).
    @('hideMode=all') + $lang | Set-Content $settings -Encoding utf8
    $p = Run1 'tidy' -Free
    $root = WaitWindow $p
    Check ((Test-Path $a) -and (Test-Path $b)) 'ücretsiz sürümde hiçbir dosya taşınmadı'
    Check ($root -ne $null) 'Ayarlar penceresi açıldı'
    if ($root) {
        $tidy = Find $root 'TabTidy'
        Check ($tidy.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) 'Toplama sayfası açık'
        $bt = Find $root 'ProBannerText'; Check ($bt -ne $null -and $bt.Current.Name.Length -gt 0) "Pro kutusu: $($bt.Current.Name)"
        $count = Find $root 'ProBannerCount'
        Check ($count -ne $null -and $count.Current.Name -match '\d') "dağınık dosya ipucu: $($count.Current.Name)"
        Check ((Find $root 'SidebarBuy') -ne $null) "yan menüde Pro'ya geç düğmesi"

        "6) Ücretsiz: 'Sadece seçtiklerim' seçilemez, Pro kutusu açıklar"
        (Find $root 'TabHide').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 400
        (Find $root 'ModeSelected').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 400
        $all = (Find $root 'ModeAll').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
        Check $all 'seçim "Tüm simgeleri gizle"de kaldı'
        $bt = Find $root 'ProBannerText'; Check ($bt -ne $null -and $bt.Current.Name.Length -gt 0) "Gizleme sayfasında Pro kutusu: $($bt.Current.Name)"
        if (-not $p.HasExited) { Stop-Process -Id $p.Id }
    }
    Start-Sleep -Milliseconds 500

    "7) Pro: aynı sayfada Pro kutusu ve düğme yok"
    $p = Run1 'settings'
    $root = WaitWindow $p
    if ($root) {
        (Find $root 'TabTidy').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Start-Sleep -Milliseconds 400
        Check ((Find $root 'ProBannerText') -eq $null) 'Pro kutusu yok'
        Check ((Find $root 'SidebarBuy') -eq $null) "Pro'ya geç düğmesi yok"
        Check ((Find $root 'SidebarOwned') -eq $null) 'Pro etkin yazısı yok (uygulama ücretsiz)'
        Stop-Process -Id $p.Id
    } else { Check $false 'Pro: Ayarlar açılmadı' }
}
finally {
    Start-Sleep -Milliseconds 500
    if (Test-Path $state) { @('hideMode=selected', 'hide=zz-pro-a.tdtest') | Set-Content $settings -Encoding utf8; (Run1 'show').WaitForExit() }
    foreach ($f in @($a, $b) + @(if ($archiveTest) { Join-Path $archiveTest 'zz-pro-a.tdtest'; Join-Path $archiveTest 'zz-pro-b.tdtest' })) {
        if (Test-Path -LiteralPath $f) { [IO.File]::SetAttributes($f, 'Normal'); Remove-Item -LiteralPath $f -Force; [PtN]::SHChangeNotify(0x4, 0x1005, $f, [IntPtr]::Zero) }
    }
    if ($archiveTest -and (Test-Path $archiveTest) -and -not (Get-ChildItem $archiveTest)) { Remove-Item $archiveTest }
    Copy-Item $backup $settings -Force
    "ayarlar geri yüklendi; hata sayısı: $fails"
}
