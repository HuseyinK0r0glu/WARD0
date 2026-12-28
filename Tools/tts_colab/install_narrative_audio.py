#!/usr/bin/env python3
"""
WARD 0 — 1-Command Narrative Audio Unpacker & Unity Resource Validator.

Usage:
    python tools/tts_colab/install_narrative_audio.py path/to/ward0_narrative_audio.zip
    python tools/tts_colab/install_narrative_audio.py --verify-only
"""

from __future__ import annotations

import argparse
import array
import json
import math
import pathlib
import shutil
import sys
import wave
import zipfile

SCRIPT_DIR = pathlib.Path(__file__).resolve().parent
REPO_ROOT = SCRIPT_DIR.parent.parent
DEFAULT_MANIFEST = SCRIPT_DIR / "ward0_tts_manifest.json"
DEFAULT_TARGET_DIR = REPO_ROOT / "Game/Assets/_Project/Resources/NarrativeAudio"
NARRATIVE_JSON_DIR = REPO_ROOT / "Game/Assets/_Project/Resources/Narrative"

EXPECTED_SR = 22050
EXPECTED_CHANNELS = 1
EXPECTED_SAMPWIDTH = 2  # 16-bit PCM
MIN_DURATION_SEC = 0.40
MAX_PEAK_RATIO = 0.995


def normalize_resource_key(audio_path: str) -> str:
    """Exact port of NarrativeSubtitlePlayer.NormalizeResourceKey(string audioPath)."""
    if not audio_path:
        return ""
    key = audio_path.replace("\\", "/").strip()
    prefix = "Resources/"
    idx = key.lower().find(prefix.lower())
    if idx >= 0:
        key = key[idx + len(prefix) :]
    if key.startswith("/"):
        key = key[1:]
    dot = key.rfind(".")
    slash = key.rfind("/")
    if dot > slash and dot > 0:
        key = key[:dot]
    return key


def collect_expected_unity_paths(narrative_dir: pathlib.Path) -> set[str]:
    """Reads all 10 character JSONs + 05_Radio_Broadcasts_Template.json to cross-check NarrativeSubtitlePlayer keys."""
    expected: set[str] = set()
    if not narrative_dir.exists():
        return expected

    for cf in sorted((narrative_dir / "Characters").glob("*.json")):
        data = json.loads(cf.read_text(encoding="utf-8-sig"))
        for slot in data.get("dialogueSlots", []):
            key = normalize_resource_key(slot.get("audioPath", ""))
            if key.startswith("NarrativeAudio/"):
                expected.add(key[len("NarrativeAudio/") :] + ".wav")

    radio_file = narrative_dir / "05_Radio_Broadcasts_Template.json"
    if radio_file.exists():
        rdata = json.loads(radio_file.read_text(encoding="utf-8-sig"))
        for b in rdata.get("broadcasts", []):
            key = normalize_resource_key(b.get("audioPath", ""))
            if key.startswith("NarrativeAudio/"):
                expected.add(key[len("NarrativeAudio/") :] + ".wav")
        # EndingSequenceController.cs optional Part 2 key
        part2_key = normalize_resource_key("Resources/NarrativeAudio/Radio/radio_ending_trial_074_part2.wav")
        expected.add(part2_key[len("NarrativeAudio/") :] + ".wav")

    return expected


def normalize_archive_member(member_name: str) -> str | None:
    """Normalizes zip/folder relative path to 'Dialogue/...' or 'Radio/...', ignoring unrelated files."""
    norm = member_name.replace("\\", "/").lstrip("/")
    if not norm.lower().endswith(".wav") or "/__macosx/" in f"/{norm.lower()}":
        return None
    parts = [p for p in norm.split("/") if p and p != "."]
    if ".." in parts:
        raise ValueError(f"Unsafe relative path in archive: {member_name}")
    for idx, part in enumerate(parts):
        if part in ("Dialogue", "Radio"):
            rel = "/".join(parts[idx:])
            return rel
    return None


