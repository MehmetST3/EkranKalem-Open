# EkranKalem · çalışma ekranı

**Kapsam:** EkranKalem Windows ve Android. Mod: Operate; varyans 4, hareket 5, yoğunluk 7.

- **Renk:** koyu mürekkep `#141A23` zemin, `#202B3A` çalışma yüzeyi, `#40526A` ayırıcı, `#EFF4FB` metin, `#B3C2D6` ikincil metin, `#A9D0FF` eylem ve odak. Videonun renkleri marka paletinden bağımsız.
- **Tipografi:** Windows Segoe UI Variable Display/Sans; Android yerel sans. Kod monospace, boyut ve hız yalnız gerçek veriden.
- **Düzen:** Windows’ta tek sol hiza; yayın kaynağı, seçenekler, yayın eylemi ve çizim görsel olarak ayrılır. Android görüntüsü ayrı bir alana oturur. İnce, yatay kaydırılabilir kontrol şeridi görüntünün üstüne binmez; kalem ve dokunmatik onun altında aynı koordinatlarda kalır. Bağlantıdan çıkma şeridin ilk eylemidir; sistemin geri eylemi de kullanılabilir.
- **İmza:** bir ekranın açık köşesinden içeri giren kalem ucu. Aynı işaret EXE, Windows başlığı ve Android başlatıcıda; başka ek markalama yok.
- **Ses:** Türkçe, ikinci tekil, kısa, sıcak. Durum bir olayı anlatır; düğme fiille başlar. Zorunlu uyumluluk farkları açıkça söylenir.

## Hareket

- Geri bildirim: Android yerel ripple, WPF Fluent odak ve tutarlı basma rengi; durum seçimi önce görünür, haptik yalnız önemli Android eylemlerinde.
- Giriş: bir grup olarak 220 ms opaklık ve 8 px yer değiştirme. Pencere başlığı ve logo sakin.
- Durum: yayın hazır olduğunda çerçeve bir kez yerleşir; minimal kontrol şeridi yalnız opaklıkla belirir. Geçen kareye ve kalem çizgisine animasyon uygulanmaz.
- Canlı durum: yalnız bağlantı kurulurken yerel ilerleme; ağ kopmasında durumu metinle açıkla. Sürekli dekoratif hareket yok.
- İmza anı: **Kareyi dondur** görünümü kenarında açar, video görüntüsü hareket etmez. Azaltılmış hareket ayarı varsa yer değiştirme ve gecikme yok.

## v0.6 çizim şeridi

Var olan 72 DIP dikey şerit ve giriş hareketi korunur. **Düz çizgi** serbest kalemin hemen altındadır. Kalınlıkta dördüncü seçenek, renkte iki sütunlu sekiz renk; seçim çizgisi ve klavye odağı ayrı görünür. Çizgi önizlemesi kalemi/fareyi anında takip eder, ekranın altında kalan içeriği değiştirmez. Kısa ekranda şerit kaydırılır; bağlanma ve sürücü hızına yeni dekoratif hareket yok.
