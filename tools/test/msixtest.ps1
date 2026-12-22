param([string]$PackageName = 'KozyDesk.Dev')
# Store paketinde (MSIX, uygulama takma adı üzerinden) TidyDesk'in işlerini dener. Paket build-msix.ps1 -Register
# (-DevBuild: Pro) ile kurulmuş olmalı. Yalnızca deneme dosyaları (.tdtest) ve %TEMP%'te bir deneme klasörü kullanılır.
# Paket AppData'ya yazdıklarını kendi özel klasörüne yönlendirebilir (sanallaştırma); ayarlar iki yerde de yedeklenir.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class MxW {
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  public static bool IconsVisible() {
    IntPtr dv = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
    if (dv == IntPtr.Zero) EnumWindows((h, l) => { dv = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null); return dv == IntPtr.Zero; }, IntPtr.Zero);
    IntPtr lv = FindWindowEx(dv, IntPtr.Zero, "SysListView32", null);
    return lv != IntPtr.Zero && IsWindowVisible(lv);
  }
}
'@
$pkg = Get-AppxPackage -Name $PackageName
if (-not $pkg) { throw "paket kurulu değil: $PackageName" }
$alias = "$env:LOCALAPPDATA\Microsoft\WindowsApps\KozyDesk.exe"
$real = "$env:LOCALAPPDATA\KozyDesk"
$private = "$env:LOCALAPPDATA\Packages\$($pkg.PackageFamilyName)\LocalCache\Local\KozyDesk"
$desk = [Environment]::GetFolderPath('DesktopDirectory')
$file = Join-Path $desk 'zz-msix.tdtest'
$folder = Join-Path $env:TEMP 'TidyDeskMsixTest'
$id = 'f0a5e1c00'
$recycle = '::{645FF040-5081-101B-9F08-00AA002F954E}'
$hideKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel'
$fails = 0
function Check($ok, $text) { if ($ok) { "  OK   $text" } else { "  HATA $text"; $script:fails++ } }
function Run($a, [int]$wait = 30000) { $p = Start-Process $alias $a -PassThru; if (-not $p.WaitForExit($wait)) { Stop-Process -Id $p.Id; return $false }; $true }
function DataFile($name) { if (Test-Path (Join-Path $private $name)) { Join-Path $private $name } else { Join-Path $real $name } }
function SetSettings($lines) {
    # Paketin gördüğü ayar dosyası: özel kopyası varsa o, yoksa gerçek dosya.
    foreach ($dir in @($real) + @(if (Test-Path "$private\settings.txt") { $private })) {
        [IO.File]::WriteAllLines("$dir\settings.txt", [string[]]$lines, (New-Object Text.UTF8Encoding $false))
    }
}
function Find($root, $id) { $root.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::AutomationIdProperty), $id)) }
function FindName($root, $name) { $root.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::NameProperty), $name)) }
function SaveInWindow {
    # Ayarlar'ı paket içinden açıp Kaydet'e basar (zamanlanmış görevler bu sırada kaydedilir).
    Start-Process $alias 'settings'
    $sw = [Diagnostics.Stopwatch]::StartNew(); $p = $null
    while (-not $p -and $sw.ElapsedMilliseconds -lt 15000) { Start-Sleep -Milliseconds 200; $p = Get-Process KozyDesk -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -eq 'Kozy Desk Ayarları' } | Select-Object -First 1 }
    if (-not $p) { return $false }
    Start-Sleep 1.5
    $root = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    (FindName $root 'Kaydet').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $p.WaitForExit(15000) | Out-Null
    $p.HasExited
}

