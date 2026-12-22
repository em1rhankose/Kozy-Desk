param([string]$Exe, [string]$From)
# Kaydedilmiş konumları (yol<TAB>x<TAB>y) TidyDesk'in toplu yerleştirmesiyle geri yükler.
$asm = [Reflection.Assembly]::LoadFrom($Exe)
$posType = $asm.GetType("TidyDesk.IconPosition")
$dictType = [System.Collections.Generic.Dictionary`2].MakeGenericType([string], $posType)
$d = [Activator]::CreateInstance($dictType, [StringComparer]::OrdinalIgnoreCase)
foreach ($l in [IO.File]::ReadAllLines($From)) { $c = $l.Split("`t"); $d[$c[0]] = [Activator]::CreateInstance($posType, [int]$c[1], [int]$c[2]) }
$asm.GetType("TidyDesk.Desktop").GetMethod("PlaceIcons").Invoke($null, @($d))
"geri yüklendi: $($d.Count)"
