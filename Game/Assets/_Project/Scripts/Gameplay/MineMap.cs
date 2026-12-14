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

        private readonly Dictionary<MineNode, (Vector3 Translation, Quaternion Rotation, MineLayout.Mouth Unused)> _rooms = new();
        private readonly HashSet<MineNode> _repaired = new();
        private MineCorridor _reserve;
        private MineCorridor _gasExit;
        private MineNode _gasRoom;
        private MineCorridor _caveIn;
        private MineNode _breakerRoom;
        private bool _layoutPrepared;

        public IReadOnlyList<MineNode> Nodes => nodes;
        public IReadOnlyList<MineCorridor> Corridors => corridors;
        public MineNode Landing => landing;
        public int? LayoutSeed { get; private set; }
        internal event System.Action<MineCorridor> PassageVanishing;

        private void Awake() { Instance = this; }

        private void OnDestroy() { if (Instance == this) Instance = null; }

        internal void PrepareLayout(int seed)
        {
            if (_layoutPrepared) return;
            _layoutPrepared = true;
            if (nodes.Length != MineLayout.AuthoredRoomCount || corridors.Length != MineLayout.AuthoredConnections.Length) return;

            // Existing builds supply the original room scenes and the reusable cave-in gates.
            var authored = new MineNode[MineLayout.RoomCount];
            for (int i = 0; i < nodes.Length; i++)
            {
                authored[i] = System.Array.Find(nodes, node => node != null && node.name == "Node_N" + i);
                if (authored[i] == null) return;
            }
            if (authored[0] != landing) return;
            for (int i = 0; i < corridors.Length; i++)
            {
                var (a, b) = MineLayout.AuthoredConnections[i];
                if (corridors[i] == null || corridors[i].a != authored[a] || corridors[i].b != authored[b]) return;
            }

            var layout = new MineLayout(seed);
            authored[6] = CreateRoom(6, "Service Junction", authored[3]);
            authored[7] = CreateRoom(7, "Supply Annex", authored[4]);
            nodes = authored;
            Vector3 origin = landing.FloorPoint;
            for (int slot = 0; slot < authored.Length; slot++)
            {
                var node = authored[layout.RoomAt[slot]];
                Vector3 destination = origin + layout.Positions[slot];
                Quaternion rotation = layout.Rotations[slot];
                _rooms.Add(node, (destination - rotation * node.FloorPoint, rotation, layout.UnusedMouths[slot]));
                node.transform.position = destination;
            }
            int authoredCount = corridors.Length;
            System.Array.Resize(ref corridors, layout.Connections.Length);
            for (int i = authoredCount; i < corridors.Length; i++)
                corridors[i] = Instantiate(corridors[0], transform);
            for (int i = 0; i < corridors.Length; i++)
            {
                var (a, b) = layout.Connections[i];
                var corridor = corridors[i];
                corridor.a = authored[layout.RoomAt[a]];
                corridor.b = authored[layout.RoomAt[b]];
                corridor.name = $"Corridor_{corridor.a.name}_{corridor.b.name}";
                corridor.transform.position = corridor.Midpoint;
                if (corridor.gate != null)
                {
                    Vector3 direction = corridor.b.FloorPoint - corridor.a.FloorPoint;
                    corridor.gate.transform.rotation = Quaternion.Euler(0, Mathf.Abs(direction.x) > 0.5f ? 90f : 0f, 0);
                }
            }

            _gasRoom = authored[5];
            _breakerRoom = authored[1];
            _caveIn = corridors[layout.CaveInConnection];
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

        private MineNode CreateRoom(int id, string label, MineNode source)
        {
            var room = new GameObject("Node_N" + id).AddComponent<MineNode>();
            room.transform.SetParent(transform);
            room.transform.position = source.FloorPoint;
            room.label = label;
            return room;
        }

        internal bool TryGetRoom(MineNode node,
            out (Vector3 Translation, Quaternion Rotation, MineLayout.Mouth Unused) room)
        {
            return _rooms.TryGetValue(node, out room);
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
                PassageVanishing?.Invoke(_gasExit);
                _gasExit.Hide();
                streamer?.RefreshGeometry();
                return _gasExit;
            }

            // Generated maps reserve one normal cave-in for breaker A in every repair order.
            if (_caveIn != null)
            {
                if (station != _breakerRoom || _caveIn.Blocked || !CanBlock(_caveIn)) return null;
                _caveIn.Block();
                return _caveIn;
            }

            var cands = new List<MineCorridor>();
            foreach (var c in CorridorsOf(station)) if (!c.Blocked) cands.Add(c);
            Vector3 fwd = Flat(playerForward).normalized;
            cands.Sort((x, y) => Score(x, station, fwd).CompareTo(Score(y, station, fwd)));
            foreach (var c in cands)
            {
                if (!CanBlock(c)) continue;
                c.Block();
                return c;
            }
            return null;
        }

        private bool CanBlock(MineCorridor corridor)
        {
            return Reachable(landing, corridor).Count == nodes.Length &&
                (_reserve == null || !_reserve.OpensOnRepair ||
                 Reachable(landing, corridor, _reserve, _gasExit).Count == nodes.Length);
        }

        private static float Score(MineCorridor c, MineNode station, Vector3 fwd)
        {
            var dir = Flat(c.Other(station).FloorPoint - station.FloorPoint).normalized;
            return Vector3.Dot(fwd, dir);   // most negative = directly behind
        }
    }
}
