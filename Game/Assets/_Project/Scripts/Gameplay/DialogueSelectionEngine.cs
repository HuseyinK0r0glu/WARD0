using System;
using System.Collections.Generic;

namespace Ward0.Gameplay
{
    /// <summary>Verdict outcome recorded per miner across the 3-shift run.</summary>
    public enum MinerVerdict
    {
        None = 0,
        Cleared = 1,
        Incinerated = 2
    }

    /// <summary>
    /// Configurable probability tuning for the seeded anti-tell dialogue bluff system.
    /// Exposed on <see cref="NarrativeRunDirector"/> in the Unity Inspector with sensible horror defaults.
    /// </summary>
    [Serializable]
    public struct DialogueBluffConfig
    {
        /// <summary>Chance an infected miner plays Intro_Infected (remaining 1 - p sound calm/healthy as an asymptomatic bluff).</summary>
        public float InfectedShowsSuspiciousIntroChance;
        /// <summary>Chance a healthy miner plays Intro_Infected due to coal dust, stimulants, hypothermia, or stress.</summary>
        public float HealthyShowsSuspiciousIntroChance;
        /// <summary>Base chance a miner's Forward_Warn / Forward_Defend line accurately reflects their partner's infection status.</summary>
        public float ForwardIntelAccuracyChance;
        /// <summary>Whether pair relationship biases (Hostile_Distrust, Close_Allies, etc.) shift the forward warn/defend roll.</summary>
        public bool ApplyRelationshipBias;

        public static DialogueBluffConfig Default => new DialogueBluffConfig
        {
            InfectedShowsSuspiciousIntroChance = 0.70f,
            HealthyShowsSuspiciousIntroChance = 0.25f,
            ForwardIntelAccuracyChance = 0.75f,
            ApplyRelationshipBias = true
        };
    }

    /// <summary>
    /// Resolved dialogue and dossier payload for the active miner in Cell A,
    /// including deterministic roll telemetry for Play Mode debugging and unit-test verification.
    /// </summary>
    public sealed class MinerDialogueBundle
    {
        public string CharacterId { get; set; }
        public string FullName { get; set; }
        public string PartnerId { get; set; }
        public string VoiceDirection { get; set; }
        public CharacterDossierDto Dossier { get; set; }

        public bool ActualInfected { get; set; }
        public float IntroRoll { get; set; }
        public float IntroSuspiciousThreshold { get; set; }
        public bool IsIntroBluffOrFalseAlarm { get; set; }
        public string SelectedIntroSlotName { get; set; }
        public DialogueSlotDto IntroSlot { get; set; }

        public bool WasPartnerProcessed { get; set; }
        public MinerVerdict PartnerVerdict { get; set; }
        public bool PartnerActualInfected { get; set; }
        public float PairRoll { get; set; }
        public float ForwardWarnThreshold { get; set; }
        public bool IsForwardIntelAccurate { get; set; }
        public string SelectedPairSlotName { get; set; }
        public DialogueSlotDto PairSlot { get; set; }

        public DialogueSlotDto TestReactionSlot { get; set; }
        public DialogueSlotDto BurnProtestSlot { get; set; }
        public DialogueSlotDto BurnScreamSlot { get; set; }
    }

    /// <summary>
    /// Pure C# deterministic seeded probabilistic dialogue selector (anti-tell bluff system)
    /// driven by <c>(dialogueSeed, shiftNumber, characterId, slotSalt)</c> bit-mixing,
    /// configurable <see cref="DialogueBluffConfig"/> overrides, <c>03_Dialogue_Probability_Rules.json</c>,
    /// and a run's <see cref="RunVerdictHistory"/>. Caches resolved choices per encounter so lines never flip mid-inspection.
    /// </summary>
    public sealed class DialogueSelectionEngine
    {
        public const uint SaltIntroSlot   = 0x51A7F00Du;
        public const uint SaltForwardSlot = 0x6B8E29C3u;

