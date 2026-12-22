param([string]$Before, [string]$After)
function Read-Pos($f) { $h = @{}; foreach ($l in [IO.File]::ReadAllLines($f)) { $c = $l.Split("`t"); $h[$c[0]] = "$($c[1]),$($c[2])" }; $h }
$a = Read-Pos $Before; $b = Read-Pos $After
$moved = 0; $missing = 0
foreach ($k in $a.Keys) { if (-not $b.ContainsKey($k)) { $missing++ } elseif ($a[$k] -ne $b[$k]) { $moved++ } }
"önce=$($a.Count) sonra=$($b.Count) yeri değişen=$moved kaybolan=$missing"
