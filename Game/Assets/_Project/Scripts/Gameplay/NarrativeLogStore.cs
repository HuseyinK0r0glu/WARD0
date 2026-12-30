using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>One unlocked Dispatch protocol summary stored for Pause &gt; NOTES.</summary>
    public sealed class ProtocolLogEntry
    {
        public string BroadcastId;
        public int Shift;
        public string Summary;
    }

    /// <summary>
    /// Runtime narrative log store for the active run: tracks unlocked Dispatch protocol summaries,
    /// collected Mine Notes, the active miner's Personnel Dossier, and a brief HUD save-toast notification.
    /// </summary>
    [DefaultExecutionOrder(-140)]
    [DisallowMultipleComponent]
    public class NarrativeLogStore : MonoBehaviour
    {
        public static NarrativeLogStore Instance { get; private set; }

        [SerializeField] private float toastDurationSeconds = 3.0f;

        public event Action OnLogUpdated;

        private readonly List<ProtocolLogEntry> _protocols = new List<ProtocolLogEntry>(10);
        private readonly HashSet<string> _protocolIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly List<MineNoteDto> _mineNotes = new List<MineNoteDto>(10);
        private readonly HashSet<string> _mineNoteIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private CharacterProfileDto _currentDossierProfile;
        private string _toastText = "";
        private float _toastTimer;

        public IReadOnlyList<ProtocolLogEntry> UnlockedProtocols => _protocols;
        public IReadOnlyList<MineNoteDto> CollectedMineNotes => _mineNotes;
        public int TotalNotesCount => _protocols.Count + _mineNotes.Count;
        public CharacterProfileDto CurrentDossierProfile => _currentDossierProfile;
        public string ActiveToastText => _toastTimer > 0f ? _toastText : "";
        public float ActiveToastAlpha => _toastTimer <= 0f ? 0f : Mathf.Clamp01(Mathf.Min(_toastTimer / 0.4f, (toastDurationSeconds - _toastTimer + 0.05f) / 0.2f));

        public static NarrativeLogStore EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<NarrativeLogStore>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            if (host == null) host = new GameObject("Narrative Log Store");
            var store = host.GetComponent<NarrativeLogStore>();
            if (store == null) store = host.AddComponent<NarrativeLogStore>();
            Instance = store;
            return store;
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

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            if (_toastTimer > 0f && !PauseMenuOverlay.IsPaused)
                _toastTimer = Mathf.Max(0f, _toastTimer - Time.deltaTime);
        }

        /// <summary>Updates the current Cell A miner dossier (pass null when the cell is empty).</summary>
        public void SetCurrentDossier(CharacterProfileDto profile)
        {
            _currentDossierProfile = profile;
            OnLogUpdated?.Invoke();
        }

        /// <summary>Unlocks a Dispatch radio protocol summary into Pause &gt; NOTES (deduplicated).</summary>
        public bool UnlockProtocol(RadioBroadcastDto broadcast)
        {
            if (broadcast == null || !broadcast.updatesPauseNotes) return false;
            string summary = !string.IsNullOrEmpty(broadcast.pauseNoteSummary)
                ? broadcast.pauseNoteSummary
                : broadcast.shiftLogSummary;
            if (string.IsNullOrEmpty(summary)) return false;
            if (!_protocolIds.Add(broadcast.id)) return false;

            _protocols.Add(new ProtocolLogEntry
            {
                BroadcastId = broadcast.id,
                Shift = broadcast.shift,
                Summary = summary
            });
            ShowToast(GameText.ProtocolLoggedToast);
            OnLogUpdated?.Invoke();
            return true;
        }

        /// <summary>Saves a collected Mine Note permanently for this run into Pause &gt; NOTES.</summary>
        public bool CollectMineNote(MineNoteDto note)
        {
            if (note == null || string.IsNullOrEmpty(note.id)) return false;
            if (!_mineNoteIds.Add(note.id)) return false;

            _mineNotes.Add(note);
            ShowToast(GameText.MineNoteLoggedToast);
            OnLogUpdated?.Invoke();
            return true;
        }

        public bool HasMineNote(string noteId)
        {
            return !string.IsNullOrEmpty(noteId) && _mineNoteIds.Contains(noteId);
        }

        public void ShowToast(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            _toastText = message;
            _toastTimer = toastDurationSeconds;
        }

        /// <summary>Silently restores unlocked protocols and collected mine notes from a saved checkpoint.</summary>
        public void RestoreFromSave(string[] protocolIds, string[] noteIds, NarrativeDatabase db)
        {
            ResetFullRun();
            if (db == null) return;

            if (protocolIds != null)
            {
                for (int i = 0; i < protocolIds.Length; i++)
                {
                    var b = db.GetRadioBroadcast(protocolIds[i]);
                    if (b == null || string.IsNullOrEmpty(b.id)) continue;
                    string summary = !string.IsNullOrEmpty(b.pauseNoteSummary) ? b.pauseNoteSummary : b.shiftLogSummary;
                    if (string.IsNullOrEmpty(summary)) continue;
                    if (!_protocolIds.Add(b.id)) continue;
                    _protocols.Add(new ProtocolLogEntry
                    {
                        BroadcastId = b.id,
                        Shift = b.shift,
                        Summary = summary
                    });
                }
            }

            if (noteIds != null)
            {
                for (int i = 0; i < noteIds.Length; i++)
                {
                    var note = db.GetMineNote(noteIds[i]);
                    if (note == null || string.IsNullOrEmpty(note.id)) continue;
                    if (!_mineNoteIds.Add(note.id)) continue;
                    _mineNotes.Add(note);
                }
            }

            OnLogUpdated?.Invoke();
        }

        /// <summary>Resets all protocols, mine notes, and dossier state for a full new run.</summary>
        public void ResetFullRun()
        {
            _protocols.Clear();
            _protocolIds.Clear();
            _mineNotes.Clear();
            _mineNoteIds.Clear();
            _currentDossierProfile = null;
            _toastText = "";
            _toastTimer = 0f;
            OnLogUpdated?.Invoke();
        }
    }
}
