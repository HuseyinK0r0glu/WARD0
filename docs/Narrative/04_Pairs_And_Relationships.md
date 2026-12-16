# WARD 0 — 5 Çift, İlişki Matrisi ve Maden Notu Kancaları

Bu doküman, WARD 0 kadrosundaki 10 madencinin 5 çiftlik yapısını, maden içindeki görev yerlerini, diyalog sapma katsayılarını (`warnBias` / `defendBias`), sabit mesleki tanı tuzaklarını ve maden inişlerinde bulunacak hikâye/kanıt notu kancalarını özetler.

---

## Özet Matris

| Çift | Karakter (`id`) | Rol | Görev Yeri (Maden) | İlişki Tipi & Sapma | Sabit Anomali (Sağlıklı Tuzak) | Mesleki Mazeret | Maden Notu Kancası |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Pair 1** | Rauf Demir (`rauf_demir`) | Foreman | Shaft Head (Ana Kuyu Girişi) | `Hostile_Distrust` (`warnBias: +0.15`) | `XRay` | Eski silikozis (maden tozu) | Rauf'un imzalayıp sakladığı ilk gaz sızıntısı raporu |
| **Pair 1** | Leyla Karaca (`leyla_karaca`) | Medical / Security | Shaft Head (Kontrol Koridoru) | `Hostile_Distrust` (`warnBias: +0.15`) | `ECG` | Uyarıcı kullanımı & uykusuzluk | Leyla'nın rapor kenarına düştüğü ihbar notu |
| **Pair 2** | Ece Yilmaz (`ece_yilmaz`) | Geology | Blasting Vein (Patlatma Galerisi) | `Personal_Hatred` (`warnBias: +0.15`) | `UV` | Numune kimyasalı cilt tahrişi | Jeoloji panosunda Ece'nin öfkeli notu / kişisel ihanet izi |
| **Pair 2** | Mert Aslan (`mert_aslan`) | Blasting | Blasting Vein (Patlatma Galerisi) | `Personal_Hatred` (`warnBias: +0.15`) | `XRay`, `Blood` *(2'li tuzak)* | Patlama tozu + CO maruziyeti | Ece'nin uyarısına rağmen patlatma emri kaydı |
| **Pair 3** | Hakan Sonmez (`hakan_sonmez`) | Elevators | Breaker Hall & Elevator Shaft | `Close_Allies` (`defendBias: +0.15`) | `Thermal` | Soğuk kuyu cereyanı / düşük yüzey ısısı | Sigorta dolabında karşılıklı kollama/şakalaşma notu |
| **Pair 3** | Nisan Korkmaz (`nisan_korkmaz`) | Electrical | Breaker Hall | `Close_Allies` (`defendBias: +0.15`) | `ECG`, `UV` *(2'li tuzak)* | Pano elektrik şoku (çarpıntı + hafif ark yanığı) | Nisan'ın pano arızası ve Hakan'a bıraktığı not |
| **Pair 4** | Samuel Okoye (`samuel_okoye`) | Pumps | Pump Chamber (Su Basmış Pompa Odası) | `Crisis_Bond` (`defendBias: +0.10`) | `Thermal` | Buz gibi pompa suyu / hipotermi başlangıcı | Pompa odasında Samuel'in soğuk suda kaldığını doğrulayan ıslak not |
| **Pair 4** | Mei Chen (`mei_chen`) | Rail & Lamps | Pump Chamber & Rail Line | `Crisis_Bond` (`defendBias: +0.10`) | `UV` | Ray yağı, pas ve tel çizikleri | Samuel'in lambasını Mei'ye verdiğine dair teşekkür/kayıt notu |
| **Pair 5** | Ibrahim Kaya (`ibrahim_kaya`) | Materials | Materials Depot (Malzeme Deposu) | `Shared_Paranoia` (`defendBias: +0.10`) | `Blood`, `UV` *(2'li tuzak)* | Sızan soğutucu / solvent teması | Defolu gaz filtresi irsaliyesi |
| **Pair 5** | Amina Diallo (`amina_diallo`) | Headcount | Materials Depot & Headcount Post | `Shared_Paranoia` (`defendBias: +0.10`) | `ECG` | Klostrofobi / panik atak | "3 isim vardiya listesinden silindi" notu |

---

## Çift Bazlı Tasarım Notları

### Pair 1 (`pair_01`): Rauf Demir & Leyla Karaca — `Hostile_Distrust` (`warnBias: +0.15`)
* **Çatışma:** Rauf sahadaki ilk gaz sızıntısı raporunu imzalayıp sümen altı etmiş; güvenlik ve tıbbi kayıtlardan sorumlu Leyla ise raporun kenarına ihbar notu düşmüştür. İkisi de birbirine güvenmez ve birbirini ihbar etmeye meyillidir.
* **Oynanış Etkisi:** Rauf veya Leyla partneri hakkında `forward_warn` verdiğinde oyuncu bunun gerçek bir enfeksiyon uyarısı mı yoksa aralarındaki husumetten kaynaklı `+0.15` sapma mı olduğunu maden notlarıyla tartmalıdır.
* **Tuzak Koruması:** Rauf'un `XRay` anomalisi tek başına enfeksiyon demek değildir (silikozis); Leyla'nın `ECG` anomalisi ise tek başına uyarıcı/uykusuzluk kaynaklıdır.

### Pair 2 (`pair_02`): Ece Yilmaz & Mert Aslan — `Personal_Hatred` (`warnBias: +0.15`)
* **Çatışma:** Patlatma galerisindeki kişisel ihanet ve Mert'in Ece'nin jeolojik güvenlik uyarısını yok sayarak patlatma emri vermesi ikili arasında açık düşmanlık yaratmıştır.
* **Oynanış Etkisi:** Mert'in `["XRay", "Blood"]` 2'li tuzağı, özellikle Vardiya 3'teki `Syndrome_Hematologic` (`XRay + Blood + Thermal`) kuralıyla doğrudan çarpışır. `XRay + Blood` pozitif göründüğünde oyuncu acele edip Mert'i yakmamalı, `Thermal` doğrulamasını aramalıdır.
* **Ece'nin Tuzağı:** Ece'de tek başına `UV` pozitif çıkabilir (numune kimyasalı); kesin enfeksiyon için `Thermal` veya `XRay` ile birleşmesi gerekir.

### Pair 3 (`pair_03`): Hakan Sonmez & Nisan Korkmaz — `Close_Allies` (`defendBias: +0.15`)
* **Çatışma / Bağ:** Asansör ve elektrik panosu ekibi olarak birbirini kollayan yakın çalışma arkadaşlarıdır. Sigorta dolabındaki not bu yakınlığı gösterir.
* **Oynanış Etkisi:** Birbirini koruma eğilimleri (`defendBias: +0.15`) yüksektir; biri enfekte olsa bile diğeri onu savunabilir. Nisan'ın `["ECG", "UV"]` 2'li tuzağı, Tip 1 (`Thermal + UV`) ve Tip 2 (`XRay + UV`) sendromlarına çok yaklaşsa da üçüncü/belirleyici cihaz (`Thermal` veya `XRay`) olmadan kesin enfeksiyon kanıtı oluşturmaz.

### Pair 4 (`pair_04`): Samuel Okoye & Mei Chen — `Crisis_Bond` (`defendBias: +0.10`)
* **Çatışma / Bağ:** Su basmış pompa odasında yaşanan krizde Samuel'in lambasını Mei'ye vermesi ikisi arasında güçlü bir kriz dayanışması oluşturmuştur.
* **Oynanış Etkisi:** İkisi de birbirini savunmaya hafifçe meyillidir (`defendBias: +0.10`). Madendeki ıslak pompa günlüğü Samuel'in düşük ısısını (`Thermal`), lamba teslim notu ise Mei'nin ray/tel çiziklerini (`UV`) bağlama oturtur.

### Pair 5 (`pair_05`): Ibrahim Kaya & Amina Diallo — `Shared_Paranoia` (`defendBias: +0.10`)
* **Çatışma / Bağ:** Malzeme deposunda defolu gaz filtrelerinin teslim edildiğini fark eden İbrahim ile vardiya listesinden 3 ismin silindiğini tespit eden Amina, yönetimin tesisi bilerek karantinada bıraktığına dair ortak bir paranoyayı paylaşır.
* **Oynanış Etkisi:** İbrahim'in `["Blood", "UV"]` 2'li tuzağı, solvent/soğutucu temasına dayanır ve hiçbir sendromun kesin tanı kuralıyla çakışmaz (Tip 1 için `Thermal`, Tip 2 için `XRay`, Tip 3 için `XRay + Thermal` gerekir). Amina'nın `ECG` tuzağı ise klostrofobi ve panik ataktan gelir.
