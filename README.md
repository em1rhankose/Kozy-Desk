<p align="right"><a href="#english">🇬🇧 Click here for English</a></p>

<a id="turkce"></a>

<p align="center">
  <img src="assets/icon.png" width="96" alt="Kozy Desk simgesi">
</p>

<h1 align="center">Kozy Desk</h1>

<p align="center">
  Masaüstünü tek tıkla sadeleştiren, ücretsiz ve açık kaynaklı bir Windows aracı.<br>
  Görev çubuğundaki düğmeye tıkla, simgeler gizlensin. Tekrar tıkla, yerli yerine geri gelsin.
</p>

<p align="center">
  <a href="https://apps.microsoft.com/detail/9N1QHN4KHHN5"><img alt="Microsoft Store'dan indir" src="https://img.shields.io/badge/Microsoft%20Store-indir-0078d4?style=for-the-badge"></a>
  <a href="../../releases/latest"><img alt="KozyDesk.exe dosyasını indir" src="https://img.shields.io/badge/indir-KozyDesk.exe-3884ff?style=for-the-badge"></a>
  <img alt="Windows 10 ve 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-6c757d?style=for-the-badge">
  <img alt="Lisans GPL-3.0" src="https://img.shields.io/badge/lisans-GPL--3.0-6c757d?style=for-the-badge">
</p>

## Ne işe yarar?

Masaüstü zamanla indirilen dosyalarla, ekran görüntüleriyle ve yarım kalmış belgelerle dolar. Kozy Desk bu dağınıklığı iki yolla çözer:
- Ekranını paylaşacağın ya da sade bir görüntüyle çalışmak istediğin anlarda simgeleri bir anda gizler.
- Dağınık dosyaları türlerine göre klasörlere toplar.

## Özellikler

- **Tek tıkla gizle ve göster:** Görev çubuğundaki düğme simgeleri gizler ve geri getirir. Simgelerin yeri hiç değişmez, dosyalarına dokunulmaz.
- **Seçerek gizle:** İstersen bütün simgeler yerine yalnızca seçtiğin öğeleri gizler.
- **Topla:** Masaüstü, İndirilenler ve seçtiğin klasörlerdeki dağınık dosyaları Resimler, Belgeler, Videolar gibi klasörlere ayırır. Her toplama geri alınabilir ve simgeler eski yerlerine döner.
- **Kurallar:** Örneğin "adında fatura geçen PDF'ler şu klasöre" gibi kendi kurallarını yazarsın.
- **Otomatik toplama:** Belirlediğin saatte Windows Görev Zamanlayıcısı ile kendiliğinden toplar.
- **Masaüstü düzenleri:** Simge düzenlerini adıyla kaydedip sağ tık menüsünden aralarında geçiş yaparsın. Simgeler karışırsa "Düzenimi kurtar" son düzgün hali geri getirir.
- **Arka planda çalışmaz:** Tıkladığında açılır, işini bitirir ve kapanır. Bilgisayarını yavaşlatmaz.
- **10 dil, açık ve koyu tema:** Türkçe, English, Deutsch, Français, Español, Русский, 中文, 日本語, 한국어, العربية.

## Kurulum

