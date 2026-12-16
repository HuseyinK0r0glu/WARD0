using System;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Single MasterSeed authority for an entire WARD 0 run.
    /// Deterministically derives isolated sub-seeds for mine corridor swaps, 3-3-4 roster ordering,
    /// symptom/syndrome assignment, and asymmetric dialogue rolls using stable integer bit-mixing
    /// (never <see cref="string.GetHashCode"/>, which varies across .NET processes).
    /// </summary>
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public class RunSeedManager : MonoBehaviour
    {
        public const uint SaltCorridor = 0xA341316Cu;
        public const uint SaltRoster   = 0xC8013EA4u;
        public const uint SaltSymptom  = 0xAD90777Du;
        public const uint SaltDialogue = 0x7E95761Eu;

        public static RunSeedManager Instance { get; private set; }

        [Header("Master Seed (QA / Repro Override)")]
        [Tooltip("Enable to lock a specific MasterSeed for reproducible QA runs.")]
        [SerializeField] private bool useSeedOverride = false;
        [SerializeField] private int overrideMasterSeed = 740001;

        private int _masterSeed;
        private bool _initialized;

        public int MasterSeed
        {
            get
            {
                if (!_initialized) InitializeSeed();
                return _masterSeed;
            }
        }

        public int CorridorSeed => DeriveSubSeed(MasterSeed, SaltCorridor);
        public int RosterSeed => DeriveSubSeed(MasterSeed, SaltRoster);
        public int SymptomSeed => DeriveSubSeed(MasterSeed, SaltSymptom);
        public int DialogueSeed => DeriveSubSeed(MasterSeed, SaltDialogue);

        /// <summary>Gets or attaches a <see cref="RunSeedManager"/> on the supplied host object.</summary>
        public static RunSeedManager EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<RunSeedManager>();
            if (existing != null)
            {
                Instance = existing;
                if (!existing._initialized) existing.InitializeSeed();
                return existing;
            }
            if (host == null) host = new GameObject("Run Seed Manager");
            var mgr = host.GetComponent<RunSeedManager>();
            if (mgr == null) mgr = host.AddComponent<RunSeedManager>();
            Instance = mgr;
            if (!mgr._initialized) mgr.InitializeSeed();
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
            InitializeSeed();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Initializes the run's MasterSeed (uses Inspector override if enabled, else auto-generates).</summary>
        public void InitializeSeed(int? explicitSeed = null)
        {
            if (explicitSeed.HasValue)
            {
                _masterSeed = NormalizeSeed(explicitSeed.Value);
            }
            else if (useSeedOverride)
            {
                _masterSeed = NormalizeSeed(overrideMasterSeed);
            }
            else
            {
                int raw = Environment.TickCount ^ (int)(DateTime.UtcNow.Ticks & 0x7FFFFFFF) ^ Guid.NewGuid().GetHashCode();
                _masterSeed = NormalizeSeed(raw);
            }

            _initialized = true;

            // Push derived CorridorSeed immediately into MineMap if already present in scene.
            var map = MineMap.Instance != null ? MineMap.Instance : FindFirstObjectByType<MineMap>();
            if (map != null) map.SetCorridorSeed(CorridorSeed);

            Debug.Log("[Ward0] RunSeedManager initialized — MasterSeed: " + _masterSeed
                + " (Corridor=" + CorridorSeed + ", Roster=" + RosterSeed
                + ", Symptom=" + SymptomSeed + ", Dialogue=" + DialogueSeed + ")");
        }

        /// <summary>
        /// Pure, session-stable SplitMix32 integer hash that derives an isolated positive sub-seed
        /// from <paramref name="masterSeed"/> and a domain <paramref name="domainSalt"/>.
        /// </summary>
        public static int DeriveSubSeed(int masterSeed, uint domainSalt)
        {
            unchecked
            {
                uint x = (uint)masterSeed ^ domainSalt;
                x += 0x9E3779B9u;
                x = (x ^ (x >> 16)) * 0x85EBCA6Bu;
                x = (x ^ (x >> 13)) * 0xC2B2AE35u;
                x = x ^ (x >> 16);
                int result = (int)(x & 0x7FFFFFFFu);
                return result == 0 ? 1 : result;
            }
        }

        private static int NormalizeSeed(int seed)
        {
            int positive = seed & 0x7FFFFFFF;
            return positive == 0 ? 1 : positive;
        }
    }
}
