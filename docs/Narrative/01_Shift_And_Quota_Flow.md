# WARD 0 — Vardiya Akışı, Test Kotası ve Seed Kuralları

Bu doküman, tek bir WARD 0 run'ının makro akışını, cihaz test kotası ekonomisini, kalıcı akıl sağlığı taşınmasını ve deterministik dağıtım kurallarını tanımlar.

---

## 1. Run Yapısı (3–3–4 Modeli)

Tek bir run toplam **3 vardiya**, **10 madenci** (tüm kadro tek run'da görülür) ve **2 maden inişinden** oluşur.

| Aşama | Madenci Sayısı | Test Kotası (Cihaz / Madenci) | Takip Eden Aşama | Amaç ve Gerilim Kaynağı |
| :--- | :---: | :---: | :--- | :--- |
| **Vardiya 1** | 3 | **3 / 5** cihaz | **Maden İnişi 1** (3 onarım + ilk notlar) | Temel tanı mantığı (`Thermal + UV`), silikozis uyarısı ve ilk ilişki kanıtları. |
| **Vardiya 2** | 3 | **3 / 5** cihaz | **Maden İnişi 2** (3 onarım + kalan notlar & örtbas belgeleri) | İkinci sendrom kuralı (`XRay + UV`), partner çapraz sorguları ve tesis örtbası. |
| **Vardiya 3 (Final)** | 4 | **2 / 5** cihaz *(güç düşüşü)* | **Run Sonu** *(3. iniş yok)* | Tesis güç kesintisi altında 3'lü hematolojik kural (`XRay + Blood + Thermal`) ve eksik testle karar baskısı. |

### Akış Şeması
1. **Vardiya 1 Başlangıcı:** Telsiz uyarıları → 3 madenci muayenesi (kişi başı en fazla 3 cihaz) → Kararlar (`CLEAR` / `INCINERATE`).
2. **Maden İnişi 1:** Asansörle iniş → 3 tesis onarımı + ilk ilişki / mesleki anomali notlarının toplanması → Kontrol noktasına dönüş.
3. **Vardiya 2 Başlangıcı:** Yeni sendrom telsiz anonsu → 3 madenci muayenesi (kişi başı en fazla 3 cihaz) → Kararlar.
4. **Maden İnişi 2:** Derin sektör onarımları (3 onarım) + kalan ilişki notları ve örtbas belgeleri (defolu filtre irsaliyesi, silinen vardiya isimleri, gizlenen gaz raporu) → Kontrol noktasına dönüş.
5. **Vardiya 3 (Final):** Güç düşüşü anonsu (kota `2 / 5` cihaza iner) + Hematolojik sendrom kuralı → Kalan 4 madencinin muayenesi → 4. karardan sonra run tamamlanır.

---

## 2. Test Kotası Ekonomisi

Kontrol noktasında toplam **5 tanı cihazı** bulunur: `XRay`, `Thermal`, `UV`, `ECG`, `Blood`.

* **Vardiya 1 & 2 (`3 / 5` Kota):** Oyuncu her madenci için en fazla 3 cihaz seçebilir. Doğru cihaz kombinasyonunu seçen bir oyuncu, 3 sendromun kesin kurallarını (`Thermal + UV`, `XRay + UV`, `XRay + Blood + Thermal`) tek madenci üzerinde tam olarak doğrulayabilir; ancak yanlış cihazlarla kota harcanırsa belirsizlik doğar.
* **Vardiya 3 (`2 / 5` Kota):** Tesis jeneratörlerindeki güç düşüşü nedeniyle madenci başına yalnızca **2 cihaz** çalıştırılabilir. Bu aşamada oyuncu tek başına `XRay + Blood + Thermal` üçlüsünü doğrudan test edemez; madende topladığı notlar, önceki partnerlerin ifadeleri, mesleki tuzak bilgisi ve eleme mantığı hayati önem taşır.

---

## 3. Akıl Sağlığı (`Sanity`) Taşınması

* **Kalıcı Taban Kaybı (`Permanent Baseline`):** Sağlıklı bir madenciyi yakmak (`INCINERATE`) oyuncunun akıl sağlığı tabanında kalıcı **`-22`** puan kayba yol açar.
* **Sıfırlanmama Kuralı:** Bu kalıcı kayıp vardiyalar veya maden inişleri arasında sıfırlanmaz; tüm run boyunca taşınır.
* Hatalı infazlar yalnızca o anı değil, özellikle Vardiya 3'teki düşük kota ve yüksek baskı finalini doğrudan zorlaştırır.

---

## 4. Geliş Sırası ve Seed Kuralları

* **Deterministik RNG:** Run başında tek bir tamsayı `runSeed` üretilir ve tüm run boyunca yalnızca bu seed ile başlatılan `System.Random` kullanılır.
* **Kadro Karıştırma:** 10 madencinin tamamı tek bir run'da görünür; geliş sırası seed ile deterministik olarak karıştırılır.
* **Çiftleri Vardiyalara Bölme Kuralı:** Dağıtıcı algoritma, **en az 3–4 çiftte** çiftin iki üyesini (A ve B) farklı vardiyalara yerleştirir.
  * Amaç 1: Partner A Vardiya 1'de geldiğinde partner B için `forward_defend` / `forward_warn` ipucu bırakabilir.
  * Amaç 2: Araya giren maden inişinde oyuncu o çiftin notunu bulur; böylece partner B sonraki vardiyada geldiğinde oyuncu hem önceki ifadeden hem maden notundan çapraz kanıt elde eder.
* **Sendrom Ataması:** Enfekte olarak belirlenen her madenciye 3 sendromdan (`Syndrome_ThermalCollapse`, `Syndrome_RespNeuro`, `Syndrome_Hematologic`) biri seed'e bağlı olarak deterministik biçimde atanır.

---

## 5. Çözülebilirlik İlkesi

* **%100 Deterministik Tanı:** Sistem hiçbir zaman gizli bir rastgelelik (hidden RNG) ile test sonucunu bozmaz veya oyuncuyu çözümsüz bir ikileme sokmaz.
  * Sağlıklı bir madencide yalnızca kendi sabit mesleki anomalisi (`fixedFalsePositives`) pozitif çıkar.
  * Enfekte bir madencide sabit mesleki anomali ile atanan sendromun pozitif cihazlarının birleşimi (`union`) pozitif çıkar.
  * Üç sendromun kesin tanı kuralları sağlıklı 10 madencinin hiçbiriyle çakışmaz.
* **Gerilimin Gerçek Kaynağı:** Korku ve baskı, keyfi şans faktöründen değil;
  1. Sınırlı cihaz test kotasından (`3/5` → `2/5`),
  2. Diyalogların asimetrik güvenilirliğinden (panikleyen sağlıklı madenciler, soğukkanlı enfekteler ve husumet/dayanışma kaynaklı sapmalar),
  3. Sağlıklı birini yakmanın geri döndürülemez `-22` akıl sağlığı maliyetinden doğar.
