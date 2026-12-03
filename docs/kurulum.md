# EkranKalem · Kurulum rehberi

[GitHub Releases](https://github.com/MehmetST3/EkranKalem-Open/releases) sayfasında Windows paketleri önizlemenin **Assets** bölümündedir. Android için aşağıdaki kaynak derleme adımlarını kullan. GitHub’ın otomatik **Source code** arşivleri kurulum dosyası değildir.

| Cihaz | İndirilecek dosya | Gerekli |
|---|---|---|
| Windows PC | `EkranKalem-Setup-0.6.0-x64.exe` | Windows 11 x64, .NET 10 Desktop + ASP.NET Core çalışma zamanları, FFmpeg ve NVIDIA NVENC |
| Android tablet | [APK’yı kendin derle](#kaynak-koddan-derle) | Android 11 veya üstü, H.264 çözücü. S Pen özelliği için kalem destekli tablet. |
| Windows, kurulum istemeyenler | `EkranKalem-Windows-0.6.0.zip` | Windows ile aynı önkoşullar; ZIP'in tamamını çıkar. |

Yayımlanan dosyalar için `SHA256SUMS.txt` bulunur. Windows Setup bu önizlemede kod imzalı değildir. GitHub’daki paketinin SHA‑256 özetini PowerShell’de `Get-FileHash` ile kontrol et. Bir güvenlik veya kuruluş ilkesi kurulumu engelliyorsa o ilkeyi değiştirme.

## 1. Windows'u hazırla

1. NVIDIA ekran kartının güncel sürücüsü kurulu olsun. Kullanılan Windows görüntü yolunda `gfxcapture` ve `h264_nvenc` gerekir.
2. Eksikse [Microsoft .NET 10 indirmelerinden](https://dotnet.microsoft.com/download/dotnet/10.0) **Desktop Runtime** ve **ASP.NET Core Runtime** x64 paketlerini kur. Windows Terminal'de WinGet ile aynı paketleri kurabilirsin:

   ```powershell
   winget install --id Microsoft.DotNet.DesktopRuntime.10 -e
   winget install --id Microsoft.DotNet.AspNetCore.10 -e
   winget install --id Gyan.FFmpeg -e
   ```

3. Yeni bir terminal aç. `dotnet --list-runtimes` çıktısında `Microsoft.WindowsDesktop.App` ve `Microsoft.AspNetCore.App` için `10.0.x` bulunmalı. `ffmpeg -hide_banner -filters | findstr gfxcapture` ve `ffmpeg -hide_banner -encoders | findstr h264_nvenc` sonuç vermeli.
4. Açık EkranKalem penceresini kapat, **Setup**'ı çalıştır, kur ve Başlat menüsünden **EkranKalem**'i aç. Yönetici izni gerekmez. Setup önkoşulları, sürücüleri veya güvenlik duvarı kurallarını otomatik kurmaz. Eski geliştirme kısayolun varsa yerinde kalır; kurduğun sürüm için Başlat menüsünü kullan.

## 2. Tablete APK'yı kur

1. [Kaynak koddan derlediğin](#kaynak-koddan-derle) APK’yı tablette aç veya zaten geliştirme için yetkilendirdiğin PC’den `adb install -r` ile yükle.
2. Güncellemede APK aynı sertifikayla imzalanmış olmalı. Android imza çakışması bildirirse eski uygulamayı kaldırmadan önce notlarını dışa aktar; uygulamayı kaldırmak yerel verileri siler.
3. EkranKalem'i aç. Model farkları için [Samsung uyum tablosuna](samsung-compatibility.md) bak.

## 3. İlk yayın

1. PC ve tablet birbirine erişebilen aynı yerel ağda olsun. PC Ethernet, tablet Wi-Fi kullanabilir; misafir ağının cihazları ayırmadığından emin ol.
2. PC'de **Yansıt** ve mevcut ekranı seç. İlk testte **60 fps + Dengeli** ile başla. S Pen, dokunmatik veya ses istiyorsan yayın öncesi ilgili izni işaretle, ardından **Yayını aç**.
3. İlk sefer Windows'taki **İlk eşleştirme kodu** (`EK2:`) değerini tablette gir ve **Bağlan**. Kod aynı yerel PC'ye özeldir; paylaşma. Sonraki sefer **Bağlan** yeterlidir. PC'nin yerel adresi değişirse tablette **Adresi değiştir** kullan.
4. Sesi tablette duymak için **Sesi tablette aç**'a dokun. Bu, PC'nin sesini otomatik susturmaz.

## 4. Windows'u genişlet ve hızı seç

- **Yeni ekran** ayrı bir Windows çıkışı ister. Yoksa önce [sanal ekran rehberini](virtual-monitor.md) kullan. Bu sürüm sürücü kurmaz. Kurulu Amyuni ile **Sanal ekranı aç**, gerekiyorsa Windows **Ayarlar → Sistem → Ekran → Bu ekranları genişlet**, sonra EkranKalem'de **Yenile**.
- **120 fps · hedef** yalnız seçilen Windows çıkışı o sırada en az **120 Hz** bildiriyorsa açılır. Sürücü o modu sunuyorsa Windows **Gelişmiş ekran** sayfasından doğru ekranı seçip 120 Hz veya üstünü uygula, sonra **Yenile**. Kurulu Amyuni'nin doğrulanan **2560 × 1600 / 60 Hz** modu değişmez. Yüksek hedef, tabletin her koşulda 120 ayrı kare göstereceğinin garantisi değildir.
- PC'de bir uygulamayı yeni ekrana taşı; tablet onu ana ekrandan bağımsız gösterir.

## 5. Ekrana çiz

Windows'ta çizmek istediğin ekranı seçip **Ekrana yaz** de. **Düz çizgi** aracını seç, başlangıç noktasından bitişe fareyle veya S Pen'le sürükle ve bırak. Dört kalınlık (sonuncusu **Çok kalın**) ve sekiz renk var. **Geri al** bir çizgiyi tek adımda geri alır; **Gez** çizgileri görünür tutarken alttaki uygulamaya tıklatır. Çizim katmanı kapandığında bu ekran üstü çizgiler silinir; tablet defteri ayrı saklanır.

## Sorun giderme

| Belirti | Ne yapmalı? |
|---|---|
| Tablet PC'yi bulamıyor | Doğru Ethernet/Wi-Fi bağdaştırıcısını ve kayıtlı adresi kontrol et. Windows yeni kurulum yolunu ilk kez farklı bir uygulama olarak görebilir; yalnız güvendiğin yerel ağda ve yalnız EkranKalem için gereken izni ver. Güvenlik duvarını bütünüyle kapatma. |
| Bağlanıyor ama kare gelmiyor | FFmpeg ve NVENC kontrollerini yap, doğru ekranı seçip **60 fps** deneyerek tekrar yayın aç. |
| Yeni ekran listede yok | Windows'un sanal ekranı etkin gördüğünü doğrula; **Genişlet** ve **Yenile** kullan. |
| 120 fps gri | Seçili çıkışın etkin hızı 120 Hz'in altında ya da okunamıyor. Uygulama sürücü sınırını aşmaz. |
| USB'ye geçmek istiyorum | Önce Wi-Fi ile eşleştir. PC'de **USB kablosuyla da bağlan (ADB)** seçeneğini işaretleyip yayını aç, `adb reverse tcp:37981 tcp:37981` çalıştır ve tablette **USB ile bağlan** de. Kaldırmak için `adb reverse --remove tcp:37981`. USB hata ayıklaması daha önce bu PC'ye yetkilendirilmiş olmalı. |

Windows sürümünü kaldırmak için **Ayarlar → Uygulamalar → Yüklü uygulamalar → EkranKalem → Kaldır**. Windows eşleşme verisi ayrı `%LOCALAPPDATA%\EkranKalem` klasöründedir ve Setup tarafından silinmez; tablet verisi de Windows'ta kaldırma işleminden etkilenmez.

## Kaynak koddan derle

Depoyu indir veya `git clone https://github.com/MehmetST3/EkranKalem-Open.git` ile klonla. Windows için kök dizinde **.NET 10 SDK** ile çalıştır:

```powershell
dotnet publish windows/ControlPanel -c Release -r win-x64 --self-contained false -o artifacts/Windows-0.6.0
```

Oluşan dizindeki `EkranKalem.exe`’yi, diğer dosyalarını yanında tutarak çalıştır. Setup üretmek için [NSIS tarifi](../packaging/README.md) var.

Android için **JDK 17** ve **Android SDK 36** kur. `ANDROID_HOME` değerini SDK dizinine ayarla, `android/` içinde çalıştır:

```powershell
.\gradlew.bat :app:assembleDebug :app:lintDebug
```

Kendi tabletinde deneyeceğin APK `android/app/build/outputs/apk/debug/app-debug.apk` konumunda. Bu, yerel geliştirme derlemesidir; public dağıtım imzası taşımaz. `:app:assembleDeviceQa` normal kuruluma dokunmadan test etmek için `dev.ekrankalem.qa` adlı ayrı bir APK üretir.