**En kolay yol:** [Microsoft Store](https://apps.microsoft.com/detail/9N1QHN4KHHN5)'dan ücretsiz indir. Güncellemeler kendiliğinden gelir.

**Exe olarak:**
1. [Releases](../../releases/latest) sayfasından `KozyDesk.exe` dosyasını indir.
2. Dosyayı silinmeyeceği kalıcı bir klasöre taşı, örneğin `%LOCALAPPDATA%\Programs\KozyDesk`.
3. Dosyaya sağ tıkla, "Diğer seçenekleri göster" menüsünü aç ve "Görev çubuğuna sabitle" seçeneğini seç.
4. Görev çubuğundaki düğmeye bir kez tıkla. Bu ilk tıklama sağ tık menüsünü de hazırlar.

> Exe dijital olarak imzalı olmadığı için Windows SmartScreen ilk açılışta "Tanınmayan uygulama" uyarısı gösterebilir. "Ek bilgi" → "Yine de çalıştır" ile devam edebilirsin. Bu uyarıyı istemiyorsan Microsoft Store sürümünü kullan.

## Komut satırından kullanım

| Komut | Ne yapar? |
|---|---|
| `KozyDesk.exe` | Simgeleri gizler veya gösterir. |
| `KozyDesk.exe hide` / `show` | Simgeleri gizler / gösterir. |
| `KozyDesk.exe tidy` | Masaüstünü toplar. |
| `KozyDesk.exe tidy-all` | Masaüstünü, İndirilenler'i ve eklenen klasörleri birlikte toplar. |
| `KozyDesk.exe undo` | Son toplamayı geri alır. |
| `KozyDesk.exe tidy-folder <id>` / `undo-folder <id>` | Tek bir konumu toplar ya da geri alır (`desktop`, `downloads` ya da eklenen klasörün kimliği). |
| `KozyDesk.exe archive` | Arşiv klasörünü açar. |
| `KozyDesk.exe settings` | Ayarlar penceresini açar. |
| `KozyDesk.exe layout <id>` | Kaydedilmiş bir masaüstü düzenine geçer. |
| `KozyDesk.exe recover` | Simgeler karıştıysa son düzgün düzeni geri getirir. |

## Kaynak kodundan derleme

[.NET SDK](https://dotnet.microsoft.com/download) 8 veya daha yenisi gerekir. Program, Windows ile birlikte gelen .NET Framework 4.8 üzerinde çalışır.

```bash
dotnet test tests/TidyDesk.Tests -c Release
dotnet build src/TidyDesk -c Release -o publish
```

`v` ile başlayan bir sürüm etiketi gönderildiğinde (`git tag v3.0.1 && git push --tags`) GitHub Actions testleri çalıştırır, exe'yi derler ve bir sürüm yayınlar. Microsoft Store paketi `tools/store/build-msix.ps1` ile hazırlanır.

> Kodun içindeki eski ad (`TidyDesk`) proje ve klasör adlarında duruyor. Uygulamanın adı Kozy Desk'tir.

## Lisans

Kozy Desk, [GNU Genel Kamu Lisansı v3.0](LICENSE) (GPL-3.0) ile yayınlanır. Kodu kullanabilir, değiştirebilir ve paylaşabilirsin. Değiştirilmiş bir sürümü dağıtırsan onun kaynak kodunu da aynı lisansla açman gerekir.

Gizlilik: Kozy Desk hiçbir veri toplamaz. Ayrıntılar için [gizlilik politikası](PRIVACY.md).

"Kozy Desk" adı ve simgesi Kozy Labs'e aittir. Kendi sürümünü dağıtacaksan lütfen farklı bir ad ve simge kullan.

---

<a id="english"></a>

<p align="right"><a href="#turkce">🇹🇷 Türkçe için buraya tıkla</a></p>

# Kozy Desk (English)

Kozy Desk is a free, open-source Windows tool that cleans up your desktop with one click. Click the taskbar button and your icons disappear. Click it again and they come back exactly where they were.

## Features

- **Hide and show with one click:** The taskbar button hides your icons and brings them back. Icon positions never change and your files are never touched.
- **Hide only what you choose:** Hide selected items instead of every icon.
- **Tidy up:** Sorts the loose files on your desktop, in Downloads and in folders you pick into Images, Documents, Videos and more. Every tidy-up can be undone, and icons go back to their old spots.
- **Rules:** Write your own rules, such as "PDFs with *invoice* in the name go to this folder".
- **Automatic tidy-up:** Tidies up at a time you choose, using Windows Task Scheduler.
- **Desktop layouts:** Save icon arrangements by name and switch between them from the right-click menu. If your icons get scrambled, "Recover my layout" brings back the last good arrangement.
- **Nothing runs in the background:** It starts when you click it, does its job and closes. It won't slow your PC down.
- **10 languages, light and dark theme.**

## Installation

**Easiest:** get it free from the [Microsoft Store](https://apps.microsoft.com/detail/9N1QHN4KHHN5). Updates arrive automatically.

**As an exe:**
1. Download `KozyDesk.exe` from the [Releases](../../releases/latest) page.
2. Move it to a permanent folder, such as `%LOCALAPPDATA%\Programs\KozyDesk`.
3. Right-click the file, open "Show more options" and choose "Pin to taskbar".
4. Click the new taskbar button once. This first click also sets up the right-click menu.

> The exe is not digitally signed, so Windows SmartScreen may show an "Unrecognized app" warning the first time. Click "More info" → "Run anyway" to continue, or use the Microsoft Store version to avoid the warning.

## Command line

| Command | What it does |
|---|---|
| `KozyDesk.exe` | Hides or shows the icons. |
| `KozyDesk.exe hide` / `show` | Hides / shows the icons. |
| `KozyDesk.exe tidy` | Tidies up the desktop. |
| `KozyDesk.exe tidy-all` | Tidies the desktop, Downloads and your added folders together. |
| `KozyDesk.exe undo` | Undoes the last tidy-up. |
| `KozyDesk.exe tidy-folder <id>` / `undo-folder <id>` | Tidies one location or undoes it (`desktop`, `downloads` or an added folder's id). |
| `KozyDesk.exe archive` | Opens the archive folder. |
| `KozyDesk.exe settings` | Opens the settings window. |
| `KozyDesk.exe layout <id>` | Switches to a saved desktop layout. |
| `KozyDesk.exe recover` | Brings back the last good icon arrangement. |

## Building from source

You need the [.NET SDK](https://dotnet.microsoft.com/download) 8 or later. The app runs on .NET Framework 4.8, which ships with Windows.

```bash
dotnet test tests/TidyDesk.Tests -c Release
dotnet build src/TidyDesk -c Release -o publish
```

Pushing a tag that starts with `v` (`git tag v3.0.1 && git push --tags`) makes GitHub Actions run the tests, build the exe and publish a release. The Microsoft Store package is built with `tools/store/build-msix.ps1`.

> The old name (`TidyDesk`) still appears in project and folder names inside the code. The app itself is called Kozy Desk.

## License

Kozy Desk is released under the [GNU General Public License v3.0](LICENSE) (GPL-3.0). You may use, change and share the code. If you distribute a modified version, you must release its source code under the same license.

Privacy: Kozy Desk collects no data. See the [privacy policy](PRIVACY.md).

The "Kozy Desk" name and icon belong to Kozy Labs. If you distribute your own version, please use a different name and icon.
