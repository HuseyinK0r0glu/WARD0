using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Dual-source sanity: a permanent baseline (lost by incinerating innocents) and a temporary decay (toxic gas)
    /// that clears when the player is back in the safe booth. Effective sanity = baseline - decay.
    /// Threshold tiers drive the URP post-processing, camera sway, movement penalty and hallucination sounds.
    /// </summary>
    public class SanitySystem : MonoBehaviour
    {
        public static SanitySystem Instance { get; private set; }

        [Header("Values (0-100)")]
        [SerializeField] private float baseline = 100f;
        [SerializeField] private float decay;
        [SerializeField] private float gasDrainPerSecond = 2.2f;
        [SerializeField] private float incinerateInnocentLoss = 22f;

        [Header("Tier thresholds (effective sanity below which the tier starts)")]
        [SerializeField] private float tier1 = 75f;
        [SerializeField] private float tier2 = 50f;
        [SerializeField] private float tier3 = 25f;

        [Header("Post processing")]
        [SerializeField] private Volume volume;

        private Vignette _vig; private ChromaticAberration _ca; private FilmGrain _grain; private ColorAdjustments _col; private LensDistortion _lens;
        private int _gasSources; private float _heartT;
        private float _endingDistressOverride = -1f;
        private AudioSource _gasLoopSource;
        private bool _gasPaused;

        public float Baseline => baseline;
        public float Decay => decay;
        public float Effective => Mathf.Clamp(baseline - decay, 0f, 100f);
        public bool InGas => _gasSources > 0 || _endingDistressOverride > 0.01f;
        public int Tier => _endingDistressOverride >= 0f
            ? (_endingDistressOverride >= 0.75f ? 3 : (_endingDistressOverride >= 0.50f ? 2 : (_endingDistressOverride >= 0.25f ? 1 : 0)))
            : (Effective < tier3 ? 3 : (Effective < tier2 ? 2 : (Effective < tier1 ? 1 : 0)));
        /// <summary>Effective sanity (0-100) below which tier 1 / 2 / 3 starts. Read by the HUD to place the bar's segment breaks.</summary>
        public float Tier1Threshold => tier1;
        public float Tier2Threshold => tier2;
        public float Tier3Threshold => tier3;
        /// <summary>0 (fine) .. 1 (broken)</summary>
        public float Distress => _endingDistressOverride >= 0f ? Mathf.Clamp01(_endingDistressOverride) : (1f - Effective / 100f);

        private void Awake()
        {
            Instance = this;
            ApplyDifficulty(RunSaveStore.GetDifficulty());
            if (volume != null && volume.profile != null)
            {
                volume.profile.TryGet(out _vig); volume.profile.TryGet(out _ca); volume.profile.TryGet(out _grain); volume.profile.TryGet(out _col); volume.profile.TryGet(out _lens);
            }
            EnsureGasLoopSource();
        }

        private void EnsureGasLoopSource()
        {
            if (_gasLoopSource != null) return;
            var g = new GameObject("ToxicGasAmbience");
            g.transform.SetParent(transform, false);
            _gasLoopSource = g.AddComponent<AudioSource>();
            _gasLoopSource.clip = ProceduralAudio.ToxicGasLoop();
            _gasLoopSource.loop = true;
            _gasLoopSource.playOnAwake = false;
            _gasLoopSource.spatialBlend = 0f;
            _gasLoopSource.volume = 0f;
        }

        private void OnDisable()
        {
            _gasPaused = false;
            if (_gasLoopSource != null)
            {
                _gasLoopSource.volume = 0f;
                _gasLoopSource.Stop();
            }
        }

        public void ApplyDifficulty(GameDifficulty difficulty)
        {
            gasDrainPerSecond = RunSaveStore.GetGasDecayPerSecond(difficulty);
            incinerateInnocentLoss = RunSaveStore.GetWrongfulBurnPenalty(difficulty);
        }

        public void RestorePermanentBaseline(float savedBaseline)
        {
            baseline = Mathf.Clamp(savedBaseline, 0f, 100f);
            decay = 0f;
            _gasSources = 0;
            _endingDistressOverride = -1f;
        }

        public void EnterGas() => _gasSources++;
        public void ExitGas() => _gasSources = Mathf.Max(0, _gasSources - 1);
        public void LoseBaseline(float amount) { baseline = Mathf.Max(0f, baseline - amount); }
        public void PunishInnocentIncineration() => LoseBaseline(incinerateInnocentLoss);
        /// <summary>Called when the player returns to the safe booth: temporary decay is cleared while permanent baseline persists across shifts.</summary>
        public void ClearTemporaryDecay() { decay = 0f; _gasSources = 0; }
        /// <summary>Called only when starting a full new run (not between shifts): restores permanent baseline to 100.</summary>
        public void ResetFullRun() { baseline = 100f; decay = 0f; _gasSources = 0; _endingDistressOverride = -1f; }
        /// <summary>Drives URP gas/sanity distortion smoothly toward Tier 3 during the Trial 074 ending without altering baseline sanity.</summary>
        public void SetEndingDistressRamp(float t01) { _endingDistressOverride = Mathf.Clamp01(t01); }

        private void Update()
        {
            if (_gasSources > 0) decay = Mathf.Min(100f, decay + gasDrainPerSecond * Time.deltaTime);
            Apply();
            UpdateToxicGasAmbience();
            if (Tier >= 3)
            {
                _heartT -= Time.deltaTime;
                if (_heartT <= 0f) { _heartT = 1.05f; ProceduralAudio.Play2D(ProceduralAudio.Heartbeat(), 0.5f); }
            }
        }

        private void UpdateToxicGasAmbience()
        {
            if (_gasLoopSource == null) return;
            // Strictly active only inside mine GasZones (_gasSources > 0); completely silent upstairs.
            bool paused = PauseMenuOverlay.IsPaused || Time.timeScale <= 0.0001f;
            bool inMineGas = _gasSources > 0 && !paused
                && !MainMenuOverlay.IsOpen && !WakeUpIntroSequence.IsPlaying && !EndingSequenceController.IsEndingActive;
            float targetVol = inMineGas ? Mathf.Lerp(0.11f, 0.24f, Mathf.Clamp01(decay / 65f)) : 0f;

            if (paused)
            {
                if (_gasLoopSource.isPlaying)
                {
                    _gasLoopSource.Pause();
                    _gasPaused = true;
                }
                return;
            }
            if (_gasPaused)
            {
                _gasPaused = false;
                if (targetVol > 0.002f) _gasLoopSource.UnPause();
                else { _gasLoopSource.volume = 0f; _gasLoopSource.Stop(); return; }
            }
            if (targetVol > 0.002f && !_gasLoopSource.isPlaying)
            {
                _gasLoopSource.volume = 0f;
                _gasLoopSource.Play();
            }
            _gasLoopSource.volume = Mathf.MoveTowards(_gasLoopSource.volume, targetVol, Time.deltaTime * 0.45f);
            if (targetVol <= 0.001f && _gasLoopSource.volume <= 0.001f && _gasLoopSource.isPlaying)
                _gasLoopSource.Stop();
        }

        private void Apply()
        {
            float d = Distress; int tier = Tier;
            if (_vig != null) { _vig.active = true; _vig.intensity.Override(Mathf.Lerp(0.28f, 0.62f, d) + (_gasSources > 0 ? 0.08f : 0f)); _vig.smoothness.Override(0.55f); }
            if (_ca != null) { _ca.active = true; _ca.intensity.Override(tier >= 2 ? Mathf.Lerp(0.15f, 0.8f, d) : 0f); }
            if (_grain != null) { _grain.active = true; _grain.intensity.Override(Mathf.Lerp(0.15f, 0.65f, d)); }
            if (_col != null) { _col.active = true; _col.saturation.Override(Mathf.Lerp(0f, -55f, d)); }
            if (_lens != null) { _lens.active = tier >= 3; _lens.intensity.Override(-0.18f - 0.12f * Mathf.Sin(Time.time * 0.9f)); }
        }
    }
}
