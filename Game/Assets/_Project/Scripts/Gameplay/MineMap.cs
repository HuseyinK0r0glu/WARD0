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
        [Tooltip("Enable to lock a manual procedural mine layout seed instead of using RunSeedManager.CorridorSeed.")]
        [SerializeField] private bool useManualCorridorSeed = false;
        [SerializeField] private int manualCorridorSeed = 20261109;

        private readonly Dictionary<MineNode, (Vector3 Translation, Quaternion Rotation, MineLayout.Mouth Unused)> _rooms = new();
        private readonly HashSet<MineNode> _repaired = new();
        private MineNode[] _authoredNodes;
        private Vector3[] _authoredOrigins;
        private MineCorridor _reserve;
        private MineCorridor _gasExit;
        private MineNode _gasRoom;
        private MineCorridor _caveIn;
        private MineNode _breakerRoom;
        private bool _layoutPrepared;
        private int _corridorSeed = 20261109;
        private bool _hasCorridorSeed;
        private int _descentIndex = 1;

        public IReadOnlyList<MineNode> Nodes => nodes;
        public IReadOnlyList<MineCorridor> Corridors => corridors;
        public MineNode Landing => landing;
        public int ActiveCorridorSeed => useManualCorridorSeed ? manualCorridorSeed : _corridorSeed;
        public int? LayoutSeed { get; private set; }
        public bool IsLayoutPrepared => _layoutPrepared;
        internal event System.Action<MineCorridor> PassageVanishing;
        public event System.Action LayoutChanged;

        private void Awake() { Instance = this; }

        private void Start()
        {
            if (RunSeedManager.Instance != null) SetCorridorSeed(RunSeedManager.Instance.CorridorSeed);
        }

        private void OnDestroy() { if (Instance == this) Instance = null; }

        /// <summary>Applies the derived CorridorSeed from <see cref="RunSeedManager"/> (honours manual debug override).</summary>
        public void SetCorridorSeed(int seed)
        {
            _corridorSeed = seed == 0 ? 1 : seed;
            _hasCorridorSeed = true;
        }

        /// <summary>
        /// Resolves the deterministic procedural layout seed for the active descent:
        /// uses <see cref="manualCorridorSeed"/> when overridden, otherwise <see cref="RunSeedManager.CorridorSeed"/>
        /// (Descent 1 uses the base seed verbatim; Descent 2+ derives a distinct sub-seed).
        /// </summary>
        internal int ResolveLayoutSeed(int descentNumber = 0)
        {
            int descent = descentNumber > 0
                ? descentNumber
                : (ShiftManager.Instance != null ? Mathf.Max(1, ShiftManager.Instance.CurrentShiftNumber) : _descentIndex);
            _descentIndex = descent;

            int baseSeed;
            if (useManualCorridorSeed)
            {
                baseSeed = manualCorridorSeed == 0 ? 1 : manualCorridorSeed;
            }
            else if (RunSeedManager.Instance != null)
            {
                SetCorridorSeed(RunSeedManager.Instance.CorridorSeed);
                baseSeed = _corridorSeed;
            }
            else if (_hasCorridorSeed)
            {
                baseSeed = _corridorSeed;
            }
            else
            {
                baseSeed = System.Guid.NewGuid().GetHashCode();
            }

            return descent <= 1 ? baseSeed : RunSeedManager.DeriveSubSeed(baseSeed, (uint)descent);
        }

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

            authored[6] = CreateRoom(6, "Service Junction", authored[3]);
            authored[7] = CreateRoom(7, "Supply Annex", authored[4]);
            nodes = authored;
            _authoredNodes = authored;
            _authoredOrigins = new Vector3[MineLayout.RoomCount];
            for (int i = 0; i < authored.Length; i++)
                _authoredOrigins[i] = authored[i].FloorPoint;

            int authoredCount = corridors.Length;
            int connectionCount = MineLayout.RoomCount + 1;
            System.Array.Resize(ref corridors, connectionCount);
            for (int i = authoredCount; i < corridors.Length; i++)
                corridors[i] = Instantiate(corridors[0], transform);

            ApplyLayout(seed);
        }

        /// <summary>
        /// Clears remembered repairs and regenerates a fresh deterministic 8-room procedural mine layout
        /// for <paramref name="nextDescentNumber"/> (called between Descent 1 and Descent 2).
        /// </summary>
        public void ResetForNextDescent(int nextDescentNumber)
        {
            _descentIndex = Mathf.Max(1, nextDescentNumber);
            _repaired.Clear();

            if (_layoutPrepared && _authoredNodes != null && _authoredOrigins != null)
            {
                ApplyLayout(ResolveLayoutSeed(_descentIndex));
                return;
            }

            if (corridors != null)
            {
                for (int i = 0; i < corridors.Length; i++)
                    if (corridors[i] != null) corridors[i].ResetForNewLayout();
            }
        }

        private void ApplyLayout(int seed)
        {
            _rooms.Clear();
            _repaired.Clear();
            _reserve = null;
            _gasExit = null;
            _caveIn = null;

            for (int i = 0; i < corridors.Length; i++)
                if (corridors[i] != null) corridors[i].ResetForNewLayout();

            var layout = new MineLayout(seed);
            Vector3 origin = _authoredOrigins[0];
            for (int slot = 0; slot < _authoredNodes.Length; slot++)
            {
                int roomId = layout.RoomAt[slot];
                var node = _authoredNodes[roomId];
                Vector3 destination = origin + layout.Positions[slot];
                Quaternion rotation = layout.Rotations[slot];
                _rooms.Add(node, (destination - rotation * _authoredOrigins[roomId], rotation, layout.UnusedMouths[slot]));
                node.transform.position = destination;
            }

            for (int i = 0; i < corridors.Length && i < layout.Connections.Length; i++)
            {
                var (a, b) = layout.Connections[i];
                var corridor = corridors[i];
                corridor.a = _authoredNodes[layout.RoomAt[a]];
                corridor.b = _authoredNodes[layout.RoomAt[b]];
                corridor.name = $"Corridor_{corridor.a.name}_{corridor.b.name}";
                corridor.transform.position = corridor.Midpoint;
                if (corridor.gate != null)
                {
                    Vector3 direction = corridor.b.FloorPoint - corridor.a.FloorPoint;
                    corridor.gate.transform.rotation = Quaternion.Euler(0, Mathf.Abs(direction.x) > 0.5f ? 90f : 0f, 0);
                }
            }

            _gasRoom = _authoredNodes[5];
            _breakerRoom = _authoredNodes[1];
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
            LayoutChanged?.Invoke();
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

        /// <summary>Returns the procedural rotation applied to <paramref name="node"/> (identity on static fallback maps).</summary>
        public Quaternion GetRoomRotation(MineNode node)
        {
            return node != null && _rooms.TryGetValue(node, out var room) ? room.Rotation : Quaternion.identity;
        }

        /// <summary>Returns every active chamber currently reachable from the landing without traversing blocked or hidden corridors.</summary>
        public List<MineNode> GetReachableActiveNodes()
        {
            var result = new List<MineNode>(nodes != null ? nodes.Length : 0);
            if (nodes == null || nodes.Length == 0) return result;
            if (landing == null)
            {
                for (int i = 0; i < nodes.Length; i++)
                    if (nodes[i] != null) result.Add(nodes[i]);
                return result;
            }
            var reachable = Reachable(landing, null);
            for (int i = 0; i < nodes.Length; i++)
                if (nodes[i] != null && reachable.Contains(nodes[i])) result.Add(nodes[i]);
            return result;
        }

        /// <summary>
        /// True when <paramref name="worldPos"/> lies safely inside <paramref name="node"/>'s chamber floor
        /// (within <paramref name="maxHalfExtent"/> of center and outside all corridor passages, cave-ins, and shiftable walls).
        /// </summary>
        public bool IsInsideChamberInterior(MineNode node, Vector3 worldPos, float maxHalfExtent = 3.1f)
        {
            if (node == null) return false;
            Vector3 d = Flat(worldPos - node.FloorPoint);
            if (Mathf.Abs(d.x) > maxHalfExtent || Mathf.Abs(d.z) > maxHalfExtent) return false;
            if (corridors != null)
            {
                for (int i = 0; i < corridors.Length; i++)
                {
                    var c = corridors[i];
                    if (c != null && c.a != null && c.b != null && c.ContainsPassagePosition(worldPos))
                        return false;
                }
            }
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
