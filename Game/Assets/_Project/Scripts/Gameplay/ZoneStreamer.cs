using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Ward0.Props;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Streams the mine in and out as additive scenes, one per chamber (with the tunnel segments nearest to it), so only
    /// the part of the level the player can reach is in memory. Nothing in the mine is loaded while the player is in the
    /// checkpoint: the landing and its neighbours are prepared during the breakdown, and the elevator waits (behind its
    /// fade) until they are ready. In the mine the chamber the player is in and its neighbours stay loaded; the rest unload.
    /// Loads and unloads run one at a time at a low integration budget so no single frame pays for a whole zone.
    /// </summary>
    public class ZoneStreamer : MonoBehaviour
    {
        public static ZoneStreamer Instance { get; private set; }
        /// <summary>Raised after a zone finished loading or unloading (light caches refresh from this).</summary>
        public static event Action ZonesChanged;

        private enum State { Unloaded, Loading, Loaded, Unloading }

        [Serializable] private class Zone
        {
            public string sceneName;
            public MineNode node;
            [NonSerialized] public State state;
            [NonSerialized] public float lastWanted;
            [NonSerialized] public bool positioned;
            [NonSerialized] public Scene scene;
        }

        [SerializeField] private Zone[] zones;
        [SerializeField] private PlayerController player;
        [SerializeField] private MineMap map;
        [Tooltip("Seconds a zone stays loaded after the player leaves its neighbourhood (stops thrash at borders).")]
        [SerializeField] private float unloadDelay = 8f;
        [Tooltip("Player Y below this means the player is in the mine.")]
        [SerializeField] private float mineCeilingY = 15f;
        [SerializeField] private float switchMargin = 2f;

        private readonly List<Zone> _wanted = new List<Zone>(8);
        private MineNode _anchor; private float _t; private bool _busy; private bool _hurry;
        private bool _prepared;
        private bool _forceUnloadAll;
        private Zone _loading;

        /// <summary>True while a load or unload is in flight.</summary>
        public bool Busy => _busy;

        internal void RefreshGeometry() => ZonesChanged?.Invoke();

        private void Awake()
        {
            Instance = this; Application.backgroundLoadingPriority = ThreadPriority.BelowNormal;
            foreach (var z in zones)
            {
                z.scene = SceneManager.GetSceneByName(z.sceneName);
                z.state = z.scene.IsValid() && z.scene.isLoaded ? State.Loaded : State.Unloaded;
                z.lastWanted = Time.time;
            }
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        private Zone Of(MineNode n) { foreach (var z in zones) if (z.node == n) return z; return null; }

        /// <summary>Is the zone that owns this chamber in memory and active?</summary>
        public bool IsLoaded(MineNode n) { var z = Of(n); return z == null || z.state == State.Loaded; }

        /// <summary>Are this chamber and every neighbour it connects to loaded (what the player needs on arrival)?</summary>
        public bool IsReady(MineNode n)
        {
            if (!IsLoaded(n)) return false;
            foreach (var c in map.CorridorsOf(n)) if (!c.Blocked && !IsLoaded(c.Other(n))) return false;
            return true;
        }

        /// <summary>
        /// Immediately unloads all currently streamed mine zones while upstairs so the next descent
        /// streams in fresh chambers positioned to the newly regenerated procedural <see cref="MineLayout"/>.
        /// </summary>
        public void ResetForNextDescent()
        {
            _forceUnloadAll = true;
            _anchor = null;
            if (zones == null) return;
            for (int i = 0; i < zones.Length; i++)
                if (zones[i] != null) zones[i].lastWanted = -999f;
        }

        /// <summary>Loads fast (uncapped integration time) until <see cref="IsReady"/>; use behind a black fade.</summary>
        public IEnumerator PrepareLanding()
        {
            _hurry = true; Application.backgroundLoadingPriority = ThreadPriority.High;
            float guard = 0f;
            while (_forceUnloadAll && guard < 10f) { guard += Time.unscaledDeltaTime; Tick(); yield return null; }
            _forceUnloadAll = false;

            PrepareMine();
            var landing = map.Landing;
            if (landing == null)
            {
                _hurry = false; Application.backgroundLoadingPriority = ThreadPriority.BelowNormal;
                yield break;
            }
            _anchor = landing; Tick();
            guard = 0f;
            while (!IsReady(landing) && guard < 20f) { guard += Time.unscaledDeltaTime; Tick(); yield return null; }
            _hurry = false; Application.backgroundLoadingPriority = ThreadPriority.BelowNormal;
        }

        private void Update()
        {
            _t -= Time.unscaledDeltaTime; if (_t > 0f && !_hurry) return; _t = 0.25f;
            Tick();
        }

        private void Tick()
        {
            if (zones == null || map == null || player == null) return;
            if (_forceUnloadAll)
            {
                _anchor = null;
                _wanted.Clear();
                if (_busy) return;
                foreach (var z in zones)
                    if (z.state == State.Loaded) { StartCoroutine(Unload(z)); return; }
                bool anyActive = false;
                foreach (var z in zones)
                    if (z.state != State.Unloaded) { anyActive = true; break; }
                if (!anyActive) _forceUnloadAll = false;
                else return;
            }

            var sm = ShiftManager.Instance; var phase = sm != null ? sm.Phase : ShiftPhase.Triage;
            bool inMine = player.transform.position.y < mineCeilingY;
            if (inMine || phase == ShiftPhase.Descent) PrepareMine();
            if (inMine) UpdateAnchor(); else if (!_hurry) _anchor = phase == ShiftPhase.Descent ? map.Landing : null;

            _wanted.Clear();
            if (_anchor != null)
            {
                Add(_anchor);
                foreach (var c in map.CorridorsOf(_anchor))
                    if (!c.Blocked || c.OpensOnRepair) Add(c.Other(_anchor));
            }
            foreach (var z in _wanted) z.lastWanted = Time.time;

            if (_busy) return;
            // one load at a time, nearest to the player first (the anchor was added first)
            foreach (var z in _wanted) if (z.state == State.Unloaded) { StartCoroutine(Load(z)); return; }
            // one unload at a time, only after the grace period
            foreach (var z in zones)
                if (z.state == State.Loaded && !_wanted.Contains(z) && Time.time - z.lastWanted > unloadDelay) { StartCoroutine(Unload(z)); return; }
        }

        private void Add(MineNode n) { var z = Of(n); if (z != null && !_wanted.Contains(z)) _wanted.Add(z); }

        private void PrepareMine()
        {
            if (_prepared) return;
            _prepared = true;
            if (zones.Length != MineLayout.AuthoredRoomCount || map.Nodes.Count < MineLayout.AuthoredRoomCount) return;
            var junction = Of(map.Nodes[3]);
            var supply = Of(map.Nodes[4]);
            if (junction == null || supply == null) return;
            map.PrepareLayout(map.ResolveLayoutSeed());
            if (map.LayoutSeed.HasValue)
            {
                // The annexes share authored scene assets, but each load receives its own handle.
                Array.Resize(ref zones, MineLayout.RoomCount);
                zones[6] = new Zone { sceneName = junction.sceneName, node = map.Nodes[6] };
                zones[7] = new Zone { sceneName = supply.sceneName, node = map.Nodes[7] };
            }
            foreach (var zone in zones)
                if (zone.state == State.Loaded) ConfigureRoom(zone);
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Additive || _loading == null || scene.name != _loading.sceneName) return;
            _loading.scene = scene;
            ConfigureRoom(_loading);
        }

        // Reposition the authored room (including landmarks and its spur) before the first rendered frame.
        // Its old corridor sections were fitted to the authored grid, so tile new sections to the new neighbours.
        private void ConfigureRoom(Zone zone)
        {
            if (map == null || zone.positioned || !map.TryGetRoom(zone.node, out var layout)) return;
            var roots = zone.scene.GetRootGameObjects();
            var room = Array.Find(roots, root => root.name.StartsWith("Zone_", StringComparison.Ordinal));
            if (room == null) return;

            var oldTunnels = new List<MineTunnelSegment>();
            foreach (Transform child in room.transform)
                if (child.name.StartsWith("Tunnel_", StringComparison.Ordinal) &&
                    child.TryGetComponent<MineTunnelSegment>(out var tunnel)) oldTunnels.Add(tunnel);
            if (oldTunnels.Count == 0) return;

            zone.positioned = true;
            room.name = "Zone_" + zone.node.name.Substring("Node_".Length);
            room.transform.SetPositionAndRotation(layout.Translation, layout.Rotation);
            foreach (var tunnel in oldTunnels) tunnel.gameObject.SetActive(false);
            for (int direction = 0; direction < 4; direction++)
            {
                if ((layout.Unused & (MineLayout.Mouth)(1 << direction)) == 0) continue;
                var outward = Quaternion.Euler(0, direction * 90f, 0) * Vector3.forward;
                CreatePassageWall(room.transform, zone.node.FloorPoint, outward).name = "Unused tunnel mouth wall";
            }

            var random = new System.Random(map.LayoutSeed.GetValueOrDefault() ^ zone.node.name[zone.node.name.Length - 1]);
            foreach (var corridor in map.CorridorsOf(zone.node))
            {
                var tunnelRoot = room.transform;
                if (corridor.ShiftsOnRepair)
                {
                    tunnelRoot = new GameObject("Shiftable passage").transform;
                    tunnelRoot.SetParent(room.transform, false);
                }
                Vector3 start = corridor.a.FloorPoint;
                Vector3 delta = corridor.b.FloorPoint - start;
                Vector3 direction = delta.normalized;
                float length = MineTunnelSegment.SegmentLength;
                int count = Mathf.RoundToInt((delta.magnitude - 2f * MineCorridor.MouthOffset) / length);
                var facing = Quaternion.LookRotation(direction);
                for (int i = 0; i < count; i++)
                {
                    var owner = i * 2 < count ? corridor.a : corridor.b;
                    if (owner != zone.node) continue;
                    var position = start + direction * (MineCorridor.MouthOffset + (i + 0.5f) * length);
                    var segment = Instantiate(oldTunnels[0], position, facing, tunnelRoot);
                    segment.name = $"Generated tunnel {corridor.a.name}-{corridor.b.name} {i}";
                    // A tiny overlap keeps raycasts from slipping between adjacent mesh colliders.
                    var scale = segment.transform.localScale;
                    scale.z *= 1.001f;
                    segment.transform.localScale = scale;
                    segment.gameObject.SetActive(true);
                    segment.SetLamp(i == 0 || i == count - 1 || random.NextDouble() >= 0.28);
                }
                if (corridor.ShiftsOnRepair)
                {
                    Vector3 outward = corridor.a == zone.node ? direction : -direction;
                    var wall = CreatePassageWall(room.transform, zone.node.FloorPoint, outward);
                    corridor.RegisterEnd(zone.node, tunnelRoot.gameObject, wall);
                }
            }
            foreach (var tunnel in oldTunnels) Destroy(tunnel.gameObject);
        }

        private static GameObject CreatePassageWall(Transform room, Vector3 center, Vector3 outward)
        {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Seamless passage wall";
            wall.transform.SetParent(room, false);
            wall.transform.SetPositionAndRotation(center + MineCorridor.MouthOffset * outward + Vector3.up * 2.05f,
                Quaternion.LookRotation(outward));
            wall.transform.localScale = new Vector3(4.3f, 5.2f, MineCorridor.PassageWallDepth);
            var rock = room.Find("Geo_MineRock");
            if (rock != null && rock.TryGetComponent<MeshRenderer>(out var mesh))
                wall.GetComponent<MeshRenderer>().sharedMaterial = mesh.sharedMaterial;
            return wall;
        }

        /// <summary>Nearest chamber to the player, with a margin so standing on a border does not flip-flop.</summary>
        private void UpdateAnchor()
        {
            var near = map.Nearest(player.transform.position);
            if (_anchor == null || near == _anchor) { _anchor = near; return; }
            var p = player.transform.position; p.y = 0f;
            float dNew = (near.FloorPoint - p).magnitude, dOld = (_anchor.FloorPoint - p).magnitude;
            if (dNew + switchMargin < dOld) _anchor = near;
        }

        private IEnumerator Load(Zone z)
        {
            _busy = true; z.state = State.Loading;
            _loading = z;
            var op = SceneManager.LoadSceneAsync(z.sceneName, LoadSceneMode.Additive);
            if (op == null) { z.state = State.Unloaded; _loading = null; _busy = false; yield break; }
            yield return op;
            _loading = null;
            z.state = z.scene.IsValid() && z.scene.isLoaded ? State.Loaded : State.Unloaded;
            z.lastWanted = Time.time; _busy = false;
            ZonesChanged?.Invoke();
        }

        private IEnumerator Unload(Zone z)
        {
            _busy = true; z.state = State.Unloading;
            foreach (var corridor in map.CorridorsOf(z.node)) corridor.UnregisterEnd(z.node);
            var op = SceneManager.UnloadSceneAsync(z.scene);
            if (op != null) yield return op;
            z.scene = default;
            z.state = State.Unloaded; z.positioned = false; _busy = false;
            ZonesChanged?.Invoke();
            bool any = false; foreach (var o in zones) if (o.state != State.Unloaded) any = true;
            if (!any) Resources.UnloadUnusedAssets();   // back upstairs: release mine textures and meshes
        }
    }
}
