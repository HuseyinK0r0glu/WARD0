using System;
using System.Collections.Generic;

namespace Ward0.Gameplay
{
    /// <summary>The 5 deterministic diagnostic channels across desk hardware and handheld instruments.</summary>
    public enum DiagnosticChannel
    {
        XRay = 0,
        ECG = 1,
        Thermal = 2,
        UV = 3,
        Blood = 4
    }

    /// <summary>
    /// Resolved 5-channel deterministic symptom state for one miner in the current run.
    /// Pure C# data container (no UnityEngine dependency) so unit tests can assert directly.
    /// </summary>
    public sealed class MinerSymptomAssignment
    {
        public string CharacterId { get; set; }
        public bool IsInfected { get; set; }
        public InfectionSyndrome Syndrome { get; set; }

        public bool XRayPositive { get; set; }
        public bool EcgPositive { get; set; }

        public bool ThermalPositive { get; set; }
        public ThermalState ThermalState { get; set; }
        public float BodyTemperatureCelsius { get; set; }

        public bool UVPositive { get; set; }
        public UVAnomalyType UVAnomalyType { get; set; }
        public float UVAnomalyIntensity { get; set; }

        public bool BloodPositive { get; set; }
        public BloodState BloodState { get; set; }

        public float PatternSeed { get; set; }

        public bool IsChannelPositive(DiagnosticChannel channel)
        {
            switch (channel)
            {
                case DiagnosticChannel.XRay: return XRayPositive;
                case DiagnosticChannel.ECG: return EcgPositive;
                case DiagnosticChannel.Thermal: return ThermalPositive;
                case DiagnosticChannel.UV: return UVPositive;
                case DiagnosticChannel.Blood: return BloodPositive;
                default: return false;
            }
        }
    }

    /// <summary>
    /// Pure C# deterministic symptom &amp; syndrome assignment engine driven by <c>02_Symptom_Matrix.json</c>
    /// and each character's <c>fixedFalsePositives</c>.
    /// Healthy miners present ONLY their fixed occupational false-positives (zero collision with the 3 confirmed-infected rules).
    /// Infected miners overlay one deterministically chosen syndrome on top of their occupational baseline.
    /// </summary>
    public static class SymptomMatrixEngine
    {
        private static readonly InfectionSyndrome[] AllSyndromes =
        {
            InfectionSyndrome.Syndrome_ThermalCollapse,
            InfectionSyndrome.Syndrome_RespNeuro,
            InfectionSyndrome.Syndrome_Hematologic
        };

        /// <summary>
        /// Builds deterministic 5-channel assignments for every miner in <paramref name="profiles"/>.
        /// </summary>
        public static Dictionary<string, MinerSymptomAssignment> BuildRunAssignments(
            IReadOnlyList<CharacterProfileDto> profiles,
            SymptomMatrixDto matrix,
            IReadOnlyDictionary<string, bool> infectionMap,
            int symptomSeed)
        {
            var results = new Dictionary<string, MinerSymptomAssignment>(StringComparer.OrdinalIgnoreCase);
            if (profiles == null || profiles.Count == 0) return results;

            var rng = new Random(symptomSeed == 0 ? 1 : symptomSeed);

            // Build a shuffled repeating syndrome deck so infected miners in a run showcase all 3 syndromes cleanly.
            var syndromeDeck = new List<InfectionSyndrome>(AllSyndromes);
            Shuffle(syndromeDeck, rng);
            int deckCursor = 0;

            for (int i = 0; i < profiles.Count; i++)
            {
                var profile = profiles[i];
                if (profile == null || string.IsNullOrEmpty(profile.id)) continue;

                bool infected = infectionMap != null && infectionMap.TryGetValue(profile.id, out bool inf) && inf;
                InfectionSyndrome assignedSyndrome = InfectionSyndrome.None;

                if (infected)
                {
                    if (deckCursor >= syndromeDeck.Count)
                    {
                        Shuffle(syndromeDeck, rng);
                        deckCursor = 0;
                    }
                    assignedSyndrome = syndromeDeck[deckCursor++];
                }

                results[profile.id] = BuildSingleAssignment(profile, matrix, infected, assignedSyndrome, rng);
            }

            return results;
        }

