#!/usr/bin/env python3
"""
WARD 0 - Apocalyptic Cathedral-Mine Incinerator Horn Generator (offline, numpy + scipy).

Renders 3 escalating colossal blast-horn clips + 1 monumental furnace ignition roar as
44,100 Hz / 16-bit PCM stereo WAVs into Game/Assets/_Project/Resources/SFX/:

    sfx_incinerator_horn_01.wav   A1 root (55 Hz), root + fifth + octave brass stack
    sfx_incinerator_horn_02.wav   A1 root + dark minor-third / minor-sixth tension shimmer
    sfx_incinerator_horn_03.wav   G1 root (49 Hz), deeper/heavier finality + b9 dissonance
    sfx_incinerator_ignition.wav  sub-drop thump + blast-furnace roar + flame crackle

Design notes
- No muffling low-pass: brass harmonics bloom up to ~3.6-4.5 kHz via a time-varying "BRAAAM"
  low-pass sweep (380 Hz -> 3600 Hz over the 0.40 s attack, ominous breath during sustain,
  gentle close on release).
- Detuned multi-voice saw/brass unison (+/-5..11 cents), tanh brass saturation, horn-throat
  formant peaks, chest-rattling sine sub.
- Synthetic ~2.2 s RT60 cavern/cathedral IR (early shaft reflections + diffuse darkened tail),
  convolved via scipy.signal.fftconvolve at ~38% wet, decorrelated L/R.
- Voice-clarity sculpting: only a gentle -3.5 dB bell dip at 1.8 kHz (Q ~1.0) so Burn_Protest
  dialogue cuts through without killing the horn's grandeur.
- Peak-normalized to -1.0 dBFS, zero clipping. Fully deterministic (fixed seeds).

Usage:
    python Tools/AudioPipeline/generate_apocalyptic_horn.py [--out-dir PATH]
"""

from __future__ import annotations

import argparse
import math
import pathlib
import wave

import numpy as np
import scipy.signal as sps

SR = 44100
PEAK_DBFS = -1.0
REPO_ROOT = pathlib.Path(__file__).resolve().parent.parent.parent
DEFAULT_OUT_DIR = REPO_ROOT / "Game/Assets/_Project/Resources/SFX"


# ----------------------------------------------------------------------------- helpers

def cents(c: float) -> float:
    return 2.0 ** (c / 1200.0)


def peaking_sos(freq: float, gain_db: float, q: float) -> np.ndarray:
    a_lin = 10.0 ** (gain_db / 40.0)
    w0 = 2.0 * math.pi * freq / SR
    alpha = math.sin(w0) / (2.0 * q)
    cw = math.cos(w0)
    b = np.array([1 + alpha * a_lin, -2 * cw, 1 - alpha * a_lin])
    a = np.array([1 + alpha / a_lin, -2 * cw, 1 - alpha / a_lin])
    return np.concatenate([b / a[0], a / a[0]])[None, :]


def saw_from_freq(freq_curve: np.ndarray, phase0: float) -> np.ndarray:
    """Naive phase-accumulated sawtooth (fundamentals <= 200 Hz -> negligible audible aliasing after the LPF)."""
    phase = (phase0 + np.cumsum(freq_curve) / SR) % 1.0
    return 2.0 * phase - 1.0


def sine_from_freq(freq_curve: np.ndarray, phase0: float = 0.0) -> np.ndarray:
    return np.sin(2.0 * math.pi * (phase0 + np.cumsum(freq_curve) / SR))


def time_varying_lowpass(x: np.ndarray, cutoff_curve: np.ndarray, block: int = 128) -> np.ndarray:
    """2nd-order Butterworth low-pass whose cutoff follows cutoff_curve (block-updated, state carried)."""
    out = np.zeros_like(x)
    zi = np.zeros((1, 2))
    for start in range(0, len(x), block):
        end = min(len(x), start + block)
        fc = float(np.clip(np.mean(cutoff_curve[start:end]), 40.0, 0.45 * SR))
        sos = sps.butter(2, fc, btype="lowpass", fs=SR, output="sos")
        out[start:end], zi = sps.sosfilt(sos, x[start:end], zi=zi)
    return out


