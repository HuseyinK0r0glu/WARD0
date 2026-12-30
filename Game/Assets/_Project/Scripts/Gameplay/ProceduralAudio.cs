using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>Synthesised analog/industrial sound effects so WARD 0 has grounded tactile audio feedback.</summary>
    public static class ProceduralAudio
    {
        const int Rate = 22050;
        static readonly Dictionary<string, AudioClip> cache = new Dictionary<string, AudioClip>();

        static AudioClip Make(string name, float seconds, System.Func<float, int, float> gen, bool loop = false)
        {
            if (cache.TryGetValue(name, out var c) && c != null) return c;
            int n = Mathf.CeilToInt(seconds * Rate); var d = new float[n];
            for (int i = 0; i < n; i++) d[i] = Mathf.Clamp(gen(i / (float)Rate, i), -1f, 1f);
            c = AudioClip.Create(name, n, 1, Rate, false); c.SetData(d, 0); cache[name] = c; return c;
        }

        static float Noise(int i, int seed) { unchecked { int h = i * 374761393 + seed * 668265263; h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xFFFF) / 32768f - 1f; } }

        public static AudioClip Step(int variant)
        {
            float lp = 0f;
            return Make("step" + (variant % 3), 0.16f, (t, i) => { lp += (Noise(i, 3 + variant % 3) - lp) * 0.18f; return lp * Mathf.Exp(-t * 28f) * 1.6f + Mathf.Sin(t * 95f * 6.28f) * Mathf.Exp(-t * 40f) * 0.35f; });
        }

        public static AudioClip Drone()
        {
            float lp = 0f;
            return Make("drone", 12f, (t, i) =>
            {
                lp += (Noise(i, 9) - lp) * 0.012f;
                float s = Mathf.Sin(t * 41f * 6.2832f) * 0.28f + Mathf.Sin(t * 61.5f * 6.2832f) * 0.18f + Mathf.Sin(t * 83f * 6.2832f) * 0.08f;
                float swell = 0.65f + 0.35f * Mathf.Sin(t / 12f * 6.2832f * 2f);
                return (s + lp * 6f) * swell * 0.55f;
            }, true);
        }

        public static AudioClip Hiss()
        {
            float b = 0f;
            return Make("hiss", 3f, (t, i) => { float n = Noise(i, 5); b += (n - b) * 0.3f; return (n - b) * 0.7f * Mathf.Clamp01(t * 6f) * Mathf.Clamp01((3f - t) * 3f); });
        }

        public static AudioClip Heartbeat()
        {
            return Make("heart", 0.9f, (t, i) =>
            {
                float a = Mathf.Sin(t * 58f * 6.2832f) * Mathf.Exp(-Mathf.Pow((t - 0.05f) * 22f, 2f));
                float b = Mathf.Sin(t * 50f * 6.2832f) * Mathf.Exp(-Mathf.Pow((t - 0.28f) * 22f, 2f)) * 0.7f;
                return (a + b) * 0.9f;
            });
        }

        public static AudioClip Clank()
        {
            return Make("clank", 1.2f, (t, i) => (Mathf.Sin(t * 180f * 6.2832f) + Mathf.Sin(t * 311f * 6.2832f) * 0.7f + Mathf.Sin(t * 571f * 6.2832f) * 0.4f) * Mathf.Exp(-t * 5f) * 0.45f + Noise(i, 4) * Mathf.Exp(-t * 60f) * 0.5f);
        }

        public static AudioClip Beep()
        {
            return Make("beep", 0.35f, (t, i) => Mathf.Sign(Mathf.Sin(t * 880f * 6.2832f)) * 0.3f * Mathf.Clamp01((0.35f - t) * 10f) * Mathf.Clamp01(t * 200f));
        }

        /// <summary>
        /// Heavy, dread-inducing industrial blast-furnace / containment klaxon blast (~1.24-1.36s).
        /// Uses a low brass fundamental (116.5-123.5 Hz) + sub-octave (58 Hz) + dissonant tritone/minor-second
        /// split-reed cluster with pneumatic release pitch sag, low-passed below ~680 Hz with Cell A metallic
        /// slapback echo so the miner's panicked Burn_Protest voice (800-3300 Hz) remains razor-clear on top.
        /// </summary>
        public static AudioClip IncineratorKlaxonBlast(int blastIndex)
        {
            int idx = Mathf.Clamp(blastIndex, 0, 2);
            float[] baseFreqs = { 116.5f, 120.0f, 123.5f };
            float[] durations = { 1.24f, 1.30f, 1.38f };
            float f0Base = baseFreqs[idx];
            float dur = durations[idx];
            float tailStart = dur - 0.30f;

            // Pre-render dry low-passed horn buffer first so we can add authentic 3-tap steel-chamber slapback echo
            string clipName = "inc_klaxon_" + idx;
            if (cache.TryGetValue(clipName, out var existing) && existing != null) return existing;

            int n = Mathf.CeilToInt(dur * Rate);
            var dry = new float[n];
            float p0 = 0f, pSub = 0f, pMin2 = 0f, pTritone = 0f, pFifth = 0f;
            float lp1 = 0f, lp2 = 0f;
            const float twoPi = 6.2831853f;
            float dtSample = 1f / Rate;

            for (int i = 0; i < n; i++)
            {
                float t = i * dtSample;
                bool inHorn = t <= tailStart;

                // Pneumatic pressure envelope: heavy 55 ms brass swell, sustained pressure with 5.5 Hz reed throb,
                // then 110 ms valve shutoff sag into chamber echo tail.
                float attack = Mathf.Clamp01(t / 0.055f);
                float release = t < (tailStart - 0.11f) ? 1f : Mathf.Clamp01((tailStart - t) / 0.11f);
                float env = inHorn ? (attack * release) : 0f;

                // Slight pneumatic pitch rise on attack and ominous -7% pitch sag as air valve closes
                float sag = t > (tailStart - 0.18f) ? Mathf.Clamp01((t - (tailStart - 0.18f)) / 0.18f) : 0f;
                float pitchMult = (1f - 0.03f * (1f - attack)) * (1f - 0.075f * sag * sag);
                float f0 = f0Base * pitchMult;

                p0 = (p0 + f0 * dtSample) % 1f;
                pSub = (pSub + (f0 * 0.5f) * dtSample) % 1f;
                pMin2 = (pMin2 + (f0 * 1.0595f) * dtSample) % 1f;     // dissonant minor-second industrial reed beat
                pTritone = (pTritone + (f0 * 1.4142f) * dtSample) % 1f; // tritone containment alarm tension
                pFifth = (pFifth + (f0 * 1.498f) * dtSample) % 1f;

                // Band-rich brassy saw/pulse blend
                float saw0 = (p0 * 2f - 1f) * 0.52f + Mathf.Sin(p0 * twoPi) * 0.38f;
                float sub = Mathf.Sin(pSub * twoPi) * 0.42f;
                float reedBeat = (pMin2 * 2f - 1f) * 0.24f;
                float tritone = (Mathf.Sin(pTritone * twoPi) * 0.26f + (pTritone * 2f - 1f) * 0.16f);
                float fifth = Mathf.Sin(pFifth * twoPi) * 0.16f;
                float grit = Noise(i, 151 + idx * 13) * 0.08f;

                float throb = 0.88f + 0.12f * Mathf.Sin(t * 5.8f * twoPi);
                float raw = (saw0 + sub + reedBeat + tritone + fifth + grit) * env * throb;

                // Warm brass waveshaper saturation
                float driven = raw * 1.85f;
                float shaped = driven / (1f + Mathf.Abs(driven) * 0.75f);

                // 2-pole low-pass around ~680 Hz so 800-3300 Hz speech formants stay wide open for Burn_Protest
                const float cutoffCoeff = 0.175f;
                lp1 += (shaped - lp1) * cutoffCoeff;
                lp2 += (lp1 - lp2) * cutoffCoeff;
                dry[i] = lp2;
            }

            // Apply 3-tap metallic Cell A chamber slapback resonance (38 ms, 79 ms, 134 ms) + smooth end taper
            var outBuf = new float[n];
            int d1 = Mathf.RoundToInt(0.038f * Rate);
            int d2 = Mathf.RoundToInt(0.079f * Rate);
            int d3 = Mathf.RoundToInt(0.134f * Rate);
            for (int i = 0; i < n; i++)
            {
                float t = i * dtSample;
                float s = dry[i];
                if (i >= d1) s += dry[i - d1] * 0.30f;
                if (i >= d2) s += dry[i - d2] * 0.19f;
                if (i >= d3) s += dry[i - d3] * 0.11f;
                float endFade = Mathf.Clamp01((dur - t) / 0.045f);
                outBuf[i] = Mathf.Clamp(s * 0.78f * endFade, -1f, 1f);
            }

            var clip = AudioClip.Create(clipName, n, 1, Rate, false);
            clip.SetData(outBuf, 0);
            cache[clipName] = clip;
            return clip;
        }

        // ------------------------------------------------------------ Offline-rendered cinematic SFX (Resources/SFX)

        public const string SfxResourceFolder = "SFX/";
        static readonly string[] IncineratorHornResourceNames =
        {
            "sfx_incinerator_horn_01", "sfx_incinerator_horn_02", "sfx_incinerator_horn_03"
        };
        static readonly Dictionary<string, AudioClip> resourceCache = new Dictionary<string, AudioClip>();
        static readonly HashSet<string> missingResources = new HashSet<string>();

        /// <summary>Loads (and caches) an offline-rendered SFX clip from Resources/SFX; returns null if absent.</summary>
        public static AudioClip LoadSfx(string resourceName)
        {
            if (string.IsNullOrEmpty(resourceName)) return null;
            if (resourceCache.TryGetValue(resourceName, out var c) && c != null) return c;
            if (missingResources.Contains(resourceName)) return null;
            c = Resources.Load<AudioClip>(SfxResourceFolder + resourceName);
            if (c != null) resourceCache[resourceName] = c;
            else
            {
                missingResources.Add(resourceName);
                Debug.LogWarning("[ProceduralAudio] Missing Resources/" + SfxResourceFolder + resourceName + " - using procedural fallback.");
            }
            return c;
        }

        /// <summary>
        /// Apocalyptic cathedral-mine incinerator horn blast (0..2, escalating). Prefers the offline-rendered
        /// 44.1 kHz WAVs from Tools/AudioPipeline/generate_apocalyptic_horn.py, falling back to the procedural klaxon.
        /// </summary>
        public static AudioClip IncineratorHorn(int blastIndex)
        {
            int idx = Mathf.Clamp(blastIndex, 0, IncineratorHornResourceNames.Length - 1);
            var clip = LoadSfx(IncineratorHornResourceNames[idx]);
            return clip != null ? clip : IncineratorKlaxonBlast(idx);
        }

        /// <summary>Monumental furnace ignition sub-drop/roar WAV, falling back to the procedural ignition thump.</summary>
        public static AudioClip IncineratorIgnition()
        {
            var clip = LoadSfx("sfx_incinerator_ignition");
            return clip != null ? clip : FurnaceIgnitionThump();
        }

        /// <summary>Deep low-end pressurized blast-furnace ignition thump layered with Whoosh() when flames fire.</summary>
        public static AudioClip FurnaceIgnitionThump()
        {
            float lp = 0f;
            return Make("furnace_ignition_thump", 0.95f, (t, i) =>
            {
                float n = Noise(i, 163);
                lp += (n - lp) * 0.09f;
                float freq = 46f + 68f * Mathf.Exp(-t * 9.5f);
                float thump = Mathf.Sin(t * freq * 6.2832f) * Mathf.Exp(-t * 5.2f) * 0.85f;
                float roar = lp * 2.4f * Mathf.Clamp01(t * 24f) * Mathf.Exp(-t * 2.6f);
                return (thump + roar) * Mathf.Clamp01((0.95f - t) * 10f);
            });
        }

        /// <summary>Legacy short warning beep retained for backward compatibility.</summary>
        public static AudioClip IncineratorWarningBeep(int stepIndex)
        {
            int idx = Mathf.Clamp(stepIndex, 0, 3);
            float[] freqs = { 880f, 930f, 985f, 1040f };
            float hz = freqs[idx];
            const float dur = 0.16f;
            return Make("inc_warn_" + idx, dur, (t, i) =>
            {
                float env = Mathf.Clamp01(t * 140f) * Mathf.Clamp01((dur - t) * 28f);
                float tone = Mathf.Sin(t * hz * 6.2832f) * 0.72f + Mathf.Sign(Mathf.Sin(t * hz * 6.2832f)) * 0.18f;
                return tone * env * 0.36f;
            });
        }

        public static AudioClip Alarm()
        {
            return Make("alarm", 2f, (t, i) => { float f = 520f + 260f * Mathf.Sin(t * 3.14159f); return Mathf.Sign(Mathf.Sin(t * f * 6.2832f)) * 0.22f * Mathf.Clamp01((2f - t) * 4f); });
        }

        public static AudioClip Growl()
        {
            float lp = 0f;
            return Make("growl", 1.6f, (t, i) =>
            {
                float f = 62f + 18f * Mathf.Sin(t * 9f); float saw = (t * f % 1f) * 2f - 1f; lp += (Noise(i, 17) - lp) * 0.08f;
                return (saw * 0.5f + lp * 2f) * (0.5f + 0.5f * Mathf.Sin(t * 28f)) * Mathf.Sin(t / 1.6f * 3.14159f) * 0.8f;
            });
        }

        public static AudioClip Rumble()
        {
            float lp = 0f;
            return Make("rumble", 4f, (t, i) => { lp += (Noise(i, 31) - lp) * 0.02f; return (lp * 7f + Mathf.Sin(t * 34f * 6.2832f) * 0.3f) * Mathf.Clamp01(t * 2f) * Mathf.Clamp01((4f - t) * 2f); });
        }

        public static AudioClip Whoosh()
        {
            float b = 0f;
            return Make("whoosh", 1.4f, (t, i) => { float n = Noise(i, 8); b += (n - b) * (0.1f + 0.3f * t / 1.4f); return b * 2.2f * Mathf.Sin(t / 1.4f * 3.14159f); });
        }

        // ------------------------------------------------------------ Targeted Industrial & Tactile SFX

        /// <summary>Layered brittle tempered-glass shatter burst with staggered shard tinkles (infected ambush breach).</summary>
        public static AudioClip GlassShatter()
        {
            float hpState = 0f;
            float[] shardTimes = { 0.015f, 0.035f, 0.062f, 0.095f, 0.14f, 0.185f, 0.24f, 0.31f, 0.38f, 0.46f, 0.54f, 0.63f, 0.74f, 0.86f };
            float[] shardHz    = { 2480f,  3620f,  4910f,  2950f,  5420f, 3180f,  4260f, 6120f, 2740f, 4680f, 3890f, 5210f, 3410f, 4490f };
            float[] shardDecay = { 34f,    42f,    52f,    30f,    58f,   36f,    44f,   62f,   32f,   46f,   40f,   54f,   38f,   48f };

            return Make("glass_shatter", 1.25f, (t, i) =>
            {
                float n = Noise(i, 73);
                hpState += (n - hpState) * 0.55f;
                float hp = n - hpState;

                // Initial tempered-glass stress crack + explosive burst
                float impact = hp * Mathf.Exp(-t * 18f) * 1.15f
                    + (Mathf.Sin(t * 2180f * 6.2832f) * 0.4f + Mathf.Sin(t * 3490f * 6.2832f) * 0.3f) * Mathf.Exp(-t * 42f)
                    + Mathf.Sin(t * 135f * 6.2832f) * Mathf.Exp(-t * 26f) * 0.35f;

                // Fine raining glass scatter noise
                float rain = hp * Mathf.Clamp01((t - 0.03f) * 14f) * Mathf.Exp(-t * 2.8f) * 0.34f;

                // Staggered shard pings
                float shards = 0f;
                for (int s = 0; s < shardTimes.Length; s++)
                {
                    float dt = t - shardTimes[s];
                    if (dt <= 0f || dt > 0.25f) continue;
                    float amp = 0.24f * (1f - s * 0.045f);
                    float env = Mathf.Exp(-dt * shardDecay[s]);
                    float tone = Mathf.Sin(dt * shardHz[s] * 6.2832f) + 0.45f * Mathf.Sin(dt * shardHz[s] * 1.37f * 6.2832f);
                    shards += tone * env * amp;
                }
                return (impact + rain + shards) * Mathf.Clamp01((1.25f - t) * 8f);
            });
        }

        /// <summary>Crisp muted VHF analog radio squelch burst at the start of a Dispatch transmission.</summary>
        public static AudioClip RadioSquelchStart()
        {
            float lp = 0f, hp = 0f;
            return Make("radio_squelch_start", 0.22f, (t, i) =>
            {
                float n = Noise(i, 41);
                hp += (n - hp) * 0.24f;
                float band = n - hp;
                lp += (band - lp) * 0.42f;
                float env = Mathf.Clamp01(t * 160f) * Mathf.Exp(-t * 13f);
                float keyClick = Mathf.Sin(t * 1080f * 6.2832f) * Mathf.Exp(-t * 85f) * 0.28f;
                float thump = Mathf.Sin(t * 190f * 6.2832f) * Mathf.Exp(-t * 55f) * 0.22f;
                return (lp * 1.15f * env + keyClick + thump) * Mathf.Clamp01((0.22f - t) * 28f);
            });
        }

        /// <summary>Crisp analog radio squelch tail and mic release click at the end of a Dispatch transmission.</summary>
        public static AudioClip RadioSquelchEnd()
        {
            float lp = 0f, hp = 0f;
            return Make("radio_squelch_end", 0.19f, (t, i) =>
            {
                float n = Noise(i, 47);
                hp += (n - hp) * 0.22f;
                float band = n - hp;
                lp += (band - lp) * 0.36f;
                float env = Mathf.Clamp01(t * 120f) * Mathf.Exp(-t * 16f);
                float relClick = (t > 0.08f) ? Mathf.Sin((t - 0.08f) * 155f * 6.2832f) * Mathf.Exp(-(t - 0.08f) * 65f) * 0.30f : 0f;
                return (lp * 1.05f * env + relClick) * Mathf.Clamp01((0.19f - t) * 32f);
            });
        }

        /// <summary>Soft low-passed booth glass intercom push-to-talk click when a miner begins speaking.</summary>
        public static AudioClip IntercomClick()
        {
            float lp = 0f;
            return Make("intercom_click", 0.11f, (t, i) =>
            {
                float n = Noise(i, 53);
                lp += (n - lp) * 0.18f;
                float click = lp * Mathf.Exp(-t * 68f) * 1.1f;
                float body = (Mathf.Sin(t * 255f * 6.2832f) * 0.45f + Mathf.Sin(t * 510f * 6.2832f) * 0.25f) * Mathf.Exp(-t * 48f);
                return (click + body * 0.55f) * Mathf.Clamp01(t * 240f) * Mathf.Clamp01((0.11f - t) * 40f);
            });
        }

        /// <summary>Crisp electromagnetic latch engage click + rising suppressor coil hum when Cell A containment arms to GREEN.</summary>
        public static AudioClip InterlockArm()
        {
            float lp = 0f;
            return Make("interlock_arm", 0.36f, (t, i) =>
            {
                float n = Noise(i, 59);
                lp += (n - lp) * 0.22f;
                // Crisp magnetic bolt lock snap at t = 0
                float snap = (Mathf.Sin(t * 210f * 6.2832f) * 0.55f + Mathf.Sin(t * 620f * 6.2832f) * 0.32f) * Mathf.Exp(-t * 36f)
                    + lp * Mathf.Exp(-t * 58f) * 0.70f;
                // Rising suppressor charge hum (75 Hz -> 165 Hz) settling cleanly
                float dt = Mathf.Max(0f, t - 0.03f);
                float freq = 165f - 90f * Mathf.Exp(-dt * 9.5f);
                float hum = (Mathf.Sin(dt * freq * 6.2832f) * 0.34f + Mathf.Sin(dt * freq * 2f * 6.2832f) * 0.14f)
                    * Mathf.Clamp01(dt * 24f) * Mathf.Exp(-dt * 5.2f);
                return (snap * 0.72f + hum * 0.65f) * Mathf.Clamp01((0.36f - t) * 18f);
            });
        }

        /// <summary>Heavy low-frequency electromagnetic relay clunk + power-down drop when CLEAR disarms Cell A interlock.</summary>
        public static AudioClip InterlockDisarm()
        {
            float lp = 0f;
            return Make("interlock_disarm", 0.72f, (t, i) =>
            {
                float n = Noise(i, 61);
                lp += (n - lp) * 0.14f;
                // Heavy solenoid bolt release thud
                float clunk = (Mathf.Sin(t * 82f * 6.2832f) * 0.75f + Mathf.Sin(t * 158f * 6.2832f) * 0.45f) * Mathf.Exp(-t * 19f)
                    + lp * Mathf.Exp(-t * 36f) * 0.9f;
                // Secondary metallic latch snap at t = 0.07s
                float latch = (t > 0.07f) ? (Mathf.Sin((t - 0.07f) * 390f * 6.2832f) * 0.35f + lp * 0.5f) * Mathf.Exp(-(t - 0.07f) * 42f) : 0f;
                // Descending coil power-down drop (210 Hz -> 52 Hz)
                float dt = Mathf.Max(0f, t - 0.04f);
                float freq = 52f + 158f * Mathf.Exp(-dt * 4.2f);
                float drop = (Mathf.Sin(dt * freq * 6.2832f) * 0.45f + Mathf.Sin(dt * freq * 2f * 6.2832f) * 0.15f)
                    * Mathf.Clamp01(dt * 28f) * Mathf.Exp(-dt * 3.4f);
                return (clunk * 0.72f + latch * 0.45f + drop * 0.55f) * Mathf.Clamp01((0.72f - t) * 10f);
            });
        }

        /// <summary>Heavy cast-iron industrial lever throw and mechanical latch clank for INCINERATE.</summary>
        public static AudioClip LeverPull()
        {
            float lp = 0f;
            return Make("lever_pull", 0.36f, (t, i) =>
            {
                float n = Noise(i, 67);
                lp += (n - lp) * 0.22f;
                float scrape = lp * Mathf.Clamp01(t * 16f) * Mathf.Clamp01((0.26f - t) * 12f) * 0.55f;
                float latch = (t > 0.21f)
                    ? ((Mathf.Sin((t - 0.21f) * 195f * 6.2832f) * 0.6f + Mathf.Sin((t - 0.21f) * 465f * 6.2832f) * 0.35f) * Mathf.Exp(-(t - 0.21f) * 24f) + lp * Mathf.Exp(-(t - 0.21f) * 45f) * 0.7f)
                    : 0f;
                return (scrape + latch * 0.85f) * Mathf.Clamp01((0.36f - t) * 18f);
            });
        }

        /// <summary>Grounded heavy metal/bakelite handheld instrument pickup or side-table dock thud.</summary>
        public static AudioClip ToolHandle(bool pickup)
        {
            float lp = 0f;
            if (pickup)
            {
                return Make("tool_pickup", 0.17f, (t, i) =>
                {
                    float n = Noise(i, 79);
                    lp += (n - lp) * 0.20f;
                    float lift = lp * Mathf.Exp(-t * 32f) * 0.85f;
                    float body = (Mathf.Sin(t * 165f * 6.2832f) * 0.45f + Mathf.Sin(t * 420f * 6.2832f) * 0.25f) * Mathf.Exp(-t * 38f);
                    return (lift + body * 0.6f) * Mathf.Clamp01(t * 180f) * Mathf.Clamp01((0.17f - t) * 28f);
                });
            }
            return Make("tool_dock", 0.20f, (t, i) =>
            {
                float n = Noise(i, 83);
                lp += (n - lp) * 0.15f;
                float thud1 = (Mathf.Sin(t * 112f * 6.2832f) * 0.75f + Mathf.Sin(t * 245f * 6.2832f) * 0.3f) * Mathf.Exp(-t * 28f) + lp * Mathf.Exp(-t * 42f) * 0.75f;
                float thud2 = (t > 0.068f) ? Mathf.Sin((t - 0.068f) * 140f * 6.2832f) * Mathf.Exp(-(t - 0.068f) * 42f) * 0.35f : 0f;
                return (thud1 * 0.75f + thud2) * Mathf.Clamp01(t * 220f) * Mathf.Clamp01((0.20f - t) * 24f);
            });
        }

        /// <summary>Subtle loopable analog transformer hum while holding Thermal Scanner LMB.</summary>
        public static AudioClip ThermalScanHum()
        {
            const float dur = 1.0f; // Exact integer cycles of 60 / 120 / 180 Hz for seamless looping.
            return Make("thermal_hum", dur, (t, i) =>
            {
                float h = Mathf.Sin(t * 60f * 6.2832f) * 0.45f
                    + Mathf.Sin(t * 120f * 6.2832f) * 0.32f
                    + Mathf.Sin(t * 180f * 6.2832f) * 0.16f
                    + Mathf.Sin(t * 300f * 6.2832f) * 0.07f;
                float pulse = 0.88f + 0.12f * Mathf.Sin(t * 4f * 6.2832f);
                return h * pulse * 0.35f;
            }, true);
        }

        /// <summary>Crisp muted vintage instrument lock-on confirmation tick/chime for Thermal Scanner.</summary>
        public static AudioClip ThermalLockChime()
        {
            float lp = 0f;
            return Make("thermal_lock", 0.22f, (t, i) =>
            {
                float n = Noise(i, 89);
                lp += (n - lp) * 0.25f;
                float tick = lp * Mathf.Exp(-t * 95f) * 0.55f;
                float chime = (Mathf.Sin(t * 1160f * 6.2832f) * 0.52f + Mathf.Sin(t * 1740f * 6.2832f) * 0.18f) * Mathf.Exp(-t * 18f);
                return (tick + chime * 0.55f) * Mathf.Clamp01(t * 220f) * Mathf.Clamp01((0.22f - t) * 24f);
            });
        }

        /// <summary>Sharp mechanical metal toggle switch snap for UV Inspection Lamp.</summary>
        public static AudioClip UVSwitchSnap(bool on)
        {
            float hp = 0f;
            float hiHz = on ? 1480f : 980f;
            float loHz = on ? 360f : 230f;
            int seed = on ? 97 : 101;
            return Make(on ? "uv_snap_on" : "uv_snap_off", 0.13f, (t, i) =>
            {
                float n = Noise(i, seed);
                hp += (n - hp) * 0.45f;
                float snap = (n - hp) * Mathf.Exp(-t * 85f) * 0.95f;
                float spring = (Mathf.Sin(t * hiHz * 6.2832f) * 0.4f + Mathf.Sin(t * loHz * 6.2832f) * 0.45f) * Mathf.Exp(-t * 58f);
                return (snap + spring * 0.65f) * Mathf.Clamp01(t * 280f) * Mathf.Clamp01((0.13f - t) * 35f);
            });
        }

        /// <summary>Brief 0.26s vintage fluorescent/Wood's lamp starter arc crackle synced to the double-flicker curve.</summary>
        public static AudioClip UVStarterCrackle()
        {
            float hp = 0f;
            return Make("uv_starter_crackle", 0.26f, (t, i) =>
            {
                float n = Noise(i, 107);
                hp += (n - hp) * 0.52f;
                float fizz = n - hp;
                // Two arc strikes matching EvaluateStarterCurve (0.01..0.05s and 0.10..0.15s)
                float s1 = (t >= 0.008f && t <= 0.052f) ? Mathf.Sin((t - 0.008f) / 0.044f * 3.14159f) : 0f;
                float s2 = (t >= 0.095f && t <= 0.150f) ? Mathf.Sin((t - 0.095f) / 0.055f * 3.14159f) : 0f;
                float arc = fizz * (s1 * 0.85f + s2 * 1.0f) * 0.9f;
                float ballast = (Mathf.Sin(t * 120f * 6.2832f) * 0.35f + Mathf.Sin(t * 240f * 6.2832f) * 0.15f)
                    * Mathf.Clamp01((t - 0.14f) * 10f) * 0.35f;
                return (arc + ballast) * Mathf.Clamp01((0.26f - t) * 20f);
            });
        }

        /// <summary>0.80s wet/vacuum mechanical syringe plunger draw and end-stop click for Blood Extractor.</summary>
        public static AudioClip SyringeDraw()
        {
            float lp = 0f, hp = 0f;
            return Make("syringe_draw", 0.80f, (t, i) =>
            {
                float n = Noise(i, 113);
                hp += (n - hp) * 0.16f;
                float mid = n - hp;
                lp += (mid - lp) * 0.26f;

                // Smooth vacuum suction + rubber gasket draw texture
                float drawEnv = Mathf.Clamp01(t * 12f) * Mathf.Clamp01((0.76f - t) * 16f);
                float wetMod = 0.65f + 0.35f * Mathf.Sin(t * 22f + Mathf.Sin(t * 7f) * 1.8f);
                float suction = lp * drawEnv * wetMod * 1.05f;
                float rubber = Mathf.Sin(t * (280f + t * 90f) * 6.2832f) * drawEnv * 0.08f;

                // Crisp brass plunger detent click at t = 0.74s
                float detent = (t > 0.73f)
                    ? (Mathf.Sin((t - 0.73f) * 520f * 6.2832f) * 0.45f + lp * 0.55f) * Mathf.Exp(-(t - 0.73f) * 62f)
                    : 0f;
                return (suction + rubber + detent * 0.65f) * Mathf.Clamp01((0.80f - t) * 24f);
            });
        }

        /// <summary>Subtle low cloth/gear rustle and muffled inhale during the first-person Wake-Up intro rise.</summary>
        public static AudioClip WakeUpRustle()
        {
            float lp = 0f, hp = 0f;
            return Make("wakeup_rustle", 1.65f, (t, i) =>
            {
                float n = Noise(i, 127);
                hp += (n - hp) * 0.08f;
                float band = n - hp;
                lp += (band - lp) * 0.15f;

                // Two soft fabric/gear weight-shift swells + gentle muffled inhale
                float cloth1 = Mathf.Exp(-Mathf.Pow((t - 0.32f) * 3.4f, 2f)) * 0.55f;
                float cloth2 = Mathf.Exp(-Mathf.Pow((t - 1.18f) * 2.9f, 2f)) * 0.65f;
                float inhale = Mathf.Exp(-Mathf.Pow((t - 0.74f) * 3.2f, 2f)) * 0.42f;
                float breathTone = Mathf.Sin(t * 310f * 6.2832f) * 0.04f * inhale;
                return (lp * (cloth1 + cloth2 + inhale) * 1.15f + breathTone) * Mathf.Clamp01(t * 8f) * Mathf.Clamp01((1.65f - t) * 6f);
            });
        }

        /// <summary>Seamlessly loopable faint pressurized toxic gas seepage hiss for mine gas pockets.</summary>
        public static AudioClip ToxicGasLoop()
        {
            const float dur = 3.0f;
            float lp = 0f, hp = 0f;
            return Make("toxic_gas_loop", dur, (t, i) =>
            {
                float n = Noise(i, 139);
                hp += (n - hp) * 0.18f;
                float band = n - hp;
                lp += (band - lp) * 0.30f;

                // Gentle periodic valve surge (exact integer cycles over 3.0s for click-free looping)
                float surge = 0.78f + 0.22f * Mathf.Sin(t / dur * 6.2832f * 2f);
                float pipe = Mathf.Sin(t * 94f * 6.2832f) * 0.07f;
                float edge = Mathf.Clamp01(t * 14f) * Mathf.Clamp01((dur - t) * 14f);
                return (lp * 0.85f * surge + pipe) * (0.25f + 0.75f * edge);
            }, true);
        }

        /// <summary>Subtle tactile cardstock / clipboard paper slide and crinkle when opening or closing a desk dossier.</summary>
        public static AudioClip PaperRustle(bool open)
        {
            float lp = 0f, hp = 0f;
            int seed = open ? 149 : 157;
            float pitchBias = open ? 0.34f : 0.26f;
            return Make(open ? "paper_open" : "paper_close", 0.20f, (t, i) =>
            {
                float n = Noise(i, seed);
                hp += (n - hp) * 0.22f;
                float band = n - hp;
                lp += (band - lp) * pitchBias;

                float swish1 = Mathf.Exp(-Mathf.Pow((t - 0.038f) * 26f, 2f)) * 0.85f;
                float swish2 = Mathf.Exp(-Mathf.Pow((t - 0.105f) * 20f, 2f)) * 0.50f;
                float tap = open
                    ? Mathf.Sin(t * 240f * 6.2832f) * Mathf.Exp(-t * 70f) * 0.14f
                    : ((t > 0.08f) ? Mathf.Sin((t - 0.08f) * 175f * 6.2832f) * Mathf.Exp(-(t - 0.08f) * 65f) * 0.18f : 0f);
                return (lp * (swish1 + swish2) * 1.25f + tap) * Mathf.Clamp01(t * 160f) * Mathf.Clamp01((0.20f - t) * 28f);
            });
        }

        /// <summary>Generates every synthesised clip once, one per frame, so none of them hitches the frame it is first heard in.</summary>
        public static IEnumerator PrewarmRoutine()
        {
            var all = new System.Func<AudioClip>[]
            {
                Drone, Beep, Clank, Hiss, Rumble, Alarm, Whoosh, Growl, Heartbeat,
                GlassShatter, RadioSquelchStart, RadioSquelchEnd, IntercomClick, InterlockArm, InterlockDisarm, LeverPull,
                () => ToolHandle(true), () => ToolHandle(false),
                () => PaperRustle(true), () => PaperRustle(false),
                ThermalScanHum, ThermalLockChime,
                () => UVSwitchSnap(true), () => UVSwitchSnap(false), UVStarterCrackle,
                SyringeDraw, WakeUpRustle, ToxicGasLoop,
                () => IncineratorKlaxonBlast(0), () => IncineratorKlaxonBlast(1), () => IncineratorKlaxonBlast(2),
                FurnaceIgnitionThump,
                () => Step(0), () => Step(1), () => Step(2)
            };
            foreach (var make in all) { make(); yield return null; }
        }

        /// <summary>Plays a one-shot 3D sound at a position.</summary>
        public static AudioSource PlayAt(AudioClip clip, Vector3 pos, float volume = 1f, float maxDistance = 20f, float pitch = 1f)
        {
            if (clip == null) return null;
            var go = new GameObject("SFX_" + clip.name); go.transform.position = pos;
            var a = go.AddComponent<AudioSource>(); a.clip = clip; a.volume = volume; a.pitch = pitch; a.spatialBlend = 1f; a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 1.5f; a.maxDistance = maxDistance;
            a.Play(); Object.Destroy(go, clip.length / Mathf.Max(0.2f, pitch) + 0.2f);
            return a;
        }

        /// <summary>Plays a non-positional sound.</summary>
        public static void Play2D(AudioClip clip, float volume = 1f)
        {
            if (clip == null) return;
            var go = new GameObject("SFX2D_" + clip.name); var a = go.AddComponent<AudioSource>(); a.clip = clip; a.volume = volume; a.spatialBlend = 0f; a.Play(); Object.Destroy(go, clip.length + 0.2f);
        }
    }
}
