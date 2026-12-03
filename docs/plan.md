# EkranKalem

Windows Ethernet ve Android Wi-Fi üzerinden, yalnızca yerel ağda çalışan Windows + Galaxy Tab S11 uygulaması.

1. İlk kontrol: RTX donanım kodlayıcısından canlı H.264 üret; eşleştirilmiş TLS oturumuna gönder; tablette canlı kareyi gör. Yanlış kod ve bağlantı kesilmesi test edilir.
2. Ayrı Windows ekranı: IddCx üzerinden ek ekran, gerçek monitör sıralaması ve çözünürlükleri. İmza, kurulum ve gerçek genişletme doğrulanmadan hazır denmez.
3. Kalem yüzeyi: bağımsız, yetkilendirilmiş giriş yolu; Windows Ink basıncı/hover gerçek uygulamada test edilir. Video yolu tek başına asla Windows'a giriş enjekte etmez.
4. Ekrana yaz: sürüklenebilir dikey araç çubuğu, üstte sabit çizim, tıklamayı alttaki uygulamaya aktaran gez modu. PDF takibi veya video takibi yok.
5. Cihaz kabulü: doğal 2560 × 1600'de hedef 120 fps; kodlama, çözme, görüntülenen kare hızı ve gecikme birbirinin yerine kullanılmaz.

## İlk bağlantı ekranı

Operasyon aracı: varyans 3, hareket 5, yoğunluk 6. Soğuk kömür zemin, mat yüzey, kırık beyaz metin, düşük tonlu ikincil metin, mavi eylem ve kırmızı hata. Yerel yazı ailesi, yalnızca kod için monospace. Sol hizalı dar bağlantı formu; akış sırasında görüntü alanı ve tek çıkış eylemi. Belirgin an: ilk kare geldiğinde bağlantı katmanı çekilir, görüntü hiç ölçeklenerek oynatılmaz.

Hareket: yerel dokunma geribildirimi; bağlantı formu için 220 ms giriş; ilk kare ve hata dönüşü için kısa durum geçişi; yalnızca gerçek bağlantı bekleyişinde hareketli ilerleme göstergesi; sistem animasyonları kapalıysa kayma ve bekleme dışındaki animasyon yok. Doğrulanmamış kare veya gecikme bilgisi gösterme.

## İkinci deneme

- Aynı kömür/mavi yerel UI; Windows ekranı seçer, tablet PC ekranı, kalem yüzeyi ve yerel not defteri arasında seçim sunar. Defter düz açık kâğıt ve koyu mürekkep; uygulama çerçevesi koyu kalır.
- Form açılışı ve deftere geçişte aynı 220 ms opacity/translate; pencere ve düğmeler yerel basma/odak tepkisi; bağlantıda tek ilerleme göstergesi ve ilk kareye anında geçiş. Kalem izine ve video karelerine giriş animasyonu uygulanmaz.
- Yansıt ve Yeni ekran farklı Windows seçimleri; yeni ekran yoksa bağlı fiziksel ekran gibi gösterilmez. Yerel not defteri PC kapalıyken açılır.
- S Pen yaklaşma/uzaklaşma aynı oturum içindeki olaydır; hazır oturumda tablet düğmesi yok. Yeniden başlatma, kopma ve eşleşmeyi unutma ayrı test edilir. Eşleştirilen bilgisayarın adresi değişirse anahtar değişmeden adres yeniden girilebilir.
- Önce ve sonra için aynı gerçek cihaz görüntü gecikmesi ölçülür. Render fps, panel Hz ve gecikme ayrı sonuçlardır.

## Üçüncü deneme

- **Yeni ekran** modunda sanal ekran açma düğmesi görünür. Durum metni Windows'un gerçek çıkışını ve sürücü hızını bildirir. Tablet ve araç çubuğunda yeni görünüm yok; kalem WebSocket kesilmesi görüntüye animasyon, uyarı veya yerleşim değişikliği eklemez.
- Kabul: birden çok kalem kesintisine rağmen aynı video isteği sürer; sonraki çizgi ulaşır. Ayrı Windows ekranındaki test işareti fiziksel ana ekranda yokken tablette okunur. Yerel defter ve kayıtlı eşleşme bozulmaz.

## Dördüncü deneme

- Birinci teslim: tablette tek parmakla tık/sürükle ve iki parmakla Windows dokunmatik olayları, S Pen temasında avuç engeli, kalem yüzeyinde hedef ve görünür çıkış. Windows'ta seçili ekrana yaz, son ekranı hatırla. Not defteri kapatıp açınca korunur ve belge seçiciyle PNG çıkar.
- Görüntü ve ses: renk aralığını açık işaretle; küçük metin, gri ve renk örnekleriyle doğrula. Tablet hoparlörü varsayılan PC çıkışını dinler. Fiziksel yansıtmada gerçek gönderim ve sunum sayılır; ayrı ekran 120 Hz ancak Windows güvenli bir sürücüyle bu modu sunarsa ilan edilir.
- Sonraki kesitler: sabit kareye tablette yaz, ağ geri gelince yayını kaldığı yerden aç, USB taşıması, pencereye kilit ve tek pencere yayını, cihazlar arası fare/klavye ve pano, webcam/mikrofon, uygulama başına ses ve çıkış seçimi. Sadece doğrulanan özellik arayüzde görünür. Sürücü imza ayarları ve mevcut eşleşme korunur.
- Operasyon aracı dilini koru: kömür zemin ve mavi eylem. Tablette görüntü sabit kalır; 48 dp uzaktan kontrol, ses ve geri dön eylemleri üstte kalır. Geçişlerde var olan 220 ms opacity/translate, nokta ve çizgide sıfır animasyon gecikmesi, düğmede yerel ripple. Yeniden bağlanırken yalnız durum metni değişir. Hareket azaltma ayarı her zaman geçerli.

## v0.6 sonrasına kalanlar

- 2560 × 1600 / 120 Hz gerçek Windows genişletme için uygun imzalı sanal çıkış ve uçtan uca sunum ölçümü. Yansıtmada 120 hedefi zaten mevcut; fiziksel panel sunum sayısı ayrı doğrulama ister.
- Tek Windows penceresini yayınla ve kalem girişini o pencereye sınırla; pencere kapanırsa masaüstüne geçme.
- PC imlecini gerçek Android'e geçir; klavye ve pano paylaşımı. Tableti Windows webcam'i ve mikrofonu olarak ayrı ayrı tanıt.
- Uygulama başına ses mikseri ve PC / Tablet / İkisi çıkış seçimi; ses-görüntü senkronu. Mevcut tablet sesi varsayılan PC çıkışını kopyalar, yönlendirme yapmaz.
- Kullanıcının gördüğü renk dalgalanmasını aynı içerikle tekrar üret; fiziksel S Pen düğmesi ve iki parmak hareketlerini manuel doğrula.