$backups = @{}
foreach ($dir in $real, $private) { if (Test-Path "$dir\settings.txt") { $backups[$dir] = Get-Content "$dir\settings.txt" -Raw -Encoding UTF8 } }
$lang = 'language=tr'
$recycleBefore = (Get-ItemProperty $hideKey -ErrorAction SilentlyContinue).'{645FF040-5081-101B-9F08-00AA002F954E}'
$iconsBefore = [MxW]::IconsVisible()
try {
    "paket: $($pkg.PackageFamilyName)  takma ad var: $(Test-Path $alias)"

    "1) Tek tık: tüm simgeleri gizle / göster"
    SetSettings @('hideMode=all', $lang)
    Run 'hide' | Out-Null; Start-Sleep -Milliseconds 500; $h = [MxW]::IconsVisible()
    Run 'show' | Out-Null; Start-Sleep -Milliseconds 500; $s = [MxW]::IconsVisible()
    Check ((-not $h) -and $s) "gizlendi ve geri geldi"

    "2) Seçerek gizleme: deneme dosyası ve Geri Dönüşüm Kutusu"
    'x' | Set-Content -LiteralPath $file -Encoding ascii
    $names = @('hide=zz-msix.tdtest') + @(if ($recycleBefore -ne 1) { "hide=$recycle" })
    SetSettings (@('hideMode=selected', $lang) + $names)
    Run 'hide' | Out-Null; Start-Sleep -Milliseconds 800
    Check ((Get-Item -LiteralPath $file -Force).Attributes -band [IO.FileAttributes]::Hidden) 'dosya gerçekten gizlendi (gerçek masaüstünde)'
    if ($recycleBefore -ne 1) {
        $v = (Get-ItemProperty $hideKey -ErrorAction SilentlyContinue).'{645FF040-5081-101B-9F08-00AA002F954E}'
        # Pakette sistem simgeleri gizlenmez (kayıt defteri sanallaşır); TidyDesk denememeli ve kayda yazmamalı.
        Check ($v -ne 1) "Geri Dönüşüm Kutusu'na dokunulmadı (değer: $v)"
        Check (-not ((Get-Content (DataFile 'hidden.txt') -ErrorAction SilentlyContinue) -match '645FF040')) 'gizleme kaydında sistem simgesi yok'
    }
    "  gizleme kaydı: $(DataFile 'hidden.txt')"
    Run 'show' | Out-Null; Start-Sleep -Milliseconds 800
    Check (-not ((Get-Item -LiteralPath $file -Force).Attributes -band [IO.FileAttributes]::Hidden)) 'dosya geri geldi'
    if ($recycleBefore -ne 1) {
        $v = (Get-ItemProperty $hideKey -ErrorAction SilentlyContinue).'{645FF040-5081-101B-9F08-00AA002F954E}'
        Check ($v -ne 1) 'Geri Dönüşüm Kutusu geri geldi'
    }

    "3) Toplama ve geri alma (deneme klasörü)"
    New-Item -ItemType Directory -Force $folder | Out-Null
    'a.pdf', 'b.jpg', 'c.mp3' | ForEach-Object { [IO.File]::WriteAllText("$folder\$_", 'x') }
    SetSettings @('hideMode=all', $lang, "folder=$id|$folder")
    Run "tidy-folder $id" | Out-Null
    Check (@(Get-ChildItem $folder -File).Count -eq 0 -and @(Get-ChildItem $folder -File -Recurse).Count -eq 3) 'toplandı'
    "  geçmiş: $(if (Test-Path "$private\history\$id") { 'paketin özel klasöründe' } elseif (Test-Path "$real\history\$id") { 'gerçek klasörde' } else { 'YOK' })"
    Run "undo-folder $id" | Out-Null
    Check (@(Get-ChildItem $folder -File).Count -eq 3) 'geri alındı'

    "4) Otomatik toplama: görev paket içinden kaydedilir, Görev Zamanlayıcısı takma adla çalıştırır"
    [IO.File]::SetLastWriteTime("$folder\a.pdf", (Get-Date).AddDays(-10)); [IO.File]::SetCreationTime("$folder\a.pdf", (Get-Date).AddDays(-10))
    SetSettings @('hideMode=all', $lang, "folder=$id|$folder", "auto=$id|days|1|03:00|3", 'auto.notify=false')
    Check (SaveInWindow) 'Ayarlar paket içinde açılıp kaydedildi'
    $task = "KozyDesk\Auto $id"
    $q = schtasks /Query /TN $task /XML 2>$null
    Check ($LASTEXITCODE -eq 0) 'görev kaydedildi'
    $cmd = ([xml]($q -join "`n")).Task.Actions.Exec.Command
    Check ($cmd.Trim('"') -like '*\WindowsApps\KozyDesk.exe') "görev takma adı çalıştırıyor: $cmd"
    schtasks /Run /TN $task | Out-Null
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ((Test-Path "$folder\a.pdf") -and $sw.ElapsedMilliseconds -lt 30000) { Start-Sleep -Milliseconds 500 }
    Check (-not (Test-Path "$folder\a.pdf")) "görev çalıştı ve eski dosyayı topladı ($($sw.ElapsedMilliseconds) ms)"
    Check (Test-Path "$folder\b.jpg") 'yeni dosyalar yerinde kaldı'
    $log = DataFile 'auto.log'
    "  otomatik kayıt: $(if (Test-Path $log) { Get-Content $log | Select-Object -Last 1 })"

    "5) Görev silinir"
    SetSettings @('hideMode=all', $lang)
    Check (SaveInWindow) 'Ayarlar kaydedildi (zamanlama kapalı)'
    schtasks /Query /TN $task 2>$null | Out-Null
    Check ($LASTEXITCODE -ne 0) 'görev silindi'
}
finally {
    Get-Process KozyDesk -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$($pkg.InstallLocation)*" } | Stop-Process
    schtasks /Delete /TN "KozyDesk\Auto $id" /F 2>$null | Out-Null
    if (Test-Path -LiteralPath $file) { [IO.File]::SetAttributes($file, 'Normal'); Remove-Item -LiteralPath $file -Force }
    if ($recycleBefore -ne 1) {
        if ($null -eq $recycleBefore) { Remove-ItemProperty $hideKey -Name '{645FF040-5081-101B-9F08-00AA002F954E}' -ErrorAction SilentlyContinue }
        else { Set-ItemProperty $hideKey -Name '{645FF040-5081-101B-9F08-00AA002F954E}' -Value $recycleBefore }
    }
    if (-not [MxW]::IconsVisible() -and $iconsBefore) { Start-Process $alias 'show' -Wait }
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
    foreach ($dir in $real, $private) {
        Remove-Item "$dir\history\$id" -Recurse -Force -ErrorAction SilentlyContinue
        if ($backups.ContainsKey($dir)) { [IO.File]::WriteAllText("$dir\settings.txt", $backups[$dir], (New-Object Text.UTF8Encoding $false)) }
        elseif ($dir -eq $private -and (Test-Path "$dir\settings.txt")) { Remove-Item "$dir\settings.txt" }
    }
    "ayarlar geri yüklendi; hata sayısı: $fails"
}
