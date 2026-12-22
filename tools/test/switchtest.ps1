param([string]$Exe, [string]$Out)
# Uçtan uca: dil menüsünden dil değiştirme, kaydedilmemiş değişikliğin korunması, tema düğmesi.
# settings.txt'yi yedekler ve sonunda geri yükler. Pencere kaydedilmeden kapatılır.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [System.Windows.Automation.AutomationElement]
$shot = Join-Path $PSScriptRoot 'shot.ps1'
$settings = Join-Path $env:LOCALAPPDATA 'KozyDesk\settings.txt'
$backup = Join-Path $Out 'settings.switch-backup.txt'
New-Item -ItemType Directory -Force $Out | Out-Null
Copy-Item $settings $backup -Force
$fail = 0
function Check($ok, $what) { if ($ok) { "  OK   $what" } else { "  HATA $what"; $script:fail++ } }
function Find-Id($root, $id) {
  $c = New-Object System.Windows.Automation.PropertyCondition ($A::AutomationIdProperty), $id
  $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
}
function Find-Name($root, $name) {
  $c = New-Object System.Windows.Automation.PropertyCondition ($A::NameProperty), $name
  $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
}
function Get-Selected($el) { $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected }
function Select-It($el) { $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 500 }
function Get-Window($p) { $p.Refresh(); $A::FromHandle($p.MainWindowHandle) }

try {
  $lines = @('language=tr', 'theme=light') + ([IO.File]::ReadAllLines($backup) | Where-Object { $_ -notmatch '^(language|theme)=' })
  [IO.File]::WriteAllLines($settings, $lines, (New-Object Text.UTF8Encoding $false))
  $hideModeBefore = ($lines | Where-Object { $_ -like 'hideMode=*' })

  $p = [Diagnostics.Process]::Start($Exe, 'settings')
  while ($p.MainWindowHandle -eq 0) { Start-Sleep -Milliseconds 50; $p.Refresh() }
  Start-Sleep -Milliseconds 1200
  $w = Get-Window $p
  Check ($w.Current.Name -eq 'Kozy Desk Ayarları') "Türkçe açıldı ($($w.Current.Name))"

  # kaydedilmemiş değişiklik + başka sekme
  $wasSelected = Get-Selected (Find-Id $w 'ModeSelected')
  Select-It (Find-Id $w ($(if ($wasSelected) { 'ModeAll' } else { 'ModeSelected' })))
  Select-It (Find-Id $w 'TabTidy')

  # tema: karanlık
  Select-It (Find-Id $w 'ThemeDark')
  Check ((Get-Content $settings) -contains 'theme=dark') 'Karanlık seçimi hemen kaydedildi'
  & $shot -ProcessId $p.Id -Out (Join-Path $Out 'switch-1-dark.png') | Out-Null

  # dil menüsü
  $btn = Find-Id $w 'LanguageButton'
  $btn.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
  Start-Sleep -Milliseconds 700
  & $shot -ProcessId $p.Id -Out (Join-Path $Out 'switch-2-menu.png') | Out-Null
  $desk = $A::RootElement
  $de = Find-Name $desk 'Deutsch'
  Check ($de -ne $null) 'Dil listesinde "Deutsch" var'
  foreach ($n in 'Türkçe','English','Français','Español','简体中文','日本語','한국어','العربية','Русский') { Check ((Find-Name $desk $n) -ne $null) "Dil listesinde $n var" }
  Select-It $de
  Start-Sleep -Milliseconds 1500

  $w = Get-Window $p
  Check ($w.Current.Name -eq 'Kozy-Desk-Einstellungen') "Pencere Almanca yeniden açıldı ($($w.Current.Name))"
  Check ((Get-Content $settings) -contains 'language=de') 'Dil seçimi hemen kaydedildi'
  Check ((Get-Selected (Find-Id $w 'TabTidy'))) 'Açık sekme korundu'
  Select-It (Find-Id $w 'TabHide')
  Check ((Get-Selected (Find-Id $w ($(if ($wasSelected) { 'ModeAll' } else { 'ModeSelected' }))))) 'Kaydedilmemiş değişiklik korundu'
  Check ((Get-Selected (Find-Id $w 'ThemeDark'))) 'Karanlık tema korundu'
  Check ((Get-Content $settings | Where-Object { $_ -like 'hideMode=*' }) -eq $hideModeBefore) 'Kaydedilmemiş değişiklik diske yazılmadı'
  & $shot -ProcessId $p.Id -Out (Join-Path $Out 'switch-3-de.png') | Out-Null

  # Arapça: sağdan sola
  $btn = Find-Id $w 'LanguageButton'
  $btn.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
  Start-Sleep -Milliseconds 700
  Select-It (Find-Name $A::RootElement 'العربية')
  Start-Sleep -Milliseconds 1500
  $w = Get-Window $p
  Check ($w.Current.Name -eq 'إعدادات Kozy Desk') "Pencere Arapça yeniden açıldı"
  & $shot -ProcessId $p.Id -Out (Join-Path $Out 'switch-4-ar.png') | Out-Null

  # aydınlığa dön
  Select-It (Find-Id $w 'ThemeLight')
  Check ((Get-Content $settings) -contains 'theme=light') 'Aydınlık seçimi kaydedildi'
  & $shot -ProcessId $p.Id -Out (Join-Path $Out 'switch-5-ar-light.png') | Out-Null

  # "Sistem dili" seçilince satır silinir
  $btn = Find-Id $w 'LanguageButton'
  $btn.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
  Start-Sleep -Milliseconds 700
  $c = New-Object System.Windows.Automation.PropertyCondition ($A::ClassNameProperty), 'RadioButton'
  $first = $null
  foreach ($el in $A::RootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants, $c)) { if ($el.Current.Name -like '* (*)') { $first = $el; break } }
  Check ($first -ne $null) "Sistem dili seçeneği var ($($first.Current.Name))"
  Select-It $first
  Start-Sleep -Milliseconds 1500
  Check (-not ((Get-Content $settings) -match '^language=')) 'Sistem dili: language satırı kaldırıldı'
  $w = Get-Window $p
  Check ($w.Current.Name -eq 'Kozy Desk Ayarları') "Sistem dili (Türkçe) ile açıldı"

  Stop-Process -Id $p.Id
}
finally {
  if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id } # test yarıda kalsa da açtığı pencere kapansın
  Copy-Item $backup $settings -Force
  "ayarlar geri yüklendi; hata sayısı: $fail"
}
