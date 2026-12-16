using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Enforces per-miner diagnostic test quotas across all 5 channels (<c>XRay</c>, <c>ECG</c>,
    /// <c>Thermal</c>, <c>UV</c>, <c>Blood</c>): 3 distinct tools in Shifts 1-2, 2 distinct tools in Shift 3.
    /// Re-checking an already unlocked tool on the same miner is always free.
    /// </summary>
    [DefaultExecutionOrder(-120)]
    [DisallowMultipleComponent]
    public class TestQuotaManager : MonoBehaviour
    {
        public static TestQuotaManager Instance { get; private set; }

        [SerializeField] private float blockedPromptSeconds = 2.2f;

        /// <summary>Raised whenever remaining/max quota changes (miner spawn, tool charge, case clear).</summary>
        public event Action<int, int> OnQuotaChanged;
        /// <summary>Raised the first time a channel consumes a quota charge on the active miner.</summary>
        public event Action<DiagnosticChannel, int, int> OnToolChargeConsumed;
        /// <summary>Raised when an unused tool is blocked because remaining quota is 0.</summary>
        public event Action<DiagnosticChannel> OnQuotaBlocked;
        /// <summary>Raised whenever a new miner case starts (lets tools like UV auto-off so next miner isn't leaked).</summary>
        public event Action<string, int> OnMinerCaseStarted;

        private readonly HashSet<DiagnosticChannel> _usedChannels = new HashSet<DiagnosticChannel>();
        private float _blockedTimer;

        public bool HasActiveMiner { get; private set; }
        public string ActiveCharacterId { get; private set; } = "";
        public int MaxQuota { get; private set; } = 3;
        public int UsedCount => _usedChannels.Count;
        public int RemainingQuota => Mathf.Max(0, MaxQuota - _usedChannels.Count);
        public bool IsQuotaDepleted => HasActiveMiner && RemainingQuota <= 0;
        public float BlockedNoticeAlpha => _blockedTimer <= 0f ? 0f : Mathf.Clamp01(_blockedTimer / 0.35f);

        public static TestQuotaManager EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<TestQuotaManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            if (host == null) host = new GameObject("Test Quota Manager");
            var mgr = host.GetComponent<TestQuotaManager>();
            if (mgr == null) mgr = host.AddComponent<TestQuotaManager>();
            Instance = mgr;
            return mgr;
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
            if (_blockedTimer > 0f && !PauseMenuOverlay.IsPaused)
                _blockedTimer = Mathf.Max(0f, _blockedTimer - Time.deltaTime);
        }

        /// <summary>Resets tool tracking and sets the quota budget when a new miner enters Cell A.</summary>
        public void BeginMinerCase(string characterId, int quotaLimit)
        {
            _usedChannels.Clear();
            ActiveCharacterId = characterId ?? "";
            MaxQuota = Mathf.Max(1, quotaLimit);
            HasActiveMiner = true;
            _blockedTimer = 0f;
            OnMinerCaseStarted?.Invoke(ActiveCharacterId, MaxQuota);
            OnQuotaChanged?.Invoke(RemainingQuota, MaxQuota);
        }

        /// <summary>Clears active miner tracking once a verdict has been submitted.</summary>
        public void ClearMinerCase()
        {
            _usedChannels.Clear();
            ActiveCharacterId = "";
            HasActiveMiner = false;
            _blockedTimer = 0f;
            OnQuotaChanged?.Invoke(RemainingQuota, MaxQuota);
        }

        /// <summary>True if <paramref name="channel"/> was already unlocked on the current miner (free to re-check).</summary>
        public bool HasUsedTool(DiagnosticChannel channel)
        {
            return _usedChannels.Contains(channel);
        }

        /// <summary>Non-mutating check of whether <paramref name="channel"/> can be used right now.</summary>
        public bool CanUseTool(DiagnosticChannel channel)
        {
            if (!HasActiveMiner) return true;
            if (_usedChannels.Contains(channel)) return true;
            return _usedChannels.Count < MaxQuota;
        }

        /// <summary>
        /// Attempts to use <paramref name="channel"/> on the active miner.
        /// First use consumes 1 charge; subsequent uses of the same channel on the same miner are free.
        /// Returns <c>false</c> and triggers the depleted warning if quota is exhausted.
        /// </summary>
        public bool TryUseTool(DiagnosticChannel channel, bool showBlockedFeedback = true)
        {
            if (!HasActiveMiner) return true;
            if (_usedChannels.Contains(channel)) return true;

            if (_usedChannels.Count < MaxQuota)
            {
                _usedChannels.Add(channel);
                Debug.Log("[Ward0] TestQuota: Unlocked " + channel + " on " + ActiveCharacterId
                    + " (" + RemainingQuota + " / " + MaxQuota + " remaining)");
                OnToolChargeConsumed?.Invoke(channel, UsedCount, MaxQuota);
                OnQuotaChanged?.Invoke(RemainingQuota, MaxQuota);
                return true;
            }

            if (showBlockedFeedback)
            {
                _blockedTimer = blockedPromptSeconds;
                ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.14f);
            }
            OnQuotaBlocked?.Invoke(channel);
            return false;
        }
    }
}
