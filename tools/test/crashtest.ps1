param([string]$Exe = "$env:LOCALAPPDATA\Programs\KozyDesk\KozyDesk.exe", [int]$Files = 400, [int[]]$KillAfterMs = @(250, 400, 600, 900))
# Toplama yarıda kesilirse (program zorla kapatılır, elektrik kesilir) dosyalar kaybolmamalı ve "Geri al"
# hepsini geri getirmeli. Masaüstüne dokunmaz: %TEMP% altında bir deneme klasörü kullanır.
# Ayarları ve geçmişi yedekler, sonunda geri yükler.
$data = "$env:LOCALAPPDATA\KozyDesk"; $settings = "$data\settings.txt"
$folder = Join-Path $env:TEMP 'TidyDeskCrashTest'
$id = 'fc0ffee01'.Substring(0,9)
$backup = "$env:TEMP\tidydesk-crashtest-settings-yedek.txt"; Copy-Item $settings $backup -Force
$histDir = "$data\history\$id"
$fails = 0
function Check($ok, $text) { if ($ok) { "  OK   $text" } else { "  HATA $text"; $script:fails++ } }
try {
    $keep = Get-Content $settings | Where-Object { $_ -like 'language=*' -or $_ -like 'theme=*' }
    @("folder=$id|$folder") + $keep | Set-Content $settings -Encoding utf8
    foreach ($ms in $KillAfterMs) {
        Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory $folder | Out-Null
        $names = 1..$Files | ForEach-Object { 'dosya{0:D4}.{1}' -f $_, @('pdf','jpg','mp3','zip')[$_ % 4] }
        foreach ($n in $names) { [IO.File]::WriteAllText((Join-Path $folder $n), $n) }

        $p = Start-Process $Exe -ArgumentList "tidy-folder $id" -PassThru
        Start-Sleep -Milliseconds $ms
        if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
        $p.WaitForExit()
        $loose = @(Get-ChildItem $folder -File).Count
        $all = @(Get-ChildItem $folder -File -Recurse).Count
        "$ms ms sonra kapatıldı: yerinde $loose, taşınmış $($all - $loose)"
        Check ($all -eq $Files) "hiçbir dosya kaybolmadı ($all / $Files)"

        if ($all - $loose -eq 0) { "  (henüz bir şey taşınmamıştı, geri al atlandı)"; continue }
        $u = Start-Process $Exe -ArgumentList "undo-folder $id" -PassThru
        if (-not $u.WaitForExit(15000)) {
            # Uyarı penceresi açık kaldı: içeriğini yaz, kapat, hata say (test takılmasın).
            Add-Type -AssemblyName UIAutomationClient; $u.Refresh()
            $msg = [Windows.Automation.AutomationElement]::FromHandle($u.MainWindowHandle).FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_.Length -gt 6 }
            Stop-Process -Id $u.Id
            Check $false "Geri al uyarı gösterdi: $($msg -join ' ')"
        } else { Check $true 'Geri al uyarısız bitti' }
        $back = @(Get-ChildItem $folder -File).Count
        Check ($back -eq $Files) "Geri al hepsini geri getirdi ($back / $Files)"
        $bad = @($names | Where-Object { -not (Test-Path (Join-Path $folder $_)) -or (Get-Content (Join-Path $folder $_)) -ne $_ })
        Check ($bad.Count -eq 0) 'adlar ve içerikler aynı'
        Check (@(Get-ChildItem $folder -Directory).Count -eq 0) 'TidyDesk klasörleri temizlendi'
        Check (-not (Test-Path $histDir) -or @(Get-ChildItem $histDir -Filter *.tsv).Count -eq 0) 'geri alınacak kayıt kalmadı'
    }
}
finally {
    Copy-Item $backup $settings -Force
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $histDir -Recurse -Force -ErrorAction SilentlyContinue
    "ayarlar geri yüklendi; hata sayısı: $fails"
}