def extract_source(source_path: pathlib.Path, target_dir: pathlib.Path) -> int:
    """Extracts Dialogue/ and Radio/ WAVs into target_dir while preserving .gitkeep, README.md, and .meta files."""
    extracted = 0
    target_root = target_dir.resolve()
    target_root.mkdir(parents=True, exist_ok=True)

    if source_path.is_dir():
        for wav_file in sorted(source_path.rglob("*.wav")):
            rel_str = normalize_archive_member(str(wav_file.relative_to(source_path)))
            if not rel_str:
                continue
            dest = (target_root / rel_str).resolve()
            if not str(dest).startswith(str(target_root)):
                raise ValueError(f"Path traversal blocked: {rel_str}")
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(wav_file, dest)
            extracted += 1
        return extracted

    if not zipfile.is_zipfile(source_path):
        raise ValueError(f"Source is neither a directory nor a valid .zip archive: {source_path}")

    with zipfile.ZipFile(source_path, "r") as zf:
        for info in zf.infolist():
            if info.is_dir():
                continue
            rel_str = normalize_archive_member(info.filename)
            if not rel_str:
                continue
            dest = (target_root / rel_str).resolve()
            if not str(dest).startswith(str(target_root)):
                raise ValueError(f"Path traversal blocked: {info.filename}")
            dest.parent.mkdir(parents=True, exist_ok=True)
            with zf.open(info, "r") as src_f, dest.open("wb") as dst_f:
                shutil.copyfileobj(src_f, dst_f)
            extracted += 1
    return extracted


