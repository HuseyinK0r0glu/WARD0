using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>One scheduled miner slot in the 3-3-4 shift plan.</summary>
    public sealed class ScheduledMinerEntry
    {
        public int ShiftNumber { get; set; }        // 1, 2, or 3
        public int IndexInShift { get; set; }       // 0-based inside the shift
        public int RunOrderIndex { get; set; }      // 0..9 across the full run
        public CharacterProfileDto Profile { get; set; }
        public bool IsInfected { get; set; }
    }

    /// <summary>Complete deterministic 10-miner run plan split across Shifts 1 (3), 2 (3), and 3 (4).</summary>
    public sealed class NarrativeRunPlan
    {
        public List<ScheduledMinerEntry>[] Shifts { get; } =
        {
            new List<ScheduledMinerEntry>(3),
            new List<ScheduledMinerEntry>(3),
            new List<ScheduledMinerEntry>(4)
        };

        public Dictionary<string, bool> InfectionMap { get; } = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> ShiftOfCharacter { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public int SplitPairCount { get; set; }
        public int TotalPairCount { get; set; }
    }

    /// <summary>
    /// Orchestrates the 3-3-4 shift schedule (10 unique miners, at least 4/5 pairs split across different shifts,
    /// balanced infection counts per shift), binds <see cref="SymptomMatrixEngine"/> and
    /// <see cref="DialogueSelectionEngine"/>, and exposes clean events for Phase B (subtitles, radio, ending).
    /// </summary>
    [DefaultExecutionOrder(-150)]
    [DisallowMultipleComponent]
    public class NarrativeRunDirector : MonoBehaviour
    {
        public static readonly int[] ShiftMinerCounts = { 3, 3, 4 };
        public static readonly int[] ShiftTestQuotas  = { 3, 3, 2 };

        [Header("Probabilistic Dialogue Bluff Tuning (Anti-Tell)")]
        [Tooltip("Chance an infected miner plays Intro_Infected (remaining 1 - p sound calm/healthy as an asymptomatic bluff).")]
        [SerializeField, Range(0.05f, 0.95f)] private float infectedShowsSuspiciousIntroChance = 0.70f;
        [Tooltip("Chance a healthy miner plays Intro_Infected due to coal dust, stimulants, hypothermia, or stress.")]
        [SerializeField, Range(0.05f, 0.95f)] private float healthyShowsSuspiciousIntroChance = 0.25f;
        [Tooltip("Base chance a miner's Forward_Warn / Forward_Defend line accurately reflects their partner's infection status.")]
        [SerializeField, Range(0.05f, 0.95f)] private float forwardIntelAccuracyChance = 0.75f;
        [Tooltip("Whether pair relationship biases (Hostile_Distrust, Close_Allies, etc.) shift the forward warn/defend roll.")]
        [SerializeField] private bool applyRelationshipBias = true;

        public DialogueBluffConfig ActiveBluffConfig => new DialogueBluffConfig
        {
            InfectedShowsSuspiciousIntroChance = infectedShowsSuspiciousIntroChance,
            HealthyShowsSuspiciousIntroChance = healthyShowsSuspiciousIntroChance,
            ForwardIntelAccuracyChance = forwardIntelAccuracyChance,
            ApplyRelationshipBias = applyRelationshipBias
        };

        public static NarrativeRunDirector Instance { get; private set; }

        /// <summary>Raised when a miner enters Cell A and their 5-channel symptoms + dialogue bundle are ready.</summary>
        public event Action<CharacterProfileDto, MinerSymptomAssignment, MinerDialogueBundle> OnMinerCasePrepared;
        /// <summary>Raised after a miner's Clear/Incinerate verdict resolves.</summary>
        public event Action<string, MinerVerdict, bool> OnMinerVerdictRecorded;
        /// <summary>Raised when a healthy miner is incinerated (triggers permanent sanity loss and Phase B dynamic radio).</summary>
        public event Action<string, int> OnWrongfulBurn;
        /// <summary>Raised when Shift 1, Shift 2, or Shift 3 begins.</summary>
        public event Action<int> OnShiftStarted;
        /// <summary>Raised after Shift 3's 4th miner verdict resolves (no 3rd mine descent; hook for Trial 074 ending).</summary>
        public event Action OnFinalShiftCompleted;

        private NarrativeDatabase _db;
        private NarrativeRunPlan _plan;
        private Dictionary<string, MinerSymptomAssignment> _symptoms;
        private DialogueSelectionEngine _dialogueEngine;
        private bool _initialized;

        public bool IsInitialized => _initialized;
        public int CurrentShiftNumber { get; private set; } = 1;
        public int TotalShifts => ShiftMinerCounts.Length;
        public int TotalMinersProcessed { get; private set; }
        public int WrongfulBurnCount { get; private set; }
        public bool FinalShiftCompleted { get; private set; }
        public int MasterSeed => RunSeedManager.Instance != null ? RunSeedManager.Instance.MasterSeed : 0;

        public NarrativeDatabase Database => _db;
        public NarrativeRunPlan Plan => _plan;
        public CharacterProfileDto CurrentMinerProfile { get; private set; }
        public MinerSymptomAssignment CurrentMinerSymptom { get; private set; }
        public MinerDialogueBundle CurrentMinerDialogueBundle { get; private set; }
        public IReadOnlyDictionary<string, MinerVerdict> RunVerdictHistory => _dialogueEngine != null ? _dialogueEngine.RunVerdictHistory : null;

        public int SplitPairCount => _plan != null ? _plan.SplitPairCount : 0;

        public static int GetShiftMinerCount(int shiftNumber)
        {
            int idx = Mathf.Clamp(shiftNumber - 1, 0, ShiftMinerCounts.Length - 1);
            return ShiftMinerCounts[idx];
        }

        public static int GetShiftTestQuota(int shiftNumber)
        {
            int idx = Mathf.Clamp(shiftNumber - 1, 0, ShiftTestQuotas.Length - 1);
            return ShiftTestQuotas[idx];
        }

        public static int GetShiftTestQuota(int shiftNumber, GameDifficulty difficulty)
        {
            return RunSaveStore.GetQuotaForShift(shiftNumber, difficulty);
        }

        public static int GetActiveShiftTestQuota(int shiftNumber)
        {
            return RunSaveStore.GetQuotaForShift(shiftNumber, RunSaveStore.GetDifficulty());
        }

        public static NarrativeRunDirector EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<NarrativeRunDirector>();
            if (existing != null)
            {
                Instance = existing;
                if (!existing._initialized) existing.InitializeRun();
                return existing;
            }
            if (host == null) host = new GameObject("Narrative Run Director");
            var dir = host.GetComponent<NarrativeRunDirector>();
            if (dir == null) dir = host.AddComponent<NarrativeRunDirector>();
            Instance = dir;
            if (!dir._initialized) dir.InitializeRun();
            return dir;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            InitializeRun();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Initializes database, 3-3-4 pair-splitting roster plan, deterministic symptoms, and dialogue selector.</summary>
        public void InitializeRun()
        {
            var seedMgr = RunSeedManager.EnsureInstance(gameObject);
            _db = NarrativeDatabase.Instance;

            CurrentShiftNumber = 1;
            TotalMinersProcessed = 0;
            WrongfulBurnCount = 0;
            FinalShiftCompleted = false;
            CurrentMinerProfile = null;
            CurrentMinerSymptom = null;
            CurrentMinerDialogueBundle = null;

            if (_db == null || _db.Characters == null || _db.Characters.Count == 0)
            {
                Debug.LogWarning("[Ward0] NarrativeRunDirector: NarrativeDatabase has no character profiles; falling back to legacy ShiftManager roster.");
                _initialized = false;
                return;
            }

            _plan = BuildRunSchedule(_db.Characters, seedMgr.RosterSeed, seedMgr.SymptomSeed);
            _symptoms = SymptomMatrixEngine.BuildRunAssignments(_db.Characters, _db.SymptomMatrix, _plan.InfectionMap, seedMgr.SymptomSeed);
            _dialogueEngine = new DialogueSelectionEngine(seedMgr.DialogueSeed, _db.DialogueRules, ActiveBluffConfig);
            _initialized = true;

            Debug.Log("[Ward0] NarrativeRunDirector ready — MasterSeed=" + seedMgr.MasterSeed
                + ", SplitPairs=" + _plan.SplitPairCount + "/" + _plan.TotalPairCount
                + ", Shifts=[3,3,4], Difficulty=" + RunSaveStore.DifficultyLabel(RunSaveStore.GetDifficulty()));

            OnShiftStarted?.Invoke(CurrentShiftNumber);
        }

        /// <summary>Re-rolls a fresh MasterSeed (or consumes a pending custom seed) and rebuilds the 3-3-4 schedule for NEW GAME / RESTART.</summary>
        public void StartFreshRun()
        {
            var seedMgr = RunSeedManager.EnsureInstance(gameObject);
            seedMgr.PrepareFreshRunSeed();
            InitializeRun();
        }

        /// <summary>
        /// Deterministically restores a saved mid-run checkpoint: re-applies <c>MasterSeed</c>, rebuilds the exact
        /// 3-3-4 schedule and symptoms, replays all recorded verdicts into <see cref="DialogueSelectionEngine"/>,
        /// and sets <see cref="CurrentShiftNumber"/> / counters without firing shift-start radio.
        /// </summary>
        public bool RestoreFromSave(RunSaveData save)
        {
            if (save == null || save.masterSeed <= 0) return false;
            var seedMgr = RunSeedManager.EnsureInstance(gameObject);
            seedMgr.InitializeSeed(save.masterSeed);

            _db = NarrativeDatabase.Instance;
            if (_db == null || _db.Characters == null || _db.Characters.Count == 0)
            {
                _initialized = false;
                return false;
            }

            _plan = BuildRunSchedule(_db.Characters, seedMgr.RosterSeed, seedMgr.SymptomSeed);
            _symptoms = SymptomMatrixEngine.BuildRunAssignments(_db.Characters, _db.SymptomMatrix, _plan.InfectionMap, seedMgr.SymptomSeed);
            _dialogueEngine = new DialogueSelectionEngine(seedMgr.DialogueSeed, _db.DialogueRules, ActiveBluffConfig);

            int restoredVerdicts = 0;
            if (save.verdictCharIds != null && save.verdictValues != null)
            {
                int n = Mathf.Min(save.verdictCharIds.Length, save.verdictValues.Length);
                for (int i = 0; i < n; i++)
                {
                    string cid = save.verdictCharIds[i];
                    var v = (MinerVerdict)save.verdictValues[i];
                    if (string.IsNullOrEmpty(cid) || v == MinerVerdict.None) continue;
                    _dialogueEngine.RecordVerdict(cid, v);
                    restoredVerdicts++;
                }
            }

            CurrentShiftNumber = Mathf.Clamp(save.currentShiftNumber, 1, TotalShifts);
            int processedPrior = 0;
            for (int s = 1; s < CurrentShiftNumber; s++) processedPrior += GetShiftMinerCount(s);
            TotalMinersProcessed = Mathf.Max(restoredVerdicts, processedPrior + Mathf.Max(0, save.processedCountInShift));
            WrongfulBurnCount = Mathf.Max(0, save.wrongfulBurnCount);
            FinalShiftCompleted = false;
            CurrentMinerProfile = null;
            CurrentMinerSymptom = null;
            CurrentMinerDialogueBundle = null;
            _initialized = true;

            Debug.Log("[Ward0] NarrativeRunDirector restored checkpoint — MasterSeed=" + seedMgr.MasterSeed
                + ", Shift=" + CurrentShiftNumber + ", ProcessedInShift=" + save.processedCountInShift
                + ", RestoredVerdicts=" + restoredVerdicts + ", Difficulty=" + RunSaveStore.DifficultyLabel((GameDifficulty)save.difficulty));
            return true;
        }

        /// <summary>Gets the scheduled miner entry for the current shift at <paramref name="indexInShift"/>.</summary>
        public ScheduledMinerEntry GetScheduledMiner(int shiftNumber, int indexInShift)
        {
            if (!_initialized || _plan == null) return null;
            int sIdx = shiftNumber - 1;
            if (sIdx < 0 || sIdx >= _plan.Shifts.Length) return null;
            var list = _plan.Shifts[sIdx];
            if (indexInShift < 0 || indexInShift >= list.Count) return null;
            return list[indexInShift];
        }

        /// <summary>Returns the precomputed 5-channel deterministic symptom assignment for <paramref name="characterId"/>.</summary>
        public MinerSymptomAssignment GetSymptomAssignment(string characterId)
        {
            if (_symptoms == null || string.IsNullOrEmpty(characterId)) return null;
            return _symptoms.TryGetValue(characterId, out var a) ? a : null;
        }

        /// <summary>
        /// Prepares the active miner's dialogue bundle and notifies listeners when they enter Cell A.
        /// </summary>
        public MinerDialogueBundle PrepareActiveMinerCase(ScheduledMinerEntry entry)
        {
            if (!_initialized || entry == null || entry.Profile == null) return null;

            CurrentMinerProfile = entry.Profile;
            CurrentMinerSymptom = GetSymptomAssignment(entry.Profile.id);

            bool partnerInfected = !string.IsNullOrEmpty(entry.Profile.partnerId)
                && _plan.InfectionMap.TryGetValue(entry.Profile.partnerId, out bool pInf) && pInf;

            CurrentMinerDialogueBundle = _dialogueEngine.PrepareCase(entry.Profile, entry.IsInfected, partnerInfected, CurrentShiftNumber);

            if (CurrentMinerDialogueBundle != null)
            {
                string introNote = entry.IsInfected
                    ? (CurrentMinerDialogueBundle.IsIntroBluffOrFalseAlarm ? "bluff" : "symptomatic")
                    : (CurrentMinerDialogueBundle.IsIntroBluffOrFalseAlarm ? "false-alarm" : "calm");
                string pairNote = CurrentMinerDialogueBundle.WasPartnerProcessed
                    ? ("history:" + CurrentMinerDialogueBundle.PartnerVerdict)
                    : ("roll=" + CurrentMinerDialogueBundle.PairRoll.ToString("F2")
                       + ", warnThresh=" + CurrentMinerDialogueBundle.ForwardWarnThreshold.ToString("F2")
                       + ", " + (CurrentMinerDialogueBundle.IsForwardIntelAccurate ? "accurate" : "misleading"));
                Debug.Log("[NarrativeSelect] " + entry.Profile.id
                    + " | shift=" + CurrentShiftNumber
                    + " | actualInfected=" + (entry.IsInfected ? "true" : "false")
                    + " | roll=" + CurrentMinerDialogueBundle.IntroRoll.ToString("F2")
                    + " -> " + CurrentMinerDialogueBundle.SelectedIntroSlotName + " (" + introNote + ")"
                    + " | pair -> " + CurrentMinerDialogueBundle.SelectedPairSlotName + " (" + pairNote + ")");
            }

            Debug.Log("[Ward0] Case Prepared [Shift " + CurrentShiftNumber + " #" + (entry.IndexInShift + 1) + "]: "
                + entry.Profile.fullName
                + " | Infected=" + entry.IsInfected
                + " | Syndrome=" + (CurrentMinerSymptom != null ? CurrentMinerSymptom.Syndrome.ToString() : "None")
                + " | Intro=" + (CurrentMinerDialogueBundle != null ? CurrentMinerDialogueBundle.SelectedIntroSlotName : "-")
                + " | PairLine=" + (CurrentMinerDialogueBundle != null ? CurrentMinerDialogueBundle.SelectedPairSlotName : "-"));

            if (NarrativeLogStore.Instance != null)
                NarrativeLogStore.Instance.SetCurrentDossier(CurrentMinerProfile);

            OnMinerCasePrepared?.Invoke(CurrentMinerProfile, CurrentMinerSymptom, CurrentMinerDialogueBundle);
            return CurrentMinerDialogueBundle;
        }

        /// <summary>Clears the active miner profile/dossier when a miner exits Cell A or is incinerated.</summary>
        public void ClearActiveMinerCase()
        {
            CurrentMinerProfile = null;
            CurrentMinerSymptom = null;
            CurrentMinerDialogueBundle = null;
            if (NarrativeLogStore.Instance != null)
                NarrativeLogStore.Instance.SetCurrentDossier(null);
        }

        /// <summary>Records the player's Clear or Incinerate verdict for the current miner.</summary>
        public void RecordVerdict(string characterId, bool incinerated, bool wasInfected)
        {
            if (!_initialized) return;
            var verdict = incinerated ? MinerVerdict.Incinerated : MinerVerdict.Cleared;
            if (_dialogueEngine != null && !string.IsNullOrEmpty(characterId))
                _dialogueEngine.RecordVerdict(characterId, verdict);

            TotalMinersProcessed++;
            OnMinerVerdictRecorded?.Invoke(characterId, verdict, wasInfected);

            if (incinerated && !wasInfected)
            {
                WrongfulBurnCount++;
                OnWrongfulBurn?.Invoke(characterId, WrongfulBurnCount);
            }
        }

        /// <summary>Advances from Shift 1 -> Shift 2 or Shift 2 -> Shift 3 after returning from a mine descent.</summary>
        public void AdvanceToNextShift()
        {
            if (CurrentShiftNumber >= TotalShifts) return;
            CurrentShiftNumber++;
            CurrentMinerProfile = null;
            CurrentMinerSymptom = null;
            CurrentMinerDialogueBundle = null;
            Debug.Log("[Ward0] Advancing to Shift " + CurrentShiftNumber
                + " (" + GetShiftMinerCount(CurrentShiftNumber) + " miners, scan quota "
                + GetActiveShiftTestQuota(CurrentShiftNumber) + ")");
            OnShiftStarted?.Invoke(CurrentShiftNumber);
        }

        /// <summary>Called after Shift 3's 4th verdict resolves (no 3rd descent).</summary>
        public void NotifyFinalShiftCompleted()
        {
            if (FinalShiftCompleted) return;
            FinalShiftCompleted = true;
            Debug.Log("[Ward0] Final shift (Shift 3, 10/10 miners) completed. Firing OnFinalShiftCompleted (Phase B Trial 074 hook).");
            OnFinalShiftCompleted?.Invoke();
        }

        /// <summary>
        /// Matches a narrative <paramref name="characterId"/> (e.g., <c>rauf_demir</c>) to the corresponding
        /// imported prefab inside <see cref="CharacterCatalog"/> regardless of roster array ordering.
        /// </summary>
        public static MinerSubject ResolvePrefabForCharacter(CharacterCatalog catalog, string characterId, MinerSubject fallback)
        {
            if (catalog != null && catalog.Roster != null && !string.IsNullOrEmpty(characterId))
            {
                string[] parts = characterId.ToLowerInvariant().Split('_');
                string first = parts.Length > 0 ? parts[0] : "";
                string last = parts.Length > 1 ? parts[parts.Length - 1] : first;

                for (int i = 0; i < catalog.Roster.Length; i++)
                {
                    var entry = catalog.Roster[i];
                    if (entry == null || entry.Prefab == null) continue;
                    string hay = ((entry.DisplayName ?? "") + " " + entry.Prefab.name).ToLowerInvariant();
                    hay = NormalizeAscii(hay);
                    if ((!string.IsNullOrEmpty(first) && hay.Contains(first))
                        || (!string.IsNullOrEmpty(last) && hay.Contains(last)))
                    {
                        return entry.Prefab;
                    }
                }
            }
            if (catalog != null && catalog.CellMiner != null) return catalog.CellMiner;
            return fallback;
        }

        // ============================================================ Pure C# 3-3-4 Pair-Splitting Schedule Builder (Unit-Test Ready)

        /// <summary>
        /// Deterministically shuffles the 10 miners into Shifts [3, 3, 4], guaranteeing at least 4 of 5 pairs
        /// (5/5 for standard 5-pair rosters) are placed in different shifts, with a balanced infection mix
        /// (1-2 infected per shift; never 0 and never all infected in any shift).
        /// </summary>
        public static NarrativeRunPlan BuildRunSchedule(
            IReadOnlyList<CharacterProfileDto> profiles,
            int rosterSeed,
            int symptomSeed)
        {
            var plan = new NarrativeRunPlan();
            if (profiles == null || profiles.Count == 0) return plan;

            var rosterRng = new System.Random(rosterSeed == 0 ? 1 : rosterSeed);
            var symptomRng = new System.Random(symptomSeed == 0 ? 1 : symptomSeed);

            // Group characters by pairId in stable order.
            var pairGroups = new List<List<CharacterProfileDto>>();
            var pairLookup = new Dictionary<string, List<CharacterProfileDto>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < profiles.Count; i++)
            {
                var p = profiles[i];
                if (p == null || string.IsNullOrEmpty(p.id)) continue;
                string key = string.IsNullOrEmpty(p.pairId) ? ("solo_" + p.id) : p.pairId;
                if (!pairLookup.TryGetValue(key, out var list))
                {
                    list = new List<CharacterProfileDto>(2);
                    pairLookup[key] = list;
                    pairGroups.Add(list);
                }
                list.Add(p);
            }

            plan.TotalPairCount = 0;
            for (int i = 0; i < pairGroups.Count; i++)
                if (pairGroups[i].Count == 2) plan.TotalPairCount++;

            // For the standard 5-pair / 10-character roster, use exact cross-shift spans:
            // 1 pair -> (Shift 1, Shift 2)
            // 2 pairs -> (Shift 1, Shift 3)
            // 2 pairs -> (Shift 2, Shift 3)
            // Shift capacities: S1 = 1+2 = 3, S2 = 1+2 = 3, S3 = 2+2 = 4, and 5/5 pairs are split!
            var shiftProfiles = new[]
            {
                new List<CharacterProfileDto>(3),
                new List<CharacterProfileDto>(3),
                new List<CharacterProfileDto>(4)
            };

            if (pairGroups.Count == 5 && plan.TotalPairCount == 5)
            {
                Shuffle(pairGroups, rosterRng);
                int[,] spans =
                {
                    { 0, 1 }, // Shift 1 & Shift 2
                    { 0, 2 }, // Shift 1 & Shift 3
                    { 0, 2 }, // Shift 1 & Shift 3
                    { 1, 2 }, // Shift 2 & Shift 3
                    { 1, 2 }  // Shift 2 & Shift 3
                };

                for (int i = 0; i < 5; i++)
                {
                    var pair = pairGroups[i];
                    bool flip = rosterRng.Next(2) == 1;
                    var first = flip ? pair[1] : pair[0];
                    var second = flip ? pair[0] : pair[1];
                    shiftProfiles[spans[i, 0]].Add(first);
                    shiftProfiles[spans[i, 1]].Add(second);
                }
            }
            else
            {
                // Generic fallback for non-standard profile counts.
                var all = new List<CharacterProfileDto>(profiles);
                Shuffle(all, rosterRng);
                int cursor = 0;
                for (int s = 0; s < 3; s++)
                {
                    int cap = ShiftMinerCounts[s];
                    for (int k = 0; k < cap && cursor < all.Count; k++)
                        shiftProfiles[s].Add(all[cursor++]);
                }
            }

            // Shuffle arrival order inside each shift & assign balanced infections (1-2 infected per shift).
            int runOrder = 0;
            for (int s = 0; s < 3; s++)
            {
                var list = shiftProfiles[s];
                Shuffle(list, rosterRng);

                int count = list.Count;
                int infectedCount = count <= 1 ? count : (count == 2 ? 1 : (1 + symptomRng.Next(2))); // 1 or 2 for size 3 or 4

                var infectedFlags = new List<bool>(count);
                for (int i = 0; i < count; i++) infectedFlags.Add(i < infectedCount);
                Shuffle(infectedFlags, symptomRng);

                for (int i = 0; i < count; i++)
                {
                    var p = list[i];
                    bool inf = infectedFlags[i];
                    var entry = new ScheduledMinerEntry
                    {
                        ShiftNumber = s + 1,
                        IndexInShift = i,
                        RunOrderIndex = runOrder++,
                        Profile = p,
                        IsInfected = inf
                    };
                    plan.Shifts[s].Add(entry);
                    plan.InfectionMap[p.id] = inf;
                    plan.ShiftOfCharacter[p.id] = s + 1;
                }
            }

            // Count verified split pairs.
            int split = 0;
            for (int i = 0; i < pairGroups.Count; i++)
            {
                var pair = pairGroups[i];
                if (pair.Count == 2
                    && plan.ShiftOfCharacter.TryGetValue(pair[0].id, out int sA)
                    && plan.ShiftOfCharacter.TryGetValue(pair[1].id, out int sB)
                    && sA != sB)
                {
                    split++;
                }
            }
            plan.SplitPairCount = split;
            return plan;
        }

        private static string NormalizeAscii(string s)
        {
            return s.Replace('ı', 'i').Replace('İ', 'i').Replace('ö', 'o').Replace('ü', 'u').Replace('ş', 's').Replace('ğ', 'g').Replace('ç', 'c');
        }

        private static void Shuffle<T>(List<T> list, System.Random rng)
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