def cavern_ir(rt60: float, length: float, seed: int) -> np.ndarray:
    """Dense exponential-decay underground shaft / cathedral impulse response (mono)."""
    rng = np.random.default_rng(seed)
    n = int(length * SR)
    t = np.arange(n) / SR
    decay = np.exp(-6.9078 * t / rt60)
    noise = rng.standard_normal(n)
    # Progressive darkening: bright early tail crossfades into a dark (<3 kHz) late tail.
    bright = sps.sosfilt(sps.butter(2, 4200.0, btype="lowpass", fs=SR, output="sos"), noise)
    dark = sps.sosfilt(sps.butter(2, 1900.0, btype="lowpass", fs=SR, output="sos"), noise)
    mix = np.clip(t / 0.9, 0.0, 1.0)
    diffuse = (bright * (1.0 - mix) + dark * mix) * decay
    # Fade-in the diffuse field after a 22 ms pre-delay so early reflections read clearly.
    pre = int(0.022 * SR)
    diffuse[:pre] = 0.0
    ramp = int(0.060 * SR)
    diffuse[pre:pre + ramp] *= np.linspace(0.0, 1.0, ramp)
    ir = diffuse * 0.55
    # Early cavern reflections (shaft walls, gantries, distant galleries).
    for ms, g in ((17, 0.62), (29, 0.48), (43, 0.41), (61, 0.36), (83, 0.30), (109, 0.26),
                  (139, 0.22), (181, 0.18), (233, 0.15), (307, 0.12), (401, 0.09)):
        idx = int((ms + rng.uniform(-2.5, 2.5)) / 1000.0 * SR)
        if idx < n:
            ir[idx] += g * (1.0 if rng.random() > 0.3 else -1.0)
    ir[0] = 0.0
    return ir / (np.sqrt(np.sum(ir * ir)) + 1e-12)


def apply_reverb(dry: np.ndarray, wet_mix: float, rt60: float, seed: int) -> np.ndarray:
    """Returns stereo (n, 2): dry centre + decorrelated L/R cavern convolution."""
    ir_l = cavern_ir(rt60, rt60 * 1.15, seed)
    ir_r = cavern_ir(rt60, rt60 * 1.15, seed + 7919)
    n = len(dry) + len(ir_l)
    pad = np.concatenate([dry, np.zeros(len(ir_l))])
    wl = sps.fftconvolve(pad, ir_l)[:n]
    wr = sps.fftconvolve(pad, ir_r)[:n]
    dry_rms = np.sqrt(np.mean(dry * dry)) + 1e-12
    wet_rms = np.sqrt(np.mean(np.concatenate([wl, wr]) ** 2)) + 1e-12
    gain = dry_rms / wet_rms
    out = np.zeros((n, 2))
    out[:, 0] = pad * (1.0 - wet_mix) + wl * gain * wet_mix
    out[:, 1] = pad * (1.0 - wet_mix) + wr * gain * wet_mix
    return out


def finalize(stereo: np.ndarray, total_sec: float, tail_fade_sec: float = 0.45) -> np.ndarray:
    n = int(total_sec * SR)
    if len(stereo) < n:
        stereo = np.concatenate([stereo, np.zeros((n - len(stereo), 2))])
    stereo = stereo[:n].copy()
    # Voice-clarity bell dip (-3.5 dB @ 1.8 kHz, Q 1.0) - sculpt, never muffle.
    dip = peaking_sos(1800.0, -3.5, 1.0)
    stereo = sps.sosfilt(dip, stereo, axis=0)
    # Remove sub-sonic rumble below ~22 Hz.
    stereo = sps.sosfilt(sps.butter(2, 22.0, btype="highpass", fs=SR, output="sos"), stereo, axis=0)
    fade_n = int(tail_fade_sec * SR)
    stereo[-fade_n:] *= (0.5 * (1.0 + np.cos(np.linspace(0.0, math.pi, fade_n))))[:, None]
    stereo[:32] *= np.linspace(0.0, 1.0, 32)[:, None]
    peak = float(np.max(np.abs(stereo)))
    target = 10.0 ** (PEAK_DBFS / 20.0)
    return stereo * (target / (peak + 1e-12))


def write_wav16(path: pathlib.Path, stereo: np.ndarray) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    pcm = np.clip(np.round(stereo * 32767.0), -32767, 32767).astype("<i2")
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(SR)
        wf.writeframes(pcm.tobytes())


# ----------------------------------------------------------------------------- horn

