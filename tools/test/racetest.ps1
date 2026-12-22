param([int[]]$Delays = @(0, 0, 0, 30, 80, 150))
$ErrorActionPreference = 'Stop'
$exe = "$env:LOCALAPPDATA\Programs\KozyDesk\KozyDesk.exe"
$data = "$env:LOCALAPPDATA\KozyDesk"
$settings = "$data\settings.txt"
$state = "$data\hidden.txt"
$desk = [Environment]::GetFolderPath('DesktopDirectory')
$test = Join-Path $desk 'zz-race.tdtest'
$backup = "$env:TEMP\tidydesk-race-settings-yedek.txt"
Copy-Item $settings $backup -Force
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class RaceN { [DllImport("shell32.dll", CharSet=CharSet.Unicode)] public static extern void SHChangeNotify(int e, uint f, string a, IntPtr b); }
'@
function Run1($a) { $p = [Diagnostics.Process]::Start($exe, $a); $p.WaitForExit() }
try {
    Set-Content -LiteralPath $test -Value 'race' -Encoding ascii
    $lang = (Get-Content $settings | Where-Object { $_ -like 'language=*' })
    @('hideMode=selected', 'hide=zz-race.tdtest') + @($lang) | Set-Content $settings -Encoding utf8
    foreach ($d in $Delays) {
        foreach ($round in 1..4) {
            # temiz başlangıç: görünür, kayıt yok
            if (Test-Path $state) { Run1 'show' }
            $a = [IO.File]::GetAttributes($test); [IO.File]::SetAttributes($test, $a -band -bnot [IO.FileAttributes]::Hidden)
            $p1 = [Diagnostics.Process]::Start($exe, 'toggle')
            Start-Sleep -Milliseconds $d
            $p2 = [Diagnostics.Process]::Start($exe, 'toggle')
            $p1.WaitForExit(); $p2.WaitForExit()
            $hidden = ([IO.File]::GetAttributes($test) -band [IO.FileAttributes]::Hidden) -ne 0
            $recorded = (Test-Path $state) -and ((Get-Content $state) -match 'zz-race')
            $verdict = if ($hidden -and -not $recorded) { 'KAYIP (gizli ama kaydı yok)' } elseif ($hidden) { 'gizli, kayıtlı' } else { 'görünür' }
            "gecikme ${d}ms #$round : $verdict"
        }
    }
}
finally {
    if (Test-Path $state) { Run1 'show' }
    if (Test-Path -LiteralPath $test) {
        [IO.File]::SetAttributes($test, [IO.FileAttributes]::Normal)
        Remove-Item -LiteralPath $test -Force
        [RaceN]::SHChangeNotify(0x4, 0x1005, $test, [IntPtr]::Zero)
    }
    Copy-Item $backup $settings -Force
    if (Test-Path $state) { "UYARI: hidden.txt kaldı" }
}

