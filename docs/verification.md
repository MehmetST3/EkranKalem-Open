# Cihaz doğrulaması

## Açık önizleme

- Açık kaynak kopyasından Android debug derlemesi ve lint, Windows x64 derlemesi, TLS/H.264 akış testi ve 15 dokunmatik paket vektörü geçti.
- Public Windows paketi ayrı kullanıcı kurulum kimliğiyle kuruldu, açıldı ve kaldırıldı; lisans dosyaları yerindeydi ve mevcut Windows eşleşmesi değişmedi. Paylaşılan Setup kod imzasız.
- README demosu gerçek Tab S11’de yapay bir test yayını kullanılarak çekildi: görüntüyü dondurma, ADB ile çizme ve canlı yayına dönme. Fiziksel S Pen basıncını veya 120 Hz panel sunumunu ölçmez.

## v0.6 sonrası kaynak kontrolleri

- Gerçek tablet kalem testini `python tests/tablet_smoke.py <adb-cihaz-id> <PC-LAN-IP> --pen-pad --qa` ile başlat. `PenSmoke` geçici eşleşme kodunu yalnız test çalıştırıcısının devrettiği anonim Windows kanalına yazar. Konsol ve süreç argümanları kodu taşımaz. `dotnet build tests/PenSmoke` sonrasında `python tests/test_pen_fixture.py`, eksik ve geçersiz kanalların reddedildiğini sınar. Yerel `PenSmoke` testi argümansız çalışır.
- Tab S11 QA uygulamasından ADB ile üretilen üç kalem çizgisi Wi-Fi üzerinden hem ana ekrana hem `--extended-pen` ile ayrı Amyuni ekranına ulaştı. Test, konsol çıktısında eşleşme anahtarı ve sertifika parmak izi bulunmadığını da kontrol etti. Fiziksel S Pen kullanımı ölçülmedi.

## v0.6 · ekran hızı, çizgi ve kurulum

- `DisplayRateSmoke`: gerçek 60 Hz Amyuni çıkışında 60 fps yayın açılabiliyor, 120 fps reddediliyor; 180 Hz fiziksel çıkışta 120 fps hedefi kabul edildi. 120 Hz sanal çıkış ya da tablette 120 sunum ölçülmedi.
- `PenSmoke`: önizleme sırasında çizgi kaydedilmedi, kalem bırakılınca 10 DIP genişlikte tek düz çizgi oluştu ve tek geri alma önceki çizgiyi korudu. `AnnotationInk.Smoke` 13/13: sekiz ayrı renk, dört kalınlık, kapanış sırasında geçici silgi değişikliğinin reddi.
- Fiziksel Tab S11 QA APK'sında kalem yüzeyinden ayrılma, avuç önce basma, paket örnekleri, basınç ve silgi regresyonları geçti. Android derleme/lint ve APK imza kontrolü geçti; ana APK bu testte değiştirilmedi.
- Aynı v0.6 Windows dosyalarıyla ayrı kullanıcı kurulum kimliği denendi: kurulum, kurulu EXE'nin pencere açması ve kaldırma doğrulandı. Kurulum/kaldırma kayıtlı eşleşmeyi değiştirmedi; ayrı test kurulumu ve kaydı silindi. Dağıtılan Windows Setup kod imzasızdır.

## v0.5 · kalem, çalışma alanı ve görüntü profilleri

- Tab S11 QA APK’sında avuç önce değdiğinde Android görünümünün kalem olayını kaybettiği tekrarlandı. Düzeltmeden sonra aynı olay dizisi basma, basınçlı hareket ve bırakmayı iletti. Fiziksel S Pen yerine cihaz üzerinde üretilen Android olayları kullanıldı.
- Windows çizim katmanında kalem düğmesi protokolü hattı açık tuttu, çizgiyi sildi ve **Geri al** ile geri getirdi. Windows bu kurulumda sentetik silgi bayrağını WPF’ye iletmedi; EkranKalem kendi çizim aracını doğrudan değiştirir. Üçüncü taraf uygulama desteği ölçülmedi.
- Kontrol şeridi, önceki düzenin başarısız olduğu video sınırı kontrolünü geçti. Defter testi basınca göre genişliği, kalem düğmesiyle silmeyi, isteğe bağlı düz çizgi düzeltmesini ve geri almayı doğruladı.
- Aynı 15 dokunmatik paket örneği Windows ve Android’de kodlayıcı ve çözücüyle kontrol edilir. Windows’ta iki eşzamanlı temas, kalem izinleri ve ardışık üç basınçlı vuruş geçti.
- Üç görüntü profili Windows arayüzünden seçildi. Tab S11 her profilde ilk kareyi ve beş saniyelik çözücü örneğini üretti. Dengeli 1440p/120 hedefinde **115,0 codec girdisi/s, 111,2 Surface gönderimi/s** ölçüldü; bu ölçüm panel Hz’i değildir. Ayrı ekranın 60 Hz sınırı değişmedi.
- SDR renk yamaları ve aralık/renk alanı işaretleri doğru. Test akışı, bildirilen renk dalgalanmasını yeniden üretmedi. VBR, kaliteye göre kare başına veri ayırır; fiziksel paneldeki dalgalanmanın nedenini veya tamamen giderildiğini kanıtlamaz.

