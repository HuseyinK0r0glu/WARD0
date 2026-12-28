using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Ward0.Gameplay
{
    public enum ShiftPhase { Triage, Descent, Mine, Return, Complete, Failed }

    /// <summary>Live status of the Cell A containment interlock hardware above the observation glass.</summary>
    public enum ContainmentInterlockState { Standby, Armed, Incinerating, Disarmed }

    /// <summary>
    /// Runs the whole shift: triage miners upstairs -> facility breakdown -> descend and repair three systems while
    /// patrols hunt you -> return to the elevator. Also owns win / fail handling.
    /// </summary>
    public class ShiftManager : MonoBehaviour
    {
        public static ShiftManager Instance { get; private set; }

        [Header("Scene references")]
        [SerializeField] private PlayerController player;
        [SerializeField] private DeskController desk;
        [SerializeField] private MinerSubject minerPrefab;
        [SerializeField] private Transform minerSpawn;
        [SerializeField] private Transform cellGlass;
        [SerializeField] private ElevatorSystem elevator;
        [SerializeField] private EnemyDirector director;
        [SerializeField] private HudOverlay hud;
        [SerializeField] private ParticleSystem incineratorFire;
        [SerializeField] private Light incineratorLight;
        [SerializeField] private Light[] alarmLights;
        [SerializeField] private Light[] boothLights;

        [Header("Tuning (difficulty)")]
        [SerializeField] private int minersToProcess = 3;
        [SerializeField] private int repairsNeeded = 3;
        [SerializeField] private float mineSeconds = 600f;
        [SerializeField] private bool[] infectedPattern = { true, false, true, false, true };

        public ShiftPhase Phase { get; private set; } = ShiftPhase.Triage;
        public float TimeLeft { get; private set; }
        public int Repairs { get; private set; }
        public int RepairsNeeded => repairsNeeded;
        public int MinersProcessed { get; private set; }
        public int MinersToProcess => minersToProcess;
        public int CurrentShiftNumber => _narrative != null && _narrative.IsInitialized ? _narrative.CurrentShiftNumber : 1;
        public int TotalShifts => _narrative != null && _narrative.IsInitialized ? _narrative.TotalShifts : 1;
        public int TotalMinersProcessed => _narrative != null && _narrative.IsInitialized ? _narrative.TotalMinersProcessed : MinersProcessed;
        public string FailReason { get; private set; }
        public MinerSubject CurrentMiner { get; private set; }
        public float ElapsedMine { get; private set; }
        public ContainmentInterlockState InterlockState { get; private set; } = ContainmentInterlockState.Standby;
        public event System.Action<ContainmentInterlockState> OnInterlockStateChanged;

        private bool _busy, _verdictReserved; private float _alarmT;
        private int _objKey = -1; private string _objText = "";
        private readonly List<RosterPick> _rosterDeck = new List<RosterPick>();
        private RunSeedManager _seedManager;
        private NarrativeRunDirector _narrative;
        private TestQuotaManager _quota;
        private NarrativeLogStore _logStore;
        private NarrativeDocumentOverlay _docOverlay;
        private NarrativeSubtitlePlayer _subtitles;
        private CheckpointRadioController _radio;
        private MineNoteManager _mineNotes;
        private EndingSequenceController _ending;
        private MainMenuOverlay _mainMenu;
        private WakeUpIntroSequence _wakeUp;
        private string _currentCharacterId = "";

        private struct RosterPick
        {
            public string DisplayName;
            public MinerSubject Prefab;
        }

        private void Awake()
        {
            Instance = this;
            Time.timeScale = 1f;
            _seedManager = RunSeedManager.EnsureInstance(gameObject);
            _narrative = NarrativeRunDirector.EnsureInstance(gameObject);
            _quota = TestQuotaManager.EnsureInstance(gameObject);
            _logStore = NarrativeLogStore.EnsureInstance(gameObject);
            _docOverlay = NarrativeDocumentOverlay.EnsureInstance(gameObject);
            _subtitles = NarrativeSubtitlePlayer.EnsureInstance(gameObject);
            _radio = CheckpointRadioController.EnsureInstance(gameObject);
            _mineNotes = MineNoteManager.EnsureInstance(gameObject);
            _ending = EndingSequenceController.EnsureInstance(gameObject);
            _mainMenu = MainMenuOverlay.EnsureInstance(gameObject);
            _wakeUp = WakeUpIntroSequence.EnsureInstance(gameObject);
            CheckpointAtmosphereDresser.EnsureInstance(gameObject);
            RunSaveStore.ApplyStoredSettings();
            if (_narrative != null && _narrative.IsInitialized)
            {
                minersToProcess = NarrativeRunDirector.GetShiftMinerCount(_narrative.CurrentShiftNumber);
            }
        }

        private void OnDestroy()
        {
            if (_mainMenu != null)
            {
                _mainMenu.OnNewGameRequested -= HandleNewGameRequested;
                _mainMenu.OnContinueRequested -= HandleContinueRequested;
            }
        }

        private void Start()
        {
            PersonnelDossierInteractable.EnsureOnDesk(desk);
            if (_mainMenu != null)
            {
                _mainMenu.OnNewGameRequested -= HandleNewGameRequested;
                _mainMenu.OnNewGameRequested += HandleNewGameRequested;
                _mainMenu.OnContinueRequested -= HandleContinueRequested;
                _mainMenu.OnContinueRequested += HandleContinueRequested;
            }

            if (MainMenuOverlay.IsOpen)
            {
                // Hold shift start, radio, and miner spawning while the opaque black Main Menu is active.
                if (player != null) player.Frozen = true;
                if (hud != null) hud.SetFade(0f);
                return;
            }

            // Reloaded via RESTART SHIFT / NEW RUN (SkipMenuOnNextLoad consumed) -> launch fresh run + Wake-Up.
            BeginNewGameFlow();
        }

        private void HandleNewGameRequested()
        {
            BeginNewGameFlow();
        }

        private void BeginNewGameFlow()
        {
            RunSaveStore.Clear();
            RunSaveStore.ApplyStoredSettings(SanitySystem.Instance);
            if (_logStore != null) _logStore.ResetFullRun();
            if (SanitySystem.Instance != null) SanitySystem.Instance.ResetFullRun();
            if (_radio != null) _radio.ResetForNewRun();
            if (_mineNotes != null) _mineNotes.ClearSpawnedNotes();
            if (_narrative != null) _narrative.StartFreshRun();

            Phase = ShiftPhase.Triage;
            SetInterlockState(ContainmentInterlockState.Standby);
            MinersProcessed = 0;
            Repairs = 0;
            minersToProcess = _narrative != null && _narrative.IsInitialized
                ? NarrativeRunDirector.GetShiftMinerCount(_narrative.CurrentShiftNumber)
                : 3;

            if (hud != null) hud.SetFade(0f);

            if (_wakeUp != null)
            {
                _wakeUp.Play(player, () => StartCoroutine(PostWakeUpStartRoutine()));
            }
            else
            {
                StartCoroutine(Intro());
            }
        }

        private IEnumerator PostWakeUpStartRoutine()
        {
            Say(GameText.Intro, 6f, true, HudOverlay.Tone.Info);
            if (_radio != null) _radio.PlayShift1OpeningAdvisory();
            SaveRunCheckpoint(false);
            yield return new WaitForSeconds(2.0f);
            SpawnNextMiner();
        }

        private void HandleContinueRequested(RunSaveData save)
        {
            StartCoroutine(ContinueSavedRunRoutine(save));
        }

        private IEnumerator ContinueSavedRunRoutine(RunSaveData save)
        {
            if (save == null)
            {
                BeginNewGameFlow();
                yield break;
            }

            var diff = (GameDifficulty)save.difficulty;
            RunSaveStore.SetDifficulty(diff);
            RunSaveStore.ApplyStoredSettings(SanitySystem.Instance);

            if (SanitySystem.Instance != null)
            {
                SanitySystem.Instance.ApplyDifficulty(diff);
                SanitySystem.Instance.RestorePermanentBaseline(save.permanentSanityBaseline);
            }

            bool restored = _narrative != null && _narrative.RestoreFromSave(save);
            if (!restored)
            {
                BeginNewGameFlow();
                yield break;
            }

            if (_logStore != null)
                _logStore.RestoreFromSave(save.unlockedProtocolIds, save.collectedNoteIds, NarrativeDatabase.Instance);
            if (_radio != null)
                _radio.RestorePlayedStateFromSave(save);

            minersToProcess = NarrativeRunDirector.GetShiftMinerCount(save.currentShiftNumber);
            MinersProcessed = Mathf.Clamp(save.processedCountInShift, 0, minersToProcess);
            Repairs = 0;

            if (hud != null) hud.SetFade(1f);
            if (player != null) player.Frozen = true;
            Cursor.visible = false;

            if (hud != null) yield return hud.Fade(0f, 1.0f);

            if (player != null) player.Frozen = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            if (save.inBreakdown || MinersProcessed >= minersToProcess)
            {
                if (_narrative.CurrentShiftNumber >= _narrative.TotalShifts)
                {
                    Phase = ShiftPhase.Complete;
                    _busy = false;
                    RunSaveStore.Clear();
                    _narrative.NotifyFinalShiftCompleted();
                }
                else
                {
                    StartBreakdown();
                }
                yield break;
            }

            Phase = ShiftPhase.Triage;
            SpawnNextMiner();
        }

        private void SaveRunCheckpoint(bool inBreakdown)
        {
            if (_narrative == null || !_narrative.IsInitialized) return;
            var sanity = SanitySystem.Instance;
            float baseline = sanity != null ? sanity.Baseline : 100f;
            RunSaveStore.SaveCurrentRun(
                _narrative.MasterSeed,
                _narrative.CurrentShiftNumber,
                MinersProcessed,
                inBreakdown,
                baseline,
                RunSaveStore.GetDifficulty(),
                _narrative.WrongfulBurnCount,
                _narrative.RunVerdictHistory,
                _logStore);
        }

        private IEnumerator Intro()
        {
            if (hud != null) yield return hud.Fade(0f, 2.2f);
            SaveRunCheckpoint(false);
            Say(GameText.Intro, 6f, true, HudOverlay.Tone.Info);
            if (_radio != null) _radio.PlayShift1OpeningAdvisory();
            yield return new WaitForSeconds(2.5f);
            SpawnNextMiner();
        }

        /// <summary>Current objective line for the HUD (cached, rebuilt only when the phase or progress changes).</summary>
        public string ObjectiveText
        {
            get
            {
                int key = ((CurrentShiftNumber * 16 + (int)Phase) * 32 + MinersProcessed) * 32 + Repairs;
                if (key != _objKey) { _objKey = key; _objText = GameText.Objective(Phase, MinersProcessed, minersToProcess, Repairs, repairsNeeded); }
                return _objText;
            }
        }

        private void Update()
        {
            if (Phase == ShiftPhase.Mine || Phase == ShiftPhase.Return)
            {
                ElapsedMine += Time.deltaTime;
                TimeLeft = Mathf.Max(0f, TimeLeft - Time.deltaTime);
                if (TimeLeft <= 0f) Fail(FailCause.Reactor);
                if (SanitySystem.Instance != null && SanitySystem.Instance.Effective <= 0.5f) Fail(FailCause.Mind);
            }
            if (Phase == ShiftPhase.Descent && alarmLights != null)
            {
                _alarmT += Time.deltaTime; float k = 0.5f + 0.5f * Mathf.Sin(_alarmT * 6f);
                foreach (var l in alarmLights) if (l != null) { l.enabled = true; l.intensity = 3f * k; }
            }
            if ((Phase == ShiftPhase.Failed || (Phase == ShiftPhase.Complete && !EndingSequenceController.IsEndingActive))
                && !MainMenuOverlay.IsOpen && !WakeUpIntroSequence.IsPlaying
                && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
            {
                RunSaveStore.Clear();
                MainMenuOverlay.SkipMenuOnNextLoad = true;
                SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
            }
        }

        /// <summary>Queue a routine on-screen message.</summary>
        public void Say(string msg, float seconds = 4f) { if (hud != null) hud.Say(msg, seconds); }
        /// <summary>Queue an on-screen message; important ones are never overwritten or dropped in favour of routine ones.</summary>
        public void Say(string msg, float seconds, bool important, HudOverlay.Tone tone = HudOverlay.Tone.Info) { if (hud != null) hud.Say(msg, seconds, important, tone); }

        // ------------------------------------------------------------ triage
        private void SpawnNextMiner()
        {
            if (Phase != ShiftPhase.Triage) return;

            var catalog = Resources.Load<CharacterCatalog>(CharacterCatalog.ResourceName);
            var prefab = minerPrefab;
            string displayName = prefab != null ? prefab.name : "";
            bool infected = infectedPattern[MinersProcessed % infectedPattern.Length];
            ScheduledMinerEntry scheduled = null;
            MinerSymptomAssignment symptomAssignment = null;

            if (_narrative != null && _narrative.IsInitialized)
            {
                scheduled = _narrative.GetScheduledMiner(_narrative.CurrentShiftNumber, MinersProcessed);
                if (scheduled != null && scheduled.Profile != null)
                {
                    prefab = NarrativeRunDirector.ResolvePrefabForCharacter(catalog, scheduled.Profile.id, minerPrefab);
                    displayName = scheduled.Profile.fullName;
                    infected = scheduled.IsInfected;
                    symptomAssignment = _narrative.GetSymptomAssignment(scheduled.Profile.id);
                    _currentCharacterId = scheduled.Profile.id;
                }
            }

            if (scheduled == null)
            {
                _currentCharacterId = "";
                if (CatalogHasRoster(catalog))
                {
                    if (_rosterDeck.Count == 0) ShuffleRoster(catalog);
                    var pick = _rosterDeck[0];
                    _rosterDeck.RemoveAt(0);
                    prefab = pick.Prefab;
                    displayName = string.IsNullOrEmpty(pick.DisplayName) ? prefab.name : pick.DisplayName;
                }
                else if (catalog != null && catalog.CellMiner != null)
                {
                    prefab = catalog.CellMiner;
                    displayName = prefab.name;
                }
            }

            if (prefab == null) return;

            CurrentMiner = Instantiate(prefab, minerSpawn.position, minerSpawn.rotation);

            // Bind deterministic 5-channel SymptomMatrixEngine profile BEFORE Setup() so UV reveal & desk readouts match on frame 0.
            if (symptomAssignment != null)
            {
                var profileComp = CurrentMiner.GetComponent<MinerDiagnosticProfile>();
                if (profileComp == null) profileComp = CurrentMiner.gameObject.AddComponent<MinerDiagnosticProfile>();
                profileComp.ApplyAssignment(symptomAssignment);
            }

            CurrentMiner.Setup(infected, cellGlass);

            if (scheduled != null && _narrative != null)
            {
                _narrative.PrepareActiveMinerCase(scheduled);
            }

            if (_quota != null)
            {
                int quotaLimit = NarrativeRunDirector.GetActiveShiftTestQuota(CurrentShiftNumber);
                string cid = !string.IsNullOrEmpty(_currentCharacterId) ? _currentCharacterId : displayName;
                _quota.BeginMinerCase(cid, quotaLimit);
            }

            if (desk != null) desk.SetSubject(CurrentMiner);
            SetInterlockState(ContainmentInterlockState.Armed);
            _busy = false;
            Debug.Log("[Ward0] Spawned miner [Shift " + CurrentShiftNumber + "]: " + displayName + " (prefab: " + prefab.name + ", infected=" + infected + ")");
            Say(GameText.MinerArrives(MinersProcessed + 1, minersToProcess), 4f);
        }

        private static bool CatalogHasRoster(CharacterCatalog catalog)
        {
            if (catalog == null || catalog.Roster == null) return false;
            for (int i = 0; i < catalog.Roster.Length; i++)
                if (catalog.Roster[i] != null && catalog.Roster[i].Prefab != null) return true;
            return false;
        }

        /// <summary>Fisher-Yates at the start of a deal. Nobody repeats until this deck is empty.</summary>
        private void ShuffleRoster(CharacterCatalog catalog)
        {
            _rosterDeck.Clear();
            if (catalog == null || catalog.Roster == null) return;
            for (int i = 0; i < catalog.Roster.Length; i++)
            {
                var entry = catalog.Roster[i];
                if (entry == null || entry.Prefab == null) continue;
                _rosterDeck.Add(new RosterPick { DisplayName = entry.DisplayName, Prefab = entry.Prefab });
            }
            for (int i = _rosterDeck.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                var swap = _rosterDeck[i];
                _rosterDeck[i] = _rosterDeck[j];
                _rosterDeck[j] = swap;
            }
        }

        public bool CanSubmitVerdict => Phase == ShiftPhase.Triage && CurrentMiner != null && !_busy && !_verdictReserved && CurrentMiner.IsReady;

        /// <summary>Immediately locks verdict levers/switches the instant INCINERATE is pulled to prevent double-triggering.</summary>
        public void ReserveVerdictLock()
        {
            if (CanSubmitVerdict) _verdictReserved = true;
        }

        /// <summary>Tell the player why no verdict can be given right now (no miner, miner still arriving, triage over).</summary>
        public void ExplainNoVerdict()
        {
            if (Phase != ShiftPhase.Triage) Say(GameText.TriageDone, 2.5f);
            else if (CurrentMiner == null) Say(GameText.NoMinerInCell, 2.5f);
            else Say(GameText.MinerNotReady, 2.5f);
        }

        public void SubmitVerdict(bool incinerate, bool fromReservedLock = false)
        {
            bool allowed = fromReservedLock ? (_verdictReserved && Phase == ShiftPhase.Triage && CurrentMiner != null && !_busy) : CanSubmitVerdict;
            if (!allowed) { ExplainNoVerdict(); return; }
            _verdictReserved = false;
            _busy = true; var m = CurrentMiner; CurrentMiner = null;
            string resolvedCharId = _currentCharacterId;
            if (string.IsNullOrEmpty(resolvedCharId) && m != null && m.DiagnosticProfile != null) resolvedCharId = m.DiagnosticProfile.CharacterId;
            if (desk != null) desk.SetSubject(null);
            if (_quota != null) _quota.ClearMinerCase();
            StartCoroutine(VerdictRoutine(m, incinerate, resolvedCharId));
        }

        private void SetInterlockState(ContainmentInterlockState state)
        {
            if (InterlockState == state) return;
            InterlockState = state;
            OnInterlockStateChanged?.Invoke(state);
        }

        private IEnumerator VerdictRoutine(MinerSubject m, bool incinerate, string characterId)
        {
            if (!incinerate)
            {
                // Flush any queued/active miner dialogue immediately without dropping [DISPATCH] radio broadcasts.
                if (_subtitles != null) _subtitles.CancelMinerSpeech();
                // Disarm containment interlock the instant CLEAR is pulled.
                SetInterlockState(ContainmentInterlockState.Disarmed);
                if (m.Infected)
                {
                    if (_narrative != null && _narrative.IsInitialized) _narrative.RecordVerdict(characterId, false, true);
                    Say(GameText.VerdictClear, 1.2f, true);
                    yield return new WaitForSeconds(1.0f);
                    yield return m.Ambush();
                    Fail(FailCause.ClearedInfected);
                    yield break;
                }
                Say(GameText.ClearHealthy, 3f, true);
                yield return m.Release();
                SetInterlockState(ContainmentInterlockState.Standby);
            }
            else
            {
                // Flush prior miner chatter right before queueing Burn_Protest -> Burn_Scream (preserving Radio broadcasts).
                if (_subtitles != null) _subtitles.CancelMinerSpeech();
                // 2.5-second pre-ignition warning countdown: 4 escalating beeps + gas-valve hiss + amber grate flicker + Burn_Protest at t=0.15s.
                SetInterlockState(ContainmentInterlockState.Incinerating);
                Say(GameText.VerdictIncinerate, 2.4f, true);
                yield return IncinerationWarningCountdown();

                // t = 2.50s — actual ignition: flames, heat roar, Burn_Scream, and burn death animation.
                if (_subtitles != null) _subtitles.PlayCurrentMinerBurnScream();
                if (incineratorFire != null) incineratorFire.Play();
                if (incineratorLight != null) incineratorLight.enabled = true;
                ProceduralAudio.PlayAt(ProceduralAudio.Whoosh(), minerSpawn.position, 1f, 30f, 0.6f);
                yield return m.Burn();
                if (incineratorFire != null) incineratorFire.Stop();
                if (incineratorLight != null) incineratorLight.enabled = false;
                SetInterlockState(ContainmentInterlockState.Standby);
                if (!m.Infected)
                {
                    if (SanitySystem.Instance != null) SanitySystem.Instance.PunishInnocentIncineration();
                    Say(GameText.IncinerateHealthy, 5f, true, HudOverlay.Tone.Danger);
                    if (hud != null) hud.Flash(new Color(0.5f, 0f, 0f), 0.6f);
                }
                else Say(GameText.IncinerateInfected, 3f, true, HudOverlay.Tone.Good);
            }

            if (_subtitles != null) _subtitles.ClearActiveMiner();

            if (_narrative != null && _narrative.IsInitialized)
                _narrative.RecordVerdict(characterId, incinerate, m.Infected);

            MinersProcessed++;
            yield return new WaitForSeconds(2.5f);

            if (MinersProcessed >= minersToProcess)
            {
                // Shifts 1 & 2 transition into Mine Descent 1 & 2.
                // Shift 3 (Final, 4th miner / 10th total) does NOT trigger a 3rd descent: fire OnFinalShiftCompleted and pause cycling.
                if (_narrative != null && _narrative.IsInitialized && _narrative.CurrentShiftNumber >= _narrative.TotalShifts)
                {
                    Phase = ShiftPhase.Complete;
                    _busy = false;
                    RunSaveStore.Clear();
                    if (SanitySystem.Instance != null) SanitySystem.Instance.ClearTemporaryDecay();
                    _narrative.NotifyFinalShiftCompleted();
                }
                else
                {
                    SaveRunCheckpoint(true);
                    StartBreakdown();
                }
            }
            else
            {
                SaveRunCheckpoint(false);
                SpawnNextMiner();
            }
        }

        /// <summary>
        /// 2.5-second pre-ignition priming sequence: 4 escalating industrial beeps (880 -> 1040 Hz),
        /// subtle gas-valve hiss, amber warning flicker on the cell grate light, and the miner's
        /// <c>Burn_Protest</c> plea at t = 0.15s before flames and <c>Burn_Scream</c> trigger at t = 2.50s.
        /// </summary>
        private IEnumerator IncinerationWarningCountdown()
        {
            const float totalDuration = 2.50f;
            float[] beepTimes = { 0.00f, 0.65f, 1.30f, 1.95f };
            int nextBeep = 0;
            bool protestFired = false;

            Vector3 gratePos = minerSpawn != null ? minerSpawn.position : transform.position;
            ProceduralAudio.PlayAt(ProceduralAudio.Hiss(), gratePos, 0.34f, 24f, 1.15f);

            Color savedLightCol = Color.white;
            float savedLightIntensity = 10f;
            if (incineratorLight != null)
            {
                savedLightCol = incineratorLight.color;
                savedLightIntensity = incineratorLight.intensity;
                incineratorLight.color = new Color(0.847f, 0.608f, 0.235f); // muted industrial amber #D89B3C
            }

            float elapsed = 0f;
            while (elapsed < totalDuration)
            {
                if (!PauseMenuOverlay.IsPaused)
                {
                    while (nextBeep < beepTimes.Length && elapsed >= beepTimes[nextBeep])
                    {
                        ProceduralAudio.Play2D(ProceduralAudio.IncineratorWarningBeep(nextBeep), 0.45f);
                        nextBeep++;
                    }

                    if (!protestFired && elapsed >= 0.15f)
                    {
                        protestFired = true;
                        if (_subtitles != null) _subtitles.PlayCurrentMinerBurnProtest();
                    }

                    if (incineratorLight != null)
                    {
                        // Pulse amber warning glow in sync with the 4 beeps (intensifying toward ignition).
                        float phase = (elapsed % 0.65f) / 0.65f;
                        bool lit = phase < 0.34f || (elapsed > 2.15f && ((int)(elapsed * 18f) & 1) == 0);
                        incineratorLight.enabled = lit;
                        incineratorLight.intensity = lit ? savedLightIntensity * Mathf.Lerp(0.32f, 0.68f, elapsed / totalDuration) : 0f;
                    }

                    elapsed += Time.deltaTime;
                }
                yield return null;
            }

            if (incineratorLight != null)
            {
                incineratorLight.color = savedLightCol;
                incineratorLight.intensity = savedLightIntensity;
                incineratorLight.enabled = false;
            }
        }

        private void StartBreakdown()
        {
            Phase = ShiftPhase.Descent; _busy = false;
            SetInterlockState(ContainmentInterlockState.Standby);
            if (_subtitles != null) _subtitles.CancelMinerSpeech();
            ProceduralAudio.Play2D(ProceduralAudio.Alarm(), 0.5f);
            StartCoroutine(AlarmLoop());
            Say(GameText.Breakdown(repairsNeeded), 8f, true, HudOverlay.Tone.Danger);
            if (hud != null) hud.Flash(new Color(0.6f, 0.05f, 0.02f), 0.5f);
            int descentNum = CurrentShiftNumber;
            if (_radio != null) _radio.OnBreakdownStarted(descentNum);
            if (_mineNotes != null) _mineNotes.PrepareNotesForDescent(descentNum);
        }

        private IEnumerator AlarmLoop()
        {
            while (Phase == ShiftPhase.Descent) { ProceduralAudio.Play2D(ProceduralAudio.Alarm(), 0.25f); yield return new WaitForSeconds(2.2f); }
            if (alarmLights != null) foreach (var l in alarmLights) if (l != null) l.enabled = false;
        }

        // ------------------------------------------------------------ elevator
        public void RequestElevator(ElevatorCar car)
        {
            if (_busy || elevator == null) return;
            if (car.IsUpper)
            {
                if (Phase == ShiftPhase.Triage) { Say(GameText.ElevatorLockedTriage(minersToProcess - MinersProcessed), 4f, false, HudOverlay.Tone.Warn); return; }
                if (Phase != ShiftPhase.Descent) { Say(GameText.ElevatorNotNeeded, 2.5f, false, HudOverlay.Tone.Warn); return; }
                StartCoroutine(RideRoutine(car, ShiftPhase.Mine));
            }
            else
            {
                if (Phase == ShiftPhase.Return) StartCoroutine(RideRoutine(car, ShiftPhase.Complete));
                else Say(GameText.ElevatorLockedRepairs(repairsNeeded - Repairs), 4f, false, HudOverlay.Tone.Warn);
            }
        }

        private IEnumerator RideRoutine(ElevatorCar from, ShiftPhase next)
        {
            _busy = true;
            yield return elevator.Ride(from, hud, player);
            if (next == ShiftPhase.Mine)
            {
                Phase = ShiftPhase.Mine; TimeLeft = mineSeconds;
                if (director != null) director.StartPatrols(1);
                Say(GameText.MineArrive(repairsNeeded), 8f, true);
            }
            else
            {
                if (director != null) director.StopPatrols();
                // Temporary gas decay clears upstairs; Permanent Baseline loss (-22 per wrongful burn) persists across Shifts 1 -> 2 -> 3.
                if (SanitySystem.Instance != null) SanitySystem.Instance.ClearTemporaryDecay();

                if (_narrative != null && _narrative.IsInitialized && _narrative.CurrentShiftNumber < _narrative.TotalShifts)
                {
                    // Return upstairs after Descent 1 or Descent 2 -> advance to Shift 2 (3 miners) or Shift 3 (4 miners, quota 2).
                    if (alarmLights != null) foreach (var l in alarmLights) if (l != null) l.enabled = false;
                    Repairs = 0;

                    _narrative.AdvanceToNextShift();
                    if (ZoneStreamer.Instance != null) ZoneStreamer.Instance.ResetForNextDescent();
                    if (MineMap.Instance != null) MineMap.Instance.ResetForNextDescent(_narrative.CurrentShiftNumber);
                    if (_mineNotes != null) _mineNotes.ClearSpawnedNotes();
                    foreach (var st in FindObjectsByType<RepairStation>(FindObjectsSortMode.None))
                        if (st != null) st.ResetForNextDescent();

                    minersToProcess = NarrativeRunDirector.GetShiftMinerCount(_narrative.CurrentShiftNumber);
                    MinersProcessed = 0;
                    Phase = ShiftPhase.Triage;
                    _busy = false;
                    SaveRunCheckpoint(false);
                    yield return new WaitForSeconds(1.2f);
                    SpawnNextMiner();
                    yield break;
                }

                Phase = ShiftPhase.Complete;
                if (hud != null) hud.ShowEnd(true, GameText.WinTitle, BuildSummary(), GameText.WinNext);
                player.Frozen = true;
            }
            _busy = false;
        }

        private string BuildSummary()
        {
            var s = SanitySystem.Instance;
            return GameText.WinBody(FormatTime(ElapsedMine), s != null ? Mathf.RoundToInt(s.Baseline) : 100, MinersProcessed);
        }

        public static string FormatTime(float t) { int m = Mathf.FloorToInt(t / 60f), s = Mathf.FloorToInt(t % 60f); return m.ToString("0") + ":" + s.ToString("00"); }

        // ------------------------------------------------------------ mine events
        public void OnRepairDone(RepairStation st)
        {
            Repairs++;
            if (director != null) director.SetMax(Mathf.Min(3, 1 + Repairs));
            if (Repairs >= repairsNeeded)
            {
                Phase = ShiftPhase.Return;
                Say(GameText.AllRepaired, 7f, true, HudOverlay.Tone.Good);
            }
            else Say(GameText.RepairDone(st.StationName, repairsNeeded - Repairs), 5f, true, HudOverlay.Tone.Good);
        }

        public void OnCorridorSwapped(MineCorridor c)
        {
            if (c != null) Say(c.Hidden ? GameText.CorridorShifted : GameText.CorridorCollapsed, 5f, true, HudOverlay.Tone.Warn);
        }

        public void PlayerCaught(PatrolEnemy e)
        {
            if (Phase == ShiftPhase.Failed) return;
            player.Frozen = true;
            e.Lunge(player.transform.position);
            ProceduralAudio.PlayAt(ProceduralAudio.Growl(), e.transform.position, 1f, 25f, 0.8f);
            Fail(FailCause.Patrol);
        }

        /// <summary>End the shift in failure with a custom explanation (generic result screen).</summary>
        public void Fail(string reason) { Fail(FailCause.Other, reason); }

        /// <summary>End the shift in failure; the result screen text comes from <see cref="GameText"/>.</summary>
        public void Fail(FailCause cause) { Fail(cause, GameText.FailBody(cause)); }

        private void Fail(FailCause cause, string reason)
        {
            if (Phase == ShiftPhase.Failed) return;
            Phase = ShiftPhase.Failed; FailReason = reason;
            SetInterlockState(ContainmentInterlockState.Standby);
            RunSaveStore.Clear();
            player.Frozen = true;
            if (director != null) director.Pause();
            if (hud != null) hud.ShowEnd(false, GameText.FailTitle(cause), reason, GameText.FailNext(cause));
        }
    }
}
