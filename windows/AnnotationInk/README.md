# EkranKalem AnnotationInk

Seçilen ekran için yerel WPF çizim katmanı. .NET 10 Windows Desktop kullanır; üçüncü taraf paket gerektirmez.
Çizimler oturum boyunca bellekte kalır. Ekran yakalama, dosyaya yazma, ağ erişimi, giriş enjeksiyonu ve global kısayol yoktur.

## Ana WPF uygulamasına bağlama

`AnnotationInk.csproj` dosyasını `ProjectReference` olarak ekle. Ana `Window` oluşturulduktan sonra WPF UI iş parçacığında:

```csharp
using EkranKalem.Annotation;

var annotations = new AnnotationSession();
mainWindow.Closed += (_, _) => annotations.Dispose();
annotations.Show();
```

Varsayılan kurucu birincil ekranı kullanır. Başka bir monitör için fiziksel masaüstü pikseli ver:

```csharp
var annotations = new AnnotationSession(screenX, screenY);
annotations.Show();
```

`screenX` ve `screenY`, hedef monitörün içinde kalan fiziksel piksel koordinatlarıdır; sanal
masaüstünde negatif koordinatlar da geçerlidir. Piksel herhangi bir monitörde değilse `Show()` hata verir.

Kurucu pencere açmaz. `Show()` iki pencereyi bir defa açar ve **Gez** ile başlar. `IsOpen`, ancak iki pencere
açıldıktan sonra `true` olur. `Dispose()` ve araç çubuğundaki **Kapat** iki pencereyi ve çizimleri kapatır;
yeniden açmak için yeni bir oturum oluştur. `Dispose()` tekrarlanabilir.
Başka bir iş parçacığından `Dispose()` çağırırsan WPF dispatcher’ı çalışır durumda bırak; çağrı kapanmayı bekler.

Çizim penceresi görev çubuğu dahil seçilen ekranı kaplar. **Gez**, yalnızca bu pencerenin katmanlı HWND’sine
`WS_EX_TRANSPARENT` uygular. Çizimler görünür kalırken araç çubuğu ve alttaki uygulamalar tıklanabilir.
Çizim araçlarında boş piksellerin de girdi alması için katmanın alfa değeri sıfırdan az farkla büyüktür.
Araç çubuğu ayrı bir HWND olarak çizimlerin üstünde kalır ve başlangıçta seçilen ekranın çalışma alanına yerleşir.

**Kalem**, siyah ve **Orta** kalınlıkla başlar. **İnce** (2 DIP), **Orta** (3 DIP), **Kalın** (6 DIP) ve
**Çok kalın** (10 DIP) yalnızca yeni kalem ve düz çizgileri etkiler; kalem basıncı ve fosforlu kalemin ucu
değişmez. **Düz çizgi**, fare veya kalem sürüklenirken düz bir önizleme gösterir; bırakıldığında tek çizim
olarak ekler. Seçili renk yeni çizimlere uygulanır: Siyah, Mavi, Sarı, Kırık beyaz, Kırmızı, Yeşil,
Turuncu ve Mor. Araç değiştirmek, gizlemek veya yakalamayı kaybetmek bitmemiş çizgiyi iptal eder.
**Gizle**, çizimleri silmeden videoyu veya alttaki
uygulamayı tıklanabilir yapar. Araç çubuğu ekranda kalır; **Göster** aynı çizimleri ve seçili aracı geri getirir.
Çizimlerin görünür kalmasını istiyorsan **Gez**’i kullan.

## Derleme ve STA smoke testi

Komutları `EkranKalem` kökünde çalıştır:

```powershell
dotnet build windows/AnnotationInk/AnnotationInk.csproj
dotnet run --project windows/AnnotationInk/tests/AnnotationInk.Smoke/AnnotationInk.Smoke.csproj
```

Smoke testi, gerçek WPF pencerelerini açar; mevcut monitörlerin fiziksel sınırlarını ve çalışma alanlarını,
HWND bayraklarını ve boyutlarını, siyah varsayılan rengi,
kalınlık seçimini, çizimleri gizleyip geri getirmeyi ve oturumun açılış/kapanışını sınar.
Fiziksel fare, kalem veya klavye girdisi üretmez.

## Manuel masaüstü kontrolü

```powershell
dotnet run --project windows/AnnotationInk/tests/AnnotationInk.Smoke/AnnotationInk.Smoke.csproj -- --manual
```

1. Altta Not Defteri gibi sıradan bir uygulama aç. **Kalem** ile boş bir noktadan başlayıp alttaki bir denetimin
   üzerinden çiz. Çizim modunda alttaki uygulama fare tıklamasını almamalı.
2. **Gez**’e dön. Mürekkep ekranda kalmalı. Çizginin tam üzerinden tıkla ve kaydır; alttaki uygulama işlemeli.
   Araç çubuğu aynı anda tıklanabilir kalmalı.
3. **Fosforlu kalem** ile metnin üzerinden geç. Metin okunabilmeli. Rengi değiştir; yalnızca sonraki çizim
   yeni rengi almalı. **Silgi** değdiği çizginin tamamını siler. **Geri al** çizgileri sırayla geri getirir;
   **Temizle** tek adımda geri alınır. Geçmiş son 64 işlemi tutar.
4. Üstteki tutamaktan çubuğu sürükle ve kenarda bırak. Çubuk seçilen ekranın çalışma alanında kalmalı.
   Çubuğa odaklandıktan sonra Tab ve Boşluk ile araçları, tutamakta yön tuşlarıyla konumu dene. Çubuk odaktayken
   Esc, **Gez**’e döner. Farklı ekran ölçeklerinde çubuğun erişilebilir kaldığını kontrol et.
5. Windows’ta Erişilebilirlik > Görsel efektler > Animasyon efektleri’ni kapat ve yeni bir oturum aç.
   200 ms’lik giriş animasyonu atlanmalı. **Kapat** her iki pencereyi ve çizimleri kaldırmalı.
6. **Düz çizgi** seçiliyken fareyle ve fiziksel kalemle ayrı ayrı sürükle: sürükleme sırasında yalnız önizleme,
   bırakınca tek düz çizgi olmalı. Kalınlık ve renk seçimini değiştirip yeni çizgi çiz; geri alma yalnız son
   çizgiyi kaldırmalı. Çizgi sürerken araç değiştir, **Gizle** veya yakalamayı kaybettir; taslak kalmamalı.
   Kalem silgi ucuyla ve uzak kalem silgisiyle mevcut çizgiyi sil; kalemden üretilen fare olayı ikinci çizgi
   oluşturmamalı. **Gez** modunda tıklamalar alttaki uygulamaya geçmeli.
