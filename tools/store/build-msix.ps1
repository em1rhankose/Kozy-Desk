param(
    # Boş bırakılırsa: Store derlemesinde Partner Center > Product identity'deki kimlik,
    # -DevBuild'de ayrı bir deneme kimliği (Store kimliğiyle karışmasın diye).
    [string]$Name = '',
    [string]$Publisher = '',
    [string]$PublisherDisplayName = 'Kozy Labs',
    [string]$DisplayName = 'Kozy Desk',
    [string]$Description = 'Hide desktop icons with one click and tidy up the clutter.',
    [string]$Version = '3.0.0.0',
    [string]$Out = (Join-Path $PSScriptRoot '..\..\store-out'),
    # Paketi kurmadan, klasörden kaydeder (Geliştirici Modu gerekir). Yerel deneme için.
    [switch]$Register,
    # Store'a yüklenecek .msix dosyasını da üretir.
    [switch]$Pack,
    # Yerel test: Store derlemesi yerine geliştirici derlemesi (lisansa bakmaz, Pro çalışır). Store'a yüklenmez.
    [switch]$DevBuild
)
if (-not $Name) { $Name = if ($DevBuild) { 'KozyDesk.Dev' } else { 'KozyLabs.KozyDesk' } }
if (-not $Publisher) { $Publisher = if ($DevBuild) { 'CN=KozyLabsDev' } else { 'CN=40F7F455-D5CA-431B-B7B6-487BFDF48D43' } }
if ($DevBuild -and $Pack) { throw '-DevBuild paketi Store için değildir; -Pack ile birlikte kullanılamaz.' }
# TidyDesk'i Store paketi (MSIX) olarak hazırlar: Store derlemesi + logolar + AppxManifest.xml + resources.pri.
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$kit = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Directory | Where-Object { Test-Path "$($_.FullName)\x64\makeappx.exe" } |
       Sort-Object Name | Select-Object -Last 1
if (-not $kit) { throw 'Windows SDK (makeappx.exe) bulunamadı.' }
$bin = "$($kit.FullName)\x64"
New-Item -ItemType Directory -Force $Out | Out-Null
$layout = Join-Path (Resolve-Path $Out) 'layout'
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }

"1) Derleme (Store: $(-not $DevBuild))"
$storeFlag = if ($DevBuild) { 'false' } else { 'true' }
dotnet build "$root\src\TidyDesk" -c Release -p:StoreBuild=$storeFlag -o $layout -v q -nologo | Out-Host
if ($LASTEXITCODE) { throw 'derleme başarısız' }
Get-ChildItem $layout -Exclude 'KozyDesk.exe', 'KozyDesk.exe.config' | Remove-Item -Recurse -Force

"2) Logolar"
python "$PSScriptRoot\make_icons.py" "$layout\Assets" (Join-Path (Resolve-Path $Out) 'store-logo-2160.png') | Out-Host
if ($LASTEXITCODE) { throw 'logolar üretilemedi' }

"3) AppxManifest.xml"
$xml = [IO.File]::ReadAllText("$PSScriptRoot\AppxManifest.template.xml")
foreach ($p in @{ Name = $Name; Publisher = $Publisher; PublisherDisplayName = $PublisherDisplayName
                  DisplayName = $DisplayName; Description = $Description; Version = $Version }.GetEnumerator()) {
    $xml = $xml.Replace("{{$($p.Key)}}", [Security.SecurityElement]::Escape($p.Value))
}
[IO.File]::WriteAllText("$layout\AppxManifest.xml", $xml, (New-Object Text.UTF8Encoding $false))

"4) resources.pri (logoların ölçek/boyut seçimi)"
Push-Location $layout
try {
    & "$bin\makepri.exe" createconfig /cf "$Out\priconfig.xml" /dq en-US /pv 10.0.0 /o | Out-Null
    & "$bin\makepri.exe" new /pr $layout /cf "$Out\priconfig.xml" /mn "$layout\AppxManifest.xml" /of "$layout\resources.pri" /o | Out-Null
    if ($LASTEXITCODE) { throw 'makepri başarısız' }
} finally { Pop-Location }

if ($Pack) {
    "5) .msix"
    $msix = Join-Path (Resolve-Path $Out) "KozyDesk_$Version.msix"
    & "$bin\makeappx.exe" pack /d $layout /p $msix /o | Out-Null
    if ($LASTEXITCODE) { throw 'makeappx başarısız' }
    "   $msix"
}

if ($Register) {
    "6) Klasörden kayıt (Geliştirici Modu)"
    Get-AppxPackage -Name $Name | Remove-AppxPackage
    Add-AppxPackage -Register "$layout\AppxManifest.xml"
    Get-AppxPackage -Name $Name | Select-Object Name, Version, PackageFamilyName, InstallLocation | Format-List | Out-Host
}
"hazır: $layout"