        private readonly int _dialogueSeed;
        private readonly DialogueProbabilityRulesDto _rules;
        private readonly bool _hasExplicitConfig;
        private readonly DialogueBluffConfig _config;
        private readonly Dictionary<string, MinerVerdict> _verdictHistory = new Dictionary<string, MinerVerdict>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CachedEncounter> _encounterCache = new Dictionary<string, CachedEncounter>(StringComparer.OrdinalIgnoreCase);

        private struct CachedEncounter
        {
            public bool IsInfected;
            public bool IsPartnerInfected;
            public MinerVerdict PartnerVerdictAtPrep;
            public int ShiftNumber;
            public MinerDialogueBundle Bundle;
        }

        public IReadOnlyDictionary<string, MinerVerdict> RunVerdictHistory => _verdictHistory;
        public int DialogueSeed => _dialogueSeed;
        public DialogueBluffConfig Config => _config;

        public DialogueSelectionEngine(int dialogueSeed, DialogueProbabilityRulesDto rules)
        {
            _dialogueSeed = dialogueSeed == 0 ? 1 : dialogueSeed;
            _rules = rules;
            _hasExplicitConfig = false;
            _config = DialogueBluffConfig.Default;
        }

        public DialogueSelectionEngine(int dialogueSeed, DialogueProbabilityRulesDto rules, DialogueBluffConfig explicitConfig)
        {
            _dialogueSeed = dialogueSeed == 0 ? 1 : dialogueSeed;
            _rules = rules;
            _hasExplicitConfig = true;
            _config = explicitConfig;
        }

        /// <summary>Clears cached encounter bundles (called when starting or restoring a run).</summary>
        public void ClearEncounterCache()
        {
            _encounterCache.Clear();
        }

        /// <summary>Records a finalized verdict for <paramref name="characterId"/> so their partner's backward reaction matches history.</summary>
        public void RecordVerdict(string characterId, MinerVerdict verdict)
        {
            if (string.IsNullOrEmpty(characterId)) return;
            _verdictHistory[characterId] = verdict;
        }

        public MinerVerdict GetVerdict(string characterId)
        {
            if (string.IsNullOrEmpty(characterId)) return MinerVerdict.None;
            return _verdictHistory.TryGetValue(characterId, out var v) ? v : MinerVerdict.None;
        }

        /// <summary>
        /// Deterministically computes a uniform [0, 1) float roll from <paramref name="dialogueSeed"/>,
        /// <paramref name="shiftNumber"/>, <paramref name="characterId"/>, and <paramref name="slotSalt"/>
        /// using stable FNV-1a ASCII hashing + SplitMix32 bit-mixing (100% reproducible across sessions and mid-run Continue loads).
        /// </summary>
        public static float DeriveCharacterSlotRoll01(int dialogueSeed, int shiftNumber, string characterId, uint slotSalt)
        {
            unchecked
            {
                uint charHash = StableFnv1a(characterId);
                uint x = (uint)dialogueSeed ^ charHash ^ slotSalt ^ ((uint)Math.Max(1, shiftNumber) * 0x9E3779B1u);
                x += 0x9E3779B9u;
                x = (x ^ (x >> 16)) * 0x85EBCA6Bu;
                x = (x ^ (x >> 13)) * 0xC2B2AE35u;
                x ^= (x >> 16);
                // Map upper 24 bits into [0.0, 1.0)
                return (x >> 8) * (1.0f / 16777216.0f);
            }
        }

