#!/usr/bin/env python3
"""
WARD 0 — Local Gemini 3.8 Flash TTS Pipeline + Studio Analog DSP + Unity Installer.

Synthesizes all 101 narrative voice-over lines via Google's `gemini-3.8-flash-tts` API (v1beta),
caches lossless raw takes in `Tools/tts_gemini/cache_raw/` (git-ignored), applies analog radio
and steel quarantine-booth intercom DSP, and writes 22,050 Hz Mono 16-bit PCM WAVs directly into
`Game/Assets/_Project/Resources/NarrativeAudio/`.

Sub-modes:
    python Tools/tts_gemini/generate_ward0_gemini_tts.py --resolve-voices
    python Tools/tts_gemini/generate_ward0_gemini_tts.py --smoke
    python Tools/tts_gemini/generate_ward0_gemini_tts.py --all
    python Tools/tts_gemini/generate_ward0_gemini_tts.py --only 01_rauf_demir/Burn_Scream --style-extra "More ragged"
    python Tools/tts_gemini/generate_ward0_gemini_tts.py --reapply-dsp
    python Tools/tts_gemini/generate_ward0_gemini_tts.py --verify
"""

from __future__ import annotations

import argparse
import base64
import hashlib
import inspect
import io
import json
import math
import os
import pathlib
import random
import re
import sys
import time
import wave
from typing import Any

import numpy as np
import scipy.signal as sps

SCRIPT_DIR = pathlib.Path(__file__).resolve().parent
REPO_ROOT = SCRIPT_DIR.parent.parent
DEFAULT_MANIFEST_PATH = SCRIPT_DIR / "ward0_gemini_manifest.json"
DEFAULT_VOICE_CAST_PATH = SCRIPT_DIR / "voice_cast_resolved.json"
DEFAULT_RAW_CACHE_DIR = SCRIPT_DIR / "cache_raw"
DEFAULT_UNITY_AUDIO_DIR = REPO_ROOT / "Game/Assets/_Project/Resources/NarrativeAudio"
NARRATIVE_JSON_DIR = REPO_ROOT / "Game/Assets/_Project/Resources/Narrative"

DEFAULT_MODEL = "gemini-3.8-flash-tts"
DEFAULT_GEMINI_SR = 24000
EXPORT_SR = 22050
SEQUENTIAL_DELAY_SEC = 0.35
MAX_RETRIES = 4
REQUEST_TIMEOUT_SEC = 90.0
MAX_CLIP_DURATION_SEC = 32.0

SMOKE_TEST_IDS = [
    "radio/radio_s1_advisory",
    "radio/radio_ending_trial_074_part2",
    "01_rauf_demir/Intro_Healthy",
    "02_leyla_karaca/Intro_Infected",
    "01_rauf_demir/Burn_Protest",
    "01_rauf_demir/Burn_Scream",
]

# Order in which non-locked characters claim unique Extended Voice Library voices
# (accent-specific roles claim first so regional voices are never taken by generic US/UK roles)
CASTING_PRIORITY_ORDER = [
    "samuel_okoye",
    "amina_diallo",
    "mei_chen",
    "hakan_sonmez",
    "ibrahim_kaya",
    "nisan_korkmaz",
    "ece_yilmaz",
    "mert_aslan",
]


# ============================================================================
# 1. Environment & Gemini v1beta Client Setup
# ============================================================================


def load_optional_dotenv() -> None:
    """Loads GEMINI_API_KEY from an untracked .env file if not already set in os.environ."""
    if os.environ.get("GEMINI_API_KEY"):
        return

    try:
        from dotenv import load_dotenv  # type: ignore
        for candidate in (REPO_ROOT / ".env", SCRIPT_DIR / ".env"):
            if candidate.exists():
                load_dotenv(dotenv_path=candidate, override=False)
    except ImportError:
        pass

    if os.environ.get("GEMINI_API_KEY"):
        return

    # Pure-stdlib fallback .env parser
    for candidate in (REPO_ROOT / ".env", SCRIPT_DIR / ".env"):
        if not candidate.exists():
            continue
        for raw_line in candidate.read_text(encoding="utf-8", errors="ignore").splitlines():
            line = raw_line.strip()
            if not line or line.startswith("#") or "=" not in line:
                continue
            if line.startswith("export "):
                line = line[len("export ") :].strip()
            k, v = line.split("=", 1)
            k = k.strip()
            v = v.strip().strip('"').strip("'")
            if k == "GEMINI_API_KEY" and v and k not in os.environ:
                os.environ[k] = v
                return


def require_api_key() -> str:
    load_optional_dotenv()
    key = os.environ.get("GEMINI_API_KEY", "").strip()
    if not key:
        raise RuntimeError(
            "GEMINI_API_KEY is not set. Export it in your shell or place GEMINI_API_KEY=... in an untracked .env file:\n"
            "  PowerShell: $env:GEMINI_API_KEY = 'your_key_here'\n"
            "  Bash      : export GEMINI_API_KEY='your_key_here'"
        )
    return key


def create_gemini_client(timeout_sec: float = REQUEST_TIMEOUT_SEC):
    """Initializes google-genai Client strictly on API version 'v1beta' with millisecond timeout."""
    api_key = require_api_key()
    try:
        from google import genai  # type: ignore
    except ImportError as exc:
        raise RuntimeError(
            "google-genai is not installed. Run: pip install -r Tools/tts_gemini/requirements.txt"
        ) from exc

    timeout_ms = int(max(5.0, timeout_sec) * 1000)
    try:
        return genai.Client(
            api_key=api_key,
            http_options={"api_version": "v1beta", "timeout": timeout_ms},
        )
    except Exception:
        return genai.Client(
            api_key=api_key,
            http_options={"api_version": "v1beta"},
        )


# ============================================================================
# 2. Extended Voice Library Discovery & Automatic Casting (--resolve-voices)
# ============================================================================


def _to_str_list(val: Any) -> list[str]:
    if val is None:
        return []
    if isinstance(val, str):
        return [val] if val.strip() else []
    if isinstance(val, (list, tuple, set)):
        return [str(x).strip() for x in val if str(x).strip()]
    return [str(val).strip()]


def _extract_voice_dict(v: Any) -> dict[str, Any]:
    """Normalizes a google-genai Voice object or dict across SDK minor versions."""
    raw: dict[str, Any] = {}
    if isinstance(v, dict):
        raw = dict(v)
    elif hasattr(v, "model_dump"):
        try:
            raw = v.model_dump()
        except Exception:
            raw = {}

    def get_field(*names: str) -> Any:
        for n in names:
            if isinstance(v, dict) and v.get(n) is not None:
                return v.get(n)
            attr = getattr(v, n, None)
            if attr is not None:
                return attr
            if raw.get(n) is not None:
                return raw.get(n)
        return None

    vid = str(get_field("id", "voice_id", "name") or "").strip()
    dname = str(get_field("display_name", "title", "label") or vid).strip()
    # Clean resource prefix if display_name fell back to "voices/XYZ"
    if dname.startswith("voices/") and "/" in dname:
        dname = dname.split("/")[-1]

    vtype = str(get_field("type", "voice_type") or "prebuilt").strip().lower()
    genders = [g.lower() for g in _to_str_list(get_field("gender", "genders"))]
    accents = _to_str_list(get_field("accent", "accents"))
    langs = _to_str_list(get_field("language_code", "language_codes", "languages", "locale"))
    pitch = ", ".join(_to_str_list(get_field("pitch")))
    age = ", ".join(_to_str_list(get_field("age")))
    persona = ", ".join(_to_str_list(get_field("persona", "context")))
    desc = str(get_field("description", "summary") or "").strip()
    if persona and persona.lower() not in desc.lower():
        desc = f"{desc} ({persona})".strip() if desc else persona
    if age and age.lower() not in desc.lower():
        desc = f"[{age}] {desc}".strip()

    return {
        "voice_id": vid,
        "display_name": dname,
        "type": vtype,
        "genders": genders,
        "gender": genders[0] if genders else "unknown",
        "accents": accents,
        "accent": ", ".join(accents) if accents else "Unspecified",
        "languages": langs,
        "pitch": pitch or "medium",
        "description": desc,
    }


