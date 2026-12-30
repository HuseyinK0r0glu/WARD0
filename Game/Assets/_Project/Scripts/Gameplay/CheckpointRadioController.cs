using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Orchestrates the 9 in-run Dispatch radio broadcasts from <c>05_Radio_Broadcasts_Template.json</c>
    /// (the 10th, <c>radio_ending_trial_074</c>, is driven by <see cref="EndingSequenceController"/>).
    /// Automatically unlocks each broadcast's <c>pauseNoteSummary</c> into <see cref="NarrativeLogStore"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public class CheckpointRadioController : MonoBehaviour
    {
        public static CheckpointRadioController Instance { get; private set; }

        private readonly HashSet<string> _playedIds = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        private bool _wrongfulBurnRadioPlayed;

        public static CheckpointRadioController EnsureInstance(GameObject host)
        {
            if (Instance != null)
            {
                Instance.EnsureSubscribed();
                return Instance;
            }
            var existing = FindFirstObjectByType<CheckpointRadioController>();
            if (existing != null)
            {
                Instance = existing;
                existing.EnsureSubscribed();
                return existing;
            }
            if (host == null) host = new GameObject("Checkpoint Radio Controller");
            var ctrl = host.GetComponent<CheckpointRadioController>();
            if (ctrl == null) ctrl = host.AddComponent<CheckpointRadioController>();
            Instance = ctrl;
            ctrl.EnsureSubscribed();
            return ctrl;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnEnable()
        {
            Subscribe();
        }

        private void Start()
        {
            Subscribe();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            if (Instance == this) Instance = null;
        }

        public void EnsureSubscribed()
        {
            Subscribe();
        }

        private void Subscribe()
        {
            var dir = NarrativeRunDirector.Instance;
            if (dir != null)
            {
                dir.OnShiftStarted -= HandleShiftStarted;
                dir.OnShiftStarted += HandleShiftStarted;
                dir.OnMinerCasePrepared -= HandleMinerCasePrepared;
                dir.OnMinerCasePrepared += HandleMinerCasePrepared;
                dir.OnWrongfulBurn -= HandleWrongfulBurn;
                dir.OnWrongfulBurn += HandleWrongfulBurn;
            }
        }

        private void Unsubscribe()
        {
            var dir = NarrativeRunDirector.Instance;
            if (dir != null)
            {
                dir.OnShiftStarted -= HandleShiftStarted;
                dir.OnMinerCasePrepared -= HandleMinerCasePrepared;
                dir.OnWrongfulBurn -= HandleWrongfulBurn;
            }
        }

        /// <summary>Clears played radio state when starting a fresh run from the Main Menu.</summary>
        public void ResetForNewRun()
        {
            EnsureSubscribed();
            _playedIds.Clear();
            _wrongfulBurnRadioPlayed = false;
        }

        /// <summary>Marks already-heard broadcasts from earlier shifts/protocols as played when loading a saved checkpoint.</summary>
        public void RestorePlayedStateFromSave(RunSaveData save)
        {
            EnsureSubscribed();
            _playedIds.Clear();
            _wrongfulBurnRadioPlayed = save != null && save.wrongfulBurnCount > 0;
            if (save == null) return;

            if (save.unlockedProtocolIds != null)
            {
                for (int i = 0; i < save.unlockedProtocolIds.Length; i++)
                    if (!string.IsNullOrEmpty(save.unlockedProtocolIds[i]))
                        _playedIds.Add(save.unlockedProtocolIds[i]);
            }

            // Always suppress earlier-shift and already-passed broadcasts on Continue.
            _playedIds.Add("radio_s1_advisory");
            if (save.currentShiftNumber > 1 || save.processedCountInShift >= 2 || save.inBreakdown)
                _playedIds.Add("radio_s1_rule_xray_uv");
            if (save.currentShiftNumber > 1 || save.processedCountInShift >= 3 || save.inBreakdown)
                _playedIds.Add("radio_s1_rule_thermal_uv");
            if (save.currentShiftNumber > 1)
            {
                _playedIds.Add("radio_s1_descent_1");
                _playedIds.Add("radio_s2_rule_hematologic");
            }
            if (save.currentShiftNumber > 2 || (save.currentShiftNumber == 2 && (save.processedCountInShift >= 2 || save.inBreakdown)))
                _playedIds.Add("radio_s2_rule_false_positives");
            if (save.currentShiftNumber > 2)
            {
                _playedIds.Add("radio_s2_descent_2");
                _playedIds.Add("radio_s3_quota_drop");
            }
            if (_wrongfulBurnRadioPlayed)
                _playedIds.Add("radio_dynamic_wrongful_burn");
        }

        /// <summary>Called by ShiftManager right after the intro fade settles to play Shift 1's opening advisory.</summary>
        public void PlayShift1OpeningAdvisory()
        {
            EnsureSubscribed();
            TriggerBroadcast("radio_s1_advisory");
        }

        /// <summary>Called by ShiftManager when a facility breakdown starts before Descent 1 or Descent 2.</summary>
        public void OnBreakdownStarted(int descentNumber)
        {
            EnsureSubscribed();
            if (descentNumber == 1) TriggerBroadcast("radio_s1_descent_1");
            else if (descentNumber == 2) TriggerBroadcast("radio_s2_descent_2");
        }

        /// <summary>Idempotent shift-start radio check (safe to call from both event listeners and ShiftManager).</summary>
        public void NotifyShiftStarted(int shiftNumber)
        {
            EnsureSubscribed();
            // Shift 1's opening advisory is fired explicitly after the intro fade via PlayShift1OpeningAdvisory().
            if (shiftNumber == 2) TriggerBroadcast("radio_s2_rule_hematologic");
            else if (shiftNumber == 3) TriggerBroadcast("radio_s3_quota_drop");
        }

        /// <summary>Idempotent miner-arrival radio check (0 = Miner #1, 1 = Miner #2, 2 = Miner #3).</summary>
        public void NotifyMinerCasePrepared(int shiftNumber, int minerIndexInShift)
        {
            EnsureSubscribed();
            if (shiftNumber == 1 && minerIndexInShift == 1)
                TriggerBroadcast("radio_s1_rule_xray_uv");
            else if (shiftNumber == 1 && minerIndexInShift == 2)
                TriggerBroadcast("radio_s1_rule_thermal_uv");
            else if (shiftNumber == 2 && minerIndexInShift == 1)
                TriggerBroadcast("radio_s2_rule_false_positives");
        }

        /// <summary>Idempotent first-wrongful-burn dynamic radio trigger.</summary>
        public void NotifyWrongfulBurn()
        {
            EnsureSubscribed();
            if (_wrongfulBurnRadioPlayed) return;
            _wrongfulBurnRadioPlayed = true;
            TriggerBroadcast("radio_dynamic_wrongful_burn");
        }

        private void HandleShiftStarted(int shiftNumber)
        {
            NotifyShiftStarted(shiftNumber);
        }

        private void HandleMinerCasePrepared(CharacterProfileDto profile, MinerSymptomAssignment symptom, MinerDialogueBundle bundle)
        {
            var sm = ShiftManager.Instance;
            var dir = NarrativeRunDirector.Instance;
            if (sm == null || dir == null) return;

            NotifyMinerCasePrepared(dir.CurrentShiftNumber, sm.MinersProcessed);
        }

        private void HandleWrongfulBurn(string characterId, int totalWrongfulBurns)
        {
            NotifyWrongfulBurn();
        }

        /// <summary>Plays a Dispatch radio broadcast once and logs its Pause NOTES summary if enabled.</summary>
        public bool TriggerBroadcast(string broadcastId, bool allowRepeat = false)
        {
            if (string.IsNullOrEmpty(broadcastId)) return false;
            EnsureSubscribed();
            if (!allowRepeat && _playedIds.Contains(broadcastId)) return false;

            var db = NarrativeDatabase.Instance;
            var dto = db != null ? db.GetRadioBroadcast(broadcastId) : null;
            if (dto == null || string.IsNullOrEmpty(dto.radioText))
            {
                Debug.LogWarning("[Ward0] CheckpointRadioController: Broadcast not found in NarrativeDatabase: " + broadcastId);
                return false;
            }

            _playedIds.Add(broadcastId);

            AudioClip clip = NarrativeSubtitlePlayer.TryLoadClip(dto.audioPath, SubtitleChannel.Radio, dto.audioId);
            float durSec = clip != null
                ? clip.length
                : NarrativeSubtitlePlayer.EstimateFallbackDuration(dto.radioText);
            string clipStatus = clip != null
                ? ("loaded (" + clip.name + ")")
                : ("missing (expected " + NarrativeSubtitlePlayer.NormalizeResourceKey(dto.audioPath) + ")");
            Debug.Log("[DispatchRadio] Triggered " + dto.id + " | clip=" + clipStatus + " | duration=" + durSec.ToString("F2") + "s");

            var sub = NarrativeSubtitlePlayer.EnsureInstance(gameObject);
            sub.Enqueue(
                "DISPATCH",
                dto.radioText,
                dto.audioPath,
                SubtitleChannel.Radio,
                false,
                0.40f,
                dto.audioId);

            if (dto.updatesPauseNotes)
            {
                var store = NarrativeLogStore.EnsureInstance(gameObject);
                store.UnlockProtocol(dto);
            }

            return true;
        }
    }
}