        /// <summary>
        /// Deterministically selects and caches the active intro line, forward/backward partner line, test reaction,
        /// burn protest, burn scream, and dossier for <paramref name="profile"/> when they enter Cell A.
        /// Cached per miner encounter so repeated lookups never flip dialogue mid-inspection.
        /// </summary>
        public MinerDialogueBundle PrepareCase(CharacterProfileDto profile, bool isInfected, bool isPartnerInfected, int shiftNumber = 1)
        {
            if (profile == null) return null;

            MinerVerdict partnerVerdict = GetVerdict(profile.partnerId);
            if (!string.IsNullOrEmpty(profile.id) && _encounterCache.TryGetValue(profile.id, out var cached))
            {
                if (cached.IsInfected == isInfected
                    && cached.IsPartnerInfected == isPartnerInfected
                    && cached.PartnerVerdictAtPrep == partnerVerdict
                    && cached.ShiftNumber == shiftNumber
                    && cached.Bundle != null)
                {
                    return cached.Bundle;
                }
            }

            // 1. Seeded probabilistic Intro slot roll (anti-tell bluff / occupational false-alarm)
            float introSuspiciousThreshold = ResolveIntroInfectedChance(isInfected);
            float introRoll = DeriveCharacterSlotRoll01(_dialogueSeed, shiftNumber, profile.id, SaltIntroSlot);
            bool pickInfectedIntro = introRoll < introSuspiciousThreshold;
            string introSlotName = pickInfectedIntro ? "Intro_Infected" : "Intro_Healthy";
            bool introBluffOrFalseAlarm = isInfected ? !pickInfectedIntro : pickInfectedIntro;

            // 2. Pair slot selection (Backward if partner already processed, else seeded Forward roll)
            bool partnerProcessed = partnerVerdict != MinerVerdict.None;
            string pairSlotName;
            float pairRoll = 0f;
            float warnChance = 0f;
            bool forwardAccurate = true;

            if (partnerProcessed)
            {
                pairSlotName = partnerVerdict == MinerVerdict.Incinerated
                    ? "Backward_PartnerIncinerated"
                    : "Backward_PartnerCleared";
            }
            else
            {
                warnChance = ComputeForwardWarnChance(profile, isInfected, isPartnerInfected);
                pairRoll = DeriveCharacterSlotRoll01(_dialogueSeed, shiftNumber, profile.id, SaltForwardSlot);
                bool pickWarn = pairRoll < warnChance;
                pairSlotName = pickWarn ? "Forward_Warn" : "Forward_Defend";
                forwardAccurate = isPartnerInfected ? pickWarn : !pickWarn;
            }

            var bundle = new MinerDialogueBundle
            {
                CharacterId = profile.id,
                FullName = profile.fullName,
                PartnerId = profile.partnerId,
                VoiceDirection = profile.voiceDirection,
                Dossier = profile.dossier,
                ActualInfected = isInfected,
                IntroRoll = introRoll,
                IntroSuspiciousThreshold = introSuspiciousThreshold,
                IsIntroBluffOrFalseAlarm = introBluffOrFalseAlarm,
                SelectedIntroSlotName = introSlotName,
                IntroSlot = profile.GetSlot(introSlotName),
                WasPartnerProcessed = partnerProcessed,
                PartnerVerdict = partnerVerdict,
                PartnerActualInfected = isPartnerInfected,
                PairRoll = pairRoll,
                ForwardWarnThreshold = warnChance,
                IsForwardIntelAccurate = forwardAccurate,
                SelectedPairSlotName = pairSlotName,
                PairSlot = profile.GetSlot(pairSlotName),
                TestReactionSlot = profile.GetSlot("Test_Reaction"),
                BurnProtestSlot = profile.GetSlot("Burn_Protest"),
                BurnScreamSlot = profile.GetSlot("Burn_Scream")
            };

            if (!string.IsNullOrEmpty(profile.id))
            {
                _encounterCache[profile.id] = new CachedEncounter
                {
                    IsInfected = isInfected,
                    IsPartnerInfected = isPartnerInfected,
                    PartnerVerdictAtPrep = partnerVerdict,
                    ShiftNumber = shiftNumber,
                    Bundle = bundle
                };
            }

            return bundle;
        }