def fetch_all_prebuilt_voices(client: Any) -> list[dict[str, Any]]:
    """Queries client.voices.list(type_=['prebuilt'], page_size=200), paginating cleanly."""
    if not hasattr(client, "voices") or not hasattr(client.voices, "list"):
        raise RuntimeError(
            "Installed google-genai SDK does not expose client.voices.list(). "
            "Upgrade to google-genai >= 2.33.0: pip install -U 'google-genai>=2.33.0'"
        )

    collected: list[Any] = []
    list_fn = client.voices.list

    def _consume_response(resp: Any) -> str | None:
        if hasattr(resp, "voices"):
            items = getattr(resp, "voices") or []
            collected.extend(items)
            return getattr(resp, "next_page_token", None) or None
        if isinstance(resp, dict) and "voices" in resp:
            collected.extend(resp.get("voices") or [])
            return resp.get("next_page_token") or None
        # google-genai Pager iterable automatically traverses pages on iteration
        for item in resp:
            collected.append(item)
        return None

    # Attempt documented Gemini 3.8 signature first, with fallbacks for config-wrapped variants
    call_modes = [
        lambda tok: list_fn(type_=["prebuilt"], page_size=200, **({"page_token": tok} if tok else {})),
        lambda tok: list_fn(config={"type": ["prebuilt"], "page_size": 200, **({"page_token": tok} if tok else {})}),
        lambda tok: list_fn(page_size=200, **({"page_token": tok} if tok else {})),
        lambda tok: list_fn(),
    ]

    last_err: Exception | None = None
    for mode in call_modes:
        collected.clear()
        try:
            token: str | None = None
            seen_tokens: set[str] = set()
            while True:
                resp = mode(token)
                next_tok = _consume_response(resp)
                if not next_tok or next_tok in seen_tokens:
                    break
                seen_tokens.add(next_tok)
                token = next_tok
            if collected:
                break
        except TypeError as exc:
            last_err = exc
            continue
        except Exception as exc:
            last_err = exc
            continue

    if not collected and last_err is not None:
        raise RuntimeError(f"Failed to list voices from Gemini Voices API: {last_err}") from last_err

    deduped: dict[str, dict[str, Any]] = {}
    for item in collected:
        vd = _extract_voice_dict(item)
        if not vd["voice_id"]:
            continue
        if vd["type"] and "prebuilt" not in vd["type"] and vd["type"] not in ("system", "extended", "unknown"):
            continue
        deduped[vd["voice_id"]] = vd

    return list(deduped.values())


def _is_english_compatible(vd: dict[str, Any]) -> bool:
    langs = [x.lower() for x in vd.get("languages", [])]
    if not langs:
        return True
    return any(l == "en" or l.startswith("en-") or l.startswith("en_") or "english" in l or "multi" in l for l in langs)


def _matches_gender(vd: dict[str, Any], target_gender: str) -> bool:
    target = target_gender.lower().strip()
    genders = {g.lower().strip() for g in vd.get("genders", [])}
    if target in genders:
        return True
    # Word-boundary fallback check on description if gender array was empty ("male" never matches "female")
    if not genders or genders == {"unknown"}:
        blob = vd.get("description", "").lower()
        tokens = set(re.findall(r"[a-z]+", blob))
        if target == "male":
            return ("male" in tokens or "man" in tokens or "baritone" in tokens) and "female" not in tokens and "woman" not in tokens
        if target == "female":
            return "female" in tokens or "woman" in tokens
    return False


def _score_candidate_voice(vd: dict[str, Any], profile: dict[str, Any]) -> float:
    score = 0.0
    accent_blob = " ".join(vd.get("accents", []) + vd.get("languages", [])).lower()
    desc_blob = f"{vd.get('description', '')} {accent_blob} {vd.get('pitch', '')}".lower()

    pref_accents = [a.lower() for a in profile.get("preferred_accents", [])]
    for rank, acc in enumerate(pref_accents):
        if acc in accent_blob or acc in desc_blob:
            # Stronger boost for first-choice regional accents (e.g. Nigerian / Hong Kong / Singapore)
            score += max(12.0, 38.0 - rank * 5.0)
            break

    pref_pitches = [p.lower() for p in profile.get("preferred_pitch", [])]
    pitch_val = vd.get("pitch", "").lower()
    for rank, pt in enumerate(pref_pitches):
        if pt in pitch_val or re.search(rf"\b{re.escape(pt)}\b", desc_blob):
            score += max(6.0, 14.0 - rank * 4.0)
            break

    for kw in profile.get("keywords", []):
        if kw.lower() in desc_blob:
            score += 8.0

    for bad_kw in profile.get("avoid_keywords", []):
        if bad_kw.lower() in desc_blob:
            score -= 15.0

    # Prefer richly annotated Extended Voice Library entries over blank metadata entries
    if vd.get("description"):
        score += 3.0
    return score


