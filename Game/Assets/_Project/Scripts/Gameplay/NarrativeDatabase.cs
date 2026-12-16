using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    // ============================================================ JsonUtility-compatible DTOs (mirroring docs/Narrative/*.json)

    [Serializable]
    public class RelationshipBiasDto
    {
        public float warnBias;
        public float defendBias;
    }

    [Serializable]
    public class CharacterDossierDto
    {
        public string id;
        public string role;
        public string sector;
        public string medFlag;
        public string note;
    }

    [Serializable]
    public class DialogueSlotDto
    {
        public string slot;
        public string slotId;
        public string audioId;
        public string audioPath;
        public string text;
        public string actingDirection;
        public string suggestedTestHint;
    }

    [Serializable]
    public class CharacterProfileDto
    {
        public string schemaVersion;
        public string id;
        public string fullName;
        public string role;
        public string pairId;
        public string partnerId;
        public string mineLocation;
        public string relationshipType;
        public RelationshipBiasDto relationshipBias;
        public string[] fixedFalsePositives;
        public string falsePositiveReason;
        public string mineNoteId;
        public string mineNoteHook;
        public string voiceDirection;
        public CharacterDossierDto dossier;
        public DialogueSlotDto[] dialogueSlots;

        public DialogueSlotDto GetSlot(string slotNameOrId)
        {
            if (dialogueSlots == null || string.IsNullOrEmpty(slotNameOrId)) return null;
            for (int i = 0; i < dialogueSlots.Length; i++)
            {
                var s = dialogueSlots[i];
                if (s == null) continue;
                if (string.Equals(s.slot, slotNameOrId, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(s.slotId, slotNameOrId, StringComparison.OrdinalIgnoreCase))
                {
                    return s;
                }
            }
            return null;
        }
    }

    [Serializable]
    public class DiagnosticDeviceDto
    {
        public string id;
        public string displayName;
        public string domain;
    }

    [Serializable]
    public class SymptomEvaluationRulesDto
    {
        public string healthyFormula;
        public string infectedFormula;
        public bool deterministicGuarantee;
        public string notes;
    }

    [Serializable]
    public class SyndromeDefinitionDto
    {
        public string id;
        public int typeIndex;
        public string displayName;
        public string[] positiveDevices;
        public string[] definitiveRuleDevices;
        public string definitiveRuleDescription;
        public int introducedInShift;
        public string radioRuleId;
    }

    [Serializable]
    public class FixedFalsePositiveTrapDto
    {
        public string characterId;
        public string fullName;
        public string pairId;
        public string[] fixedFalsePositives;
        public int trapCount;
        public string reason;
    }

    [Serializable]
    public class SymptomMatrixDto
    {
        public string schemaVersion;
        public DiagnosticDeviceDto[] devices;
        public SymptomEvaluationRulesDto evaluationRules;
        public SyndromeDefinitionDto[] syndromes;
        public FixedFalsePositiveTrapDto[] fixedFalsePositiveTraps;
    }

    [Serializable]
    public class ClampRangeDto
    {
        public float min = 0.05f;
        public float max = 0.95f;
    }

    [Serializable]
    public class DialogueSlotMetaDto
    {
        public string slot;
        public string category;
        public string description;
    }

    [Serializable]
    public class IntroInfectedProbDto
    {
        public float introInfected = 0.6f;
        public float introHealthy = 0.4f;
        public string designNote;
    }

    [Serializable]
    public class IntroHealthyProbDto
    {
        public float introHealthy = 0.7f;
        public float introInfected = 0.3f;
        public string designNote;
    }

    [Serializable]
    public class IntroProbabilitiesDto
    {
        public IntroInfectedProbDto whenSpeakerInfected;
        public IntroHealthyProbDto whenSpeakerHealthy;
    }

    [Serializable]
    public class ForwardSpeakerHealthyDto
    {
        public float truthfulHintChance = 0.7f;
        public float falseHintChance = 0.3f;
        public string designNote;
    }

    [Serializable]
    public class ForwardSpeakerInfectedDto
    {
        public float truthfulHintChance = 0.25f;
        public float deceptiveHintChance = 0.75f;
        public string designNote;
    }

    [Serializable]
    public class ForwardHintProbabilitiesDto
    {
        public string truthDefinition;
        public ForwardSpeakerHealthyDto whenSpeakerHealthy;
        public ForwardSpeakerInfectedDto whenSpeakerInfected;
        public string deviceCueRequirement;
    }

    [Serializable]
    public class RelationshipBiasRuleDto
    {
        public string relationshipType;
        public float warnBias;
        public float defendBias;
        public string[] appliesToPairs;
        public string calculationRule;
    }

    [Serializable]
    public class DialogueProbabilityRulesDto
    {
        public string schemaVersion;
        public string rngSource;
        public ClampRangeDto clampRange;
        public DialogueSlotMetaDto[] dialogueSlots;
        public IntroProbabilitiesDto introProbabilities;
        public ForwardHintProbabilitiesDto forwardHintProbabilities;
        public RelationshipBiasRuleDto[] relationshipBiases;
    }

    [Serializable]
    public class RadioBroadcastDto
    {
        public string id;
        public int shift;
        public string index;
        public string trigger;
        public string triggerPhase;
        public string audioId;
        public string audioPath;
        public string relatedRuleId;
        public bool updatesPauseNotes;
        public string stageDirection;
        public float blackoutPauseSeconds;
        public string endingPart1Text;
        public string endingPart2Text;
        public string radioText;
        public string pauseNoteSummary;
        public string shiftLogSummary;
    }

    [Serializable]
    public class RadioBroadcastsDto
    {
        public string schemaVersion;
        public string audioResourceFolder;
        public string audioNamingFormat;
        public string voiceDirection;
        public RadioBroadcastDto[] broadcasts;
    }

    [Serializable]
    public class DescentPlanDto
    {
        public string descent1Summary;
        public string descent2Summary;
    }

    [Serializable]
    public class MineNoteDto
    {
        public string id;
        public string pairId;
        public int descent;
        public int descentIndex;
        public string location;
        public string mineLocation;
        public string title;
        public string author;
        public string[] linkedCharacters;
        public string[] relatedCharacterIds;
        public string body;
        public string gameplayHint;
    }

    [Serializable]
    public class MineNotesDto
    {
        public string schemaVersion;
        public DescentPlanDto descentPlan;
        public MineNoteDto[] notes;
    }

    // ============================================================ Runtime Loader & Cache

    /// <summary>
    /// Loads and caches all 14 validated narrative JSON files from <c>Resources/Narrative/</c>
    /// (works identically in Unity Editor and standalone Steam builds). Pure <see cref="JsonUtility"/>
    /// DTOs guarantee zero external package dependencies and zero runtime reflection hazards.
    /// </summary>
    public sealed class NarrativeDatabase
    {
        public const string ResourceRoot = "Narrative";

        public static readonly string[] CharacterResourceNames =
        {
            "01_rauf_demir",
            "02_leyla_karaca",
            "03_ece_yilmaz",
            "04_mert_aslan",
            "05_hakan_sonmez",
            "06_nisan_korkmaz",
            "07_samuel_okoye",
            "08_mei_chen",
            "09_ibrahim_kaya",
            "10_amina_diallo"
        };

        private static NarrativeDatabase _cached;

        private readonly List<CharacterProfileDto> _characters = new List<CharacterProfileDto>(10);
        private readonly Dictionary<string, CharacterProfileDto> _characterById = new Dictionary<string, CharacterProfileDto>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, RadioBroadcastDto> _radioById = new Dictionary<string, RadioBroadcastDto>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MineNoteDto> _noteById = new Dictionary<string, MineNoteDto>(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<CharacterProfileDto> Characters => _characters;
        public SymptomMatrixDto SymptomMatrix { get; private set; }
        public DialogueProbabilityRulesDto DialogueRules { get; private set; }
        public RadioBroadcastsDto RadioBroadcasts { get; private set; }
        public MineNotesDto MineNotes { get; private set; }
        public bool IsLoaded { get; private set; }

        /// <summary>Gets or loads the cached database from <c>Resources/Narrative/</c>.</summary>
        public static NarrativeDatabase Instance
        {
            get
            {
                if (_cached == null)
                {
                    _cached = new NarrativeDatabase();
                    _cached.LoadFromResources();
                }
                return _cached;
            }
        }

        /// <summary>Forces a fresh reload (useful for tests or editor reloads).</summary>
        public static NarrativeDatabase Reload()
        {
            _cached = new NarrativeDatabase();
            _cached.LoadFromResources();
            return _cached;
        }

        public void LoadFromResources()
        {
            _characters.Clear();
            _characterById.Clear();
            _radioById.Clear();
            _noteById.Clear();

            for (int i = 0; i < CharacterResourceNames.Length; i++)
            {
                string path = ResourceRoot + "/Characters/" + CharacterResourceNames[i];
                var dto = LoadJson<CharacterProfileDto>(path);
                if (dto == null || string.IsNullOrEmpty(dto.id))
                {
                    Debug.LogWarning("[Ward0] NarrativeDatabase: Missing or invalid character JSON at Resources/" + path);
                    continue;
                }
                _characters.Add(dto);
                _characterById[dto.id] = dto;
            }

            SymptomMatrix = LoadJson<SymptomMatrixDto>(ResourceRoot + "/02_Symptom_Matrix");
            DialogueRules = LoadJson<DialogueProbabilityRulesDto>(ResourceRoot + "/03_Dialogue_Probability_Rules");
            RadioBroadcasts = LoadJson<RadioBroadcastsDto>(ResourceRoot + "/05_Radio_Broadcasts_Template");
            MineNotes = LoadJson<MineNotesDto>(ResourceRoot + "/06_Mine_Notes_Template");

            if (RadioBroadcasts != null && RadioBroadcasts.broadcasts != null)
            {
                for (int i = 0; i < RadioBroadcasts.broadcasts.Length; i++)
                {
                    var b = RadioBroadcasts.broadcasts[i];
                    if (b != null && !string.IsNullOrEmpty(b.id)) _radioById[b.id] = b;
                }
            }

            if (MineNotes != null && MineNotes.notes != null)
            {
                for (int i = 0; i < MineNotes.notes.Length; i++)
                {
                    var n = MineNotes.notes[i];
                    if (n != null && !string.IsNullOrEmpty(n.id)) _noteById[n.id] = n;
                }
            }

            ValidateCounts();
            IsLoaded = true;
        }

        public CharacterProfileDto GetCharacter(string characterId)
        {
            if (string.IsNullOrEmpty(characterId)) return null;
            return _characterById.TryGetValue(characterId, out var c) ? c : null;
        }

        public RadioBroadcastDto GetRadioBroadcast(string broadcastId)
        {
            if (string.IsNullOrEmpty(broadcastId)) return null;
            return _radioById.TryGetValue(broadcastId, out var b) ? b : null;
        }

        public MineNoteDto GetMineNote(string noteId)
        {
            if (string.IsNullOrEmpty(noteId)) return null;
            return _noteById.TryGetValue(noteId, out var n) ? n : null;
        }

        private void ValidateCounts()
        {
            int charCount = _characters.Count;
            int totalSlots = 0;
            for (int i = 0; i < _characters.Count; i++)
            {
                int slotCount = _characters[i].dialogueSlots != null ? _characters[i].dialogueSlots.Length : 0;
                totalSlots += slotCount;
                if (slotCount != 9)
                    Debug.LogWarning("[Ward0] NarrativeDatabase: Character '" + _characters[i].id + "' expected 9 dialogue slots, found " + slotCount);
            }

            int syndromeCount = SymptomMatrix != null && SymptomMatrix.syndromes != null ? SymptomMatrix.syndromes.Length : 0;
            int radioCount = RadioBroadcasts != null && RadioBroadcasts.broadcasts != null ? RadioBroadcasts.broadcasts.Length : 0;
            int noteCount = MineNotes != null && MineNotes.notes != null ? MineNotes.notes.Length : 0;

            if (charCount != 10)
                Debug.LogWarning("[Ward0] NarrativeDatabase: Expected 10 character profiles, loaded " + charCount);
            if (syndromeCount != 3)
                Debug.LogWarning("[Ward0] NarrativeDatabase: Expected 3 syndromes in 02_Symptom_Matrix, loaded " + syndromeCount);
            if (DialogueRules == null)
                Debug.LogWarning("[Ward0] NarrativeDatabase: 03_Dialogue_Probability_Rules failed to load.");
            if (radioCount != 10)
                Debug.LogWarning("[Ward0] NarrativeDatabase: Expected 10 radio broadcasts, loaded " + radioCount);
            if (noteCount != 10)
                Debug.LogWarning("[Ward0] NarrativeDatabase: Expected 10 mine notes, loaded " + noteCount);

            Debug.Log("[Ward0] NarrativeDatabase loaded: " + charCount + " characters (" + totalSlots + " dialogue slots), "
                + syndromeCount + " syndromes, " + radioCount + " radio broadcasts, " + noteCount + " mine notes.");
        }

        private static T LoadJson<T>(string resourcePath) where T : class
        {
            var asset = Resources.Load<TextAsset>(resourcePath);
            if (asset == null || string.IsNullOrEmpty(asset.text))
            {
                Debug.LogWarning("[Ward0] NarrativeDatabase: TextAsset not found at Resources/" + resourcePath);
                return null;
            }
            try
            {
                return JsonUtility.FromJson<T>(asset.text);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Ward0] NarrativeDatabase: Failed to parse Resources/" + resourcePath + ": " + ex.Message);
                return null;
            }
        }
    }
}