        /// <summary>
        /// Computes the exact clamped [0.05, 0.95] probability of selecting <c>Forward_Warn</c> given speaker state,
        /// partner state, and pair relationship bias (<c>warnBias</c> / <c>defendBias</c>).
        /// </summary>
        public float ComputeForwardWarnChance(CharacterProfileDto profile, bool isSpeakerInfected, bool isPartnerInfected)
        {
            float truthfulChance;
            if (_hasExplicitConfig)
            {
                // Inspector-configured forward intel accuracy (default 0.75: 75% accurate intel, 25% false alarm / cover-up;
                // infected speakers are still slightly less reliable when rules specify asymmetric deception).
                truthfulChance = Clamp01(_config.ForwardIntelAccuracyChance);
            }
            else if (!isSpeakerInfected)
            {
                truthfulChance = _rules != null && _rules.forwardHintProbabilities != null && _rules.forwardHintProbabilities.whenSpeakerHealthy != null
                    ? _rules.forwardHintProbabilities.whenSpeakerHealthy.truthfulHintChance
                    : 0.70f;
            }
            else
            {
                truthfulChance = _rules != null && _rules.forwardHintProbabilities != null && _rules.forwardHintProbabilities.whenSpeakerInfected != null
                    ? _rules.forwardHintProbabilities.whenSpeakerInfected.truthfulHintChance
                    : 0.25f;
            }

            // Truthful hint when partner is Infected = Forward_Warn; when partner is Healthy = Forward_Defend.
            float baseWarnChance = isPartnerInfected ? truthfulChance : (1f - truthfulChance);

            bool useBias = !_hasExplicitConfig || _config.ApplyRelationshipBias;
            float warnBias = useBias && profile != null && profile.relationshipBias != null ? profile.relationshipBias.warnBias : 0f;
            float defendBias = useBias && profile != null && profile.relationshipBias != null ? profile.relationshipBias.defendBias : 0f;
            float adjusted = baseWarnChance + warnBias - defendBias;

            float minClamp = _rules != null && _rules.clampRange != null ? _rules.clampRange.min : 0.05f;
            float maxClamp = _rules != null && _rules.clampRange != null ? _rules.clampRange.max : 0.95f;
            if (adjusted < minClamp) return minClamp;
            if (adjusted > maxClamp) return maxClamp;
            return adjusted;
        }

        public float ResolveIntroInfectedChance(bool isSpeakerInfected)
        {
            float minClamp = _rules != null && _rules.clampRange != null ? _rules.clampRange.min : 0.05f;
            float maxClamp = _rules != null && _rules.clampRange != null ? _rules.clampRange.max : 0.95f;

            float raw;
            if (_hasExplicitConfig)
            {
                raw = isSpeakerInfected
                    ? _config.InfectedShowsSuspiciousIntroChance
                    : _config.HealthyShowsSuspiciousIntroChance;
            }
            else if (isSpeakerInfected)
            {
                raw = _rules != null && _rules.introProbabilities != null && _rules.introProbabilities.whenSpeakerInfected != null
                    ? _rules.introProbabilities.whenSpeakerInfected.introInfected
                    : 0.70f;
            }
            else
            {
                raw = _rules != null && _rules.introProbabilities != null && _rules.introProbabilities.whenSpeakerHealthy != null
                    ? _rules.introProbabilities.whenSpeakerHealthy.introInfected
                    : 0.25f;
            }

            if (raw < minClamp) return minClamp;
            if (raw > maxClamp) return maxClamp;
            return raw;
        }

        private static float Clamp01(float v)
        {
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }

        private static uint StableFnv1a(string s)
        {
            unchecked
            {
                uint h = 2166136261u;
                if (string.IsNullOrEmpty(s)) return h;
                for (int i = 0; i < s.Length; i++)
                {
                    char c = char.ToLowerInvariant(s[i]);
                    h ^= (byte)(c & 0xFF);
                    h *= 16777619u;
                }
                return h;
            }
        }
    }
}
