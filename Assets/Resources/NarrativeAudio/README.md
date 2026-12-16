# WARD 0 — Narrative Audio Assets Standard

Bu klasör, ileride Unity runtime tarafından `Resources.Load<AudioClip>(...)` (veya Addressables'a geçişte ilgili grup) ile yüklenecek `.wav` ses dosyaları için standart dizin yapısıdır.

> **Estetik Not:** Tüm ses kayıtları analog-endüstriyel karantina atmosferine uygun olarak işlenmiş (interkom camı arkasından gelen bastırılmış ses veya parazitli telsiz yayını) olmalıdır.

---

## Klasör ve Dosya İsimlendirme Standardı

### 1. Karakter Diyalogları (`Dialogue/`)
* **Format:** `{charId}_{slotName}.wav`
* **Örnekler:**
  * `rauf_demir_intro_healthy.wav`
  * `rauf_demir_intro_infected.wav`
  * `rauf_demir_forward_defend.wav`
  * `rauf_demir_forward_warn.wav`
  * `rauf_demir_backward_partner_cleared.wav`
  * `rauf_demir_backward_partner_incinerated.wav`
  * `rauf_demir_test_reaction.wav`
* **Kaynak Eşleşmesi:** Dosya adı (uzantısız), `docs/Narrative/Characters/*.json` içindeki `dialogueSlots[].audioId` alanıyla birebir aynıdır.
* **Toplam Slot:** 10 karakter × 7 slot = **70 diyalog klibi**.

### 2. Telsiz Anonsları (`Radio/`)
* **Format:** `radio_s{shift}_{index}.wav`
* **Örnekler:**
  * `radio_s1_01.wav` (`radio_s1_advisory`)
  * `radio_s1_02.wav` (`radio_s1_rule_thermal_uv`)
  * `radio_s1_03.wav` (`radio_s1_rule_silicosis`)
  * `radio_s2_01.wav` (`radio_s2_rule_resp_neuro`)
  * `radio_s3_01.wav` (`radio_s3_rule_hematologic_and_power`)
* **Kaynak Eşleşmesi:** Dosya adı (uzantısız), `docs/Narrative/05_Radio_Broadcasts_Template.json` içindeki `broadcasts[].audioId` alanıyla birebir aynıdır.

---

## Teknik Öneriler (İleride İçe Aktarım)
* **Format:** Uncompressed PCM `.wav`, **Mono**, 44.1 kHz, 16-bit.
* **Unity `.meta` Notu:** Bu klasör yenidir; Unity projeyi bir sonraki açışında klasör ve `.wav` dosyaları için gerekli `.meta` dosyalarını otomatik olarak oluşturacaktır.
