using System;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>Core thermal reading category for handheld thermal triage.</summary>
    public enum ThermalState
    {
        /// <summary>Healthy baseline human core temperature (~36.3 - 36.9 C).</summary>
        Normal = 0,
        /// <summary>Occupational cold exposure false-positive (~32.0 - 34.2 C, e.g., elevator draft / sump water).</summary>
        Hypothermia = 1,
        /// <summary>Infection thermal collapse (~0.0 - 1.8 C).</summary>
        ZeroCore = 2
    }

    /// <summary>UV-reactive hidden surface anomaly pattern revealed only inside the UV inspection beam.</summary>
    public enum UVAnomalyType
    {
        None = 0,
        /// <summary>Branching pale-cyan bioluminescent vein network across face, neck, and hands (infection cue).</summary>
        NeurotoxicVeins = 1,
        /// <summary>Clustered parallel pale-violet / bruised scratch striations around neck, cheeks, and forearms (infection cue).</summary>
        SelfScratchMarks = 2,
        /// <summary>Irregular matte-fluorescent blotches/spatter on torso uniform and lower face (occupational false-positive).</summary>
        ChemicalSplash = 3
    }

    /// <summary>Deterministic infection syndromes matching docs/Narrative/02_Symptom_Matrix.json.</summary>
    public enum InfectionSyndrome
    {
        None = 0,
        Syndrome_ThermalCollapse = 1,
        Syndrome_RespNeuro = 2,
        Syndrome_Hematologic = 3
    }

    /// <summary>Hematology blood panel state aligned with docs/Narrative/02_Symptom_Matrix.json.</summary>
    public enum BloodState
    {
        /// <summary>Normal hematology; no neurotoxin or occupational toxin detected.</summary>
        Clear = 0,
        /// <summary>Occupational false-positive (blasting CO/dust on Mert Aslan; industrial coolant/solvent on Ibrahim Kaya).</summary>
        OccupationalTrace = 1,
        /// <summary>Confirmed hematologic infection (Syndrome_Hematologic hemolysis / neurotoxin positive).</summary>
        NeurotoxinPositive = 2
    }

    /// <summary>
    /// Deterministic diagnostic data hook attached to a <see cref="MinerSubject"/>.
    /// Drives handheld Thermal Scanner temperatures and URP UV-reactive reveal patterns so the
    /// full symptom matrix can feed into it directly without refactoring.
    /// Includes Inspector overrides and context menus for immediate Play Mode verification.
    /// </summary>
    [DisallowMultipleComponent]
    public class MinerDiagnosticProfile : MonoBehaviour
    {
        [Header("Resolved Diagnostic Profile (Read-Only Unless Overridden)")]
        [SerializeField] private string characterId = "";
        [SerializeField] private InfectionSyndrome assignedSyndrome = InfectionSyndrome.None;
        [SerializeField] private bool xrayAnomaly = false;
        [SerializeField] private bool ecgAnomaly = false;
        [SerializeField] private ThermalState thermalState = ThermalState.Normal;
        [SerializeField] private float bodyTemperatureCelsius = 36.6f;
        [SerializeField] private UVAnomalyType uvAnomalyType = UVAnomalyType.None;
        [SerializeField, Range(0f, 1f)] private float uvAnomalyIntensity = 0f;
        [SerializeField] private BloodState bloodState = BloodState.Clear;
        [SerializeField] private float patternSeed = 1f;

        [Header("Play Mode / Inspector Override (For Testing)")]
        [Tooltip("Enable to force custom 5-channel diagnostic values directly from the Inspector.")]
        [SerializeField] private bool useInspectorOverride = false;
        [SerializeField] private bool overrideXRayAnomaly = false;
        [SerializeField] private bool overrideEcgAnomaly = false;
        [SerializeField] private ThermalState overrideThermalState = ThermalState.ZeroCore;
        [SerializeField] private float overrideTemperatureCelsius = 0.8f;
        [SerializeField] private UVAnomalyType overrideUVAnomalyType = UVAnomalyType.NeurotoxicVeins;
        [SerializeField, Range(0f, 1f)] private float overrideUVAnomalyIntensity = 0.9f;
        [SerializeField] private BloodState overrideBloodState = BloodState.Clear;

        /// <summary>Raised whenever diagnostic values change (initial setup or Inspector override).</summary>
        public event Action<MinerDiagnosticProfile> OnProfileChanged;

        public string CharacterId => characterId;
        public InfectionSyndrome AssignedSyndrome => assignedSyndrome;
        public bool XRayAnomaly => useInspectorOverride ? overrideXRayAnomaly : xrayAnomaly;
        public bool EcgAnomaly => useInspectorOverride ? overrideEcgAnomaly : ecgAnomaly;
        public ThermalState ThermalState => useInspectorOverride ? overrideThermalState : thermalState;
        public float BodyTemperatureCelsius => useInspectorOverride ? overrideTemperatureCelsius : bodyTemperatureCelsius;
        public UVAnomalyType UVAnomalyType => useInspectorOverride ? overrideUVAnomalyType : uvAnomalyType;
        public float UVAnomalyIntensity => useInspectorOverride ? overrideUVAnomalyIntensity : uvAnomalyIntensity;
        public BloodState BloodState => useInspectorOverride ? overrideBloodState : bloodState;
        public float PatternSeed => patternSeed;
        public bool IsInitialized { get; private set; }

        /// <summary>
        /// Returns the miner's body temperature with subtle realistic IR sensor micro-jitter (+/- 0.1 C).
        /// </summary>
        public float SampleTemperatureCelsius(float time)
        {
            float baseTemp = BodyTemperatureCelsius;
            float jitter = (Mathf.Sin(time * 7.3f + patternSeed * 1.7f) * 0.6f + Mathf.Sin(time * 17.9f + patternSeed * 3.1f) * 0.4f) * 0.1f;
            return Mathf.Max(0f, baseTemp + jitter);
        }

        /// <summary>Applies a complete 5-channel deterministic assignment from <see cref="SymptomMatrixEngine"/>.</summary>
        public void ApplyAssignment(MinerSymptomAssignment assignment)
        {
            if (assignment == null) return;
            ApplyProfile(
                assignment.CharacterId,
                assignment.Syndrome,
                assignment.ThermalState,
                assignment.BodyTemperatureCelsius,
                assignment.UVAnomalyType,
                assignment.UVAnomalyIntensity,
                assignment.PatternSeed,
                assignment.BloodState,
                assignment.XRayPositive,
                assignment.EcgPositive);
        }

        /// <summary>
        /// Explicit programmatic setter for the deterministic symptom matrix / ShiftManager.
        /// </summary>
        public void ApplyProfile(
            string id,
            InfectionSyndrome syndrome,
            ThermalState thermal,
            float tempCelsius,
            UVAnomalyType uvType,
            float uvIntensity,
            float seed,
            BloodState blood = BloodState.Clear,
            bool xray = false,
            bool ecg = false)
        {
            characterId = id ?? "";
            assignedSyndrome = syndrome;
            xrayAnomaly = xray;
            ecgAnomaly = ecg;
            thermalState = thermal;
            bodyTemperatureCelsius = Mathf.Max(0f, tempCelsius);
            uvAnomalyType = uvType;
            uvAnomalyIntensity = uvType == UVAnomalyType.None ? 0f : Mathf.Clamp01(uvIntensity);
            bloodState = blood;
            patternSeed = seed;
            IsInitialized = true;
            OnProfileChanged?.Invoke(this);
        }

        /// <summary>
        /// Deterministic fallback assignment aligned with docs/Narrative/02_Symptom_Matrix.json
        /// so Thermal states (Normal, Hypothermia, ZeroCore) and all 3 UV patterns are immediately testable.
        /// </summary>
        public void InitializeDeterministicFallback(bool infected, int spawnIndex)
        {
            string id = ResolveCharacterId(gameObject.name);
            int hash = StableHash(id);
            var rng = new System.Random(hash ^ ((spawnIndex + 1) * 48611));
            float seed = (float)(rng.NextDouble() * 97.0 + 1.0);

            bool hasThermalTrap = HasOccupationalThermalTrap(id);
            bool hasUVTrap = HasOccupationalUVTrap(id);
            bool hasBloodTrap = HasOccupationalBloodTrap(id);
            bool hasXRayTrap = HasOccupationalXRayTrap(id);
            bool hasEcgTrap = HasOccupationalEcgTrap(id);

            InfectionSyndrome syndrome = InfectionSyndrome.None;
            ThermalState thermal;
            float temp;
            UVAnomalyType uvType;
            float uvIntensity;
            BloodState blood;

            if (!infected)
            {
                if (hasThermalTrap)
                {
                    thermal = ThermalState.Hypothermia;
                    temp = Range(rng, 32.0f, 34.2f);
                }
                else
                {
                    thermal = ThermalState.Normal;
                    temp = Range(rng, 36.3f, 36.9f);
                }

                if (hasUVTrap)
                {
                    uvType = UVAnomalyType.ChemicalSplash;
                    uvIntensity = Range(rng, 0.78f, 0.94f);
                }
                else
                {
                    uvType = UVAnomalyType.None;
                    uvIntensity = 0f;
                }

                blood = hasBloodTrap ? BloodState.OccupationalTrace : BloodState.Clear;
                ApplyProfile(id, syndrome, thermal, temp, uvType, uvIntensity, seed, blood, hasXRayTrap, hasEcgTrap);
                return;
            }
            else
            {
                // Cycle deterministically across the 3 syndromes starting with ThermalCollapse so the
                // first infected miner showcases both ZeroCore thermal collapse and a UV anomaly.
                int mod = ((spawnIndex % 3) + 3) % 3;
                syndrome = mod == 0
                    ? InfectionSyndrome.Syndrome_ThermalCollapse
                    : (mod == 1 ? InfectionSyndrome.Syndrome_RespNeuro : InfectionSyndrome.Syndrome_Hematologic);

                bool thermalCollapse = syndrome == InfectionSyndrome.Syndrome_ThermalCollapse
                    || syndrome == InfectionSyndrome.Syndrome_Hematologic;
                bool uvInfected = syndrome == InfectionSyndrome.Syndrome_ThermalCollapse
                    || syndrome == InfectionSyndrome.Syndrome_RespNeuro;
                bool bloodInfected = syndrome == InfectionSyndrome.Syndrome_Hematologic;

                if (thermalCollapse)
                {
                    thermal = ThermalState.ZeroCore;
                    temp = Range(rng, 0.0f, 1.8f);
                }
                else if (hasThermalTrap)
                {
                    thermal = ThermalState.Hypothermia;
                    temp = Range(rng, 32.0f, 34.2f);
                }
                else
                {
                    thermal = ThermalState.Normal;
                    temp = Range(rng, 36.3f, 36.9f);
                }

                if (uvInfected)
                {
                    uvType = ((hash + spawnIndex) & 1) == 0
                        ? UVAnomalyType.NeurotoxicVeins
                        : UVAnomalyType.SelfScratchMarks;
                    uvIntensity = Range(rng, 0.85f, 1.0f);
                }
                else if (hasUVTrap)
                {
                    uvType = UVAnomalyType.ChemicalSplash;
                    uvIntensity = Range(rng, 0.78f, 0.94f);
                }
                else
                {
                    uvType = UVAnomalyType.None;
                    uvIntensity = 0f;
                }

                blood = bloodInfected
                    ? BloodState.NeurotoxinPositive
                    : (hasBloodTrap ? BloodState.OccupationalTrace : BloodState.Clear);

                bool xrayInf = syndrome == InfectionSyndrome.Syndrome_RespNeuro || syndrome == InfectionSyndrome.Syndrome_Hematologic;
                bool ecgInf = syndrome == InfectionSyndrome.Syndrome_ThermalCollapse || syndrome == InfectionSyndrome.Syndrome_RespNeuro;
                ApplyProfile(id, syndrome, thermal, temp, uvType, uvIntensity, seed, blood, hasXRayTrap || xrayInf, hasEcgTrap || ecgInf);
                return;
            }
        }

        private void OnValidate()
        {
            overrideTemperatureCelsius = Mathf.Max(0f, overrideTemperatureCelsius);
            bodyTemperatureCelsius = Mathf.Max(0f, bodyTemperatureCelsius);
            if (Application.isPlaying) OnProfileChanged?.Invoke(this);
        }

        // ------------------------------------------------------------ Inspector Debug Context Menus
        [ContextMenu("Debug/Force Normal (36.6 C) + No UV")]
        private void DebugForceNormal()
        {
            useInspectorOverride = true;
            overrideThermalState = ThermalState.Normal;
            overrideTemperatureCelsius = 36.6f;
            overrideUVAnomalyType = UVAnomalyType.None;
            overrideUVAnomalyIntensity = 0f;
            OnProfileChanged?.Invoke(this);
        }

        [ContextMenu("Debug/Force Hypothermia (33.1 C) + ChemicalSplash")]
        private void DebugForceHypothermiaSplash()
        {
            useInspectorOverride = true;
            overrideThermalState = ThermalState.Hypothermia;
            overrideTemperatureCelsius = 33.1f;
            overrideUVAnomalyType = UVAnomalyType.ChemicalSplash;
            overrideUVAnomalyIntensity = 0.9f;
            OnProfileChanged?.Invoke(this);
        }

        [ContextMenu("Debug/Force ZeroCore (0.6 C) + NeurotoxicVeins")]
        private void DebugForceZeroCoreVeins()
        {
            useInspectorOverride = true;
            overrideThermalState = ThermalState.ZeroCore;
            overrideTemperatureCelsius = 0.6f;
            overrideUVAnomalyType = UVAnomalyType.NeurotoxicVeins;
            overrideUVAnomalyIntensity = 0.95f;
            OnProfileChanged?.Invoke(this);
        }

        [ContextMenu("Debug/Force ZeroCore (1.2 C) + SelfScratchMarks")]
        private void DebugForceZeroCoreScratches()
        {
            useInspectorOverride = true;
            overrideThermalState = ThermalState.ZeroCore;
            overrideTemperatureCelsius = 1.2f;
            overrideUVAnomalyType = UVAnomalyType.SelfScratchMarks;
            overrideUVAnomalyIntensity = 0.95f;
            OnProfileChanged?.Invoke(this);
        }

        [ContextMenu("Debug/Force Blood: Clear")]
        private void DebugForceBloodClear()
        {
            SyncOverrideWithCurrent();
            overrideBloodState = BloodState.Clear;
            OnProfileChanged?.Invoke(this);
        }

        [ContextMenu("Debug/Force Blood: OccupationalTrace (CO / Solvent)")]
        private void DebugForceBloodOccupationalTrace()
        {
            SyncOverrideWithCurrent();
            overrideBloodState = BloodState.OccupationalTrace;
            OnProfileChanged?.Invoke(this);
        }

        [ContextMenu("Debug/Force Blood: NeurotoxinPositive (Hemolysis)")]
        private void DebugForceBloodNeurotoxinPositive()
        {
            SyncOverrideWithCurrent();
            overrideBloodState = BloodState.NeurotoxinPositive;
            OnProfileChanged?.Invoke(this);
        }

        private void SyncOverrideWithCurrent()
        {
            if (!useInspectorOverride)
            {
                overrideXRayAnomaly = xrayAnomaly;
                overrideEcgAnomaly = ecgAnomaly;
                overrideThermalState = thermalState;
                overrideTemperatureCelsius = bodyTemperatureCelsius;
                overrideUVAnomalyType = uvAnomalyType;
                overrideUVAnomalyIntensity = uvAnomalyIntensity;
                overrideBloodState = bloodState;
                useInspectorOverride = true;
            }
        }

        // ------------------------------------------------------------ Helpers aligned with 02_Symptom_Matrix.json
        private static bool HasOccupationalXRayTrap(string id)
        {
            return id == "rauf_demir" || id == "mert_aslan";
        }

        private static bool HasOccupationalEcgTrap(string id)
        {
            return id == "leyla_karaca" || id == "nisan_korkmaz" || id == "amina_diallo";
        }

        private static bool HasOccupationalThermalTrap(string id)
        {
            return id == "hakan_sonmez" || id == "samuel_okoye";
        }

        private static bool HasOccupationalUVTrap(string id)
        {
            return id == "ece_yilmaz" || id == "mei_chen" || id == "nisan_korkmaz" || id == "ibrahim_kaya";
        }

        private static bool HasOccupationalBloodTrap(string id)
        {
            return id == "mert_aslan" || id == "ibrahim_kaya";
        }

        private static string ResolveCharacterId(string rawName)
        {
            if (string.IsNullOrEmpty(rawName)) return "unknown_miner";
            string s = rawName.Replace("(Clone)", "").Trim().ToLowerInvariant();
            if (s.Contains("rauf")) return "rauf_demir";
            if (s.Contains("leyla")) return "leyla_karaca";
            if (s.Contains("ece")) return "ece_yilmaz";
            if (s.Contains("mert")) return "mert_aslan";
            if (s.Contains("hakan")) return "hakan_sonmez";
            if (s.Contains("nisan")) return "nisan_korkmaz";
            if (s.Contains("samuel")) return "samuel_okoye";
            if (s.Contains("mei")) return "mei_chen";
            if (s.Contains("ibrahim")) return "ibrahim_kaya";
            if (s.Contains("amina")) return "amina_diallo";
            return s.Replace(' ', '_');
        }

        private static float Range(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * (max - min);
        }

        private static int StableHash(string s)
        {
            unchecked
            {
                int h = 216613626;
                for (int i = 0; i < s.Length; i++) h = (h * 16777619) ^ s[i];
                return h & 0x7FFFFFFF;
            }
        }
    }
}