## v0.4 · giriş, yerel not ve medya

- `tests/TouchSmoke`: izin kapalı/anahtar yok durumları reddedildi; Windows iki eşzamanlı temasın basma/hareket/bırakmasını aldı. `tests/tablet_touch.py` fiziksel Tab S11'de ADB parmak sürüklemesinin Wi-Fi ile aynı Windows girişine ulaştığını doğruladı. Fiziksel iki parmak ve uygulamaya göre yakınlaştırma ayrı kabul gerektirir.
- AnnotationInk STA kontrolü **11/11**: seçilen monitörde çizim penceresi ve araç çubuğu, önceki çizim özellikleri. Cihazda defterde yazma/silme/geri alma ve Android süreç yeniden açıldığında notun korunması geçti.
- `tests/tablet_media.py`: gerçek Windows WASAPI, 48 kHz stereo PCM ile yerel test sesini yakaladı. Fiziksel Tab S11'de AudioTrack başladı, kare donduruldu, yerel çizim PNG olarak Galeri'ye kaydedildi ve canlı yayına dönüldü. Yayın kapanınca görüntüleyici açık kaldı; aynı Windows kimliğiyle yeniden açınca tablet uygulamasının süreci değişmeden görüntü geri geldi. Hoparlör akustiği ve ses/görüntü senkronu ölçülmedi.
- Son QA APK'sında dört kalem bağlantısı kesildikten sonra görüntü yenilenmeden kalem geri geldi. `NoteCanvasSmoke` eski çizgi sırasını koruyan geri alma kontrolünü geçti. Windows Release uygulaması, yayını açıp kapatmayı, sabit eşleşme kimliğini ve çizim araçlarını geçti. Android derleme/lint başarılı.
- `tests/tablet_usb.py`: açıkça etkinleştirilen USB bağlantısı ve `adb reverse` üzerinden Tab S11 ilk görüntüyü aldı; Wi-Fi adresi ve kimliği değişmedi. Test eklediği yönlendirmeyi kaldırdı.
- `tests/video_color.py`: NVENC'in SDR çıkışı doğru sınırlı aralık, dönüşüm matrisi, sRGB transferi ve Rec.709 birincil renklerle işaretlendi. Dört gri yamanın merkezleri tam, doygun renkler 8 bitte en fazla iki değer farkıyla çözüldü. Bu test, Android panel kalibrasyonu ve HDR ölçümü değildir.
- 2560 × 1440 hareketli Windows yansıtmada ilk 120 fps hedefi denemesi **93,4 codec girdisi/s, 90,8 Surface gönderimi/s** verdi; 110 gönderim/s kabul sınırını geçmedi. Gönderim sayısı panelde gösterilen kare sayısı değildir.
- Kaynak 180 Hz hızında yakalanıp yalnız yeni görüntüler 120 fps hedefiyle seçildiğinde aynı tablet **122,2 codec girdisi/s ve 117,6 Surface gönderimi/s** aldı; beş saniyelik örnek 110 gönderim/s sınırını geçti. Ayrı Amyuni ekranı 60 Hz ile sınırlı kalır.

## v0.3 · gerçek Yeni ekran ve kalem

- Windows’un etkin Amyuni çıkışı **2560 × 1600 / 60 Hz** olarak okundu; fiziksel ana ekran ayrı ve değişmeden kaldı. Yalnız sanal çıkıştaki hareketli saat, **Yeni ekran** modundan fiziksel Tab S11’e ulaştı. İki uygulamayı kapatıp açınca kayıtlı eşleşme tekrar çalıştı.
- `tests/tablet_pen_recovery.py`: ayrılmış QA APK’sı v0.2’de kalem bildirimi nedeniyle başarısız oldu. v0.3’te kalem WebSocket’i dört kez kesildi; video isteği **bir** kaldı, kalem bildirimi çıkmadı ve sonraki stylus hareketi alındı. Ayrı `--extended-pen --qa` testi basma/hareket/bırakmanın gerçekten ayrı Windows ekranında gerçekleştiğini doğruladı. Fiziksel S Pen hissini ölçmez.
- `:app:assembleDeviceQa :app:assembleDebug :app:lintDebug`, Windows `Release`, TLS akış testi, Windows Ink ve 10 çizim aracı STA kontrolü geçti. Yerel not defterinde çizim, silme, geri alma ve görünüm değişiminden sonra koruma geçti.
- Kalem hareketleri Android olay tamponunu beklemeden gönderilir; OkHttp birikiminde eski hareket/hover örnekleri atlanır, basma/bırakma önceliklidir. Android çözücüsü birden çok hazırlanmış video karesi görürse yalnız en yenisini Surface’a verir. Bu tasarım değişiklikleri, ölçülmemiş bir kalem gecikmesi iyileşmesi iddiası değildir.

