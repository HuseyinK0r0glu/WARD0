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

        private readonly Dictionary<MineNode, Vector3> _authoredPositions = new();
        private readonly Dictionary<MineNode, Quaternion> _roomRotations = new();
        private readonly HashSet<MineNode> _repaired = new();
        private MineCorridor _reserve;
        private MineCorridor _gasExit;
        private MineNode _gasRoom;
        private bool _layoutPrepared;

        public IReadOnlyList<MineNode> Nodes => nodes;
        public IReadOnlyList<MineCorridor> Corridors => corridors;
        public MineNode Landing => landing;
        public int? LayoutSeed { get; private set; }

        private void Awake() { Instance = this; }

        private void OnDestroy() { if (Instance == this) Instance = null; }

        internal void PrepareLayout(int seed)
        {
            if (_layoutPrepared) return;
            _layoutPrepared = true;
            if (nodes.Length != 6 || corridors.Length != MineLayout.Connections.Length) return;

            // Existing builds supply the original room scenes and the reusable cave-in gates.
            var authored = new MineNode[nodes.Length];
            for (int i = 0; i < authored.Length; i++)
            {
                authored[i] = System.Array.Find(nodes, node => node != null && node.name == "Node_N" + i);
                if (authored[i] == null) return;
            }
            if (authored[0] != landing) return;
            for (int i = 0; i < corridors.Length; i++)
            {
                var (a, b) = MineLayout.Connections[i];
                if (corridors[i] == null || corridors[i].a != authored[a] || corridors[i].b != authored[b]) return;
            }

            var layout = new MineLayout(seed);
            Vector3 origin = landing.FloorPoint;
            for (int slot = 0; slot < authored.Length; slot++)
            {
                var node = authored[layout.RoomAt[slot]];
                _authoredPositions.Add(node, node.FloorPoint);
                _roomRotations.Add(node, layout.Rotations[slot]);
                node.transform.position = origin + layout.Positions[slot];
            }
            for (int i = 0; i < corridors.Length; i++)
            {
                var (a, b) = MineLayout.Connections[i];
                var corridor = corridors[i];
                corridor.a = authored[layout.RoomAt[a]];
                corridor.b = authored[layout.RoomAt[b]];
                corridor.transform.position = corridor.Midpoint;
                if (corridor.gate != null)
                {
                    Vector3 direction = corridor.b.FloorPoint - corridor.a.FloorPoint;
                    corridor.gate.transform.rotation = Quaternion.Euler(0, Mathf.Abs(direction.x) > 0.5f ? 90f : 0f, 0);
                }
            }

            _gasRoom = authored[5];
            _reserve = corridors[layout.ReservedConnection];
            _reserve.Reserve();
            foreach (var exit in CorridorsOf(_gasRoom))
            {
                if (exit == _reserve) continue;
                _gasExit = exit;
                _gasExit.MarkShiftable();
            }
            LayoutSeed = seed;
        }

        internal bool TryGetRoomTransform(MineNode node, out Vector3 translation, out Quaternion rotation)
        {
            translation = Vector3.zero;
            rotation = Quaternion.identity;
            if (!_authoredPositions.TryGetValue(node, out var authored)) return false;
            rotation = _roomRotations[node];
            translation = node.FloorPoint - rotation * authored;
            return true;
        }

        internal bool IsRepaired(MineNode node) => node != null && _repaired.Contains(node);
        internal void RememberRepair(MineNode node) { if (node != null) _repaired.Add(node); }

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
            return Reachable(from, extraBlocked).Contains(to);
        }

        private HashSet<MineNode> Reachable(MineNode from, MineCorridor closing, MineCorridor opening = null,
            MineCorridor alsoClosing = null)
        {
            var seen = new HashSet<MineNode> { from };
            var queue = new Queue<MineNode>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                var n = queue.Dequeue();
                foreach (var c in CorridorsOf(n))
                {
                    if (c == closing || c == alsoClosing || (c.Blocked && c != opening)) continue;
                    var other = c.Other(n);
                    if (seen.Add(other)) queue.Enqueue(other);
                }
            }
            return seen;
        }

        /// <summary>Closes a rear exit or opens the reserved gas-room exit in exchange for the old one.</summary>
        public MineCorridor BlockRear(MineNode station, Vector3 playerPos, Vector3 playerForward)
        {
            if (Nearest(playerPos) != station) return null;
            if (_reserve != null && _reserve.OpensOnRepair && station == _gasRoom)
            {
                var streamer = ZoneStreamer.Instance;
                if (streamer != null && !streamer.IsLoaded(_reserve.Other(station))) return null;
                if (Reachable(landing, _gasExit, _reserve).Count != nodes.Length) return null;
                _reserve.Open();
                _gasExit.Hide();
                streamer?.RefreshGeometry();
                return _gasExit;
            }

            var cands = new List<MineCorridor>();
            foreach (var c in CorridorsOf(station)) if (!c.Blocked) cands.Add(c);
            Vector3 fwd = Flat(playerForward).normalized;
            cands.Sort((x, y) => Score(x, station, fwd).CompareTo(Score(y, station, fwd)));
            foreach (var c in cands)
            {
                if (Reachable(landing, c).Count != nodes.Length) continue;
                if (_reserve != null && _reserve.OpensOnRepair &&
                    Reachable(landing, c, _reserve, _gasExit).Count != nodes.Length) continue;
                c.Block();
                return c;
            }
            return null;
        }

        private static float Score(MineCorridor c, MineNode station, Vector3 fwd)
        {
            var dir = Flat(c.Other(station).FloorPoint - station.FloorPoint).normalized;
            return Vector3.Dot(fwd, dir);   // most negative = directly behind
        }
    }
}
