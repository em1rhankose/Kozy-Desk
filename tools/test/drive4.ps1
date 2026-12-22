param([string]$Exe, [string]$Dir)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$shot = Join-Path $Dir 'shot.ps1'
$p = Start-Process $Exe -ArgumentList settings -PassThru
Start-Sleep -Seconds 3
$root = [System.Windows.Automation.AutomationElement]::FromHandle((Get-Process -Id $p.Id).MainWindowHandle)
$A = [System.Windows.Automation.AutomationElement]
function El($id) { $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($A::AutomationIdProperty), $id)) }
function ByName($n) { $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition ($A::NameProperty), $n)) }
function Pick($id) { (El $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 600 }
Pick 'TabTidy'
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 'l_top.png')
# İndirilenler kartında zamanlamayı aç: "Değiştir" metnini taşıyan düğmeler
$btns = @(ByName 'Değiştir')
"değiştir düğmesi: $($btns.Count)"
if ($btns.Count -ge 2) {
  $b = $btns[1]; while ($b -and $b.Current.ControlType.ProgrammaticName -ne 'ControlType.Button') { $b = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($b) }
  $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 400
  $r = @(ByName 'Belirli aralıklarla')[1]
  while ($r -and $r.Current.ControlType.ProgrammaticName -ne 'ControlType.RadioButton') { $r = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($r) }
  if ($r) { $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
  Start-Sleep -Milliseconds 600
  $b.SetFocus(); Start-Sleep -Milliseconds 300
}
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 'l_edit.png')
(El 'TidyPanel').GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(-1, 100); Start-Sleep -Milliseconds 500
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 'l_bottom.png')
Pick 'TabRules'
(El 'RulesPanel').GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).SetScrollPercent(-1, 30); Start-Sleep -Milliseconds 500
& $shot -ProcessId $p.Id -Out (Join-Path $Dir 'l_rules.png')
Stop-Process -Id $p.Id