HORN_SPECS = [
    # name, root Hz, chord (ratio, gain), body seconds, file seconds, seed, tension shimmer
    dict(name="sfx_incinerator_horn_01", root=55.0, body=1.85, total=2.75, seed=101,
         chord=[(1.0, 1.00), (1.4983, 0.70), (2.0, 0.62)], shimmer=[]),
    dict(name="sfx_incinerator_horn_02", root=55.0, body=1.95, total=2.95, seed=202,
         chord=[(1.0, 1.00), (1.4983, 0.72), (2.0, 0.64)],
         shimmer=[(2.3784, 0.22), (3.1748, 0.14)]),               # minor 3rd (C3) + minor 6th (F3)
    dict(name="sfx_incinerator_horn_03", root=49.0, body=2.10, total=3.20, seed=303,
         chord=[(1.0, 1.05), (1.4983, 0.74), (2.0, 0.66), (3.0, 0.28)],
         shimmer=[(2.1189, 0.24), (2.8284, 0.12)]),               # b9 (Ab2) + tritone (C#3) dread
]


def render_horn(spec: dict) -> np.ndarray:
    rng = np.random.default_rng(spec["seed"])
    body = spec["body"]
    attack, release = 0.40, 0.55
    n = int((body + 0.25) * SR)
    t = np.arange(n) / SR
    rel_start = body - release

    # Amplitude: slow brass swell, sustain with ominous 0.55 Hz breath, release.
    amp = np.clip(t / attack, 0.0, 1.0) ** 1.6
    breath = 1.0 + 0.07 * np.sin(2 * math.pi * 0.55 * t + 0.4) + 0.035 * np.sin(2 * math.pi * 1.7 * t)
    rel = np.where(t < rel_start, 1.0, np.clip(1.0 - (t - rel_start) / release, 0.0, 1.0) ** 1.4)
    amp = amp * breath * rel

    # Pitch: -35 cent scoop into the note, -6% sag as the air pressure dies.
    scoop = cents(-35.0 * np.exp(-t / 0.09))
    sag = np.where(t < rel_start, 1.0, 1.0 - 0.06 * np.clip((t - rel_start) / release, 0.0, 1.0) ** 1.3)
    pitch_env = scoop * sag

    # Detuned unison ensemble across the chord stack.
    detunes = [-11.0, -7.0, -5.0, 0.0, 5.0, 7.5, 11.0]
    stack = np.zeros(n)
    for ratio, gain in spec["chord"]:
        f = spec["root"] * ratio
        for d in detunes:
            vib = 1.0 + 0.0022 * np.sin(2 * math.pi * rng.uniform(4.2, 5.6) * t + rng.uniform(0, 6.28))
            stack += saw_from_freq(f * cents(d) * pitch_env * vib, rng.uniform()) * gain / len(detunes)

    # Tension shimmer (blast 2 & 3): enters late in the attack, quieter and slightly beating.
    shim = np.zeros(n)
    shim_env = np.clip((t - 0.30) / 0.6, 0.0, 1.0)
    for ratio, gain in spec["shimmer"]:
        for d in (-9.0, 0.0, 9.0):
            shim += saw_from_freq(spec["root"] * ratio * cents(d) * pitch_env, rng.uniform()) * gain / 3.0
    stack += shim * shim_env

    # Brass saturation (horn-throat overdrive).
    stack = np.tanh(stack * 2.1) / np.tanh(2.1)

    # Cinematic BRAAAM low-pass bloom: 380 -> 3600 Hz attack, breathing sustain, closing release.
    cutoff = 380.0 + (3600.0 - 380.0) * (np.clip(t / attack, 0.0, 1.0) ** 0.8)
    cutoff *= 1.0 + 0.12 * np.sin(2 * math.pi * 0.55 * t)
    cutoff = np.where(t < rel_start, cutoff,
                      cutoff * (1.0 - 0.72 * np.clip((t - rel_start) / release, 0.0, 1.0)))
    brass = time_varying_lowpass(stack, cutoff)

    # Horn-throat / bell formants (iron resonance) + top-end ceiling at ~4.5 kHz.
    for fc, g, q in ((310.0, 3.0, 1.4), (720.0, 2.5, 1.6), (1250.0, 2.0, 2.2), (2600.0, 1.5, 3.0)):
        brass = sps.sosfilt(peaking_sos(fc, g, q), brass)
    brass = sps.sosfilt(sps.butter(2, 4500.0, btype="lowpass", fs=SR, output="sos"), brass)

    # Chest-rattling sub (root sine + soft sub-octave on the final blast).
    sub = sine_from_freq(spec["root"] * pitch_env) * 0.55
    if spec["root"] < 52.0:
        sub += sine_from_freq(spec["root"] * 0.5 * pitch_env) * 0.18
    sub = np.tanh(sub * 1.4)

    # Pneumatic air-blast noise layer at onset.
    air = rng.standard_normal(n)
    air = sps.sosfilt(sps.butter(2, [600.0, 3800.0], btype="bandpass", fs=SR, output="sos"), air)
    air *= np.exp(-t / 0.12) * np.clip(t / 0.01, 0.0, 1.0) * 0.10

    dry = (brass * 0.78 + sub * 0.55 * np.clip(t / (attack * 0.7), 0.0, 1.0) * rel + air) * amp
    dry /= np.max(np.abs(dry)) + 1e-12
    wet = apply_reverb(dry, wet_mix=0.38, rt60=2.2, seed=spec["seed"] * 13)
    return finalize(wet, spec["total"], tail_fade_sec=0.50)


