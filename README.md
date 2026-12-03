# EkranKalem

![Mavi kalem çizgisiyle birbirine bağlanan Windows ekranı ve tablet; tablette dondurulmuş bir grafiğin üzerine çiziliyor.](design/readme-cover.svg)

**Windows ekranını Galaxy Tab’a taşı. Videoyu durdur, S Pen’le üstüne yaz, sonra derse dön.** Görüntü, ses ve kalem aynı yerel ağda kalır; bulut hesabı gerekmez.

[Windows’u indir](https://github.com/MehmetST3/EkranKalem-Open/releases/tag/v0.6.0) · [Android’i derle](docs/kurulum.md#kaynak-koddan-derle) · [Kurulum rehberi](docs/kurulum.md) · [Tablet uyumu](docs/samsung-compatibility.md)

## Ne yapabilirsin?

| Mod | Ne işe yarar? |
| --- | --- |
| **Yansıt** | Windows’taki seçili ekranı tablette göster. İstersen dokunmatiği ve PC sesini de aç. |
| **Yeni ekran** | Uyumlu bir sanal ekran sürücüsüyle Windows masaüstünü genişlet. Pencereleri tablete taşı. |
| **Kalem yüzeyi** | Görüntü göndermeden S Pen konumunu ve basıncı Windows Ink’e aktar. |
| **Not defteri** | PC kapalıyken de çiz, sil ve geri al. Notlar tablette kalır; PNG olarak çıkarabilirsin. |

## İlk deneme: durdur → yaz → devam et

![Galaxy Tab S11 demosu: canlı test görüntüsünü dondur, üzerine yaz ve canlı yayına dön.](design/readme-demo.gif)

*Gerçek Tab S11 ekran görüntüleri. Gösterilen yayın, yapay bir test deseni.*

1. PC’de **Yansıt → 60 fps → Yayını aç**. Tablette ilk eşleştirme kodunu girip **Bağlan**.
2. Tablette **Kareyi dondur**. S Pen’le yaz; istersen **Kareyi kaydet** ile çizimli PNG’yi Galeri’ye at.
3. **Canlıya dön**. Windows ekranının üstüne yazmak için PC’de **Ekrana yaz**: düz çizgi, dört kalınlık, sekiz renk ve tek adımda geri alma var.

## Deneysel önizleme

- **Doğrulanan cihaz:** Galaxy Tab S11 Wi‑Fi. Android 11+ gerekir; her Galaxy Tab’da kalem veya 120 Hz desteği yok.
- **Windows:** Windows 11 x64, NVIDIA NVENC, gerekli .NET 10 çalışma zamanları ve `gfxcapture` destekli FFmpeg. Yeni ekran sürücüsü pakete dahil değil.
- **Hız:** 120 fps bir yayın hedefi ve yalnız etkin Windows çıkışı en az 120 Hz bildirirse seçilebilir. Test edilen Amyuni genişletmesi **2560 × 1600 / 60 Hz**. 120 Hz panel sunumu ve uçtan uca gecikme garantisi yok.
- **Dağıtım:** Windows Setup kod imzasız. Android’in bu ilk açık önizlemesi kaynak koddan derlenir; geliştirme APK’sı public’e taşınmadı.

## Kaynak ve katkı

Windows: C# / WPF + FFmpeg/NVENC. Android: Kotlin + MediaCodec. Yerel TLS eşleştirmesinden sonra kalem, dokunmatik ve ses ayrı kanallarda; giriş izinleri PC’de seçilir.

[Kaynak derleme](docs/kurulum.md#kaynak-koddan-derle) · [Test sonuçları](docs/verification.md) · [Yol haritası](docs/plan.md) · [Lisans: MIT](LICENSE)

Bir cihazda denediysen tablet modelini, Android sürümünü ve **Yansıt** mı **Yeni ekran** mı kullandığını bir [issue](https://github.com/MehmetST3/EkranKalem-Open/issues) ile yaz. Eşleştirme kodunu paylaşma.

**English:** EkranKalem turns a Galaxy Tab into a local Windows display and pressure-sensitive pen surface. This experimental preview was tested on a Tab S11. See [setup and source builds](docs/kurulum.md) and the [Windows preview downloads](https://github.com/MehmetST3/EkranKalem-Open/releases).
