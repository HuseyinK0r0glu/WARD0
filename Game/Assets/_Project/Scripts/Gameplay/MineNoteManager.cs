using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Spawns physical weathered clipboard/paper pickups in the mine chambers for Descent 1
    /// (<c>note_01</c>–<c>note_05</c>) and swaps them out for Descent 2 (<c>note_06</c>–<c>note_10</c>).
    /// Dynamically queries active, reachable, non-collapsed chambers from <see cref="MineMap"/> / <see cref="MineLayout"/>
    /// (supporting the 8-room procedural mine and per-shift regeneration), rotates chamber-local interior offsets
    /// by each room's procedural rotation, and raycast-grounds clipboards onto loaded floor geometry on
    /// <see cref="ZoneStreamer.ZonesChanged"/> so zero notes spawn inside cave-ins, spurs, or vanishing passages.
    /// </summary>
    [DisallowMultipleComponent]
    public class MineNoteManager : MonoBehaviour
    {
        public static MineNoteManager Instance { get; private set; }

        private struct LocalSlot
        {
            public Vector3 Offset;
            public float Yaw;

            public LocalSlot(float x, float z, float yaw)
            {
                Offset = new Vector3(x, 0f, z);
                Yaw = yaw;
            }
        }

        private struct NotePreference
        {
            public string NoteId;
            public string[] PreferredNodes;
            public bool PreferNearStation;
        }

        private sealed class SpawnedNote
        {
            public MineNoteDto Dto;
            public GameObject Root;
            public MineNode AssignedNode;
            public bool PreferNearStation;
            public bool Grounded;
        }

        // Thematic chamber preferences across the 8-room procedural mine (N0 Landing, N1 Breaker A,
        // N2 Pump House, N3 Central Hub, N4 East Hall, N5 Gas Chamber, N6 Service Junction, N7 Supply Annex).
        // Any unavailable/unreachable chamber falls back dynamically to remaining reachable active chambers.
        private static readonly NotePreference[] Preferences =
        {
            // Descent 1 (notes 1-5)
            new NotePreference { NoteId = "note_01_rauf_report",        PreferredNodes = new[] { "Node_N0" },                     PreferNearStation = false },
            new NotePreference { NoteId = "note_02_ece_letter",         PreferredNodes = new[] { "Node_N3", "Node_N6" },          PreferNearStation = false },
            new NotePreference { NoteId = "note_03_hakan_nisan_locker", PreferredNodes = new[] { "Node_N1" },                     PreferNearStation = true  },
            new NotePreference { NoteId = "note_04_samuel_pump_log",    PreferredNodes = new[] { "Node_N2" },                     PreferNearStation = true  },
            new NotePreference { NoteId = "note_05_ibrahim_crate",      PreferredNodes = new[] { "Node_N4", "Node_N7" },          PreferNearStation = false },

            // Descent 2 (notes 6-10)
            new NotePreference { NoteId = "note_06_leyla_audit",        PreferredNodes = new[] { "Node_N0", "Node_N6" },          PreferNearStation = false },
            new NotePreference { NoteId = "note_07_mert_blast_order",   PreferredNodes = new[] { "Node_N5" },                     PreferNearStation = true  },
            new NotePreference { NoteId = "note_08_nisan_panel_log",    PreferredNodes = new[] { "Node_N1", "Node_N6" },          PreferNearStation = true  },
            new NotePreference { NoteId = "note_09_mei_chalk_map",      PreferredNodes = new[] { "Node_N6", "Node_N3", "Node_N2" }, PreferNearStation = false },
            new NotePreference { NoteId = "note_10_amina_roster",       PreferredNodes = new[] { "Node_N7", "Node_N4" },          PreferNearStation = false }
        };

        // Curated safe interior floor spots per authored chamber archetype (chamber clear interior is +/-3.5 m;
        // tunnel mouths begin at MouthOffset = 4.0 m). Rotated at runtime by MineMap.GetRoomRotation(node).
        private static readonly LocalSlot[] SlotsLanding =
        {
            new LocalSlot( 2.0f,  2.1f, -35f),
            new LocalSlot(-2.0f, -1.9f,  42f),
            new LocalSlot( 1.9f, -2.0f, -55f)
        };

        private static readonly LocalSlot[] SlotsBreakerA =
        {
            new LocalSlot(-2.0f,  1.5f,  52f),  // near BreakerPanel_A (-3.3, 0, 0)
            new LocalSlot( 1.8f,  2.0f, -22f),
            new LocalSlot(-1.9f,  2.1f,  35f)
        };

        private static readonly LocalSlot[] SlotsPumpHouse =
        {
            new LocalSlot( 1.4f, -2.1f, -40f),  // near ValveStation_Coolant (0, 0, -3.0)
            new LocalSlot(-1.7f,  2.0f,  18f),
            new LocalSlot(-1.6f, -2.0f,  45f)
        };

        // N3 Central Hub & N6 Service Junction (pillars at [+1.6..+2.6, +1.6..+2.6] and [-2.6..-1.6, -2.6..-1.6]).
        private static readonly LocalSlot[] SlotsHub =
        {
            new LocalSlot(-1.8f,  2.0f,  28f),  // NW diagonal clear of both pillars
            new LocalSlot( 1.8f, -2.0f, -32f),  // SE diagonal clear of both pillars
            new LocalSlot(-0.6f,  1.6f,  14f)
        };

        // N4 East Hall & N7 Supply Annex (SupplyCluster at [+3.0, 0, 0], CartCover on W).
        private static readonly LocalSlot[] SlotsEastHall =
        {
            new LocalSlot( 1.7f,  1.6f, -65f),  // beside supply crates
            new LocalSlot(-1.8f,  2.0f,  48f),
            new LocalSlot( 1.7f, -1.8f, -25f)
        };

        // N5 Gas Chamber (BreakerPanel_B at [0, 0, -3.3], SteamVent at [-1.3, 0, -1.4], Minecart at [2.6, 0, 2.2]).
        private static readonly LocalSlot[] SlotsGasChamber =
        {
            new LocalSlot(-1.6f, -2.1f,  35f),  // beside BreakerPanel_B
            new LocalSlot(-1.9f,  1.8f, -40f),
            new LocalSlot( 1.5f, -2.0f, -20f)
        };

        private readonly List<SpawnedNote> _spawned = new List<SpawnedNote>(5);
        private Material _boardMat, _paperMat, _clipMat, _inkMat;
        private int _activeDescent;
        private int? _placedLayoutSeed;
        private MineMap _subscribedMap;

        public static MineNoteManager EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<MineNoteManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            if (host == null) host = new GameObject("Mine Note Manager");
            var mgr = host.GetComponent<MineNoteManager>();
            if (mgr == null) mgr = host.AddComponent<MineNoteManager>();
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
            BuildMaterials();
        }

        private void OnEnable()
        {
            ZoneStreamer.ZonesChanged += HandleZonesChanged;
            BindMapEvents();
        }

        private void OnDisable()
        {
            ZoneStreamer.ZonesChanged -= HandleZonesChanged;
            UnbindMapEvents();
        }

        private void OnDestroy()
        {
            UnbindMapEvents();
            ClearSpawnedNotes();
            if (_boardMat != null) Destroy(_boardMat);
            if (_paperMat != null) Destroy(_paperMat);
            if (_clipMat != null) Destroy(_clipMat);
            if (_inkMat != null) Destroy(_inkMat);
            if (Instance == this) Instance = null;
        }

        private void BindMapEvents()
        {
            var map = MineMap.Instance;
            if (map == null || _subscribedMap == map) return;
            UnbindMapEvents();
            _subscribedMap = map;
            _subscribedMap.LayoutChanged += HandleLayoutChanged;
        }

        private void UnbindMapEvents()
        {
            if (_subscribedMap != null)
            {
                _subscribedMap.LayoutChanged -= HandleLayoutChanged;
                _subscribedMap = null;
            }
        }

        private void HandleLayoutChanged()
        {
            if (_activeDescent < 1 || _spawned.Count == 0) return;
            AssignChambersAndPlaceNotes();
            GroundLoadedNotes();
        }

        private void HandleZonesChanged()
        {
            BindMapEvents();
            var map = MineMap.Instance;
            if (_activeDescent >= 1 && _spawned.Count > 0 && map != null && map.IsLayoutPrepared && _placedLayoutSeed != map.LayoutSeed)
            {
                AssignChambersAndPlaceNotes();
            }
            GroundLoadedNotes();
        }

        /// <summary>Clears any previous descent's physical pickups and spawns the 5 notes for <paramref name="descentNumber"/> (1 or 2).</summary>
        public void PrepareNotesForDescent(int descentNumber)
        {
            if (descentNumber < 1 || descentNumber > 2) return;
            BindMapEvents();
            var map = MineMap.Instance;
            if (_activeDescent == descentNumber && _spawned.Count > 0 && (map == null || _placedLayoutSeed == map.LayoutSeed))
                return;

            ClearSpawnedNotes();
            _activeDescent = descentNumber;

            var db = NarrativeDatabase.Instance;
            if (db == null || db.MineNotes == null || db.MineNotes.notes == null)
            {
                Debug.LogWarning("[Ward0] MineNoteManager: No mine notes loaded in NarrativeDatabase.");
                return;
            }

            for (int i = 0; i < db.MineNotes.notes.Length; i++)
            {
                var note = db.MineNotes.notes[i];
                if (note == null) continue;
                int noteDescent = note.descent > 0 ? note.descent : note.descentIndex;
                if (noteDescent != descentNumber) continue;

                NotePreference pref = FindPreference(note.id);
                var go = SpawnClipboardProp(note, Vector3.zero, 0f);
                _spawned.Add(new SpawnedNote
                {
                    Dto = note,
                    Root = go,
                    AssignedNode = null,
                    PreferNearStation = pref.PreferNearStation,
                    Grounded = false
                });
            }

            AssignChambersAndPlaceNotes();
            GroundLoadedNotes();
            Debug.Log("[Ward0] MineNoteManager: Spawned " + _spawned.Count
                + " physical mine notes for Descent " + descentNumber
                + (map != null && map.LayoutSeed.HasValue ? " (LayoutSeed=" + map.LayoutSeed.Value + ")." : " (awaiting layout)."));
        }

        public void ClearSpawnedNotes()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null && _spawned[i].Root != null) Destroy(_spawned[i].Root);
            _spawned.Clear();
            _activeDescent = 0;
            _placedLayoutSeed = null;
        }

        /// <summary>
        /// Dynamically maps all active descent notes onto distinct reachable, non-collapsed chambers
        /// queried from <see cref="MineMap.GetReachableActiveNodes"/> and places each clipboard at a safe
        /// room-rotated interior floor anchor.
        /// </summary>
        private void AssignChambersAndPlaceNotes()
        {
            var map = MineMap.Instance;
            if (map == null) return;

            List<MineNode> reachable = map.GetReachableActiveNodes();
            if (reachable.Count == 0) return;

            int baseSeed = map.LayoutSeed ?? map.ActiveCorridorSeed;
            int mixSeed = RunSeedManager.DeriveSubSeed(baseSeed == 0 ? 1 : baseSeed, (uint)(0x4E4F5400u + (uint)_activeDescent));
            var rng = new System.Random(mixSeed);

            // Deterministic shuffled pool of reachable chambers for fallback & spread across all 8 rooms.
            var pool = new List<MineNode>(reachable);
            for (int i = pool.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (pool[i], pool[j]) = (pool[j], pool[i]);
            }

            var usedNodes = new HashSet<MineNode>();
            for (int i = 0; i < _spawned.Count; i++)
            {
                var entry = _spawned[i];
                if (entry == null || entry.Root == null) continue;

                MineNode chosen = PickReachableNode(entry.Dto.id, reachable, pool, usedNodes);
                if (chosen != null) usedNodes.Add(chosen);
                entry.AssignedNode = chosen;
                entry.Grounded = false;

                if (chosen != null)
                {
                    PlaceAtSafeChamberInterior(entry, map, rng);
                }
            }

            _placedLayoutSeed = map.LayoutSeed;
        }

        private static MineNode PickReachableNode(string noteId, List<MineNode> reachable, List<MineNode> shuffledPool, HashSet<MineNode> usedNodes)
        {
            NotePreference pref = FindPreference(noteId);
            if (pref.PreferredNodes != null)
            {
                for (int p = 0; p < pref.PreferredNodes.Length; p++)
                {
                    string wantName = pref.PreferredNodes[p];
                    for (int i = 0; i < reachable.Count; i++)
                    {
                        var candidate = reachable[i];
                        if (candidate != null && candidate.name == wantName && !usedNodes.Contains(candidate))
                            return candidate;
                    }
                }
            }

            for (int i = 0; i < shuffledPool.Count; i++)
            {
                var candidate = shuffledPool[i];
                if (candidate != null && !usedNodes.Contains(candidate))
                    return candidate;
            }

            return shuffledPool.Count > 0 ? shuffledPool[0] : null;
        }

        private static void PlaceAtSafeChamberInterior(SpawnedNote entry, MineMap map, System.Random rng)
        {
            var node = entry.AssignedNode;
            Quaternion roomRot = map.GetRoomRotation(node);
            LocalSlot[] slots = GetSlotsForNode(node);
            int startIdx = rng != null ? rng.Next(slots.Length) : 0;

            for (int k = 0; k < slots.Length; k++)
            {
                var slot = slots[(startIdx + k) % slots.Length];
                Vector3 candidate = node.FloorPoint + roomRot * slot.Offset;
                if (map.IsInsideChamberInterior(node, candidate, 2.9f))
                {
                    entry.Root.transform.position = new Vector3(candidate.x, node.FloorPoint.y + 0.008f, candidate.z);
                    entry.Root.transform.rotation = Quaternion.Euler(0f, roomRot.eulerAngles.y + slot.Yaw, 0f);
                    return;
                }
            }

            // Guaranteed safe interior fallback near chamber center.
            entry.Root.transform.position = new Vector3(node.FloorPoint.x, node.FloorPoint.y + 0.008f, node.FloorPoint.z);
            entry.Root.transform.rotation = Quaternion.Euler(0f, roomRot.eulerAngles.y, 0f);
        }

        private void GroundLoadedNotes()
        {
            var map = MineMap.Instance;
            var streamer = ZoneStreamer.Instance;
            RepairStation[] stations = null;

            for (int i = 0; i < _spawned.Count; i++)
            {
                var entry = _spawned[i];
                if (entry == null || entry.Root == null) continue;
                if (entry.AssignedNode != null && streamer != null && !streamer.IsLoaded(entry.AssignedNode))
                    continue;

                if (entry.AssignedNode != null && map != null && !entry.Grounded)
                {
                    if (entry.PreferNearStation)
                    {
                        if (stations == null) stations = FindObjectsByType<RepairStation>(FindObjectsSortMode.None);
                        if (TryPlaceNearChamberStation(entry, map, stations))
                        {
                            entry.Grounded = true;
                            continue;
                        }
                    }

                    if (TryPickClearLoadedSlot(entry, map))
                    {
                        entry.Grounded = true;
                        continue;
                    }
                }

                // Fallback direct downward floor raycast at current XZ.
                if (TryRaycastFloor(entry.Root, entry.Root.transform.position, out float floorY))
                {
                    Vector3 p = entry.Root.transform.position;
                    entry.Root.transform.position = new Vector3(p.x, floorY + 0.008f, p.z);
                    entry.Grounded = true;
                }
                else
                {
                    Vector3 p = entry.Root.transform.position;
                    float fallbackY = entry.AssignedNode != null ? entry.AssignedNode.FloorPoint.y : 0f;
                    entry.Root.transform.position = new Vector3(p.x, fallbackY + 0.008f, p.z);
                }
            }
        }

        private static bool TryPlaceNearChamberStation(SpawnedNote entry, MineMap map, RepairStation[] stations)
        {
            if (stations == null || stations.Length == 0 || entry.AssignedNode == null) return false;
            Vector3 center = entry.AssignedNode.FloorPoint;
            RepairStation localStation = null;
            float bestDistSq = 3.8f * 3.8f;

            for (int i = 0; i < stations.Length; i++)
            {
                var st = stations[i];
                if (st == null) continue;
                Vector3 d = st.transform.position - center;
                d.y = 0f;
                float sq = d.sqrMagnitude;
                if (sq < bestDistSq)
                {
                    bestDistSq = sq;
                    localStation = st;
                }
            }

            if (localStation == null) return false;

            // Place the clipboard 1.15 m in front of the repair station, slightly to the side, inside chamber bounds.
            Vector3 toCenter = center - localStation.transform.position;
            toCenter.y = 0f;
            Vector3 inward = toCenter.sqrMagnitude > 0.01f ? toCenter.normalized : localStation.transform.forward;
            Vector3 side = Vector3.Cross(Vector3.up, inward);

            Vector3[] candidates =
            {
                localStation.transform.position + inward * 1.15f + side * 0.65f,
                localStation.transform.position + inward * 1.15f - side * 0.65f,
                localStation.transform.position + inward * 1.45f
            };

            for (int c = 0; c < candidates.Length; c++)
            {
                Vector3 cand = candidates[c];
                if (!map.IsInsideChamberInterior(entry.AssignedNode, cand, 2.9f)) continue;
                if (!TryRaycastFloor(entry.Root, cand, out float floorY)) continue;
                if (!IsSpotClearOfProps(entry.Root, new Vector3(cand.x, floorY, cand.z))) continue;

                entry.Root.transform.position = new Vector3(cand.x, floorY + 0.008f, cand.z);
                float yaw = Mathf.Atan2(inward.x, inward.z) * Mathf.Rad2Deg + (c == 0 ? -18f : 18f);
                entry.Root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                return true;
            }
            return false;
        }

        private static bool TryPickClearLoadedSlot(SpawnedNote entry, MineMap map)
        {
            var node = entry.AssignedNode;
            Quaternion roomRot = map.GetRoomRotation(node);
            LocalSlot[] slots = GetSlotsForNode(node);

            for (int i = 0; i < slots.Length; i++)
            {
                Vector3 cand = node.FloorPoint + roomRot * slots[i].Offset;
                if (!map.IsInsideChamberInterior(node, cand, 2.9f)) continue;
                if (!TryRaycastFloor(entry.Root, cand, out float floorY)) continue;
                if (!IsSpotClearOfProps(entry.Root, new Vector3(cand.x, floorY, cand.z))) continue;

                entry.Root.transform.position = new Vector3(cand.x, floorY + 0.008f, cand.z);
                entry.Root.transform.rotation = Quaternion.Euler(0f, roomRot.eulerAngles.y + slots[i].Yaw, 0f);
                return true;
            }
            return false;
        }

        private static bool TryRaycastFloor(GameObject noteRoot, Vector3 xzPos, out float floorY)
        {
            Vector3 origin = new Vector3(xzPos.x, xzPos.y + 1.4f, xzPos.z);
            var hits = Physics.RaycastAll(origin, Vector3.down, 2.8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            floorY = 0f;
            bool found = false;

            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.transform == null || (noteRoot != null && h.transform.IsChildOf(noteRoot.transform))) continue;
                if (h.point.y > xzPos.y + 0.45f) continue; // ignore ceilings / overhead pipes
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    floorY = h.point.y;
                    found = true;
                }
            }
            return found;
        }

        private static bool IsSpotClearOfProps(GameObject noteRoot, Vector3 floorPoint)
        {
            Vector3 checkCenter = floorPoint + new Vector3(0f, 0.22f, 0f);
            Vector3 halfExtents = new Vector3(0.22f, 0.14f, 0.26f);
            var hits = Physics.OverlapBox(checkCenter, halfExtents, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                var col = hits[i];
                if (col == null) continue;
                if (noteRoot != null && col.transform.IsChildOf(noteRoot.transform)) continue;
                return false;
            }
            return true;
        }

        private static LocalSlot[] GetSlotsForNode(MineNode node)
        {
            if (node == null) return SlotsLanding;
            switch (node.name)
            {
                case "Node_N0": return SlotsLanding;
                case "Node_N1": return SlotsBreakerA;
                case "Node_N2": return SlotsPumpHouse;
                case "Node_N3":
                case "Node_N6": return SlotsHub;
                case "Node_N4":
                case "Node_N7": return SlotsEastHall;
                case "Node_N5": return SlotsGasChamber;
                default: return SlotsLanding;
            }
        }

        private static NotePreference FindPreference(string noteId)
        {
            for (int i = 0; i < Preferences.Length; i++)
                if (Preferences[i].NoteId == noteId) return Preferences[i];
            return new NotePreference { NoteId = noteId, PreferredNodes = null, PreferNearStation = false };
        }

        private GameObject SpawnClipboardProp(MineNoteDto note, Vector3 worldPos, float yaw)
        {
            var root = new GameObject("MineNote_" + note.id);
            root.transform.SetParent(transform, false);
            root.transform.position = new Vector3(worldPos.x, 0.008f, worldPos.z);
            root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            // Grounded weathered clipboard: matte charcoal board + aged off-cream paper + dark clip + ink lines.
            MakePart("Board", root.transform, new Vector3(0f, 0.007f, 0f), new Vector3(0.30f, 0.014f, 0.38f), _boardMat);
            MakePart("Paper", root.transform, new Vector3(0f, 0.016f, -0.01f), new Vector3(0.25f, 0.004f, 0.31f), _paperMat);
            MakePart("Clip", root.transform, new Vector3(0f, 0.022f, 0.155f), new Vector3(0.095f, 0.012f, 0.032f), _clipMat);
            MakePart("InkHeader", root.transform, new Vector3(-0.02f, 0.0188f, 0.09f), new Vector3(0.15f, 0.001f, 0.014f), _inkMat);
            MakePart("InkLine1", root.transform, new Vector3(0f, 0.0188f, 0.035f), new Vector3(0.19f, 0.001f, 0.008f), _inkMat);
            MakePart("InkLine2", root.transform, new Vector3(-0.01f, 0.0188f, -0.01f), new Vector3(0.17f, 0.001f, 0.008f), _inkMat);
            MakePart("InkLine3", root.transform, new Vector3(-0.025f, 0.0188f, -0.055f), new Vector3(0.14f, 0.001f, 0.008f), _inkMat);

            // Generous low-profile box collider so looking down at the clipboard highlights cleanly with [E] Read Note.
            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.045f, 0f);
            col.size = new Vector3(0.42f, 0.10f, 0.48f);

            var interactable = root.AddComponent<MineNoteInteractable>();
            interactable.Initialize(note);
            return root;
        }

        private static void MakePart(string partName, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = partName;
            var c = g.GetComponent<Collider>();
            if (c != null) DestroyImmediate(c);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localScale = localScale;
            var r = g.GetComponent<MeshRenderer>();
            if (r != null)
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        private void BuildMaterials()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");

            _boardMat = new Material(shader) { name = "MineNoteBoard" };
            _boardMat.SetColor("_BaseColor", new Color(0.10f, 0.105f, 0.10f)); // matte dark charcoal
            _boardMat.SetFloat("_Metallic", 0.25f);
            _boardMat.SetFloat("_Smoothness", 0.18f);

            _paperMat = new Material(shader) { name = "MineNotePaper" };
            _paperMat.SetColor("_BaseColor", new Color(0.76f, 0.72f, 0.63f)); // weathered off-cream
            _paperMat.SetFloat("_Metallic", 0f);
            _paperMat.SetFloat("_Smoothness", 0.08f);
            // Very subtle matte readability in dark tunnels (never neon, never pure white).
            _paperMat.EnableKeyword("_EMISSION");
            _paperMat.SetColor("_EmissionColor", new Color(0.10f, 0.09f, 0.07f));

            _clipMat = new Material(shader) { name = "MineNoteClip" };
            _clipMat.SetColor("_BaseColor", new Color(0.32f, 0.31f, 0.29f));
            _clipMat.SetFloat("_Metallic", 0.85f);
            _clipMat.SetFloat("_Smoothness", 0.45f);

            _inkMat = new Material(shader) { name = "MineNoteInk" };
            _inkMat.SetColor("_BaseColor", new Color(0.12f, 0.10f, 0.09f));
            _inkMat.SetFloat("_Metallic", 0f);
            _inkMat.SetFloat("_Smoothness", 0.05f);
        }
    }
}
