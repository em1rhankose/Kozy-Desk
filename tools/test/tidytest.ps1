param([string]$Dir)
# Gerçek masaüstünde güvenli toplama + geri alma testi: yalnızca .tdtest test dosyaları taşınır.
$exe = "$env:LOCALAPPDATA\Programs\KozyDesk\KozyDesk.exe"
$data = "$env:LOCALAPPDATA\KozyDesk"
$desk = [Environment]::GetFolderPath("DesktopDirectory")
$settings = Join-Path $data "settings.txt"
$historyBefore = @(Get-ChildItem "$data\history" -Filter *.tsv).Count

Copy-Item $settings "$Dir\settings-yedek.txt" -Force
$tests = 1..4 | ForEach-Object { Join-Path $desk "tidydesk-test-$_.tdtest" }
try {
    foreach ($t in $tests) { Set-Content -LiteralPath $t -Value "test" }
    # Explorer yeni dosyaları gösterene kadar bekle (OneDrive klasöründe birkaç saniye sürebilir)
    $deadline = (Get-Date).AddSeconds(15)
    do {
        Start-Sleep -Milliseconds 500
        & "$Dir\positions.ps1" -Exe $exe -Out "$Dir\tt-once.tsv" | Out-Null
        $seen = @([IO.File]::ReadAllLines("$Dir\tt-once.tsv") | Where-Object { $_ -like '*tidydesk-test-*' }).Count
    } while ($seen -lt 4 -and (Get-Date) -lt $deadline)
    Start-Sleep 1
    & "$Dir\positions.ps1" -Exe $exe -Out "$Dir\tt-once.tsv" | Out-Null
    "önce fotoğrafında görünen test dosyası: $seen / 4"

    $keep = Get-Content $settings -Encoding UTF8 | Where-Object { $_ -notlike 'tidy.*' }
    $tmp = @($keep) + @('tidy.folders=false', 'tidy.shortcuts=false') +
           (@('images','documents','videos','music','archives','installers','code') | ForEach-Object { "tidy.skip=$_" })
    [IO.File]::WriteAllLines($settings, [string[]]$tmp)

    function Run($a) { $sw = [Diagnostics.Stopwatch]::StartNew(); $p = [Diagnostics.Process]::Start($exe, $a); $p.WaitForExit(); $sw.ElapsedMilliseconds }

    $ms = Run "tidy"; Start-Sleep 1
    & "$Dir\positions.ps1" -Exe $exe -Out "$Dir\tt-topla.tsv" | Out-Null
    "TOPLAMA ($ms ms):"
    & "$Dir\compare.ps1" -Before "$Dir\tt-once.tsv" -After "$Dir\tt-topla.tsv"
    "  test dosyaları masaüstünden gitti mi: $(-not ($tests | Where-Object { Test-Path -LiteralPath $_ }))"

    $ms = Run "undo"; Start-Sleep 1
    & "$Dir\positions.ps1" -Exe $exe -Out "$Dir\tt-geri.tsv" | Out-Null
    "GERİ ALMA ($ms ms):"
    & "$Dir\compare.ps1" -Before "$Dir\tt-once.tsv" -After "$Dir\tt-geri.tsv"
    "  test dosyaları geri geldi mi: $(-not ($tests | Where-Object { -not (Test-Path -LiteralPath $_) }))"
}
finally {
    Copy-Item "$Dir\settings-yedek.txt" $settings -Force
    Add-Type @'
using System; using System.Runtime.InteropServices;
public static class TtDel { [DllImport("shell32.dll", CharSet=CharSet.Unicode)] public static extern void SHChangeNotify(int e, uint f, string a, IntPtr b); }
'@
    foreach ($t in $tests) {
        Remove-Item -LiteralPath $t -Force -ErrorAction SilentlyContinue
        [TtDel]::SHChangeNotify(0x4, 0x1005, $t, [IntPtr]::Zero) # masaüstünde hayalet simge kalmasın
    }
    $leftover = Join-Path $desk "Masaüstü Arşivi\Diğer"
    "TEMİZLİK: ayarlar geri yüklendi, test dosyaları silindi"
    "  geçmiş oturum sayısı: önce $historyBefore, şimdi $(@(Get-ChildItem "$data\history" -Filter *.tsv).Count)"
    "  arşivde 'Diğer' klasörü kaldı mı: $(Test-Path -LiteralPath $leftover)"
}
