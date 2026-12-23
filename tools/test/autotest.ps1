param([string]$Dir)
# Uçtan uca deneme: yalnızca .tdtest deneme dosyaları taşınır; kullanıcının ayarları yedeklenip geri yüklenir.
$exe = "$env:LOCALAPPDATA\Programs\KozyDesk\KozyDesk.exe"
$data = "$env:LOCALAPPDATA\KozyDesk"
$desk = [Environment]::GetFolderPath("DesktopDirectory")
$dl = (New-Object -ComObject Shell.Application).NameSpace('shell:Downloads').Self.Path
$custom = Join-Path $env:TEMP "TidyDesk-deneme-klasoru"
$id = "f7e57e57e"
$settings = Join-Path $data "settings.txt"
function Count-Sessions { @(Get-ChildItem "$data\history" -Recurse -Filter *.tsv -ErrorAction SilentlyContinue).Count }
$sessionsBefore = Count-Sessions
$autoLogBefore = if (Test-Path "$data\auto.log") { (Get-Content "$data\auto.log").Count } else { 0 }

Copy-Item $settings "$Dir\settings-yedek.txt" -Force
New-Item -ItemType Directory -Force $custom | Out-Null
$f1 = Join-Path $desk "tidydesk-deneme-1.tdtest"
$f2 = Join-Path $dl "tidydesk-deneme-2.tdtest"
$f3 = Join-Path $custom "tidydesk-deneme-3.tdtest"
$all = @($f1, $f2, $f3)
function Run($a) { $sw = [Diagnostics.Stopwatch]::StartNew(); $p = [Diagnostics.Process]::Start($exe, $a); $p.WaitForExit(); $sw.ElapsedMilliseconds }
function Exists($p) { Test-Path -LiteralPath $p }
try {
    foreach ($t in $all) { Set-Content -LiteralPath $t -Value "deneme" }
    $deadline = (Get-Date).AddSeconds(15)
    do {
        Start-Sleep -Milliseconds 500
        & "$Dir\positions.ps1" -Exe $exe -Out "$Dir\at-once.tsv" | Out-Null
        $seen = @([IO.File]::ReadAllLines("$Dir\at-once.tsv") | Where-Object { $_ -like '*tidydesk-deneme-1*' }).Count
    } while ($seen -lt 1 -and (Get-Date) -lt $deadline)
    Start-Sleep 1
    & "$Dir\positions.ps1" -Exe $exe -Out "$Dir\at-once.tsv" | Out-Null

    # Geçici ayarlar: bütün türler kapalı, tek kural ".tdtest → TidyDeskDeneme", bir deneme klasörü ve zamanlaması.
    $keep = Get-Content $settings -Encoding UTF8 | Where-Object { $_ -notlike 'tidy.*' -and $_ -notlike 'rule=*' -and $_ -notlike 'folder=*' -and $_ -notlike 'auto*' }
    $tmp = @($keep) + @('tidy.folders=false', 'tidy.shortcuts=false', 'auto.notify=true') +
           (@('images','documents','videos','music','archives','installers','code','other') | ForEach-Object { "tidy.skip=$_" }) +
           @("folder=$id|$custom", "auto=$id|days|1|03:00|3", 'rule=on|all||.tdtest|TidyDeskDeneme')
    [IO.File]::WriteAllLines($settings, [string[]]$tmp)

    $ms = Run "tidy-all"; Start-Sleep 1
    & "$Dir\positions.ps1" -Exe $exe -Out "$Dir\at-topla.tsv" | Out-Null
    "HER YERİ TOPLA ($ms ms): taşınan deneme dosyası $(@($all | Where-Object { -not (Exists $_) }).Count) / 3"
    "  hedefler: masaüstü=$(Exists (Join-Path $desk 'Masaüstü Arşivi\TidyDeskDeneme\tidydesk-deneme-1.tdtest')) indirilenler=$(Exists (Join-Path $dl 'TidyDeskDeneme\tidydesk-deneme-2.tdtest')) klasör=$(Exists (Join-Path $custom 'TidyDeskDeneme\tidydesk-deneme-3.tdtest'))"
    & "$Dir\compare.ps1" -Before "$Dir\at-once.tsv" -After "$Dir\at-topla.tsv"

    $ms = Run "undo"; Start-Sleep 1
    & "$Dir\positions.ps1" -Exe $exe -Out "$Dir\at-geri.tsv" | Out-Null
    "SON TOPLAMAYI GERİ AL ($ms ms): geri gelen $(@($all | Where-Object { Exists $_ }).Count) / 3"
    "  boş kalan TidyDeskDeneme klasörleri silindi mi: masaüstü=$(-not (Exists (Join-Path $desk 'Masaüstü Arşivi\TidyDeskDeneme'))) indirilenler=$(-not (Exists (Join-Path $dl 'TidyDeskDeneme'))) klasör=$(-not (Exists (Join-Path $custom 'TidyDeskDeneme')))"
    & "$Dir\compare.ps1" -Before "$Dir\at-once.tsv" -After "$Dir\at-geri.tsv"

    # Otomatik toplama: 3 günden eski olan taşınır, yeni olan kalır; bildirim çıkar.
    $old = Join-Path $custom "tidydesk-eski.tdtest"; Set-Content -LiteralPath $old -Value "eski"
    (Get-Item -LiteralPath $old).CreationTime = (Get-Date).AddDays(-10); (Get-Item -LiteralPath $old).LastWriteTime = (Get-Date).AddDays(-10)
    (Get-Item -LiteralPath $f3).CreationTime = (Get-Date).AddHours(-1)
    $p = [Diagnostics.Process]::Start($exe, "auto $id")
    Start-Sleep -Milliseconds 2500
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $wa = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $b = New-Object Drawing.Bitmap 420, 260; $g = [Drawing.Graphics]::FromImage($b)
    $g.CopyFromScreen($wa.Width - 420, $wa.Height - 260, 0, 0, $b.Size); $b.Save("$Dir\bildirim.png")
    "OTOMATİK: eski dosya taşındı=$(-not (Exists $old)) yeni dosya yerinde=$(Exists $f3) (program bildirim için bekliyor: $(-not $p.HasExited))"
    if (-not $p.WaitForExit(30000)) { "  UYARI: 30 sn'de kapanmadı"; $p.Kill() } else { "  bildirimden sonra kendiliğinden kapandı" }
    "  kayıt: $((Get-Content "$data\auto.log" | Select-Object -Last 1))"
    $ms = Run "undo-folder $id"
    "  klasörü geri al ($ms ms): eski dosya geri geldi=$(Exists $old)"

    # Windows Görev Zamanlayıcısı: gerçek XML ile kaydet, sorgula, sil (çalıştırmadan).
    $asm = [Reflection.Assembly]::LoadFrom($exe)
    $schedT = $asm.GetType("TidyDesk.Schedule"); $sched = [Activator]::CreateInstance($schedT)
    $schedT.GetProperty("Mode").SetValue($sched, [Enum]::Parse($asm.GetType("TidyDesk.ScheduleMode"), "EveryDays"))
    $schedT.GetProperty("Days").SetValue($sched, 3)
    $xml = $asm.GetType("TidyDesk.AutoScheduler").GetMethod("BuildXml", [Reflection.BindingFlags]"Static,NonPublic").Invoke($null, @($sched, $exe, $id, [DateTime]::Today))
    $xf = Join-Path $Dir "gorev.xml"; [IO.File]::WriteAllText($xf, $xml, [Text.Encoding]::Unicode)
    $name = "KozyDesk\Deneme $id"
    $out = schtasks /Create /TN $name /XML $xf /F 2>&1; "ZAMANLAYICI kayıt: $LASTEXITCODE $out"
    $q = schtasks /Query /TN $name /FO LIST /V 2>&1
    "  sonraki çalışma: $(($q | Select-String 'Next Run Time|Sonraki Çalışma').Line)"
    "  komut: $(($q | Select-String 'Task To Run|Çalıştırılacak').Line)"
    schtasks /Delete /TN $name /F 2>&1 | Out-Null
    schtasks /Query /TN $name 2>&1 | Out-Null; "  silindi mi: $($LASTEXITCODE -ne 0)"
}
finally {
    Copy-Item "$Dir\settings-yedek.txt" $settings -Force
    Add-Type @'
using System; using System.Runtime.InteropServices;
public static class AtDel { [DllImport("shell32.dll", CharSet=CharSet.Unicode)] public static extern void SHChangeNotify(int e, uint f, string a, IntPtr b); }
'@
    foreach ($t in @($f1, $f2)) {
        Remove-Item -LiteralPath $t -Force -ErrorAction SilentlyContinue
        [AtDel]::SHChangeNotify(0x4, 0x1005, $t, [IntPtr]::Zero)
    }
    foreach ($d in @((Join-Path $desk 'Masaüstü Arşivi\TidyDeskDeneme'), (Join-Path $dl 'TidyDeskDeneme'))) {
        if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force; "  artık klasör silindi: $d" }
    }
    Remove-Item -LiteralPath $custom -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath "$data\history\$id" -Recurse -Force -ErrorAction SilentlyContinue
    # Deneme kayıtlarını otomatik toplama kaydından çıkar
    if (Test-Path "$data\auto.log") { $l = @(Get-Content "$data\auto.log" | Where-Object { $_ -notlike "*|$id|*" }); if ($l.Count) { [IO.File]::WriteAllLines("$data\auto.log", [string[]]$l) } else { Remove-Item "$data\auto.log" } }
    "TEMİZLİK: ayarlar geri yüklendi, deneme dosyaları silindi"
    "  geçmiş oturum sayısı: önce $sessionsBefore, şimdi $(Count-Sessions)"
}
