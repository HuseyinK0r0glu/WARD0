# WARD 0 — Local Gemini 3.8 Flash TTS Pipeline (`Tools/tts_gemini/`)

Local command-line voice-over pipeline powered by Google's **`gemini-3.8-flash-tts`** (`v1beta`) + studio analog VHF radio / quarantine-booth intercom DSP, writing all **101 drop-in `.wav` files** (`22,050 Hz`, `Mono`, `16-bit PCM`) directly into `Game/Assets/_Project/Resources/NarrativeAudio/`.

---

## Quick Runbook (5 Steps)

### 1. Install Dependencies & Set `GEMINI_API_KEY`
```powershell
pip install -r Tools/tts_gemini/requirements.txt
$env:GEMINI_API_KEY = "YOUR_API_KEY_HERE"   # Or place GEMINI_API_KEY=... in an untracked .env file
```

### 2. Resolve & Review the 11-Speaker Extended Voice Cast (0 TTS Spend)
```powershell
python Tools/tts_gemini/generate_ward0_gemini_tts.py --resolve-voices
```
- Queries `client.voices.list(type_=["prebuilt"], page_size=200)` on `v1beta`.
- Locks **`Cruz`** (`dispatch`), **`Neno`** (`rauf_demir`), and **`Nyla`** (`leyla_karaca`).
- Auto-selects **8 distinct non-cliche Extended Voice Library voices** (strictly excluding the 30 default Gemini 2.5 studio voices) scored by gender, regional accent (Nigerian, East Asian, West African, US/UK/European), pitch, and character timbre.
- Writes `Tools/tts_gemini/voice_cast_resolved.json` so you can inspect or swap any `voice_id` before batch generation.

### 3. Run the 6-Clip Smoke Test (~15 Seconds)
```powershell
python Tools/tts_gemini/generate_ward0_gemini_tts.py --smoke
```
Synthesizes and applies analog DSP to 6 representative clips (`radio_s1_advisory`, `radio_ending_trial_074_part2`, `rauf_demir/Intro_Healthy`, `leyla_karaca/Intro_Infected`, `rauf_demir/Burn_Protest`, `rauf_demir/Burn_Scream`) directly into `Game/Assets/_Project/Resources/NarrativeAudio/` for instant audition.

### 4. Generate All 101 Clips (Resumable) & Re-Roll Any Individual Take
```powershell
# Full 101-clip batch (skips clips already cached in git-ignored Tools/tts_gemini/cache_raw/)
python Tools/tts_gemini/generate_ward0_gemini_tts.py --all

# Re-roll specific clip(s) with an optional extra acting note
python Tools/tts_gemini/generate_ward0_gemini_tts.py --only "02_leyla_karaca/Burn_Scream,radio/radio_ending_trial_074_part2" --style-extra "Even more breathless and desperate"

# Re-run analog DSP locally across all cached clips with ZERO API calls
python Tools/tts_gemini/generate_ward0_gemini_tts.py --reapply-dsp
```

### 5. Verify 101/101 Unity Readiness
```powershell
python Tools/tts_gemini/generate_ward0_gemini_tts.py --verify
```
Confirms all `101/101` WAVs match `NarrativeSubtitlePlayer.NormalizeResourceKey` and `EndingSequenceController` paths, `22,050 Hz` Mono `16-bit PCM` format, `duration > 0.40s`, `peak <= 0.99`, and zero trailing DC/garbage. On next Unity open, `NarrativeSubtitlePlayer` loads and plays every line automatically.
