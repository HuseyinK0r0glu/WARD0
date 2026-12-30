# WARD 0 — Narrative Audio Drop-In Guide (`Resources/NarrativeAudio/`)

Place voice-over `.wav` files directly inside this Unity `Resources` folder so `NarrativeSubtitlePlayer` loads them automatically at runtime via `Resources.Load<AudioClip>(...)` with zero code changes.

> **Path Resolution (`NarrativeSubtitlePlayer.NormalizeResourceKey`):**
> Every JSON `audioPath` starts with `Resources/NarrativeAudio/...wav`. `NormalizeResourceKey` strips the leading `Resources/` prefix and file extension (`.wav`), then passes the remaining key directly to `Resources.Load<AudioClip>(key)`. When a clip is present, playback drives subtitle timing (`clip.length + 0.40s`); when absent, timed subtitles display cleanly as fallback.

---

## 1. Miner Dialogue (`Dialogue/`) — 90 Clips (10 Characters × 9 Slots)

- **Primary path (exact JSON `audioPath` match):**
  `Game/Assets/_Project/Resources/NarrativeAudio/Dialogue/{charId}/{SlotName}.wav`
  Resolves to `Resources.Load<AudioClip>("NarrativeAudio/Dialogue/{charId}/{SlotName}")`.
- **Fallback path (`fallbackAudioId` if nested folder clip is missing):**
  `Game/Assets/_Project/Resources/NarrativeAudio/Dialogue/{charId}_{slot_id}.wav`
  Resolves to `Resources.Load<AudioClip>("NarrativeAudio/Dialogue/{audioId}")`.

### Character IDs (`{charId}`)
`rauf_demir`, `leyla_karaca`, `ece_yilmaz`, `mert_aslan`, `hakan_sonmez`, `nisan_korkmaz`, `samuel_okoye`, `mei_chen`, `ibrahim_kaya`, `amina_diallo`

### Slot Filenames (`{SlotName}.wav`)
1. `Intro_Healthy.wav`
2. `Intro_Infected.wav`
3. `Forward_Defend.wav`
4. `Forward_Warn.wav`
5. `Backward_PartnerCleared.wav`
6. `Backward_PartnerIncinerated.wav`
7. `Test_Reaction.wav`
8. `Burn_Protest.wav`
9. `Burn_Scream.wav`

**Example:** `Game/Assets/_Project/Resources/NarrativeAudio/Dialogue/rauf_demir/Intro_Healthy.wav`

---

## 2. Dispatch Radio Broadcasts (`Radio/`) — 10 Broadcasts (+ Optional Finale Part 2)

- **Exact path:** `Game/Assets/_Project/Resources/NarrativeAudio/Radio/{broadcastId}.wav`
  Resolves to `Resources.Load<AudioClip>("NarrativeAudio/Radio/{broadcastId}")`.

### Expected Radio Filenames
1. `radio_s1_advisory.wav`
2. `radio_s1_rule_xray_uv.wav`
3. `radio_s1_rule_thermal_uv.wav`
4. `radio_s1_descent_1.wav`
5. `radio_s2_rule_hematologic.wav`
6. `radio_s2_rule_false_positives.wav`
7. `radio_s2_descent_2.wav`
8. `radio_s3_quota_drop.wav`
9. `radio_dynamic_wrongful_burn.wav`
10. `radio_ending_trial_074.wav`
11. `radio_ending_trial_074_part2.wav` *(optional Part 2 line loaded by `EndingSequenceController` after the 3.0s blackout)*

---

## Recommended Audio Format
- Uncompressed PCM `.wav`, **Mono**, 44.1 kHz, 16-bit.
- Process Dialogue with subtle booth-glass intercom bandpass and Radio with analog VHF filtering.
