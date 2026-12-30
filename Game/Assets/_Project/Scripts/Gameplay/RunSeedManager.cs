using System;
using System.Globalization;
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

        private static bool _hasPendingCustomSeed;
        private static int _pendingCustomSeed;

        /// <summary>True when a custom seed is queued for the next run initialization / scene reload.</summary>
        public static bool HasPendingCustomSeed => _hasPendingCustomSeed;

        [Header("Master Seed (QA / Repro Override)")]
        [Tooltip("Enable to lock a specific MasterSeed for reproducible QA runs.")]
        [SerializeField] private bool useSeedOverride = false;
        [SerializeField] private int overrideMasterSeed = 740001;

        private int _masterSeed;
        private bool _initialized;
        private bool _preserveConsumedSeedOnce;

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
            bool hadPending = _hasPendingCustomSeed;
            InitializeSeed();
            // Preserve a pending seed consumed in Awake() across ShiftManager.Start() -> StartFreshRun() on the same scene reload.
            if (hadPending) _preserveConsumedSeedOnce = true;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Queues a specific custom seed to be consumed by the next run initialization or scene reload.</summary>
        public static void SetPendingCustomSeed(int seed)
        {
            _pendingCustomSeed = NormalizeSeed(seed);
            _hasPendingCustomSeed = true;
        }

        /// <summary>Clears any queued pending custom seed so subsequent standard restarts roll random seeds.</summary>
        public static void ClearPendingCustomSeed()
        {
            _hasPendingCustomSeed = false;
            _pendingCustomSeed = 0;
        }

        /// <summary>Atomically consumes the pending custom seed if one was queued.</summary>
        public static bool TryConsumePendingCustomSeed(out int seed)
        {
            if (_hasPendingCustomSeed)
            {
                seed = _pendingCustomSeed;
                _hasPendingCustomSeed = false;
                _pendingCustomSeed = 0;
                return true;
            }
            seed = 0;
            return false;
        }

        /// <summary>
        /// Parses a user-entered custom seed string into a deterministic positive MasterSeed:
        /// numeric strings (e.g. "42074") resolve directly to their normalized integer value;
        /// arbitrary text strings (e.g. "WARD-074") hash deterministically via 32-bit FNV-1a.
        /// Returns false only when <paramref name="input"/> is null or whitespace.
        /// </summary>
        public static bool TryParseSeedInput(string input, out int resolvedSeed)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                resolvedSeed = 0;
                return false;
            }

            string trimmed = input.Trim();
            if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long numeric))
            {
                if (numeric > 0L && numeric <= int.MaxValue)
                {
                    resolvedSeed = NormalizeSeed((int)numeric);
                    return true;
                }
                if (numeric == 0L)
                {
                    resolvedSeed = 1;
                    return true;
                }
            }

            // Arbitrary string or out-of-range/negative integer literal -> session-stable 32-bit FNV-1a hash
            resolvedSeed = NormalizeSeed((int)StableFnv1a32(trimmed));
            return true;
        }

        /// <summary>
        /// Resolves <paramref name="input"/> via <see cref="TryParseSeedInput"/>, falling back to a fresh random seed if blank.
        /// </summary>
        public static int ParseSeedInput(string input)
        {
            return TryParseSeedInput(input, out int parsed) ? parsed : GenerateRandomSeed();
        }

        /// <summary>Generates a fresh positive random MasterSeed.</summary>
        public static int GenerateRandomSeed()
        {
            int raw = Environment.TickCount ^ (int)(DateTime.UtcNow.Ticks & 0x7FFFFFFF) ^ Guid.NewGuid().GetHashCode();
            return NormalizeSeed(raw);
        }

        /// <summary>
        /// Called by <see cref="NarrativeRunDirector.StartFreshRun"/>: honours any pending custom seed
        /// (including one just consumed during <see cref="Awake"/> on a seeded scene reload), otherwise rolls a new seed.
        /// </summary>
        public void PrepareFreshRunSeed()
        {
            if (TryConsumePendingCustomSeed(out int pending))
            {
                _preserveConsumedSeedOnce = false;
                InitializeSeed(pending);
                return;
            }
            if (_preserveConsumedSeedOnce && _initialized)
            {
                _preserveConsumedSeedOnce = false;
                PushCorridorSeedToMap();
                return;
            }
            InitializeSeed(null);
        }

        /// <summary>Initializes the run's MasterSeed (explicit -> pending custom seed -> Inspector override -> random).</summary>
        public void InitializeSeed(int? explicitSeed = null)
        {
            _preserveConsumedSeedOnce = false;
            if (explicitSeed.HasValue)
            {
                ClearPendingCustomSeed();
                _masterSeed = NormalizeSeed(explicitSeed.Value);
            }
            else if (TryConsumePendingCustomSeed(out int pendingSeed))
            {
                _masterSeed = pendingSeed;
            }
            else if (useSeedOverride)
            {
                _masterSeed = NormalizeSeed(overrideMasterSeed);
            }
            else
            {
                _masterSeed = GenerateRandomSeed();
            }

            _initialized = true;
            PushCorridorSeedToMap();

            Debug.Log("[Ward0] RunSeedManager initialized — MasterSeed: " + _masterSeed
                + " (Corridor=" + CorridorSeed + ", Roster=" + RosterSeed
                + ", Symptom=" + SymptomSeed + ", Dialogue=" + DialogueSeed + ")");
        }

        private void PushCorridorSeedToMap()
        {
            var map = MineMap.Instance != null ? MineMap.Instance : FindFirstObjectByType<MineMap>();
            if (map != null) map.SetCorridorSeed(CorridorSeed);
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

        private static uint StableFnv1a32(string text)
        {
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    h ^= (byte)(c & 0xFF);
                    h *= 16777619u;
                    if ((c >> 8) != 0)
                    {
                        h ^= (byte)((c >> 8) & 0xFF);
                        h *= 16777619u;
                    }
                }
                return h;
            }
        }
    }
}