def resolve_voice_cast(
    client: Any,
    manifest: dict[str, Any],
    out_path: pathlib.Path = DEFAULT_VOICE_CAST_PATH,
) -> dict[str, dict[str, Any]]:
    """Locks Cruz/Neno/Nyla and selects 8 unique non-cliche Extended Voice Library voices."""
    voices = fetch_all_prebuilt_voices(client)
    if not voices:
        raise RuntimeError("client.voices.list() returned 0 prebuilt voices.")

    excluded_names = {n.lower() for n in manifest.get("excluded_default_studio_voices", [])}
    speaker_profiles: dict[str, dict[str, Any]] = manifest["speaker_profiles"]

    resolved: dict[str, dict[str, Any]] = {}
    taken_voice_ids: set[str] = set()

    # 1. Resolve user-locked voices first (Cruz, Neno, Nyla)
    for spk_id, prof in speaker_profiles.items():
        locked_name = prof.get("locked_voice_name")
        if not locked_name:
            continue
        target_low = locked_name.lower().strip()

        exact = [
            v for v in voices
            if v["display_name"].lower() == target_low or v["voice_id"].lower() == target_low
        ]
        if not exact:
            # Word-boundary display_name match (e.g. "Cruz - English" or "voices/cruz")
            exact = [
                v for v in voices
                if re.search(rf"\b{re.escape(target_low)}\b", v["display_name"].lower())
                or v["voice_id"].lower().endswith(f"/{target_low}")
            ]

        if exact:
            chosen = exact[0]
        else:
            avail_preview = ", ".join(sorted({v["display_name"] for v in voices})[:40])
            raise RuntimeError(
                f"Locked Extended Voice '{locked_name}' for '{spk_id}' was not found in client.voices.list() "
                f"(fetched {len(voices)} voices; sample names: {avail_preview})."
            )

        taken_voice_ids.add(chosen["voice_id"])
        resolved[spk_id] = {
            "speaker_id": spk_id,
            "character_name": prof["display_name"],
            "voice_id": chosen["voice_id"],
            "display_name": chosen["display_name"],
            "locked": True,
            "gender": chosen["gender"],
            "accent": chosen["accent"],
            "pitch": chosen["pitch"],
            "description": chosen["description"],
        }

    # Build filtered Extended Voice Library pool excluding the 30 default studio voices
    extended_pool = [
        v for v in voices
        if v["display_name"].lower() not in excluded_names
        and v["voice_id"].lower() not in excluded_names
        and v["voice_id"].split("/")[-1].lower() not in excluded_names
        and _is_english_compatible(v)
    ]

    # 2. Score and assign the remaining 8 characters in priority order without duplicates
    ordered_unlocked = [s for s in CASTING_PRIORITY_ORDER if s in speaker_profiles and not speaker_profiles[s].get("locked_voice_name")]
    for extra_s in speaker_profiles:
        if extra_s not in resolved and extra_s not in ordered_unlocked:
            ordered_unlocked.append(extra_s)

    for spk_id in ordered_unlocked:
        prof = speaker_profiles[spk_id]
        target_gender = prof["gender"]

        candidates = [
            v for v in extended_pool
            if v["voice_id"] not in taken_voice_ids and _matches_gender(v, target_gender)
        ]
        if not candidates:
            # Relax gender metadata filter only if Extended Library metadata omitted gender tags
            candidates = [v for v in extended_pool if v["voice_id"] not in taken_voice_ids]
        if not candidates:
            raise RuntimeError(
                f"Not enough non-default Extended Library voices to assign unique voice for '{spk_id}' "
                f"(pool size={len(extended_pool)})."
            )

        scored = sorted(
            candidates,
            key=lambda v: (_score_candidate_voice(v, prof), v["display_name"]),
            reverse=True,
        )
        chosen = scored[0]
        taken_voice_ids.add(chosen["voice_id"])
        resolved[spk_id] = {
            "speaker_id": spk_id,
            "character_name": prof["display_name"],
            "voice_id": chosen["voice_id"],
            "display_name": chosen["display_name"],
            "locked": False,
            "score": round(_score_candidate_voice(chosen, prof), 1),
            "gender": chosen["gender"],
            "accent": chosen["accent"],
            "pitch": chosen["pitch"],
            "description": chosen["description"],
        }

    # Preserve manifest speaker ordering in saved JSON
    ordered_cast = {spk: resolved[spk] for spk in speaker_profiles if spk in resolved}
    payload = {
        "schema_version": "1.0",
        "model": DEFAULT_MODEL,
        "total_prebuilt_voices_scanned": len(voices),
        "excluded_default_studio_count": len(excluded_names),
        "speakers": ordered_cast,
    }
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(payload, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print_voice_cast_table(ordered_cast, out_path)
    return ordered_cast


def print_voice_cast_table(cast: dict[str, dict[str, Any]], path: pathlib.Path) -> None:
    print("\n" + "=" * 106)
    print(f"WARD 0 — RESOLVED GEMINI 3.8 EXTENDED VOICE CAST ({len(cast)} UNIQUE SPEAKERS)")
    print("=" * 106)
    print(f"{'SPEAKER':16s} | {'LOCKED':6s} | {'VOICE NAME':16s} | {'GENDER':7s} | {'ACCENT':18s} | {'VOICE ID'}")
    print("-" * 106)
    for spk_id, info in cast.items():
        lock_str = "LOCKED" if info.get("locked") else "AUTO"
        print(
            f"{spk_id:16s} | {lock_str:6s} | {str(info['display_name'])[:16]:16s} | "
            f"{str(info['gender'])[:7]:7s} | {str(info['accent'])[:18]:18s} | {info['voice_id']}"
        )
    print("=" * 106)
    print(f"Saved editable voice cast mapping -> {path}\n")


def load_or_resolve_voice_cast(
    client: Any,
    manifest: dict[str, Any],
    cast_path: pathlib.Path = DEFAULT_VOICE_CAST_PATH,
) -> dict[str, dict[str, Any]]:
    if cast_path.exists():
        data = json.loads(cast_path.read_text(encoding="utf-8"))
        speakers = data.get("speakers", data)
        missing = [s for s in manifest["speaker_profiles"] if s not in speakers or not speakers[s].get("voice_id")]
        if not missing:
            return speakers
        print(f"voice_cast_resolved.json missing speakers {missing}; re-resolving via Voices API...")
    return resolve_voice_cast(client, manifest, cast_path)


# ============================================================================
# 3. Gemini 3.8 Flash TTS Request & Audio Decoder
# ============================================================================


def _supports_typed_gemini38_schema() -> bool:
    """Checks whether installed google.genai.types exposes SpeechMetadata.style and VoiceConfig.voice."""
    try:
        from google.genai import types  # type: ignore
        if not hasattr(types, "SpeechMetadata") or not hasattr(types, "VoiceConfig"):
            return False
        vc_fields = getattr(types.VoiceConfig, "model_fields", {}) or {}
        part_sig = inspect.signature(types.Part)
        return ("voice" in vc_fields) and ("speech_metadata" in part_sig.parameters)
    except Exception:
        return False


def _extract_inline_audio(response: Any) -> tuple[bytes, str]:
    """Extracts audio bytes and mime_type from a GenerateContentResponse."""
    candidates = getattr(response, "candidates", None)
    if not candidates:
        raise RuntimeError(f"Gemini TTS returned no candidates: {response}")

    for cand in candidates:
        content = getattr(cand, "content", None)
        parts = getattr(content, "parts", None) if content is not None else None
        if not parts:
            continue
        for part in parts:
            inline = getattr(part, "inline_data", None)
            if inline is None and isinstance(part, dict):
                inline = part.get("inline_data") or part.get("inlineData")
            if inline is None:
                continue
            data = getattr(inline, "data", None) if not isinstance(inline, dict) else inline.get("data")
            mime = getattr(inline, "mime_type", None) if not isinstance(inline, dict) else (inline.get("mime_type") or inline.get("mimeType"))
            if data:
                if isinstance(data, str):
                    raw = base64.b64decode(data)
                else:
                    raw = bytes(data)
                return raw, str(mime or "audio/pcm;rate=24000")

    raise RuntimeError("Gemini TTS response contained no inline_data audio payload.")


def decode_gemini_audio_bytes(raw_bytes: bytes, mime_type: str = "") -> tuple[np.ndarray, int]:
    """Decodes either RIFF/WAVE bytes or raw 16-bit signed little-endian PCM (24 kHz default) into float32 mono."""
    if len(raw_bytes) < 32:
        raise ValueError(f"Audio payload too small ({len(raw_bytes)} bytes).")

    # Case 1: WAV container with RIFF/WAVE header
    if raw_bytes[:4] == b"RIFF" and raw_bytes[8:12] == b"WAVE":
        with wave.open(io.BytesIO(raw_bytes), "rb") as wf:
            n_ch = wf.getnchannels()
            sampw = wf.getsampwidth()
            sr = wf.getframerate()
            frames = wf.readframes(wf.getnframes())

        if sampw == 2:
            pcm = np.frombuffer(frames, dtype="<i2").astype(np.float32) / 32768.0
        elif sampw == 4:
            pcm = np.frombuffer(frames, dtype="<i4").astype(np.float32) / 2147483648.0
        elif sampw == 3:
            b_arr = np.frombuffer(frames, dtype=np.uint8).reshape(-1, 3)
            signed = (
                b_arr[:, 0].astype(np.int32)
                | (b_arr[:, 1].astype(np.int32) << 8)
                | (b_arr[:, 2].astype(np.int32) << 16)
            )
            signed = np.where(signed & 0x800000, signed - 0x1000000, signed)
            pcm = signed.astype(np.float32) / 8388608.0
        else:
            pcm = (np.frombuffer(frames, dtype=np.uint8).astype(np.float32) - 128.0) / 128.0

        if n_ch > 1:
            pcm = pcm.reshape(-1, n_ch).mean(axis=1)
        return np.nan_to_num(pcm, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32), int(sr)

    # Case 2: Raw 16-bit little-endian signed PCM (standard Gemini inline_data audio/L16 or audio/pcm)
    sr = DEFAULT_GEMINI_SR
    m = re.search(r"rate\s*=\s*(\d+)", mime_type or "", flags=re.IGNORECASE)
    if m:
        sr = int(m.group(1))

    even_len = len(raw_bytes) - (len(raw_bytes) % 2)
    pcm = np.frombuffer(raw_bytes[:even_len], dtype="<i2").astype(np.float32) / 32768.0
    return np.nan_to_num(pcm, nan=0.0, posinf=0.0, neginf=0.0).astype(np.float32), sr


def _is_retryable_error(exc: Exception) -> bool:
    msg = f"{type(exc).__name__}: {exc}".lower()
    retry_markers = (
        "429", "500", "502", "503", "504",
        "resource_exhausted", "resourceexhausted", "rate limit", "quota",
        "unavailable", "deadline", "timeout", "timed out", "connection", "reset", "internal",
    )
    return any(tok in msg for tok in retry_markers)


def synthesize_gemini_turn(
    client: Any,
    model: str,
    transcript_text: str,
    style_instruction: str,
    voice_id: str,
    max_retries: int = MAX_RETRIES,
    max_duration_sec: float = MAX_CLIP_DURATION_SEC,
) -> tuple[np.ndarray, int]:
    """
    Calls gemini-3.8-flash-tts sequentially with strict transcript vs speech_metadata.style separation
    and exponential backoff retry on transient errors.
    """
    use_typed = _supports_typed_gemini38_schema()

    for attempt in range(max_retries + 1):
        try:
            if use_typed:
                from google.genai import types  # type: ignore
                contents_arg: Any = [
                    types.Content(
                        role="user",
                        parts=[
                            types.Part(
                                text=transcript_text,
                                speech_metadata=types.SpeechMetadata(style=style_instruction),
                            )
                        ],
                    )
                ]
                config_arg: Any = types.GenerateContentConfig(
                    response_modalities=["AUDIO"],
                    speech_config=types.SpeechConfig(
                        voice_config=types.VoiceConfig(voice=voice_id)
                    ),
                )
            else:
                contents_arg = [
                    {
                        "role": "user",
                        "parts": [
                            {
                                "text": transcript_text,
                                "speech_metadata": {"style": style_instruction},
                            }
                        ],
                    }
                ]
                config_arg = {
                    "response_modalities": ["AUDIO"],
                    "speech_config": {
                        "voice_config": {"voice": voice_id},
                    },
                }

            resp = client.models.generate_content(
                model=model,
                contents=contents_arg,
                config=config_arg,
            )
            raw_bytes, mime_type = _extract_inline_audio(resp)
            pcm, sr = decode_gemini_audio_bytes(raw_bytes, mime_type)
            dur_sec = (len(pcm) / float(sr)) if sr > 0 else 0.0
            if dur_sec > max_duration_sec:
                raise RuntimeError(
                    f"Runaway TTS duration {dur_sec:.2f}s (> {max_duration_sec:.1f}s timeout/loop artifact)"
                )
            return pcm, sr

        except Exception as exc:
            # If installed SDK typed wrapper rejected a new field, retry immediately once with raw dict payload
            if use_typed and ("validation" in type(exc).__name__.lower() or "extra" in str(exc).lower()):
                use_typed = False
                continue

            if attempt < max_retries and (_is_retryable_error(exc) or "runaway tts duration" in str(exc).lower()):
                backoff = (2.0 ** (attempt + 1)) + random.uniform(0.15, 0.75)
                print(f"    [Retry {attempt + 1}/{max_retries}] Transient API error ({exc}); sleeping {backoff:.1f}s...")
                time.sleep(backoff)
                continue
            raise

    raise RuntimeError("Exhausted retries unexpectedly.")


def ensure_dramatic_pause(
    audio: np.ndarray,
    sr: int,
    entry: dict[str, Any],
    client: Any | None = None,
    model: str = DEFAULT_MODEL,
    style_instruction: str = "",
    voice_id: str = "",
) -> np.ndarray:
    """
    Verifies that radio_ending_trial_074_part2 has at least min_pause_sec (0.60s) of dramatic silence
    between 'Thank you for your shift, Technician.' and 'There is no escape from Ward Zero.'
    Expands an existing short pause cleanly to target_pause_sec (0.95s), or falls back to 2-part synthesis.
    """
    min_pause = float(entry.get("min_pause_sec", 0.60))
    target_pause = float(entry.get("target_pause_sec", 0.95))

    y = np.nan_to_num(np.asarray(audio, dtype=np.float32).squeeze(), nan=0.0, posinf=0.0, neginf=0.0)
    if y.ndim != 1 or len(y) < int(0.8 * sr):
        return y

    # Compute 20 ms frame RMS inside the interior [18% .. 82%] of the clip
    win = max(1, int(0.020 * sr))
    peak = float(np.max(np.abs(y))) + 1e-8
    silence_thresh = peak * (10.0 ** (-33.0 / 20.0))

    i_start = int(len(y) * 0.18)
    i_end = int(len(y) * 0.82)
    best_run = (0, 0)
    cur_start = None

    for pos in range(i_start, max(i_start + win, i_end - win), win // 2):
        seg = y[pos : pos + win]
        seg_rms = float(np.sqrt(np.mean(seg * seg)))
        if seg_rms <= silence_thresh:
            if cur_start is None:
                cur_start = pos
            if (pos + win) - cur_start > (best_run[1] - best_run[0]):
                best_run = (cur_start, pos + win)
        else:
            cur_start = None

    gap_samples = best_run[1] - best_run[0]
    gap_sec = gap_samples / float(sr)

    if gap_sec >= min_pause:
        return y

    if gap_sec >= 0.12:
        # Cleanly widen Gemini's existing short pause at the midpoint of the silence valley to exact 0.95s
        mid = (best_run[0] + best_run[1]) // 2
        extra_samples = max(0, int(target_pause * sr) - gap_samples)
        fade_n = min(int(0.012 * sr), mid, len(y) - mid)
        left = y[:mid].copy()
        right = y[mid:].copy()
        if fade_n > 1:
            ramp = np.linspace(1.0, 0.0, fade_n, dtype=np.float32)
            left[-fade_n:] *= ramp
            right[:fade_n] *= ramp[::-1]
        return np.concatenate([left, np.zeros(extra_samples, dtype=np.float32), right])

    # Fallback: synthesize the two sentences separately and join with an exact 0.95s tension silence
    segments = entry.get("fallback_split_segments") or []
    if client is not None and len(segments) == 2 and voice_id:
        print("    [Pause Guard] <long pause> was <0.12s; running 2-segment split-and-pad fallback (0.95s)...")
        time.sleep(SEQUENTIAL_DELAY_SEC)
        a1, sr1 = synthesize_gemini_turn(client, model, segments[0], style_instruction, voice_id)
        time.sleep(SEQUENTIAL_DELAY_SEC)
        a2, sr2 = synthesize_gemini_turn(client, model, segments[1], style_instruction, voice_id)
        if sr2 != sr1:
            g = math.gcd(sr1, sr2)
            a2 = sps.resample_poly(a2, sr1 // g, sr2 // g).astype(np.float32)
        c1 = trim_dead_air(a1, sr1, lead_pad_ms=65.0, trail_pad_ms=160.0)
        c2 = trim_dead_air(a2, sr1, lead_pad_ms=65.0, trail_pad_ms=240.0)
        joined = np.concatenate([c1, np.zeros(int(target_pause * sr1), dtype=np.float32), c2])
        if sr1 != sr:
            g = math.gcd(sr, sr1)
            joined = sps.resample_poly(joined, sr // g, sr1 // g).astype(np.float32)
        return joined

    return y


# ============================================================================
# 4. Studio Analog DSP Post-Processing & PCM_16 WAV IO
# ============================================================================


def write_pcm16_wav(path: pathlib.Path, audio: np.ndarray, sr: int) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    y = np.clip(np.nan_to_num(audio, nan=0.0, posinf=0.0, neginf=0.0), -0.9999, 0.9999)
    pcm16 = (y * 32767.0).astype("<i2")
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(int(sr))
        wf.writeframes(pcm16.tobytes())


def read_pcm_wav(path: pathlib.Path) -> tuple[np.ndarray, int]:
    return decode_gemini_audio_bytes(path.read_bytes(), "audio/wav")


def stable_clip_seed(entry_id: str) -> int:
    digest = hashlib.sha256(f"WARD0_GEMINI_DSP::{entry_id}".encode("utf-8")).digest()
    return int.from_bytes(digest[:4], "little") & 0x7FFFFFFF


def trim_dead_air(
    audio: np.ndarray,
    sr: int,
    rel_db: float = -48.0,
    lead_pad_ms: float = 75.0,
    trail_pad_ms: float = 240.0,
) -> np.ndarray:
    """
    Gently trims only genuine leading/trailing dead air while preserving soft trailing consonants
    (-r, -v, -s, -t, -d, breath releases) and opening breath/gasp intakes.
    Uses a low -48 dB threshold relative to peak plus a generous 75 ms pre-speech margin and
    240 ms post-speech holdover margin, without fading over spoken syllables.
    """
    y = np.nan_to_num(np.asarray(audio, dtype=np.float32).squeeze(), nan=0.0, posinf=0.0, neginf=0.0)
    if y.ndim != 1 or len(y) < int(0.06 * sr):
        return y

    y = y - float(np.mean(y))
    peak = float(np.max(np.abs(y)))
    if peak < 1e-5:
        return y

    win = max(1, int(0.010 * sr))  # 10 ms analysis window
    hop = max(1, win // 2)         # 5 ms hop for consonant-accurate boundaries
    rms_thresh = max(3.5e-4, peak * (10.0 ** (rel_db / 20.0)))
    peak_thresh = rms_thresh * 1.8

    first_active: int | None = None
    last_active: int | None = None

    for pos in range(0, max(1, len(y) - win + 1), hop):
        seg = y[pos : pos + win]
        rms = float(np.sqrt(np.mean(seg * seg)))
        seg_pk = float(np.max(np.abs(seg)))
        if rms >= rms_thresh or seg_pk >= peak_thresh:
            if first_active is None:
                first_active = pos
            last_active = min(len(y), pos + win)

    # Check final partial tail frame (< win samples) at buffer end so tight raw clips never lose final samples
    rem_start = max(0, len(y) - win)
    rem_seg = y[rem_start:]
    if len(rem_seg) > 0:
        rem_rms = float(np.sqrt(np.mean(rem_seg * rem_seg)))
        rem_pk = float(np.max(np.abs(rem_seg)))
        if rem_rms >= rms_thresh or rem_pk >= peak_thresh:
            if first_active is None:
                first_active = rem_start
            last_active = len(y)

    if first_active is None or last_active is None:
        return y

    lead_pad = int((lead_pad_ms / 1000.0) * sr)
    trail_pad = int((trail_pad_ms / 1000.0) * sr)
    start = max(0, first_active - lead_pad)
    end = min(len(y), last_active + trail_pad)
    out = y[start:end].copy()

    # Tiny 6 ms edge anti-click de-step ONLY if we actually sliced inside the buffer
    declick_n = min(int(0.006 * sr), len(out) // 12)
    if declick_n > 1:
        ramp = np.linspace(0.0, 1.0, declick_n, dtype=np.float32)
        if start > 0:
            out[:declick_n] *= ramp
        if end < len(y):
            out[-declick_n:] *= ramp[::-1]
    return out


def _biquad_peaking_eq(sr: int, freq_hz: float, gain_db: float, q: float = 1.2) -> tuple[np.ndarray, np.ndarray]:
    A = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * math.pi * freq_hz / float(sr)
    alpha = math.sin(w0) / (2.0 * q)
    cos_w0 = math.cos(w0)
    b0 = 1.0 + alpha * A
    b1 = -2.0 * cos_w0
    b2 = 1.0 - alpha * A
    a0 = 1.0 + alpha / A
    a1 = -2.0 * cos_w0
    a2 = 1.0 - alpha / A
    b = np.array([b0 / a0, b1 / a0, b2 / a0], dtype=np.float64)
    a = np.array([1.0, a1 / a0, a2 / a0], dtype=np.float64)
    return b, a


def _rms_compress(x: np.ndarray, sr: int, threshold_db: float = -20.0, ratio: float = 2.8, release_ms: float = 55.0) -> np.ndarray:
    alpha = math.exp(-1.0 / max(1.0, (release_ms / 1000.0) * sr))
    power = sps.lfilter([1.0 - alpha], [1.0, -alpha], (x.astype(np.float64) ** 2))
    env_db = 10.0 * np.log10(np.maximum(power, 1e-10))
    over_db = np.maximum(0.0, env_db - threshold_db)
    gain_reduction_db = over_db * (1.0 - 1.0 / ratio)
    gain = (10.0 ** (-gain_reduction_db / 20.0)).astype(np.float32)
    return x * gain


def _loudness_normalize(x: np.ndarray, target_rms_db: float = -18.0, ceiling_db: float = -1.5) -> np.ndarray:
    y = x.astype(np.float32).copy()
    active = y[np.abs(y) > (10.0 ** (-42.0 / 20.0))]
    ref = active if len(active) > 256 else y
    cur_rms = float(np.sqrt(np.mean(ref * ref))) + 1e-8
    target_rms = 10.0 ** (target_rms_db / 20.0)
    y *= (target_rms / cur_rms)

    ceiling = 10.0 ** (ceiling_db / 20.0)  # ~0.8414
    peak = float(np.max(np.abs(y))) if len(y) > 0 else 0.0
    if peak > ceiling:
        knee = ceiling * 0.85
        above = np.abs(y) > knee
        sign = np.sign(y[above])
        excess = (np.abs(y[above]) - knee) / max(1e-6, ceiling - knee)
        y[above] = sign * (knee + (ceiling - knee) * np.tanh(excess))
        max_after = float(np.max(np.abs(y)))
        if max_after > ceiling:
            y *= (ceiling / max_after)
    return y


def apply_analog_dsp(audio: np.ndarray, sr: int, dsp_profile: str, seed: int = 0) -> np.ndarray:
    """Applies WARD 0's studio analog radio / quarantine-booth intercom DSP and resamples to 22,050 Hz."""
    voice = trim_dead_air(audio, sr, rel_db=-48.0, lead_pad_ms=75.0, trail_pad_ms=240.0)
    if len(voice) == 0:
        raise ValueError("Cannot apply DSP to empty audio buffer.")

    rng = np.random.default_rng(seed % (2 ** 32 - 1))

    # Append post-speech digital silence BEFORE filtering & chamber reflections so filter ringing,
    # 11/23/37 ms booth reflections, and carrier/heat tails decay naturally instead of slamming into EOF.
    tail_sec = 0.190 if dsp_profile == "intercom_burn" else 0.185
    tail_pad_n = int(tail_sec * sr)
    voice_end_idx = len(voice)
    x = np.concatenate([voice, np.zeros(tail_pad_n, dtype=np.float32)])

    if dsp_profile in ("radio", "radio_ending"):
        # 4th-order Butterworth bandpass 340 - 2750 Hz + 1450 Hz (+2.5 dB) presence + light tanh drive 1.5
        sos_bp = sps.butter(4, [340.0, min(2750.0, 0.45 * sr)], btype="bandpass", fs=sr, output="sos")
        y = sps.sosfiltfilt(sos_bp, x).astype(np.float32)

        b_eq, a_eq = _biquad_peaking_eq(sr, 1450.0, gain_db=2.5, q=1.2)
        y = sps.lfilter(b_eq, a_eq, y).astype(np.float32)

        drive = 1.40 if dsp_profile == "radio_ending" else 1.50
        norm_pre = y / (float(np.max(np.abs(y))) + 1e-6)
        y = np.tanh(norm_pre * drive + 0.04) - math.tanh(0.04)
        y = sps.sosfiltfilt(sos_bp, y).astype(np.float32)
        y = _rms_compress(y, sr, threshold_db=-20.0, ratio=3.0, release_ms=52.0)
        y = _loudness_normalize(y, target_rms_db=-18.0, ceiling_db=-1.5)

        # Subtle band-limited radio static floor (-42 dB standard, -46 dB Trial 074 ending)
        static_db = -46.0 if dsp_profile == "radio_ending" else -42.0
        noise = rng.standard_normal(len(y)).astype(np.float32)
        noise = sps.sosfilt(sos_bp, noise).astype(np.float32)
        noise /= (float(np.sqrt(np.mean(noise * noise))) + 1e-8)
        noise *= (10.0 ** (static_db / 20.0))
        in_ramp_n = min(int(0.015 * sr), len(noise) // 8)
        if in_ramp_n > 1:
            noise[:in_ramp_n] *= np.linspace(0.0, 1.0, in_ramp_n, dtype=np.float32)
        y = _loudness_normalize(y + noise, target_rms_db=-18.0, ceiling_db=-1.5)

        # Gentle 35 ms fade-out strictly on the final appended carrier/decay tail (never over speech)
        end_fade_n = min(int(0.035 * sr), tail_pad_n)
        if end_fade_n > 1:
            cos_fade = 0.5 * (1.0 + np.cos(np.linspace(0.0, math.pi, end_fade_n, dtype=np.float32)))
            y[-end_fade_n:] *= cos_fade

    elif dsp_profile == "intercom_burn":
        # Full outcry finishes intact; chamber reflections + thermal roar extend ~190 ms past voice end,
        # then fade across the final 70 ms of that post-voice heat tail (never chopping the last word).
        sos_bp = sps.butter(4, [220.0, min(3300.0, 0.45 * sr)], btype="bandpass", fs=sr, output="sos")
        y = sps.sosfiltfilt(sos_bp, x).astype(np.float32)

        refl = np.zeros_like(y)
        for delay_ms, tap_gain in ((11.0, 0.55), (23.0, 0.34), (37.0, 0.20)):
            d = int((delay_ms / 1000.0) * sr)
            if d < len(y):
                refl[d:] += y[:-d] * tap_gain
        sos_lp = sps.butter(2, min(2200.0, 0.45 * sr), btype="lowpass", fs=sr, output="sos")
        refl = sps.sosfilt(sos_lp, refl).astype(np.float32)
        y = 0.88 * y + 0.12 * refl

        norm_pre = y / (float(np.max(np.abs(y))) + 1e-6)
        y = np.tanh(norm_pre * 2.2 + 0.06) - math.tanh(0.06)
        y = sps.sosfilt(sos_bp, y).astype(np.float32)
        y = _rms_compress(y, sr, threshold_db=-18.0, ratio=3.5, release_ms=42.0)

        # Low-end thermal rumble + subtle booth-mic heat crackle extending through the 190 ms post-voice tail
        rumble_raw = rng.standard_normal(len(y)).astype(np.float32)
        sos_rumble = sps.butter(2, [65.0, 195.0], btype="bandpass", fs=sr, output="sos")
        rumble = sps.sosfilt(sos_rumble, rumble_raw).astype(np.float32)
        rumble /= (float(np.sqrt(np.mean(rumble * rumble))) + 1e-8)

        crackle_raw = rng.standard_normal(len(y)).astype(np.float32)
        sos_crackle = sps.butter(2, [350.0, 1600.0], btype="bandpass", fs=sr, output="sos")
        crackle = np.clip(sps.sosfilt(sos_crackle, crackle_raw), -2.5, 2.5).astype(np.float32)
        crackle /= (float(np.sqrt(np.mean(crackle * crackle))) + 1e-8)

        # Swell thermal bed smoothly toward voice_end_idx and sustain across the 190 ms post-voice tail
        t_norm = np.minimum(1.0, np.arange(len(y), dtype=np.float32) / float(max(1, voice_end_idx)))
        swell = 0.15 + 0.85 * (t_norm ** 1.5)
        thermal_tail = (rumble * (10.0 ** (-27.5 / 20.0)) + crackle * (10.0 ** (-35.0 / 20.0))) * swell
        y = y + thermal_tail
        y = _loudness_normalize(y, target_rms_db=-16.8, ceiling_db=-1.5)

        # 70 ms fade-out strictly inside the trailing 190 ms thermal tail (~120 ms AFTER the voice ended)
        cut_n = min(int(0.070 * sr), tail_pad_n)
        if cut_n > 1:
            cos_fade = 0.5 * (1.0 + np.cos(np.linspace(0.0, math.pi, cut_n, dtype=np.float32)))
            y[-cut_n:] *= cos_fade

    else:  # "intercom" (Normal miner dialogue & Burn_Protest behind armored glass)
        sos_bp = sps.butter(4, [180.0, min(3800.0, 0.45 * sr)], btype="bandpass", fs=sr, output="sos")
        y = sps.sosfiltfilt(sos_bp, x).astype(np.float32)

        # Subtle tight steel booth early reflections (11 ms, 23 ms, 37 ms at ~10% wet mix, LP @ 2.2 kHz)
        refl = np.zeros_like(y)
        for delay_ms, tap_gain in ((11.0, 0.55), (23.0, 0.32), (37.0, 0.18)):
            d = int((delay_ms / 1000.0) * sr)
            if d < len(y):
                refl[d:] += y[:-d] * tap_gain
        sos_lp = sps.butter(2, min(2200.0, 0.45 * sr), btype="lowpass", fs=sr, output="sos")
        refl = sps.sosfilt(sos_lp, refl).astype(np.float32)
        y = 0.90 * y + 0.10 * refl

        norm_pre = y / (float(np.max(np.abs(y))) + 1e-6)
        y = np.tanh(norm_pre * 1.18)
        y = _rms_compress(y, sr, threshold_db=-20.0, ratio=2.3, release_ms=58.0)
        y = _loudness_normalize(y, target_rms_db=-18.0, ceiling_db=-1.5)

        # Gentle 35 ms fade-out strictly on the final appended chamber decay tail (never over speech)
        end_fade_n = min(int(0.035 * sr), tail_pad_n)
        if end_fade_n > 1:
            cos_fade = 0.5 * (1.0 + np.cos(np.linspace(0.0, math.pi, end_fade_n, dtype=np.float32)))
            y[-end_fade_n:] *= cos_fade

    if sr != EXPORT_SR:
        g = math.gcd(EXPORT_SR, sr)
        y = sps.resample_poly(y, EXPORT_SR // g, sr // g).astype(np.float32)

    hard_limit = 10.0 ** (-1.2 / 20.0)  # ~0.8710
    peak = float(np.max(np.abs(y))) if len(y) > 0 else 0.0
    if peak > hard_limit:
        y *= (hard_limit / peak)
    return y


# ============================================================================
# 5. Batch Synthesis, Reapply-DSP & Strict 101/101 Verification
# ============================================================================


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
        part2_key = normalize_resource_key("Resources/NarrativeAudio/Radio/radio_ending_trial_074_part2.wav")
        expected.add(part2_key[len("NarrativeAudio/") :] + ".wav")
    return expected


def resolve_entry_queries(entries: list[dict[str, Any]], queries: list[str]) -> list[dict[str, Any]]:
    by_id = {e["id"]: e for e in entries}
    matched: list[dict[str, Any]] = []
    seen: set[str] = set()

    for raw_q in queries:
        q = raw_q.strip().replace("\\", "/")
        if not q:
            continue
        found = by_id.get(q)
        if found is None:
            for e in entries:
                short_spk_slot = f"{e['speaker_id']}/{e['slot']}"
                radio_short = e["id"].split("/", 1)[-1] if e["id"].startswith("radio/") else ""
                if q in (short_spk_slot, radio_short, e["relative_wav_path"], e["unity_resource_key"]):
                    found = e
                    break
        if found is None:
            raise KeyError(f"Unknown clip identifier '{q}'. Check Tools/tts_gemini/ward0_gemini_manifest.json.")
        if found["id"] not in seen:
            seen.add(found["id"])
            matched.append(found)
    return matched


def run_synthesis_batch(
    client: Any,
    manifest: dict[str, Any],
    cast: dict[str, dict[str, Any]],
    target_entries: list[dict[str, Any]],
    raw_cache_dir: pathlib.Path,
    unity_out_dir: pathlib.Path,
    model: str = DEFAULT_MODEL,
    force: bool = False,
    style_extra: str = "",
    delay_sec: float = SEQUENTIAL_DELAY_SEC,
) -> None:
    total = len(target_entries)
    generated = 0
    cached_reused = 0
    t0 = time.time()

    for idx, entry in enumerate(target_entries, 1):
        rel_wav = entry["relative_wav_path"]
        raw_path = raw_cache_dir / rel_wav
        final_path = unity_out_dir / rel_wav
        spk_id = entry["speaker_id"]
        voice_info = cast[spk_id]
        voice_id = voice_info["voice_id"]

        style = entry["style_instruction"]
        if style_extra:
            style = f"{style} {style_extra.strip()}"

        if not force and raw_path.exists() and raw_path.stat().st_size > 1024:
            raw_audio, raw_sr = read_pcm_wav(raw_path)
            cached_reused += 1
            src_tag = "CACHE"
        else:
            if generated > 0 and delay_sec > 0:
                time.sleep(delay_sec)

            print(f"[{idx:3d}/{total:3d}] API -> {entry['id']} (voice={voice_info['display_name']} / {voice_id}) ...")
            raw_audio, raw_sr = synthesize_gemini_turn(
                client=client,
                model=model,
                transcript_text=entry["tts_text"],
                style_instruction=style,
                voice_id=voice_id,
                max_duration_sec=float(entry.get("max_duration_sec", MAX_CLIP_DURATION_SEC)),
            )
            if entry.get("enforce_dramatic_pause"):
                raw_audio = ensure_dramatic_pause(
                    raw_audio,
                    raw_sr,
                    entry=entry,
                    client=client,
                    model=model,
                    style_instruction=style,
                    voice_id=voice_id,
                )
            write_pcm16_wav(raw_path, raw_audio, raw_sr)
            generated += 1
            src_tag = "GEMINI"

        final_audio = apply_analog_dsp(
            raw_audio,
            raw_sr,
            dsp_profile=entry["dsp_profile"],
            seed=stable_clip_seed(entry["id"]),
        )
        write_pcm16_wav(final_path, final_audio, EXPORT_SR)
        dur = len(final_audio) / float(EXPORT_SR)
        peak = float(np.max(np.abs(final_audio)))
        print(f"          [{src_tag:6s}] -> {final_path.relative_to(REPO_ROOT)} ({dur:.2f}s, peak={peak:.3f}, dsp={entry['dsp_profile']})")

    elapsed = time.time() - t0
    print("\n" + "=" * 78)
    print(
        f"Batch complete in {elapsed:.1f}s | API synthesized: {generated} | "
        f"Reused raw cache: {cached_reused} | Output dir: {unity_out_dir}"
    )
    print("=" * 78)


def run_reapply_dsp(
    target_entries: list[dict[str, Any]],
    raw_cache_dir: pathlib.Path,
    unity_out_dir: pathlib.Path,
) -> int:
    processed = 0
    missing_raw: list[str] = []

    for entry in target_entries:
        rel_wav = entry["relative_wav_path"]
        raw_path = raw_cache_dir / rel_wav
        if not raw_path.exists():
            missing_raw.append(rel_wav)
            continue
        raw_audio, raw_sr = read_pcm_wav(raw_path)
        if entry.get("enforce_dramatic_pause"):
            raw_audio = ensure_dramatic_pause(raw_audio, raw_sr, entry=entry)
        final_audio = apply_analog_dsp(
            raw_audio,
            raw_sr,
            dsp_profile=entry["dsp_profile"],
            seed=stable_clip_seed(entry["id"]),
        )
        write_pcm16_wav(unity_out_dir / rel_wav, final_audio, EXPORT_SR)
        processed += 1

    print(f"Reapplied analog DSP on {processed}/{len(target_entries)} cached WAV(s) -> {unity_out_dir} (0 API calls).")
    if missing_raw:
        print(f"Skipped {len(missing_raw)} uncached clip(s) not yet in {raw_cache_dir}.")
    return 0 if processed > 0 else 1


def verify_unity_outputs(
    manifest: dict[str, Any],
    unity_out_dir: pathlib.Path,
) -> int:
    entries = manifest["entries"]
    manifest_paths = {e["relative_wav_path"] for e in entries}
    unity_paths = collect_expected_unity_paths(NARRATIVE_JSON_DIR)

    if unity_paths and manifest_paths != unity_paths:
        print("[FAIL] ward0_gemini_manifest.json <-> Unity Narrative JSON path mismatch!", file=sys.stderr)
        return 1

    missing: list[str] = []
    invalid: list[tuple[str, str]] = []
    durations: list[float] = []
    peaks: list[float] = []
    total_bytes = 0

    for entry in entries:
        rel = entry["relative_wav_path"]
        wav_file = unity_out_dir / rel
        if not wav_file.exists():
            missing.append(rel)
            continue

        total_bytes += wav_file.stat().st_size
        try:
            with wave.open(str(wav_file), "rb") as wf:
                n_ch = wf.getnchannels()
                sampw = wf.getsampwidth()
                fr = wf.getframerate()
                n_frames = wf.getnframes()
                comp = wf.getcomptype()
                raw_bytes = wf.readframes(n_frames)
        except Exception as exc:
            invalid.append((rel, f"corrupt WAV ({exc})"))
            continue

        dur = (n_frames / float(fr)) if fr > 0 else 0.0
        samples = np.frombuffer(raw_bytes[: len(raw_bytes) - (len(raw_bytes) % 2)], dtype="<i2").astype(np.float32) / 32768.0
        peak = float(np.max(np.abs(samples))) if len(samples) > 0 else 0.0
        rms = float(np.sqrt(np.mean(samples * samples))) if len(samples) > 0 else 0.0

        # Trailing garbage / stuck DC check on final 25 ms
        tail_n = min(len(samples), max(1, int(0.025 * fr)))
        tail_dc = abs(float(np.mean(samples[-tail_n:]))) if tail_n > 0 else 0.0

        errs: list[str] = []
        if fr != EXPORT_SR:
            errs.append(f"sr={fr}Hz!=22050Hz")
        if n_ch != 1:
            errs.append(f"channels={n_ch}!=1")
        if sampw != 2 or comp != "NONE":
            errs.append(f"pcm={sampw*8}bit/{comp}")
        if dur <= 0.40:
            errs.append(f"dur={dur:.3f}s<=0.40s")
        if dur > MAX_CLIP_DURATION_SEC:
            errs.append(f"runaway_dur={dur:.2f}s>{MAX_CLIP_DURATION_SEC:.1f}s")
        if peak > 0.99 or peak < 0.02:
            errs.append(f"peak={peak:.4f}")
        if rms < 0.003:
            errs.append(f"near_silent(rms={rms:.5f})")
        if tail_dc > 0.05:
            errs.append(f"tail_dc_offset={tail_dc:.3f}")

        if errs:
            invalid.append((rel, "; ".join(errs)))
        else:
            durations.append(dur)
            peaks.append(peak)

    total_mb = total_bytes / (1024.0 * 1024.0)
    print("\n" + "=" * 74)
    print("WARD 0 — GEMINI 3.8 TTS UNITY NARRATIVEAUDIO VERIFICATION REPORT")
    print("=" * 74)
    print(f"Target Unity directory : {unity_out_dir}")
    print(f"NormalizeResourceKey   : {'PASS (101/101 Unity JSON parity)' if unity_paths else 'SKIPPED'}")
    print(f"Valid WAV count        : {len(durations)} / {len(entries)}")
    print(f"Audio format           : {EXPORT_SR} Hz | Mono | 16-bit PCM")
    if durations:
        print(f"Duration range         : min={min(durations):.2f}s | max={max(durations):.2f}s | total={sum(durations)/60.0:.2f} min")
        print(f"Peak ceiling check     : max_peak={max(peaks):.4f} (<= 0.99, zero clipping)")
    print(f"Total installed size   : {total_mb:.2f} MB")

    if missing:
        print(f"\n[MISSING — {len(missing)} file(s)]:")
        for m in missing[:12]:
            print(f"  - {m}")
        if len(missing) > 12:
            print(f"  ... and {len(missing) - 12} more")

    if invalid:
        print(f"\n[INVALID — {len(invalid)} file(s)]:")
        for rel, err in invalid[:12]:
            print(f"  - {rel}: {err}")
        if len(invalid) > 12:
            print(f"  ... and {len(invalid) - 12} more")

    print("=" * 74)
    if len(durations) == len(entries) and not missing and not invalid:
        print("STATUS: PASS (101/101) — Ready for Unity automatic Resources.Load<AudioClip>()!")
        return 0
    print("STATUS: INCOMPLETE / FAIL — Run --all (or --only) to generate missing/invalid clips.")
    return 1


# ============================================================================
# 6. CLI Entrypoint
# ============================================================================


def build_arg_parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(
        description="WARD 0 Local Gemini 3.8 Flash TTS API Pipeline + Studio Analog DSP."
    )
    mode = p.add_mutually_exclusive_group(required=True)
    mode.add_argument("--resolve-voices", action="store_true", help="Query Extended Voice Library, lock Cruz/Neno/Nyla + 8 distinct voices, and write voice_cast_resolved.json.")
    mode.add_argument("--smoke", action="store_true", help="Synthesize and DSP-process 6 representative smoke-test WAVs.")
    mode.add_argument("--all", action="store_true", help="Synthesize and DSP-process all 101 WAVs (resumable via cache_raw/).")
    mode.add_argument("--only", type=str, help="Comma-separated clip IDs to synthesize/re-roll (e.g. '01_rauf_demir/Burn_Scream,radio/radio_s1_advisory').")
    mode.add_argument("--reapply-dsp", action="store_true", help="Re-run analog DSP locally from cache_raw/ with ZERO API calls.")
    mode.add_argument("--verify", action="store_true", help="Run strict 101/101 WAV & NormalizeResourceKey audit on Unity NarrativeAudio/.")

    p.add_argument("--force", action="store_true", help="Ignore cache_raw/ and re-synthesize via Gemini API.")
    p.add_argument("--style-extra", type=str, default="", help="Extra turn-level acting note appended to style_instruction (useful with --only).")
    p.add_argument("--filter-ids", type=str, default="", help="Optional comma-separated ID filter when running --reapply-dsp.")
    p.add_argument("--model", type=str, default=DEFAULT_MODEL, help=f"Gemini TTS model ID (default: {DEFAULT_MODEL}).")
    p.add_argument("--delay", type=float, default=SEQUENTIAL_DELAY_SEC, help=f"Polite delay in seconds between sequential API calls (default: {SEQUENTIAL_DELAY_SEC}).")
    p.add_argument("--manifest", type=pathlib.Path, default=DEFAULT_MANIFEST_PATH, help="Path to ward0_gemini_manifest.json.")
    p.add_argument("--voice-cast", type=pathlib.Path, default=DEFAULT_VOICE_CAST_PATH, help="Path to voice_cast_resolved.json.")
    p.add_argument("--cache-dir", type=pathlib.Path, default=DEFAULT_RAW_CACHE_DIR, help="Path to git-ignored raw WAV cache directory.")
    p.add_argument("--out-dir", type=pathlib.Path, default=DEFAULT_UNITY_AUDIO_DIR, help="Target Unity NarrativeAudio Resources directory.")
    return p


def main() -> int:
    parser = build_arg_parser()
    args = parser.parse_args()

    if not args.manifest.exists():
        print(f"[FAIL] Manifest not found: {args.manifest}", file=sys.stderr)
        return 1

    manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
    entries: list[dict[str, Any]] = manifest["entries"]

    if args.verify:
        return verify_unity_outputs(manifest, args.out_dir)

    if args.reapply_dsp:
        targets = (
            resolve_entry_queries(entries, [x for x in args.filter_ids.split(",") if x.strip()])
            if args.filter_ids.strip()
            else entries
        )
        return run_reapply_dsp(targets, args.cache_dir, args.out_dir)

    client = create_gemini_client()

    if args.resolve_voices:
        resolve_voice_cast(client, manifest, args.voice_cast)
        return 0

    cast = load_or_resolve_voice_cast(client, manifest, args.voice_cast)

    if args.smoke:
        targets = resolve_entry_queries(entries, SMOKE_TEST_IDS)
        run_synthesis_batch(
            client=client,
            manifest=manifest,
            cast=cast,
            target_entries=targets,
            raw_cache_dir=args.cache_dir,
            unity_out_dir=args.out_dir,
            model=args.model,
            force=args.force,
            style_extra=args.style_extra,
            delay_sec=args.delay,
        )
        return 0

    if args.only:
        queries = [x for x in args.only.split(",") if x.strip()]
        targets = resolve_entry_queries(entries, queries)
        run_synthesis_batch(
            client=client,
            manifest=manifest,
            cast=cast,
            target_entries=targets,
            raw_cache_dir=args.cache_dir,
            unity_out_dir=args.out_dir,
            model=args.model,
            force=True,  # --only is explicitly for generating / re-rolling specific takes
            style_extra=args.style_extra,
            delay_sec=args.delay,
        )
        return 0

    if args.all:
        run_synthesis_batch(
            client=client,
            manifest=manifest,
            cast=cast,
            target_entries=entries,
            raw_cache_dir=args.cache_dir,
            unity_out_dir=args.out_dir,
            model=args.model,
            force=args.force,
            style_extra=args.style_extra,
            delay_sec=args.delay,
        )
        return verify_unity_outputs(manifest, args.out_dir)

    return 0


if __name__ == "__main__":
    sys.exit(main())