        /// <summary>
        /// Computes a single miner's 5-channel diagnostic profile from their JSON fixed false positives
        /// plus an optional infection syndrome overlay.
        /// </summary>
        public static MinerSymptomAssignment BuildSingleAssignment(
            CharacterProfileDto profile,
            SymptomMatrixDto matrix,
            bool infected,
            InfectionSyndrome syndrome,
            Random rng)
        {
            if (rng == null) rng = new Random(1);

            var activeDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (profile.fixedFalsePositives != null)
            {
                for (int i = 0; i < profile.fixedFalsePositives.Length; i++)
                    if (!string.IsNullOrEmpty(profile.fixedFalsePositives[i]))
                        activeDevices.Add(profile.fixedFalsePositives[i]);
            }

            bool hasOccThermal = activeDevices.Contains("Thermal");
            bool hasOccUV = activeDevices.Contains("UV");
            bool hasOccBlood = activeDevices.Contains("Blood");

            // Overlay syndrome positive devices onto occupational baseline (union).
            var syndromeDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (infected && syndrome != InfectionSyndrome.None)
            {
                string[] pos = ResolveSyndromeDevices(matrix, syndrome);
                for (int i = 0; i < pos.Length; i++)
                {
                    syndromeDevices.Add(pos[i]);
                    activeDevices.Add(pos[i]);
                }
            }

            bool xray = activeDevices.Contains("XRay");
            bool ecg = activeDevices.Contains("ECG");
            bool thermalPositive = activeDevices.Contains("Thermal");
            bool uvPositive = activeDevices.Contains("UV");
            bool bloodPositive = activeDevices.Contains("Blood");

            // Thermal channel
            ThermalState thermalState;
            float tempCelsius;
            if (infected && syndromeDevices.Contains("Thermal"))
            {
                thermalState = ThermalState.ZeroCore;
                tempCelsius = Range(rng, 0.0f, 1.8f);
            }
            else if (hasOccThermal)
            {
                thermalState = ThermalState.Hypothermia;
                tempCelsius = Range(rng, 32.0f, 34.2f);
            }
            else
            {
                thermalState = ThermalState.Normal;
                tempCelsius = Range(rng, 36.3f, 36.9f);
            }

            // UV channel
            UVAnomalyType uvType;
            float uvIntensity;
            if (infected && syndromeDevices.Contains("UV"))
            {
                uvType = rng.Next(2) == 0 ? UVAnomalyType.NeurotoxicVeins : UVAnomalyType.SelfScratchMarks;
                uvIntensity = Range(rng, 0.85f, 1.0f);
            }
            else if (hasOccUV)
            {
                uvType = UVAnomalyType.ChemicalSplash;
                uvIntensity = Range(rng, 0.78f, 0.94f);
            }
            else
            {
                uvType = UVAnomalyType.None;
                uvIntensity = 0f;
            }

            // Blood channel
            BloodState bloodState;
            if (infected && syndromeDevices.Contains("Blood"))
            {
                bloodState = BloodState.NeurotoxinPositive;
            }
            else if (hasOccBlood)
            {
                bloodState = BloodState.OccupationalTrace;
            }
            else
            {
                bloodState = BloodState.Clear;
            }

            return new MinerSymptomAssignment
            {
                CharacterId = profile.id,
                IsInfected = infected,
                Syndrome = infected ? syndrome : InfectionSyndrome.None,
                XRayPositive = xray,
                EcgPositive = ecg,
                ThermalPositive = thermalPositive,
                ThermalState = thermalState,
                BodyTemperatureCelsius = tempCelsius,
                UVPositive = uvPositive,
                UVAnomalyType = uvType,
                UVAnomalyIntensity = uvIntensity,
                BloodPositive = bloodPositive,
                BloodState = bloodState,
                PatternSeed = Range(rng, 1.0f, 98.0f)
            };
        }

        /// <summary>
        /// Evaluates whether a 5-channel reading matches any of the 3 deterministic confirmed-infected rules
        /// from <c>02_Symptom_Matrix.json</c>. Always returns <c>false</c> for every healthy miner.
        /// </summary>
        public static bool MatchesConfirmedInfectionRule(MinerSymptomAssignment a)
        {
            if (a == null) return false;
            bool rule1ThermalUv = a.ThermalPositive && a.UVPositive;
            bool rule2XrayUv = a.XRayPositive && a.UVPositive;
            bool rule3Hematologic = a.XRayPositive && a.BloodPositive && a.ThermalPositive;
            return rule1ThermalUv || rule2XrayUv || rule3Hematologic;
        }

        private static string[] ResolveSyndromeDevices(SymptomMatrixDto matrix, InfectionSyndrome syndrome)
        {
            string targetId = syndrome.ToString();
            if (matrix != null && matrix.syndromes != null)
            {
                for (int i = 0; i < matrix.syndromes.Length; i++)
                {
                    var s = matrix.syndromes[i];
                    if (s != null && string.Equals(s.id, targetId, StringComparison.OrdinalIgnoreCase) && s.positiveDevices != null)
                        return s.positiveDevices;
                }
            }

            // Deterministic fallback matching 02_Symptom_Matrix.json
            switch (syndrome)
            {
                case InfectionSyndrome.Syndrome_ThermalCollapse: return new[] { "Thermal", "UV", "ECG" };
                case InfectionSyndrome.Syndrome_RespNeuro: return new[] { "XRay", "UV", "ECG" };
                case InfectionSyndrome.Syndrome_Hematologic: return new[] { "XRay", "Blood", "Thermal" };
                default: return Array.Empty<string>();
            }
        }

        private static float Range(Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * (max - min);
        }

        private static void Shuffle<T>(List<T> list, Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                T tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }
    }
}
