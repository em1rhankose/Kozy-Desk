param([string]$Dir)
# Düzen uygulama ve "Düzenimi kurtar" uçtan uca testi (gerçek masaüstü, kurulu exe).
$exe = "$env:LOCALAPPDATA\Programs\KozyDesk\KozyDesk.exe"
$asm = [Reflection.Assembly]::LoadFrom($exe)
$desk = $asm.GetType("TidyDesk.Desktop")
$prog = $asm.GetType("TidyDesk.Program")
$store = $asm.GetType("TidyDesk.LayoutStore")
$nonPublic = [Reflection.BindingFlags]"Static,NonPublic,Public"
$layoutsDir = $prog.GetField("LayoutsDir", $nonPublic).GetValue($null)
$posType = $asm.GetType("TidyDesk.IconPosition")
$dictType = [System.Collections.Generic.Dictionary`2].MakeGenericType([string], $posType)
function Run($a) { $sw = [Diagnostics.Stopwatch]::StartNew(); $p = [Diagnostics.Process]::Start($exe, $a); $p.WaitForExit(); $sw.ElapsedMilliseconds }

# İlk 6 simgeyi ikişer ikişer yer değiştirerek masaüstünü "karıştır"
function Scramble {
    $cur = $desk.GetMethod("GetIconPositions").Invoke($null, @())
    $keys = @($cur.Keys | Select-Object -First 6)
    $want = [Activator]::CreateInstance($dictType, [StringComparer]::OrdinalIgnoreCase)
    for ($i = 0; $i -lt 6; $i += 2) { $want[$keys[$i]] = $cur[$keys[$i + 1]]; $want[$keys[$i + 1]] = $cur[$keys[$i]] }
    $desk.GetMethod("PlaceIcons").Invoke($null, [object[]]@($want, $null))
    Start-Sleep 1
}

& "$Dir\positions.ps1" -Exe $exe -Out "$Dir\lt-iyi.tsv" | Out-Null

# --- Düzen kaydet / karıştır / uygula
$layout = $prog.GetMethod("CaptureLayout", $nonPublic).Invoke($null, @("TidyDesk testi"))
$store.GetMethod("Save").Invoke($null, [object[]]@($layoutsDir, $layout))
Scramble
& "$Dir\positions.ps1" -Exe $exe -Out "$Dir\lt-karisik.tsv" | Out-Null
"karıştırma sonrası:"; & "$Dir\compare.ps1" -Before "$Dir\lt-iyi.tsv" -After "$Dir\lt-karisik.tsv"
$ms = Run "layout $($layout.Id)"; Start-Sleep 1
& "$Dir\positions.ps1" -Exe $exe -Out "$Dir\lt-uygula.tsv" | Out-Null
"DÜZEN UYGULA ($ms ms):"; & "$Dir\compare.ps1" -Before "$Dir\lt-iyi.tsv" -After "$Dir\lt-uygula.tsv"
$store.GetMethod("Delete").Invoke($null, [object[]]@($layoutsDir, $layout.Id))

# --- Kurtarma: karıştır, TidyDesk'i bir kez çalıştır (karışık hal de yedeklenir), sonra kurtar
Run "show" | Out-Null   # iyi hal yedeklensin
Scramble
Run "show" | Out-Null   # karışık hal yedeklenir
$ms = Run "recover"; Start-Sleep 1
& "$Dir\positions.ps1" -Exe $exe -Out "$Dir\lt-kurtar.tsv" | Out-Null
"DÜZENİMİ KURTAR ($ms ms):"; & "$Dir\compare.ps1" -Before "$Dir\lt-iyi.tsv" -After "$Dir\lt-kurtar.tsv"
