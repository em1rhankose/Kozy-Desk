param([string]$Exe, [string]$Out)
# Masaüstündeki tüm simgelerin konumunu "yol<TAB>x<TAB>y" olarak dosyaya yazar.
$asm = [Reflection.Assembly]::LoadFrom($Exe)
$pos = $asm.GetType("TidyDesk.Desktop").GetMethod("GetIconPositions").Invoke($null, @())
$lines = foreach ($k in $pos.Keys) { "$k`t$($pos[$k].X)`t$($pos[$k].Y)" }
[IO.File]::WriteAllLines($Out, [string[]]$lines, [Text.Encoding]::UTF8)
"$($pos.Count) simge kaydedildi"