# ----------------------------------------------------------------------------- ignition

def render_ignition(total: float = 2.8, seed: int = 909) -> np.ndarray:
    rng = np.random.default_rng(seed)
    n = int(2.2 * SR)
    t = np.arange(n) / SR

    # Sub-drop: 95 Hz -> 27 Hz pressure collapse.
    f_drop = 27.0 + 68.0 * np.exp(-t / 0.28)
    drop = np.tanh(sine_from_freq(f_drop) * 1.8) * np.exp(-t / 0.95) * np.clip(t / 0.004, 0.0, 1.0)

    # Whoomp transient (gas front igniting).
    whoomp_noise = rng.standard_normal(n)
    whoomp = sps.sosfilt(sps.butter(2, 260.0, btype="lowpass", fs=SR, output="sos"), whoomp_noise)
    whoomp *= np.exp(-t / 0.07) * 3.2

    # Blast-furnace roar: low-mid noise swelling then settling, with a slow cutoff bloom.
    roar_raw = rng.standard_normal(n)
    roar_cut = 300.0 + 2900.0 * np.clip(t / 0.25, 0.0, 1.0) * np.exp(-np.maximum(0.0, t - 0.25) / 1.4) + 350.0
    roar = time_varying_lowpass(roar_raw, roar_cut)
    roar = sps.sosfilt(sps.butter(1, 70.0, btype="highpass", fs=SR, output="sos"), roar)
    roar_env = np.clip(t / 0.18, 0.0, 1.0) * (0.55 + 0.45 * np.exp(-t / 0.6)) * np.clip((2.2 - t) / 1.2, 0.0, 1.0)
    roar_flutter = 1.0 + 0.18 * sps.sosfilt(sps.butter(1, 9.0, btype="lowpass", fs=SR, output="sos"),
                                            rng.standard_normal(n)) * 6.0
    roar *= roar_env * np.clip(roar_flutter, 0.5, 1.6) * 0.9

    # Flame crackle: sparse sharp bandpassed pops.
    crackle = np.zeros(n)
    pops = rng.uniform(0.08, 2.0, 70)
    for p in pops:
        i0 = int(p * SR)
        ln = int(rng.uniform(0.002, 0.009) * SR)
        if i0 + ln < n:
            crackle[i0:i0 + ln] += rng.standard_normal(ln) * np.exp(-np.arange(ln) / (ln / 3.0)) * rng.uniform(0.2, 0.7)
    crackle = sps.sosfilt(sps.butter(2, [1200.0, 5200.0], btype="bandpass", fs=SR, output="sos"), crackle)
    crackle *= np.clip(t / 0.2, 0.0, 1.0)

    dry = drop * 0.95 + whoomp * 0.55 + roar * 0.75 + crackle * 0.35
    dry /= np.max(np.abs(dry)) + 1e-12
    wet = apply_reverb(dry, wet_mix=0.34, rt60=2.0, seed=seed * 13)
    return finalize(wet, total, tail_fade_sec=0.55)


# ----------------------------------------------------------------------------- main

def main() -> int:
    ap = argparse.ArgumentParser(description="Render WARD 0 apocalyptic incinerator horn + ignition SFX.")
    ap.add_argument("--out-dir", type=pathlib.Path, default=DEFAULT_OUT_DIR)
    args = ap.parse_args()

    for spec in HORN_SPECS:
        audio = render_horn(spec)
        path = args.out_dir / f"{spec['name']}.wav"
        write_wav16(path, audio)
        print(f"Wrote {path} ({len(audio) / SR:.2f}s, peak={np.max(np.abs(audio)):.4f})")

    ign = render_ignition()
    path = args.out_dir / "sfx_incinerator_ignition.wav"
    write_wav16(path, ign)
    print(f"Wrote {path} ({len(ign) / SR:.2f}s, peak={np.max(np.abs(ign)):.4f})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
