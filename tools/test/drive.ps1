param([string]$Exe, [string]$Dir)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$shot = Join-Path $Dir 'shot.ps1'
$p = Start-Process $Exe -ArgumentList settings -PassThru
Start-Sleep -Seconds 3
$root = [System.Windows.Automation.AutomationElement]::FromHandle((Get-Process -Id $p.Id).MainWindowHandle)
function Pick($id) {
  $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), $id
  $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
  $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
  Start-Sleep -Milliseconds 800
}
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 's_all.png')
Pick 'ModeSelected'
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 's_selected.png')
Pick 'TabTidy'
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 's_tidy.png')
Stop-Process -Id $p.Id
