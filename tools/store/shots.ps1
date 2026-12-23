param(
    [string]$Exe = "$env:LOCALAPPDATA\Programs\KozyDesk\KozyDesk.exe",
    [string]$Out = (Join-Path $PSScriptRoot '..\..\store-out\shots-raw'),
    [string[]]$Languages = @('en', 'tr')
)
# Store ekran görüntüleri için Ayarlar penceresinin sayfalarını örnek ayarlarla yakalar.
# Kullanıcının bütün veri klasörünü yedekler, örnek kurallar ve düzenler koyar, sonunda her şeyi geri yükler.
# Masaüstü listesi gerçek dosya adlarını gösterdiği için Gizleme sayfasının yalnızca üst kısmı kullanılmalı.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Cap {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int s);
}
'@
$data = "$env:LOCALAPPDATA\KozyDesk"
$backup = Join-Path ([IO.Path]::GetTempPath()) "kozydesk-shots-yedek-$([guid]::NewGuid().ToString('N').Substring(0, 6))"
if (Get-Process KozyDesk -ErrorAction SilentlyContinue) { throw 'Kozy Desk açık; önce kapat.' }
New-Item -ItemType Directory -Force $Out | Out-Null
Copy-Item $data $backup -Recurse
"yedek: $backup"

$A = [Windows.Automation.AutomationElement]
function Find($root, $id) { $root.FindFirst([Windows.Automation.TreeScope]::Descendants, (New-Object Windows.Automation.PropertyCondition ($A::AutomationIdProperty), $id)) }
function Open-Settings {
    $p = Start-Process $Exe 'settings' -PassThru
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 15000) { Start-Sleep -Milliseconds 200; $p.Refresh(); if ($p.MainWindowHandle -ne 0) { break } }
    if ($p.MainWindowHandle -eq 0) { throw 'Ayarlar açılmadı' }
    Start-Sleep -Milliseconds 1200
    $p
}
function Select-Tab($root, $id) { (Find $root $id).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 700 }
function Save-Shot($p, $file) {
    $h = $p.MainWindowHandle
    # PrintWindow: pencere başka pencerelerin arkasında kalsa bile kendi içeriğini çizer.
    $wr = New-Object Cap+RECT; [Cap]::GetWindowRect($h, [ref]$wr) | Out-Null
    $r = New-Object Cap+RECT
    # DWM sınırı: pencerenin görünen kenarları (gölge hariç).
    [Cap]::DwmGetWindowAttribute($h, 9, [ref]$r, 16) | Out-Null
    $full = New-Object Drawing.Bitmap ($wr.R - $wr.L), ($wr.B - $wr.T)
    $g = [Drawing.Graphics]::FromImage($full); $hdc = $g.GetHdc()
    [Cap]::PrintWindow($h, $hdc, 2) | Out-Null
    $g.ReleaseHdc($hdc); $g.Dispose()
    $crop = New-Object Drawing.Rectangle ($r.L - $wr.L), ($r.T - $wr.T), ($r.R - $r.L), ($r.B - $r.T)
    $bmp = $full.Clone($crop, $full.PixelFormat); $full.Dispose()
    $bmp.Save($file, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    "  $file"
}

$demo = @{
    en = @{ rules = @('rule=on|all|invoice,receipt|.pdf|Invoices', 'rule=on|all||.psd,.ai,.fig|Design', 'rule=on|downloads|setup,installer||Installers')
            layouts = @('Work', 'Gaming', 'Presenting') }
    tr = @{ rules = @('rule=on|all|fatura,makbuz|.pdf|Faturalar', 'rule=on|all||.psd,.ai,.fig|Tasarım', 'rule=on|downloads|setup,kurulum||Kurulumlar')
            layouts = @('İş', 'Oyun', 'Sunum') }
}
$utf8 = New-Object Text.UTF8Encoding $false
try {
    foreach ($lang in $Languages) {
        foreach ($theme in 'light', 'dark') {
            "== $lang / $theme"
            $orig = [IO.File]::ReadAllLines("$backup\settings.txt", $utf8) |
                    Where-Object { $_ -notmatch '^(language|theme|hideMode|hide|rule)=' }
            $lines = @("language=$lang", "theme=$theme", 'hideMode=all') + $demo[$lang].rules + $orig
            [IO.File]::WriteAllLines("$data\settings.txt", [string[]]$lines, $utf8)
            # Örnek düzenler: kullanıcınınkiler gizlensin, yerine bu dildeki örnek adlar kaydedilsin.
            Get-ChildItem "$data\layouts" -File -ErrorAction SilentlyContinue | Remove-Item -Force
            $p = Open-Settings
            $root = $A::FromHandle($p.MainWindowHandle)
            if ($theme -eq 'light') {
                Select-Tab $root 'TabLayouts'
                foreach ($name in $demo[$lang].layouts) {
                    $box = Find $root 'LayoutName'
                    $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($name)
                    # Kaydet düğmesinin adı yok: kutuyla aynı satırda, sağındaki düğme.
                    $br = $box.Current.BoundingRectangle
                    $btn = $root.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.PropertyCondition]::new($A::ControlTypeProperty, [Windows.Automation.ControlType]::Button)) |
                           Where-Object { $b = $_.Current.BoundingRectangle; $b.Left -ge $br.Right - 2 -and [Math]::Abs(($b.Top + $b.Height / 2) - ($br.Top + $br.Height / 2)) -lt 25 } |
                           Select-Object -First 1
                    if (-not $btn) { throw 'Düzeni kaydet düğmesi bulunamadı' }
                    $btn.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
                    Start-Sleep -Milliseconds 900
                }
                foreach ($tab in 'TabHide', 'TabTidy', 'TabRules', 'TabLayouts') {
                    Select-Tab $root $tab
                    Save-Shot $p (Join-Path $Out "$lang-$theme-$($tab.Substring(3).ToLower()).png")
                }
            } else {
                foreach ($tab in 'TabTidy', 'TabRules') {
                    Select-Tab $root $tab
                    Save-Shot $p (Join-Path $Out "$lang-$theme-$($tab.Substring(3).ToLower()).png")
                }
            }
            Stop-Process -Id $p.Id
            Start-Sleep -Milliseconds 500
        }
    }
}
finally {
    Get-Process KozyDesk -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe } | Stop-Process -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
    Remove-Item $data -Recurse -Force
    Copy-Item $backup $data -Recurse
    # Görev çubuğu menüsü örnek düzen adlarıyla kurulmuş olabilir: bir sonraki tıklamada yeniden kurulsun.
    Remove-Item "$data\jumplist.txt" -ErrorAction SilentlyContinue
    "geri yüklendi: $data"
}