| Son v0.3 ölçümü | Geçerli örnek | Medyan kare yaşı | p90 | ADB ekran görüntüsü RTT medyanı |
|---|---:|---:|---:|---:|
| Yansıt, 2560 × 1440 | 10/10 | 220 ms | 240 ms | 281 ms |
| Yeni ekran, 2560 × 1600 | 10/10 | 215 ms | 230 ms | 274 ms |

v0.2 ile 1440p medyanı aynı; bu test v0.3 için ek ölçülebilir gecikme düşüşü göstermedi. Ölçüm ADB’yi içerir, kamera ile uçtan uca gecikme değildir. Sürücünün gerçek çıkış sınırı 60 Hz; önceki 120 Hz test deseni ayrı bir denemedir.

### v0.3 bakım kontrolleri

- Ayrı `deviceQa` APK’sındaki `NoteCanvasSmoke`, gerçek Tab S11’de defterin çizgi sınırını aştıktan sonra hem atılan çizginin hem silinen çizgilerin sırasıyla geri geldiğini doğruladı. Aynı test düzeltmeden önce atılan çizgide başarısızdı.
- `python -m unittest discover -s tests/LatencyProbe -p test_decode_latency.py`: sekiz geçerli örnekte gecikme ve ADB RTT özetleri için p90, sıralı listenin sekizinci değeri. On örnekli önceki ölçümlerin p90 değerleri değişmedi.
- Ortak tablet yardımcısıyla dört kalem kesintisi, sanal ekrana ADB stylus aktarımı ve yerel defter testleri geçti. Sanal ekran kalemi ilk denemede zaman aşımına uğradı; test Windows tarafındaki eksik işaretçi olaylarını yazacak şekilde güncellendi, sonraki denemede basma/hareket/bırakma alındı. İlk zaman aşımının nedeni belirlenmedi.

### v0.3 kalem düzeltmesi

- Windows, arka arkaya gelen kalem örneklerinden birini hata 87 ile reddedince kalem bağlantısı kapanıyordu. Ardışık gönderimler arasına en az 1 ms koyuldu; normal kalem örnekleri bu beklemeye girmez. Görüntü akışı, Android APK’sı ve eşleştirme değişmedi.
- `dotnet run --project tests/PenSmoke`: önceden bağlantıyı koparan hızlı örneklerle üç çizginin basma, basınçlı hareket ve bırakma olayları tek bağlantıda alındı. Windows Ink ve Gez modu kontrolleri de geçti.
- Gerçek Tab S11’de `tests/tablet_smoke.py --pen-pad --extended-pen --qa` ile üretilen üç ADB stylus çizgisi aynı Wi-Fi bağlantısında ayrı Windows monitörüne ulaştı. Fiziksel S Pen denemesi değildir. Mevcut masaüstü kısayolunun çalıştırdığı Windows klasöründe yalnız `StreamHost.dll` güncellendi.

## v0.2 görüntü gecikmesi

PC'nin 2560 × 1440 tam ekran saat deseni, her iki denemede aynı gerçek Tab S11'e 60 fps hedefiyle Wi-Fi üzerinden gönderildi. `tests/LatencyProbe` ADB ekran görüntüsündeki saati okuyup örneğin PC'ye döndüğü andaki kare yaşını hesapladı.

| Sürüm | Geçerli örnek | Medyan kare yaşı | p90 | ADB ekran görüntüsü RTT medyanı |
|---|---:|---:|---:|---:|
| İlk deneme, MPEG-TS / Media3 | 10/10 | 525 ms | 550 ms | 492 ms |
| v0.2 ara deneme, doğrudan H.264 / MediaCodec | 10/10 | 225 ms | 250 ms | 281 ms |
| v0.2 son deneme, uzunluk çerçeveli H.264 / MediaCodec | 10/10 | 220 ms | 220 ms | 297 ms |

