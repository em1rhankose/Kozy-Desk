param([string]$Exe, [string]$Dir)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$shot = Join-Path $Dir 'shot.ps1'
$p = Start-Process $Exe -ArgumentList settings -PassThru
Start-Sleep -Seconds 3
$root = [System.Windows.Automation.AutomationElement]::FromHandle((Get-Process -Id $p.Id).MainWindowHandle)
function El($id) {
  $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), $id
  $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function Pick($id) { (El $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 500 }
function SetText($id, $text) { (El $id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 300 }
function Click($id) { (El $id).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 500 }
Pick 'TabRules'
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 'r_empty.png')
SetText 'RuleWords' 'fatura, makbuz'
SetText 'RuleExts' 'pdf'
SetText 'RuleTarget' 'Faturalar'
Click 'AddRuleButton'
SetText 'RuleExts' 'psd, ai'
SetText 'RuleTarget' 'D:\Tasarım'
Pick 'ScopeDesktop'
Click 'AddRuleButton'
SetText 'RuleWords' 'ödev'
Pick 'ScopeDownloads'
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 'r_filled.png')
(El 'RulesPanel').GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(-1, 100); Start-Sleep -Milliseconds 500
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 'r_list.png')
Pick 'TabTidy'
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 'r_tidy.png')
Stop-Process -Id $p.Id
