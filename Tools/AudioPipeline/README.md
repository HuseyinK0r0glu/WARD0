# WARD 0 — Audio Pipeline (Yer Tutucu)

Bu klasör, ileride WARD 0 diyalog ve telsiz seslerinin toplu üretimi ve analog-endüstriyel ses işleme hattı (TTS + Python post-processing) için ayrılmıştır.

> **Not:** Bu aşamada çalışan bir script veya üretilmiş ses dosyası içermez; yalnızca gelecekteki üretim hattının dizin ve akış standardını tanımlar.

---

## Planlanan Üretim Akışı

1. **Kaynak Okuma:**
   * Karakter replikleri: `docs/Narrative/Characters/*.json` içindeki `dialogueSlots[].text` ve `dialogueSlots[].audioId` alanları.
   * Telsiz anonsları: `docs/Narrative/05_Radio_Broadcasts_Template.json` içindeki `broadcasts[].transcriptPlaceholder` ve `broadcasts[].audioId` alanları.
2. **Ham Ses Üretimi (TTS / Seslendirme):**
   * Her karakter için tutarlı bir ses profili atanır.
   * Çıktılar geçici ham `.wav` (mono, 44.1 kHz / 48 kHz, 16-bit PCM) olarak alınır.
3. **Python Analog-Endüstriyel Post-Processing (İleride):**
   * **Kontrol Noktası İnterkom Filtresi (`Dialogue/`):**
     * Bandpass filtre (ör. `300 Hz – 3400 Hz`), hafif saturasyon/kompresyon, çok düşük seviye hat uğultusu ve hafif oda/cam yansıması.
   * **Tesis Telsiz Filtresi (`Radio/`):**
     * Daha dar bandpass (ör. `400 Hz – 2800 Hz`), belirgin telsiz squelch (başlangıç/bitiş klik sesi) ve analog statik tabanı.
   * **Ses Düzeyi Normalizasyonu:** Tüm klipler tutarlı LUFS / peak tavanına çekilir.
4. **Dışa Aktarım Hedefi:**
   * İşlenmiş `.wav` dosyaları doğrudan `Assets/Resources/NarrativeAudio/Dialogue/` ve `Assets/Resources/NarrativeAudio/Radio/` altına kopyalanır.
