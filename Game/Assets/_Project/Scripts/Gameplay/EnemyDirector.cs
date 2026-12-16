using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>Spawns and despawns patrols out of the player's field of view. More patrols appear as repairs complete.</summary>
    public class EnemyDirector : MonoBehaviour
    {
        [SerializeField] private PatrolEnemy enemyPrefab;
        [SerializeField] private MineMap map;
        [SerializeField] private PlayerController player;
        [SerializeField] private float spawnInterval = 14f;
        [SerializeField] private float minSpawnDistance = 24f;
        [SerializeField] private float despawnDistance = 48f;

        private readonly List<PatrolEnemy> _active = new List<PatrolEnemy>();
        private int _maxActive; private float _timer = 4f; private int _seq;
        public bool Running { get; private set; }
        public int ActiveCount => _active.Count;

        private void OnEnable() { if (map != null) map.PassageVanishing += DespawnInPassage; }
        private void OnDisable() { if (map != null) map.PassageVanishing -= DespawnInPassage; }

        public void SetMax(int n) { _maxActive = n; }
        public void StartPatrols(int initialMax) { Running = true; _maxActive = initialMax; _timer = 35f; }
        public void Pause() { Running = false; }
        public void StopPatrols() { Running = false; foreach (var e in _active) if (e != null) Destroy(e.gameObject); _active.Clear(); }

        private void DespawnInPassage(MineCorridor corridor)
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var patrol = _active[i];
                if (patrol == null || !corridor.ContainsPassagePosition(patrol.transform.position)) continue;
                _active.RemoveAt(i);
                patrol.gameObject.SetActive(false);
                Destroy(patrol.gameObject);
            }
        }

        private void Update()
        {
            if (!Running || map == null || player == null) return;
            if (enemyPrefab == null && !CatalogHasPatrol()) return;
            _active.RemoveAll(e => e == null);
            _timer -= Time.deltaTime;
            if (_active.Count < _maxActive && _timer <= 0f) { TrySpawn(); _timer = spawnInterval * Random.Range(0.7f, 1.2f); }

            var cam = Camera.main; var zones = ZoneStreamer.Instance;
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                var e = _active[i]; if (e == null || e.Caught) continue;
                float d = Vector3.Distance(e.transform.position, player.transform.position);
                bool visible = cam != null && InFrustum(cam, e.transform.position + Vector3.up);
                bool orphaned = zones != null && !zones.IsLoaded(map.Nearest(e.transform.position));   // its chamber streamed out
                if (orphaned || d > despawnDistance || (!visible && d > 26f && e.UnseenFor > 18f)) { Destroy(e.gameObject); _active.RemoveAt(i); }
            }
        }

        private void TrySpawn()
        {
            var cam = Camera.main; var cands = new List<MineNode>(); var zones = ZoneStreamer.Instance;
            foreach (var n in map.Nodes)
            {
                if (n.isLanding || (zones != null && !zones.IsLoaded(n))) continue;
                float d = Vector3.Distance(n.FloorPoint, player.transform.position);
                if (d < minSpawnDistance) continue;
                if (cam != null && InFrustum(cam, n.FloorPoint + Vector3.up) && !Physics.Linecast(cam.transform.position, n.FloorPoint + Vector3.up * 1.5f, ~0, QueryTriggerInteraction.Ignore)) continue;
                cands.Add(n);
            }
            if (cands.Count == 0) return;
            var node = cands[(_seq * 7 + Random.Range(0, cands.Count)) % cands.Count];
            var prefab = PickPrefab();
            if (prefab == null) return;
            var e = Instantiate(prefab, node.FloorPoint, Quaternion.identity);
            e.Init(map, player, node, _seq++);
            _active.Add(e);
        }

        private static bool CatalogHasPatrol()
        {
            var catalog = Resources.Load<CharacterCatalog>(CharacterCatalog.ResourceName);
            if (catalog == null) return false;
            if (catalog.Patrol != null) return true;
            if (catalog.PatrolPool == null) return false;
            for (int i = 0; i < catalog.PatrolPool.Length; i++)
                if (catalog.PatrolPool[i] != null) return true;
            return false;
        }

        /// <summary>Catalog pool when it has prefabs; otherwise the scene prefab (procedural InfectedPatrol).</summary>
        private PatrolEnemy PickPrefab()
        {
            var catalog = Resources.Load<CharacterCatalog>(CharacterCatalog.ResourceName);
            if (catalog != null && catalog.PatrolPool != null)
            {
                int count = 0;
                for (int i = 0; i < catalog.PatrolPool.Length; i++)
                    if (catalog.PatrolPool[i] != null) count++;
                if (count > 0)
                {
                    int pick = _seq % count;
                    for (int i = 0; i < catalog.PatrolPool.Length; i++)
                    {
                        if (catalog.PatrolPool[i] == null) continue;
                        if (pick == 0) return catalog.PatrolPool[i];
                        pick--;
                    }
                }
            }
            if (catalog != null && catalog.Patrol != null) return catalog.Patrol;
            return enemyPrefab;
        }

        private static bool InFrustum(Camera cam, Vector3 p)
        {
            var v = cam.WorldToViewportPoint(p); return v.z > 0f && v.x > -0.05f && v.x < 1.05f && v.y > -0.05f && v.y < 1.05f;
        }
    }
}
