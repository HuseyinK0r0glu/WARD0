using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Spawns physical weathered clipboard/paper pickups in the mine chambers for Descent 1
    /// (<c>note_01</c>–<c>note_05</c>) and swaps them out for Descent 2 (<c>note_06</c>–<c>note_10</c>).
    /// Ground-snaps notes automatically as additive mine zones stream in via <see cref="ZoneStreamer"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public class MineNoteManager : MonoBehaviour
    {
        public static MineNoteManager Instance { get; private set; }

        private struct NoteAnchor
        {
            public string NoteId;
            public string ChamberId;
            public Vector3 ChamberOffset;
            public float YawDegrees;
        }

        // Grounded interior offsets inside the 6 mine chambers (walls at +/-3.5m, floor at y=0),
        // placed near repair stations, supply crates, and chamber entrances without colliding with props.
        private static readonly NoteAnchor[] Anchors =
        {
            // Descent 1 (notes 1-5)
            new NoteAnchor { NoteId = "note_01_rauf_report",        ChamberId = "N0", ChamberOffset = new Vector3( 2.2f, 0f,  2.3f), YawDegrees = -35f },
            new NoteAnchor { NoteId = "note_02_ece_letter",         ChamberId = "N3", ChamberOffset = new Vector3(-1.9f, 0f,  2.2f), YawDegrees =  28f },
            new NoteAnchor { NoteId = "note_03_hakan_nisan_locker", ChamberId = "N1", ChamberOffset = new Vector3(-2.2f, 0f,  1.7f), YawDegrees =  52f },
            new NoteAnchor { NoteId = "note_04_samuel_pump_log",    ChamberId = "N2", ChamberOffset = new Vector3( 1.5f, 0f, -2.1f), YawDegrees = -40f },
            new NoteAnchor { NoteId = "note_05_ibrahim_crate",      ChamberId = "N4", ChamberOffset = new Vector3( 1.9f, 0f,  1.6f), YawDegrees = -65f },

            // Descent 2 (notes 6-10)
            new NoteAnchor { NoteId = "note_06_leyla_audit",        ChamberId = "N0", ChamberOffset = new Vector3(-2.1f, 0f, -2.0f), YawDegrees =  42f },
            new NoteAnchor { NoteId = "note_07_mert_blast_order",   ChamberId = "N5", ChamberOffset = new Vector3(-1.8f, 0f, -2.2f), YawDegrees =  35f },
            new NoteAnchor { NoteId = "note_08_nisan_panel_log",    ChamberId = "N1", ChamberOffset = new Vector3( 1.8f, 0f,  2.1f), YawDegrees = -22f },
            new NoteAnchor { NoteId = "note_09_mei_chalk_map",      ChamberId = "N2", ChamberOffset = new Vector3(-1.8f, 0f,  2.2f), YawDegrees =  18f },
            new NoteAnchor { NoteId = "note_10_amina_roster",       ChamberId = "N4", ChamberOffset = new Vector3(-1.9f, 0f,  2.1f), YawDegrees =  48f }
        };

        private readonly List<GameObject> _spawned = new List<GameObject>(5);
        private Material _boardMat, _paperMat, _clipMat, _inkMat;
        private int _activeDescent;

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
            ZoneStreamer.ZonesChanged += SnapSpawnedNotesToGround;
        }

        private void OnDisable()
        {
            ZoneStreamer.ZonesChanged -= SnapSpawnedNotesToGround;
        }

        private void OnDestroy()
        {
            ClearSpawnedNotes();
            if (_boardMat != null) Destroy(_boardMat);
            if (_paperMat != null) Destroy(_paperMat);
            if (_clipMat != null) Destroy(_clipMat);
            if (_inkMat != null) Destroy(_inkMat);
            if (Instance == this) Instance = null;
        }

        /// <summary>Clears any previous descent's physical pickups and spawns the 5 notes for <paramref name="descentNumber"/> (1 or 2).</summary>
        public void PrepareNotesForDescent(int descentNumber)
        {
            if (descentNumber < 1 || descentNumber > 2) return;
            if (_activeDescent == descentNumber && _spawned.Count > 0) return;

            ClearSpawnedNotes();
            _activeDescent = descentNumber;

            var db = NarrativeDatabase.Instance;
            if (db == null || db.MineNotes == null || db.MineNotes.notes == null)
            {
                Debug.LogWarning("[Ward0] MineNoteManager: No mine notes loaded in NarrativeDatabase.");
                return;
            }

            int spawnedCount = 0;
            for (int i = 0; i < db.MineNotes.notes.Length; i++)
            {
                var note = db.MineNotes.notes[i];
                if (note == null) continue;
                int noteDescent = note.descent > 0 ? note.descent : note.descentIndex;
                if (noteDescent != descentNumber) continue;

                NoteAnchor anchor = FindAnchor(note.id, spawnedCount);
                Vector3 basePos = ResolveChamberCenter(anchor.ChamberId) + anchor.ChamberOffset;
                var go = SpawnClipboardProp(note, basePos, anchor.YawDegrees);
                _spawned.Add(go);
                spawnedCount++;
            }

            SnapSpawnedNotesToGround();
            Debug.Log("[Ward0] MineNoteManager: Spawned " + spawnedCount + " physical mine notes for Descent " + descentNumber + ".");
        }

        public void ClearSpawnedNotes()
        {
            for (int i = 0; i < _spawned.Count; i++)
                if (_spawned[i] != null) Destroy(_spawned[i]);
            _spawned.Clear();
            _activeDescent = 0;
        }

        private void SnapSpawnedNotesToGround()
        {
            for (int i = 0; i < _spawned.Count; i++)
            {
                var go = _spawned[i];
                if (go == null) continue;
                Vector3 p = go.transform.position;
                Vector3 origin = new Vector3(p.x, p.y + 1.1f, p.z);
                if (Physics.Raycast(origin, Vector3.down, out var hit, 2.2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (!hit.transform.IsChildOf(go.transform))
                        go.transform.position = new Vector3(p.x, hit.point.y + 0.008f, p.z);
                }
                else
                {
                    // Chamber floor top in MapBuilder is exact Y = 0.0.
                    go.transform.position = new Vector3(p.x, 0.008f, p.z);
                }
            }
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

        private static NoteAnchor FindAnchor(string noteId, int fallbackIndex)
        {
            for (int i = 0; i < Anchors.Length; i++)
                if (Anchors[i].NoteId == noteId) return Anchors[i];
            return Anchors[fallbackIndex % Anchors.Length];
        }

        private static Vector3 ResolveChamberCenter(string chamberId)
        {
            var map = MineMap.Instance;
            if (map != null && map.Nodes != null)
            {
                string targetObjName = "Node_" + chamberId;
                for (int i = 0; i < map.Nodes.Count; i++)
                {
                    var n = map.Nodes[i];
                    if (n != null && n.gameObject.name == targetObjName)
                        return n.FloorPoint;
                }
            }
            // Exact MapBuilder fallback coordinates
            switch (chamberId)
            {
                case "N0": return new Vector3(0f, 0f, 0f);
                case "N1": return new Vector3(-26f, 0f, 0f);
                case "N2": return new Vector3(-26f, 0f, -20f);
                case "N3": return new Vector3(0f, 0f, -20f);
                case "N4": return new Vector3(26f, 0f, 0f);
                default:   return new Vector3(26f, 0f, -20f);
            }
        }
    }
}