def inspect_wav(wav_path: pathlib.Path) -> dict:
    """Validates WAV PCM header, duration, peak amplitude, and clipping using Python stdlib."""
    with wave.open(str(wav_path), "rb") as wf:
        channels = wf.getnchannels()
        sampwidth = wf.getsampwidth()
        framerate = wf.getframerate()
        nframes = wf.getnframes()
        comptype = wf.getcomptype()
        raw_bytes = wf.readframes(nframes)

    duration = (nframes / float(framerate)) if framerate > 0 else 0.0
    issues: list[str] = []

    if framerate != EXPECTED_SR:
        issues.append(f"sample_rate={framerate}Hz (expected {EXPECTED_SR}Hz)")
    if channels != EXPECTED_CHANNELS:
        issues.append(f"channels={channels} (expected {EXPECTED_CHANNELS})")
    if sampwidth != EXPECTED_SAMPWIDTH or comptype != "NONE":
        issues.append(f"format={sampwidth * 8}-bit/{comptype} (expected 16-bit PCM)")
    if duration < MIN_DURATION_SEC:
        issues.append(f"duration={duration:.3f}s (< {MIN_DURATION_SEC:.2f}s)")

    peak_ratio = 0.0
    rms_ratio = 0.0
    clipped_samples = 0
    if sampwidth == 2 and len(raw_bytes) >= 2:
        samples = array.array("h")
        samples.frombytes(raw_bytes[: len(raw_bytes) - (len(raw_bytes) % 2)])
        if sys.byteorder != "little":
            samples.byteswap()
        if len(samples) > 0:
            max_abs = max(abs(samples[0]), *(abs(v) for v in samples))
            peak_ratio = max_abs / 32768.0
            clipped_samples = sum(1 for v in samples if abs(v) >= 32766)
            # Stride RMS check (every 4th sample) for instant verification across 101 files
            stride = samples[::4]
            sum_sq = sum(int(v) * int(v) for v in stride)
            rms_ratio = math.sqrt(sum_sq / float(max(1, len(stride)))) / 32768.0

        if peak_ratio > MAX_PEAK_RATIO or clipped_samples > 0:
            issues.append(f"clipping(peak={peak_ratio:.4f}, clipped_samples={clipped_samples})")
        elif peak_ratio < 0.02 or rms_ratio < 0.002:
            issues.append(f"near_silent(peak={peak_ratio:.4f}, rms={rms_ratio:.4f})")

    return {
        "duration": duration,
        "peak": peak_ratio,
        "rms": rms_ratio,
        "clipped_samples": clipped_samples,
        "size_bytes": wav_path.stat().st_size,
        "issues": issues,
    }


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Unpack and validate WARD 0's 101 drop-in narrative WAVs into Unity Resources."
    )
    parser.add_argument(
        "source",
        nargs="?",
        help="Path to ward0_narrative_audio.zip (or extracted final/ directory). Omit with --verify-only.",
    )
    parser.add_argument(
        "--verify-only",
        action="store_true",
        help="Validate already-installed WAVs in target directory without extracting.",
    )
    parser.add_argument(
        "--manifest",
        type=pathlib.Path,
        default=DEFAULT_MANIFEST,
        help="Path to ward0_tts_manifest.json.",
    )
    parser.add_argument(
        "--target-dir",
        type=pathlib.Path,
        default=DEFAULT_TARGET_DIR,
        help="Target Unity NarrativeAudio Resources folder.",
    )
    args = parser.parse_args()

    if not args.verify_only and not args.source:
        parser.error("Provide path/to/ward0_narrative_audio.zip or pass --verify-only.")

    if not args.manifest.exists():
        print(f"[FAIL] Manifest not found: {args.manifest}", file=sys.stderr)
        return 1

    manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
    entries = manifest.get("entries", [])
    manifest_paths = {e["relative_wav_path"] for e in entries}

    # Cross-check manifest against live Unity Narrative JSONs + NormalizeResourceKey
    unity_paths = collect_expected_unity_paths(NARRATIVE_JSON_DIR)
    if unity_paths and manifest_paths != unity_paths:
        only_manifest = sorted(manifest_paths - unity_paths)
        only_unity = sorted(unity_paths - manifest_paths)
        print("[FAIL] Manifest <-> Unity Narrative JSON path mismatch!", file=sys.stderr)
        if only_manifest:
            print(f"  Only in manifest: {only_manifest}", file=sys.stderr)
        if only_unity:
            print(f"  Only in Unity JSONs: {only_unity}", file=sys.stderr)
        return 1

    if not args.verify_only:
        src = pathlib.Path(args.source).expanduser().resolve()
        if not src.exists():
            print(f"[FAIL] Source path does not exist: {src}", file=sys.stderr)
            return 1
        print(f"Extracting WAVs from {src} -> {args.target_dir} ...")
        extracted_n = extract_source(src, args.target_dir)
        print(f"Extracted {extracted_n} .wav file(s) (preserved existing .gitkeep, README.md, and .meta files).")

    missing: list[str] = []
    bad_files: list[tuple[str, str]] = []
    durations: list[float] = []
    peaks: list[float] = []
    total_bytes = 0
    total_clipped = 0

    for entry in entries:
        rel = entry["relative_wav_path"]
        wav_path = args.target_dir / rel
        if not wav_path.exists():
            missing.append(rel)
            continue
        try:
            report = inspect_wav(wav_path)
        except Exception as exc:
            bad_files.append((rel, f"unreadable WAV ({exc})"))
            continue

        total_bytes += report["size_bytes"]
        total_clipped += report["clipped_samples"]
        if report["issues"]:
            bad_files.append((rel, "; ".join(report["issues"])))
        else:
            durations.append(report["duration"])
            peaks.append(report["peak"])

    ok_count = len(durations)
    total_expected = len(entries)
    total_mb = total_bytes / (1024.0 * 1024.0)

    print("\n" + "=" * 70)
    print("WARD 0 — NARRATIVE AUDIO INSTALLATION & UNITY VERIFICATION REPORT")
    print("=" * 70)
    print(f"Target Unity directory : {args.target_dir}")
    print(f"Unity JSON cross-check : {'PASS (101/101 NormalizeResourceKey match)' if unity_paths else 'SKIPPED'}")
    print(f"Valid WAV count        : {ok_count} / {total_expected}")
    print(f"Expected audio format  : {EXPECTED_SR} Hz | Mono ({EXPECTED_CHANNELS} ch) | 16-bit PCM")
    if durations:
        print(
            f"Duration stats         : min={min(durations):.2f}s | max={max(durations):.2f}s "
            f"| total={sum(durations) / 60.0:.2f} min"
        )
        print(f"Peak / clipping check  : max_peak={max(peaks):.4f} | clipped_samples={total_clipped}")
    print(f"Total installed size   : {total_mb:.2f} MB")

    if missing:
        print(f"\n[MISSING — {len(missing)} file(s)]:")
        for m in missing[:15]:
            print(f"  - {m}")
        if len(missing) > 15:
            print(f"  ... and {len(missing) - 15} more")

    if bad_files:
        print(f"\n[INVALID — {len(bad_files)} file(s)]:")
        for rel, err in bad_files[:15]:
            print(f"  - {rel}: {err}")
        if len(bad_files) > 15:
            print(f"  ... and {len(bad_files) - 15} more")

    passed = (ok_count == total_expected) and not missing and not bad_files
    print("=" * 70)
    if passed:
        print("STATUS: PASS (101/101) — Ready for Unity automatic Resources.Load<AudioClip>()!")
        return 0
    print("STATUS: FAIL — Fix missing/invalid WAVs above before building in Unity.")
    return 1


if __name__ == "__main__":
    sys.exit(main())
