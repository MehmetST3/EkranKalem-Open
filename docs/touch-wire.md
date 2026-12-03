# Dokunmatik tel biçimi · v1

Yetkilendirilmiş `/touch` WebSocket'i, her ikili mesajda tek bir tam dokunma anlık görüntüsü taşır. Bu biçim kalemden ve video akışından ayrıdır. İstemci yalnızca etkin parmakları sıralar; çıkmış parmak bir sonraki anlık görüntüde bulunmaz.

| Bayt | Anlamı |
|---|---|
| 0 | Sürüm: `01` |
| 1 | Etkin temas sayısı: `00`, `01` veya `02` |
| 2 + 5 × sıra | Kimlik: `01`–`20` (1–32), aynı mesajda benzersiz |
| 3–4 + 5 × sıra | X: 0–65535 normalize koordinat, big-endian unsigned 16-bit |
| 5–6 + 5 × sıra | Y: 0–65535 normalize koordinat, big-endian unsigned 16-bit |

Geçerli uzunluk tam olarak `2 + 5 × temas sayısı` bayttır (en çok 12 bayt). `01 00` tüm temasların normal bırakılmasıdır. **Yalnızca** iki baytlık `01 ff` tüm temasların iptalidir; sonuna bayt eklenirse geçersizdir. Sürüm, uzunluk, kimlik aralığı veya benzersizliği bozuk mesajlar reddedilir. Koordinatlar monitörün genişlik/yüksekliğine göre normalize edilmiştir; telde piksel veya little-endian sayı yoktur.

`protocol/touch-v1.tsv`, iki tarafta da kullanılan geçerli ve bozuk paketleri içerir. Sütunlar `kind`, `name`, `hex`, `count`, `canceled`, `contacts`. Temaslar `id:xxxx:yyyy` biçiminde noktalı virgülle ayrılır; temas yoksa `-` kullanılır. `dotnet run --project tests/TouchSmoke -- --wire-only`, C# kodlayıcı ve çözücüyü pencere açmadan sınar. Android `TouchWireSmoke`, aynı dosyayı test APK'sından okur ve Android kodlayıcısıyla çözücüsünü denetler. Ağ ve yerel dokunma ayrı cihaz testlerinin kapsamındadır.

## Kalem düğmesi

`/pen` eski 8 baytlık düzeni ve 4 baytlık ekran ölçüsü selamını korur. Sunucu WebSocket yükseltmesinde `X-EkranKalem-Pen-Eraser: 1` döndürürse, istemci evre baytının en üst bitini (`0x80`) silgi için kullanabilir. Bu başlık yoksa bit gönderilmez, böylece eski PC kalem bağlantısını korur. Kalem ucunu indirmeden önce düğmeye basılı tut; silgi seçimi o çizgi bitene kadar sabit kalır. EkranKalem'in Windows çizim katmanı silgiye geçer. İşletim sistemi sentetik silgi bayraklarını iletmeyebilir; üçüncü taraf çizim uygulamalarında silgi garantisi yoktur.
