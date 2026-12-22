param(
    # Herkese açık depo. Geliştirme bu gizli depoda yapılır, açık depoya yalnızca temiz son hal gider.
    [string]$Remote = 'https://github.com/em1rhankose/Kozy-Desk.git',
    [string]$Message = '',
    # Yalnızca hazırlar ve kontrol eder, göndermez.
    [switch]$DryRun
)
# Açık depoya giden kopyayı hazırlar: gizli deponun son commit'i (HEAD), iç notlar ve kişisel dosyalar hariç.
# Açık deponun kendi geçmişi olur; gizli deponun geçmişi (eski kişisel dosyalar dahil) oraya hiç gitmez.
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
# Açık depoya hiç gitmeyecek yollar.
$exclude = @('DURUM.md', 'settings.txt')
# Bunlardan biri bulunursa gönderim durur (kişisel bilgi sızmasın).
$forbidden = 'kosee|Emirhan|KÖSE|K\u00d6SE|IBAN|TR\d{2}\s?\d{4}\s?\d{4}'

Push-Location $root
try {
    if (git status --porcelain) { throw 'Kaydedilmemiş değişiklik var. Önce commit et; açık depoya yalnızca commit edilmiş hal gider.' }
    $head = (git rev-parse --short HEAD).Trim()
    if (-not $Message) { $Message = "Kozy Desk güncellemesi ($head)" }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) "kozydesk-public-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
    "1) Açık depo indiriliyor: $Remote"
    # Boş depoda git uyarı yazar; PowerShell 5.1 bunu hata saymasın.
    & { $ErrorActionPreference = 'Continue'; git clone -q $Remote $tmp 2>&1 | Out-Host }
    if ($LASTEXITCODE) { throw 'Açık depo indirilemedi. GitHub''da boş bir kozydesk deposu açıldı mı?' }
    Get-ChildItem $tmp -Force | Where-Object Name -ne '.git' | Remove-Item -Recurse -Force

    "2) Son hal kopyalanıyor ($head)"
    $zip = "$tmp.zip"
    $specs = @('.') + ($exclude | ForEach-Object { ":(exclude)$_" })
    git archive --format=zip -o $zip HEAD -- @specs
    if ($LASTEXITCODE) { throw 'git archive başarısız' }
    Expand-Archive $zip $tmp -Force
    Remove-Item $zip

    "3) Kişisel bilgi kontrolü"
    $hits = Get-ChildItem $tmp -Recurse -File | Where-Object { $_.FullName -notlike "*\.git\*" -and $_.Name -notin 'LICENSE', 'publish-public.ps1' } |
            Select-String -Pattern $forbidden
    if ($hits) {
        $hits | Select-Object -First 10 | ForEach-Object { "   $($_.Path.Substring($tmp.Length)):$($_.LineNumber)" } | Out-Host
        throw 'Kişisel bilgi olabilecek satırlar bulundu, gönderilmedi.'
    }
    foreach ($e in $exclude) { if (Test-Path (Join-Path $tmp $e)) { throw "$e açık kopyaya girmiş" } }
    '   temiz'

    Push-Location $tmp
    try {
        git add -A
        if (-not (git status --porcelain)) { 'Değişiklik yok, gönderilecek bir şey yok.'; return }
        git -c user.name="$(git -C $root config user.name)" -c user.email="$(git -C $root config user.email)" commit -q -m $Message
        git branch -M main
        if ($DryRun) { "4) Deneme: gönderilmedi. Hazır kopya: $tmp"; return }
        "4) Gönderiliyor"
        & { $ErrorActionPreference = 'Continue'; git push -q origin main 2>&1 | Out-Host }
        if ($LASTEXITCODE) { throw 'Gönderilemedi' }
        "hazır: $Remote ($head)"
    }
    finally { Pop-Location }
}
finally { Pop-Location }
