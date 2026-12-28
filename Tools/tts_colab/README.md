# WARD 0 — Chatterbox TTS Colab Voice-Over Runbook (L4 GPU → Unity)

Generates and installs all **101 analog-processed `.wav` voice-over files** (`90` miner intercom dialogue lines + `11` Dispatch VHF radio / Trial 074 ending broadcasts) into `Game/Assets/_Project/Resources/NarrativeAudio/` with zero C# or Unity wiring changes.

---

## 5-Step Colab → Unity Workflow

### Step 1 — Open Notebook on Google Colab Pro (L4 GPU)
1. Upload `tools/tts_colab/ward0_chatterbox_colab.ipynb` to [Google Colab](https://colab.research.google.com/).
2. Select **Runtime → Change runtime type → Hardware accelerator: `L4 GPU`** (24 GB VRAM; A100/T4 also work).
3. Run **Cell 1** to mount Google Drive (`/content/drive/MyDrive/WARD0_TTS_Work/`) and install `chatterbox-tts`, `edge-tts`, and `faster-whisper` safely on Colab's CUDA PyTorch stack.

### Step 2 — Upload Manifest & Audition the 11 Reference Voices
1. Run **Cell 2** and upload `tools/tts_colab/ward0_tts_manifest.json` when prompted (saved to Google Drive so reconnects resume automatically).
2. Run **Cell 3** to synthesize (or load custom overrides from `WARD0_TTS_Work/custom_refs/<speaker_id>.wav`) all **11 distinct speaker prompts** and listen to the inline players before batch synthesis.

### Step 3 — Run 6-Clip Smoke Test, Then Full 101-Clip Batch
1. Run **Cell 4** (loads `ChatterboxTTS` + `faster-whisper` `base.en` QA gate + studio analog DSP chains) and **Cell 5** (audition 6 representative radio, intercom, protest, scream, and Trial 074 ending clips in ~30 seconds).
2. Run **Cell 6** to synthesize all **101 clips** with automatic Best-of-3 Whisper QA selection and review the bottom-scoring takes inline.
3. *(Optional)* Use **Cell 7** (`REROLL_IDS`) to tweak `exaggeration`, `cfg_weight`, or `EXTRA_SEED_OFFSET` on any single line without regenerating the batch.

### Step 4 — Export & Download `ward0_narrative_audio.zip`
Run **Cell 8** to validate all `101/101` WAV headers (`22,050 Hz`, `Mono`, `16-bit PCM`, non-clipping) and download `ward0_narrative_audio.zip`.

### Step 5 — Install & Verify Locally in 1 Command
From the `WARD0` repo root, run:

```bash
python tools/tts_colab/install_narrative_audio.py path/to/ward0_narrative_audio.zip
```

The installer extracts `Dialogue/...` and `Radio/...` directly into `Game/Assets/_Project/Resources/NarrativeAudio/` (preserving `.gitkeep`, `README.md`, and `.meta` files), cross-checks every path against `NarrativeSubtitlePlayer.NormalizeResourceKey`, verifies all 101 PCM headers and peak ceilings, and prints `STATUS: PASS (101/101)`. On next Unity open, `NarrativeSubtitlePlayer` and `EndingSequenceController` automatically play all 101 clips and sync subtitle durations (`leadIn + clip.length + 0.40s`).
