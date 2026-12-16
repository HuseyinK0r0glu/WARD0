using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>Graph of chambers and corridors. Drives corridor swapping (never trapping the player) and enemy patrol routes.</summary>
    public class MineMap : MonoBehaviour
    {
        public static MineMap Instance { get; private set; }

        [SerializeField] private MineNode[] nodes;
        [SerializeField] private MineCorridor[] corridors;
        [SerializeField] private MineNode landing;

        [Header("Corridor Seed (Driven by RunSeedManager Unless Overridden)")]
        [Tooltip("Enable to lock a manual corridor swap seed instead of using RunSeedManager.CorridorSeed.")]
        [SerializeField] private bool useManualCorridorSeed = false;
        [SerializeField] private int manualCorridorSeed = 20261109;

        private int _corridorSeed = 20261109;
        private int _swapCount;

        public IReadOnlyList<MineNode> Nodes => nodes;
        public IReadOnlyList<MineCorridor> Corridors => corridors;
        public MineNode Landing => landing;
        public int ActiveCorridorSeed => useManualCorridorSeed ? manualCorridorSeed : _corridorSeed;

        private void Awake() { Instance = this; }

        private void Start()
        {
            if (RunSeedManager.Instance != null) SetCorridorSeed(RunSeedManager.Instance.CorridorSeed);
        }

        /// <summary>Applies the derived CorridorSeed from <see cref="RunSeedManager"/> (honours manual debug override).</summary>
        public void SetCorridorSeed(int seed)
        {
            _corridorSeed = seed == 0 ? 1 : seed;
        }

        /// <summary>Reopens all sealed corridors and resets swap index for the next mine descent.</summary>
        public void ResetAllCorridors()
        {
            _swapCount = 0;
            if (corridors == null) return;
            for (int i = 0; i < corridors.Length; i++)
                if (corridors[i] != null) corridors[i].Unblock();
        }

        public MineNode Nearest(Vector3 p)
        {
            MineNode best = null; float bd = float.MaxValue;
            foreach (var n in nodes) { var d = Flat(n.FloorPoint - p).sqrMagnitude; if (d < bd) { bd = d; best = n; } }
            return best;
        }

        public IEnumerable<MineCorridor> CorridorsOf(MineNode n)
        {
            foreach (var c in corridors) if (c.a == n || c.b == n) yield return c;
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0; return v; }

        public bool Connected(MineNode from, MineNode to, MineCorridor extraBlocked = null)
        {
            var seen = new HashSet<MineNode> { from }; var q = new Queue<MineNode>(); q.Enqueue(from);
            while (q.Count > 0)
            {
                var n = q.Dequeue(); if (n == to) return true;
                foreach (var c in CorridorsOf(n))
                {
                    if (c.Blocked || c == extraBlocked) continue;
                    var o = c.Other(n); if (seen.Add(o)) q.Enqueue(o);
                }
            }
            return false;
        }

        /// <summary>
        /// Seals a corridor behind the player using deterministic seeded tie-breaking from <see cref="ActiveCorridorSeed"/>,
        /// always guaranteeing the station remains connected to the landing.
        /// </summary>
        public MineCorridor BlockRear(MineNode station, Vector3 playerPos, Vector3 playerForward)
        {
            var cands = new List<MineCorridor>();
            foreach (var c in CorridorsOf(station)) if (!c.Blocked) cands.Add(c);
            Vector3 fwd = Flat(playerForward).normalized;
            int stepSeed = RunSeedManager.DeriveSubSeed(ActiveCorridorSeed, (uint)(_swapCount + 1));
            var rng = new System.Random(stepSeed);
            var seededJitter = new Dictionary<MineCorridor, float>(cands.Count);
            for (int i = 0; i < cands.Count; i++) seededJitter[cands[i]] = (float)(rng.NextDouble() * 0.35);

            cands.Sort((x, y) =>
            {
                float sx = Score(x, station, fwd, playerPos) + seededJitter[x];
                float sy = Score(y, station, fwd, playerPos) + seededJitter[y];
                return sx.CompareTo(sy);
            });
            foreach (var c in cands)
                if (Connected(station, landing, c))
                {
                    _swapCount++;
                    c.Block();
                    return c;
                }
            return null;
        }

        private float Score(MineCorridor c, MineNode station, Vector3 fwd, Vector3 pos)
        {
            var dir = Flat(c.Other(station).FloorPoint - station.FloorPoint).normalized;
            return Vector3.Dot(fwd, dir);   // most negative = directly behind
        }
    }
}
