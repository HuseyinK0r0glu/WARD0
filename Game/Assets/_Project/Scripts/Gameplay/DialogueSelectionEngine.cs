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
    /// Resolved dialogue and dossier payload for the active miner in Cell A,
    /// ready for Phase B's subtitle, dossier card, and voice playback layers.
    /// </summary>
    public sealed class MinerDialogueBundle
    {
        public string CharacterId { get; set; }
        public string FullName { get; set; }
        public string PartnerId { get; set; }
        public string VoiceDirection { get; set; }
        public CharacterDossierDto Dossier { get; set; }

        public string SelectedIntroSlotName { get; set; }
        public DialogueSlotDto IntroSlot { get; set; }

        public bool WasPartnerProcessed { get; set; }
        public MinerVerdict PartnerVerdict { get; set; }
        public string SelectedPairSlotName { get; set; }
        public DialogueSlotDto PairSlot { get; set; }

        public DialogueSlotDto TestReactionSlot { get; set; }
        public DialogueSlotDto BurnProtestSlot { get; set; }
        public DialogueSlotDto BurnScreamSlot { get; set; }
    }

    /// <summary>
    /// Pure C# deterministic asymmetric dialogue selector driven by <c>03_Dialogue_Probability_Rules.json</c>
    /// and a run's <see cref="RunVerdictHistory"/>. No UnityEngine dependencies (unit-test ready).
    /// </summary>
    public sealed class DialogueSelectionEngine
    {
        private readonly Random _rng;
        private readonly DialogueProbabilityRulesDto _rules;
        private readonly Dictionary<string, MinerVerdict> _verdictHistory = new Dictionary<string, MinerVerdict>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, MinerVerdict> RunVerdictHistory => _verdictHistory;

        public DialogueSelectionEngine(int dialogueSeed, DialogueProbabilityRulesDto rules)
        {
            _rng = new Random(dialogueSeed == 0 ? 1 : dialogueSeed);
            _rules = rules;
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
        /// Deterministically selects the active intro line, forward/backward partner line, test reaction,
        /// burn scream, and dossier for <paramref name="profile"/> when they enter Cell A.
        /// </summary>
        public MinerDialogueBundle PrepareCase(CharacterProfileDto profile, bool isInfected, bool isPartnerInfected)
        {
            if (profile == null) return null;

            // 1. Intro slot selection
            float introInfectedChance = ResolveIntroInfectedChance(isInfected);
            bool pickInfectedIntro = _rng.NextDouble() < introInfectedChance;
            string introSlotName = pickInfectedIntro ? "Intro_Infected" : "Intro_Healthy";

            // 2. Pair slot selection (Backward if partner already processed, else biased Forward roll)
            MinerVerdict partnerVerdict = GetVerdict(profile.partnerId);
            bool partnerProcessed = partnerVerdict != MinerVerdict.None;
            string pairSlotName;

            if (partnerProcessed)
            {
                pairSlotName = partnerVerdict == MinerVerdict.Incinerated
                    ? "Backward_PartnerIncinerated"
                    : "Backward_PartnerCleared";
            }
            else
            {
                float warnChance = ComputeForwardWarnChance(profile, isInfected, isPartnerInfected);
                pairSlotName = _rng.NextDouble() < warnChance ? "Forward_Warn" : "Forward_Defend";
            }

            return new MinerDialogueBundle
            {
                CharacterId = profile.id,
                FullName = profile.fullName,
                PartnerId = profile.partnerId,
                VoiceDirection = profile.voiceDirection,
                Dossier = profile.dossier,
                SelectedIntroSlotName = introSlotName,
                IntroSlot = profile.GetSlot(introSlotName),
                WasPartnerProcessed = partnerProcessed,
                PartnerVerdict = partnerVerdict,
                SelectedPairSlotName = pairSlotName,
                PairSlot = profile.GetSlot(pairSlotName),
                TestReactionSlot = profile.GetSlot("Test_Reaction"),
                BurnProtestSlot = profile.GetSlot("Burn_Protest"),
                BurnScreamSlot = profile.GetSlot("Burn_Scream")
            };
        }

        /// <summary>
        /// Computes the exact clamped probability of selecting <c>Forward_Warn</c> given speaker state,
        /// partner state, and pair relationship bias (<c>warnBias</c> / <c>defendBias</c>).
        /// Exposed as public for direct unit-test verification.
        /// </summary>
        public float ComputeForwardWarnChance(CharacterProfileDto profile, bool isSpeakerInfected, bool isPartnerInfected)
        {
            float truthfulChance;
            if (!isSpeakerInfected)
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

            float warnBias = profile != null && profile.relationshipBias != null ? profile.relationshipBias.warnBias : 0f;
            float defendBias = profile != null && profile.relationshipBias != null ? profile.relationshipBias.defendBias : 0f;
            float adjusted = baseWarnChance + warnBias - defendBias;

            float minClamp = _rules != null && _rules.clampRange != null ? _rules.clampRange.min : 0.05f;
            float maxClamp = _rules != null && _rules.clampRange != null ? _rules.clampRange.max : 0.95f;
            if (adjusted < minClamp) return minClamp;
            if (adjusted > maxClamp) return maxClamp;
            return adjusted;
        }

        private float ResolveIntroInfectedChance(bool isSpeakerInfected)
        {
            if (isSpeakerInfected)
            {
                return _rules != null && _rules.introProbabilities != null && _rules.introProbabilities.whenSpeakerInfected != null
                    ? _rules.introProbabilities.whenSpeakerInfected.introInfected
                    : 0.60f;
            }
            return _rules != null && _rules.introProbabilities != null && _rules.introProbabilities.whenSpeakerHealthy != null
                ? _rules.introProbabilities.whenSpeakerHealthy.introInfected
                : 0.30f;
        }
    }
}
