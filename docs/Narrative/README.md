# WARD 0 — Narrative & Data Architecture

Bu klasör, **WARD 0** (Unity 6 URP, 1. şahıs psikolojik karantina korku oyunu) için tüm deterministik tanı kurallarını, 3 vardiyalı run akışını, 10 madenci / 5 çift karakter profillerini, asimetrik diyalog olasılık parametrelerini, telsiz anonsu ve maden notu şablonlarını içerir.

> **Estetik Çerçeve:** Analog-endüstriyel karantina korkusu (*Alien: Isolation*, *RE7*, *Signalis*). Soğuk floresan, mekanik şalterler, parazitli interkom hatları ve bürokratik örtbas gerilimi. Zombi klişesi, abartılı kan sıçraması veya neon görsel dili kullanılmaz.
>
> **İçerik Durumu (Tamamlandı):** 10 karakter profilinin tamamı (`dossier`, `voiceDirection` ve `Burn_Scream` dahil 8'er slot = **80 İngilizce replik**), `WrongfulBurn` ve `Trial 074` finali dahil **10 Dispatch telsiz yayını** (Pause `NOTES` özetleriyle) ve İniş 1–2'ye bölünmüş **10 maden notu** kesinleştirilmiş İngilizce metinleriyle doldurulmuştur; TTS ses üretim hattı ve C# runtime entegrasyonu için hazırdır.

---

## Dosya Haritası

### Dokümantasyon ve Veri Şablonları (`docs/Narrative/`)
| Dosya | Tür | İçerik |
| :--- | :--- | :--- |
| [README.md](README.md) | Doküman | Genel indeks, veri standartları ve C# entegrasyon rehberi |
| [01_Shift_And_Quota_Flow.md](01_Shift_And_Quota_Flow.md) | Tasarım | 3–3–4 vardiya akışı, test kotası, kalıcı akıl sağlığı ve deterministik seed kuralları |
| [02_Symptom_Matrix.json](02_Symptom_Matrix.json) | Veri (JSON) | 5 test cihazı, 3 deterministik enfeksiyon sendromu, kesin tanı kuralları ve 10 sabit mesleki anomali |
| [03_Dialogue_Probability_Rules.json](03_Dialogue_Probability_Rules.json) | Veri (JSON) | 7 diyalog slotu, Intro / Forward olasılık tabloları ve ilişki sapma (`warnBias` / `defendBias`) sınırları |
| [04_Pairs_And_Relationships.md](04_Pairs_And_Relationships.md) | Tasarım | 5 çiftin görev yerleri, ilişki dinamikleri, mesleki tuzakları ve maden notu kancaları |
| [05_Radio_Broadcasts_Template.json](05_Radio_Broadcasts_Template.json) | Veri (JSON) | Vardiya başı/arası 5 temel telsiz anonsu ve `SHIFT LOG` özet kuralları şablonu |
| [06_Mine_Notes_Template.json](06_Mine_Notes_Template.json) | Veri (JSON) | İniş 1 ve İniş 2 boyunca madende bulunacak 10 notun şablonu |
| `Characters/01_*.json` – `10_*.json` | Veri (JSON) | 10 madencinin ayrı profil, tuzak, ilişki sapması ve 7 diyalog slotu yer tutucu dosyaları |

### Ses Üretim ve Unity Ses Klasör İskeleti
| Yol | Amaç |
| :--- | :--- |
| `Tools/AudioPipeline/README.md` | İleride kurulacak TTS + Python bandpass/interkom filtre hattı kılavuzu |
| `Assets/Resources/NarrativeAudio/README.md` | Unity tarafı `.wav` ses dosyası isimlendirme ve yükleme standardı |
| `Assets/Resources/NarrativeAudio/Dialogue/` | Karakter replikleri (`{charId}_{slotName}.wav`) |
| `Assets/Resources/NarrativeAudio/Radio/` | Telsiz anonsları (`radio_s{shift}_{index}.wav`) |

---

## JSON Veri Standartları

1. **Dil Ayrımı:** Tüm JSON anahtarları İngilizce ve `camelCase` formatındadır. Oyun içi metin yer tutucuları (`text`, `titlePlaceholder`, `bodyPlaceholder`, `transcriptPlaceholder`, `shiftLogSummary`) İngilizce tutulmuştur; tasarım açıklamaları Markdown dosyalarında Türkçe olarak yer alır.
2. **Unity `JsonUtility` Uyumluluğu:** JSON dosyaları rastgele key'li sözlükler (`Dictionary<string, T>`) yerine doğrudan serileştirilebilir diziler (`List<T>` / `T[]`) kullanır. Böylece ek paket gerekmeden `UnityEngine.JsonUtility` ile de, istenirse `Newtonsoft.Json` ile de parse edilebilir.
3. **Sürüm Alanı:** Her JSON kökü `"schemaVersion": "1.0"` taşır.

---

## İleride Unity C# Entegrasyon Rehberi

Aşağıdaki yapı, ileride C# implementasyonuna geçildiğinde bu JSON şablonlarının mevcut oyun sistemlerine nasıl bağlanacağını özetler:

### 1. Veri Konumu (Runtime Yükleme)
* Geliştirme aşamasında kaynak dosyalar `docs/Narrative/` altında tutulur.
* Unity runtime'da okuma aşamasına geçildiğinde JSON dosyaları `Assets/Resources/NarrativeData/` (veya `Addressables` grubu) altına kopyalanır/taşınır ve `TextAsset` olarak yüklenir.

### 2. `CharacterCatalog` (Karakter ve Semptom Yükleyici)
* `Characters/*.json` dosyalarını `CharacterProfileData` DTO sınıfına deserialize eder.
* `02_Symptom_Matrix.json` dosyasını `SymptomMatrixData` içine yükler.
* Her run başında, `ShiftManager` tarafından sağlanan `seed` ile:
  * Enfekte seçilen madencilere `syndromes` listesinden deterministik olarak bir sendrom atar.
  * Bir karakterin gerçek test sonuçlarını şu kural ile hesaplar:
    * **Sağlıklı:** `result = fixedFalsePositives`
    * **Enfekte:** `result = fixedFalsePositives ∪ assignedSyndrome.positiveDevices`

### 3. `ShiftManager` (3–3–4 Vardiya, Kota ve Diyalog Seçimi)
* Run başlangıcında `System.Random(runSeed)` örneği oluşturur.
* 10 karakteri karıştırırken en az 3–4 çiftin üyelerini farklı vardiyalara (`Shift 1 [3]`, `Shift 2 [3]`, `Shift 3 [4]`) dağıtır.
* Vardiya bazlı cihaz test kotasını uygular (`3`, `3`, `2`) ve `Permanent Baseline` (`-22` / sağlıklı yakma) cezasını vardiyalar arasında sıfırlamadan taşır.
* `03_Dialogue_Probability_Rules.json` parametrelerini kullanarak her madenci için:
  * **Intro slotu:** `intro_healthy` veya `intro_infected` seçimini deterministik olarak yapar.
  * **Partner ilişkisi slotu:** Partner henüz gelmediyse `forward_defend` / `forward_warn` (konuşanın durumuna göre temel olasılık + `warnBias` / `defendBias`, `[0.05, 0.95]` clamp); partner daha önce geldiyse karara göre `backward_partner_cleared` veya `backward_partner_incinerated` slotunu seçer.
* Seçilen slotun `audioId` değeriyle `Resources.Load<AudioClip>("NarrativeAudio/Dialogue/" + audioId)` çağrısı yapılır.

### 4. `CheckpointRadio` ve `ShiftLog`
* `05_Radio_Broadcasts_Template.json` dosyasını yükler.
* `shift` ve `triggerPhase` eşleştiğinde `Resources.Load<AudioClip>("NarrativeAudio/Radio/" + audioId)` ile anonsu oynatır.
* Anons tamamlandığında `shiftLogSummary` metnini oyuncunun `SHIFT LOG` panosuna kalıcı kural maddesi olarak ekler.

### 5. Maden Notları (`MineNoteSpawner` / `DescentManager`)
* `06_Mine_Notes_Template.json` dosyasını yükler.
* İniş 1 (`descentIndex == 1`) ve İniş 2 (`descentIndex == 2`) sahnelerindeki ilgili `mineLocation` noktalarına not etkileşim nesnelerini yerleştirir.
* Oyuncu notu okuduğunda ilgili karakterin mesleki mazereti veya çiftin ilişkisel sapması hakkında kanıt günlüğüne işlenir.