Kare yaşı, video akışı kadar ekran görüntüsü/ADB yolunu da içerir. RTT koşular arasında değiştiği için farkın tamamı videoya atfedilemez; 220 ms kamerayla ölçülen uçtan uca gecikme değildir. Son denemede önce PC monitöründeki saat işareti doğrulandı ve tablette video alanı örneklendi. Ara deneme 5 saniyede Surface'a 310 kare teslim etti; bu sayı benzersiz kaynak kareleri veya panelde sunulan kareleri saymaz. S Pen izni olmayan yayında video devam etti ve tablette **Bağlantıyı kes** ana ekrana döndürdü.

### v0.2 işlev testleri

- Tab S11'de gerçek Windows Release uygulamasıyla bir kez eşleşildi. Sabit masaüstü yayını açık kaldı. Windows ve Android uygulamaları kapatılıp açıldığında kod alanı görünmeden tekrar bağlanıldı. Release EXE/DLL'leri arşivdeki muadilleriyle aynı hash'e sahip. Bu PC'deki güvenlik duvarı, yeni arşiv dizinindeki EXE'yi engelledi; test zaten izinli Release dizininde yapıldı.
- Fiziksel tablette yerel **Not defteri** açıldı; ADB kalemiyle çizildi, silindi ve geri alındı. Gidip geri gelince çizim durdu; uygulama kapatıldığında korunmaz.
- Windows kalem smoke testi: izin kapalıyken erişim yok, izin açıkken basınç ve kalem uzaklaşıp dönme aynı WebSocket’te çalıştı. Ayrı tablet testinde ADB kalem hareketi Wi-Fi üzerinden Windows’a ulaştı; fiziksel S Pen hâlâ manuel test gerektiriyor.
- Windows çizim araçları 10/10 STA kontrolünden geçti: araç durumu, siyah başlangıç, üç kalınlık, Gizle/Göster ile mürekkebin korunması ve katman kapanışı dahil.

## İlk deneme

Windows 11, RTX 3090, Ethernet ile bağlı PC ve Wi-Fi üzerindeki fiziksel Galaxy Tab S11. ADB yalnızca uygulama yükleme ve testi sürmek için USB'deydi. Android sayıları Media3 `DecoderCounters` üzerinden, yaklaşık beş saniyelik örneklerden gelir. Bunlar uçtan uca gecikme veya benzersiz kaynak kare sayısı değildir.

| Deneme | İlk görüntü | Örnek | Kare / düşen | Panel |
|---|---|---:|---:|---:|
| Test deseni, `--native-120` | 2560 × 1600 | 5,002 s | 606 / 0 | 120 Hz |
| Seçili mevcut ikinci Windows çıkışı | 1920 × 1080 | 5,004 s | 303 / 0 | 60 Hz |
| Son Windows Graphics Capture yolu, ana ekran | 2560 × 1440 | 5,003 s | 253 / 0 | 60 Hz |

- `python tests/stream_smoke.py`: Doğru sertifika izi ile TLS, kod yok/yanlışsa 401, ikinci eşzamanlı görüntü talebinde 409 ve FFprobe'da gerçek H.264 akışı.
- `dotnet run --project tests/PenSmoke`: Windows'ta kalem izni varsayılan olarak kapalı, eşleştirme zorunlu; basınçlı Windows Ink ve kesilince bırakma. Açık çizim katmanında kalem gerçek çizgi üretti, **Gez** çizgiyi koruyup alttaki pencereyi yeniden hedef yapılabilir bıraktı.
- `python tests/tablet_smoke.py <adb-cihaz-id> <PC-LAN-IP> --pen-pad`: Tablette ADB ile üretilen giriş, Wi-Fi üzerinden Windows'a kalem basma/hareket/bırakma olarak ulaştı. Bu, fiziksel S Pen'in ergonomisi veya sensör basıncı ölçümü değildir.
- `dotnet run --project tests/DesktopSmoke`: Windows Automation ile mevcut ekran seçimi, yayını aç/kapat ve çizim araç çubuğunun açılması.
- `gradlew.bat :app:assembleDebug :app:lintDebug`: APK üretildi, lint hatası yok. Council'in Expo/React Native/Flutter'a yönelik mobil kapısı native Kotlin projesini tanımıyor; donanım testleri özel ADB smoke komutlarıyla gerçekleştirildi.

Sonraki kabuller: ayrı bir sanal ekranı sürücüyle gerçekten eklemek; o çıkıştan doğal çözünürlükte 120 fps canlı masaüstü ve uçtan uca gecikme; fiziksel S Pen basıncı/hover ve hedef çizim uygulaması. Ses bu denemeye dahil değil.
