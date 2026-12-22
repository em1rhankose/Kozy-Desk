param([string]$Exe, [string]$Out, [string[]]$Langs = @('tr'), [string[]]$Themes = @('light'), [string[]]$Tabs = @('TabHide','TabTidy','TabRules','TabLayouts'))
# Ayarlar penceresini her dil ve tema için açıp sekmelerin ekran görüntüsünü alır, kaydetmeden kapatır.
# settings.txt'yi kendisi yedekler ve sonunda geri yükler.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$shot = Join-Path $PSScriptRoot 'shot.ps1'
$settings = Join-Path $env:LOCALAPPDATA 'KozyDesk\settings.txt'
$backup = Join-Path $Out 'settings.backup.txt'
New-Item -ItemType Directory -Force $Out | Out-Null
Copy-Item $settings $backup -Force
$original = [IO.File]::ReadAllLines($settings) | Where-Object { $_ -notmatch '^(language|theme)=' }
try {
  foreach ($lang in $Langs) { foreach ($theme in $Themes) {
    $lines = @("language=$lang", "theme=$theme") + $original
    [IO.File]::WriteAllLines($settings, $lines, (New-Object Text.UTF8Encoding $false))
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = [Diagnostics.Process]::Start($Exe, 'settings')
    while ($p.MainWindowHandle -eq 0 -and $sw.ElapsedMilliseconds -lt 10000) { Start-Sleep -Milliseconds 50; $p.Refresh() }
    "$lang/$theme açılış: $($sw.ElapsedMilliseconds) ms"
    Start-Sleep -Milliseconds 1500
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    foreach ($tab in $Tabs) {
      $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), $tab
      $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
      $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
      Start-Sleep -Milliseconds 600
      & $shot -ProcessId $p.Id -Out (Join-Path $Out "$lang-$theme-$tab.png") | Out-Null
    }
    Stop-Process -Id $p.Id
    Start-Sleep -Milliseconds 400
  } }
}
finally {
  Copy-Item $backup $settings -Force
  "ayarlar geri yüklendi"
}
