# Gerçek ikinci ekran

**Yeni ekran**, yansıtma değil. Windows’un tanıdığı ayrı bir sanal çıkışı aktarır. Amyuni USB Mobile Monitor v2 **önceden kuruluysa**, EkranKalem’de **Sanal ekranı aç** ve **Yayını aç**, ardından tablette **Bağlan**. Windows Ekran Ayarları’nda **Genişlet** seçili olsun; pencereleri yeni ekrana taşı. **Yayını kapat** yalnız görüntüyü keser. **Sanal ekranı kapat** çıkışı ayırır; Windows o ekrandaki pencereleri yeniden yerleştirebilir.

## Denenen sürücü

- Kaynak: [Amyuni Technologies USBMMIDD v2](https://www.amyuni.com/downloads/usbmmidd_v2.zip), sürücü 2.0.0.1. Kendi lisansıyla dağıtılır; EkranKalem bu sürücüyü paketlemez veya kurmaz. Ayrı ekranı denemek için üreticinin kurulum kılavuzunu izle. **Yansıt** için sürücü gerekmez.
- Denenen arşivin SHA-256 özeti: `629B51E9944762BAE73948171C65D09A79595CF4C771A82EBC003FBBA5B24F51`. INF ve x64 sürücü için Windows sürücü imzası `signtool verify /kp /c` ile doğrulandı. Windows bir sürücüyü güvenilir bulmazsa sürücü imza ilkesini değiştirme.
- Windows’un testte sunduğu mod **2560 × 1600 / 60 Hz**. EkranKalem 120 fps seçeneğini yalnız etkin kaynak en az 120 Hz olduğunda açar; Amyuni bu testte 120 Hz sunmadı.

## Geri alma

Çıkışı kullanmamak için yayını durdurup **Sanal ekranı kapat** de; sürücüyü kaldırman gerekmez. Sürücüyü tamamen kaldırmak istiyorsan üreticinin kaldırma adımlarını izle. Uygulama kaldırılırken sürücüye dokunulmaz.
