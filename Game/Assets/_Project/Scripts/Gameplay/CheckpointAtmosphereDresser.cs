using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Modular runtime decorator for the Quarantine Checkpoint 7 booth and Cell A.
    /// Adds 1970s–80s industrial storytelling details without altering scene YAML, colliders,
    /// player walkways, or <see cref="GlassShatterBurst"/> panes:
    /// <list type="bullet">
    ///   <item>Armored Containment Interlock sensor box + status LED above the observation frame (wired to <see cref="ShiftManager"/>).</item>
    ///   <item>Overhead steel conduits, bolted junction boxes, and catenary power cables behind the desk &amp; side table.</item>
    ///   <item>Three weathered matte-steel wall stencil plaques and a working ticking analog wall clock.</item>
    ///   <item>Dead-corner archive boxes, ledger binders, and riveted steel corner trim plates.</item>
    ///   <item>Cell A dry ash/soot scorch ring around the incinerator grate, caged overhead fluorescent fixture with subtle ballast flicker, and faint drifting dust motes.</item>
    ///   <item>URP shadow-atlas cleanup disabling shadows on minor booth/desk accent lights.</item>
    /// </list>
    /// </summary>
    [DisallowMultipleComponent]
    public class CheckpointAtmosphereDresser : MonoBehaviour
    {
        public static CheckpointAtmosphereDresser Instance { get; private set; }

        private const float Y0 = 30f; // Exact upper checkpoint floor height from MapBuilder.

        private static readonly Color MatteCastIron  = new Color(0.105f, 0.110f, 0.115f);
        private static readonly Color WornSteel      = new Color(0.24f,  0.25f,  0.245f);
        private static readonly Color TarnishedBrass = new Color(0.49f,  0.36f,  0.155f);
        private static readonly Color WornOlive      = new Color(0.20f,  0.215f, 0.175f);
        private static readonly Color DarkEnamel     = new Color(0.145f, 0.155f, 0.145f);
        private static readonly Color MatteRubber    = new Color(0.055f, 0.055f, 0.058f);
        private static readonly Color OffCream       = new Color(0.867f, 0.839f, 0.773f); // #DDD6C5
        private static readonly Color WarmAmber      = new Color(0.847f, 0.608f, 0.235f); // #D89B3C
        private static readonly Color InterlockRed   = new Color(0.68f,  0.15f,  0.11f);
        private static readonly Color RustRed        = new Color(0.64f,  0.18f,  0.14f);

        private readonly List<Material> _ownedMats = new List<Material>();
        private readonly List<Texture2D> _ownedTextures = new List<Texture2D>();
        private GameObject _decorRoot;

        // Containment Interlock live state
        private Material _interlockLedMat;
        private Light _interlockLedLight;
        private ContainmentInterlockState _interlockState = ContainmentInterlockState.Standby;
        private ShiftManager _subscribedShift;

        // Analog wall clock hands
        private Transform _clockHourPivot;
        private Transform _clockMinutePivot;
        private Transform _clockSecondPivot;
        private float _clockBaseSeconds;

        // Cell A overhead fluorescent ballast
        private Material _cellTubeMat;
        private float _ballastSeed;

        public int OptimizedShadowLightsCount { get; private set; }

        public static CheckpointAtmosphereDresser EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<CheckpointAtmosphereDresser>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            if (host == null) host = new GameObject("Checkpoint Atmosphere Dresser");
            var dresser = host.GetComponent<CheckpointAtmosphereDresser>();
            if (dresser == null) dresser = host.AddComponent<CheckpointAtmosphereDresser>();
            Instance = dresser;
            return dresser;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            _ballastSeed = 17.3f;
            var now = DateTime.Now;
            _clockBaseSeconds = (now.Hour % 12) * 3600f + now.Minute * 60f + now.Second;

            // Run shadow audit in Awake (before LampBudget.Start) so trimmed accent lights never bloat the URP shadow atlas.
            AuditAndOptimizeBoothLights();
            BuildAllDecor();
        }

        private void Start()
        {
            BindShiftManager();
        }

        private void OnDestroy()
        {
            UnbindShiftManager();
            if (_decorRoot != null) Destroy(_decorRoot);
            for (int i = 0; i < _ownedMats.Count; i++)
                if (_ownedMats[i] != null) Destroy(_ownedMats[i]);
            for (int i = 0; i < _ownedTextures.Count; i++)
                if (_ownedTextures[i] != null) Destroy(_ownedTextures[i]);
            _ownedMats.Clear();
            _ownedTextures.Clear();
            if (Instance == this) Instance = null;
        }

        private void BindShiftManager()
        {
            var sm = ShiftManager.Instance != null ? ShiftManager.Instance : FindFirstObjectByType<ShiftManager>();
            if (sm == null || _subscribedShift == sm) return;
            UnbindShiftManager();
            _subscribedShift = sm;
            _subscribedShift.OnInterlockStateChanged += HandleInterlockChanged;
            HandleInterlockChanged(_subscribedShift.InterlockState);
        }

        private void UnbindShiftManager()
        {
            if (_subscribedShift != null)
            {
                _subscribedShift.OnInterlockStateChanged -= HandleInterlockChanged;
                _subscribedShift = null;
            }
        }

        private void HandleInterlockChanged(ContainmentInterlockState state)
        {
            var prev = _interlockState;
            _interlockState = state;
            if (state == ContainmentInterlockState.Disarmed && prev != ContainmentInterlockState.Disarmed)
                ProceduralAudio.PlayAt(ProceduralAudio.InterlockDisarm(), new Vector3(3.92f, Y0 + 2.74f, 0.40f), 0.78f, 18f, 1.0f);
            ApplyInterlockVisuals(Time.time);
        }

        private void Update()
        {
            if (_subscribedShift == null && ShiftManager.Instance != null)
                BindShiftManager();

            float t = Time.time;
            UpdateWallClock(t);
            ApplyInterlockVisuals(t);
            UpdateCellBallastFlicker(t);
        }

        // ------------------------------------------------------------ URP Shadow Atlas Audit
        /// <summary>
        /// Trims shadow casting on non-essential small accent/fill lights in the upper checkpoint
        /// (keeping <see cref="LightShadows.Soft"/> strictly on the primary booth overhead key light,
        /// the primary Cell A overhead key light, the flashlight, and the UV inspection spot) to
        /// prevent URP's 24-shadow-map atlas overflow warning.
        /// </summary>
        private void AuditAndOptimizeBoothLights()
        {
            int trimmed = 0;
            Light keyBoothPanel = null;
            Light keyCellPanel = null;
            float bestBoothDist = float.MaxValue;
            float bestCellDist = float.MaxValue;

            Vector3 targetBoothKey = new Vector3(-1.5f, Y0 + 3.1f, -1.0f);
            Vector3 targetCellKey = new Vector3(10.6f, Y0 + 3.1f, 1.0f);

            var allLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < allLights.Length; i++)
            {
                var l = allLights[i];
                if (l == null || l.type != LightType.Point || l.shadows == LightShadows.None) continue;
                if (l.transform.position.y < Y0 - 2f) continue; // leave mine lights to LampBudget

                if (l.name == "PanelLight")
                {
                    float dBooth = (l.transform.position - targetBoothKey).sqrMagnitude;
                    if (dBooth < bestBoothDist && l.transform.position.x < 4.2f)
                    {
                        bestBoothDist = dBooth;
                        keyBoothPanel = l;
                    }
                    float dCell = (l.transform.position - targetCellKey).sqrMagnitude;
                    if (dCell < bestCellDist && l.transform.position.x >= 4.2f)
                    {
                        bestCellDist = dCell;
                        keyCellPanel = l;
                    }
                }
            }

            for (int i = 0; i < allLights.Length; i++)
            {
                var l = allLights[i];
                if (l == null || l.type != LightType.Point || l.shadows == LightShadows.None) continue;
                if (l.transform.position.y < Y0 - 2f) continue;
                if (l == keyBoothPanel || l == keyCellPanel) continue;

                // Disable shadows on minor desk lamp (QuarantineDesk/LampLight) & secondary booth fill panel.
                l.shadows = LightShadows.None;
                trimmed++;
            }

            OptimizedShadowLightsCount = trimmed;
            if (trimmed > 0)
            {
                Debug.Log("[Ward0] CheckpointAtmosphereDresser: Disabled shadows on " + trimmed
                    + " minor upper-checkpoint point light(s) (-" + (trimmed * 6) + " URP shadow maps).");
            }
        }

        // ------------------------------------------------------------ Master Runtime Dressing
        private void BuildAllDecor()
        {
            if (_decorRoot != null) return;
            _decorRoot = new GameObject("CheckpointAtmosphereDecor");

            var litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material matIron   = MakeMat(litShader, "Decor_CastIron", MatteCastIron, 0.72f, 0.26f);
            Material matSteel  = MakeMat(litShader, "Decor_WornSteel", WornSteel, 0.80f, 0.34f);
            Material matBrass  = MakeMat(litShader, "Decor_TarnishedBrass", TarnishedBrass, 0.85f, 0.40f);
            Material matOlive  = MakeMat(litShader, "Decor_WornOlive", WornOlive, 0.28f, 0.22f);
            Material matEnamel = MakeMat(litShader, "Decor_DarkEnamel", DarkEnamel, 0.22f, 0.28f);
            Material matRubber = MakeMat(litShader, "Decor_MatteCable", MatteRubber, 0.04f, 0.16f);
            // Weathered dark charcoal cover (#282927) & aged muted tan pages (#3E3A32) for corner ledgers — never bright white.
            Material matBinderCover = MakeMat(litShader, "Decor_BinderCharcoal", new Color(0.157f, 0.161f, 0.153f), 0.08f, 0.14f);
            Material matBinderPages = MakeMat(litShader, "Decor_BinderAgedTan",  new Color(0.243f, 0.227f, 0.196f), 0.00f, 0.08f);
            Material matRust   = MakeMat(litShader, "Decor_RustHand", RustRed, 0.20f, 0.30f);

            BuildContainmentInterlock(litShader, matIron, matSteel, matBrass);
            BuildBoothConduitsAndCables(matIron, matSteel, matRubber);
            BuildAnalogWallClock(litShader, matIron, matBrass, matRubber, matRust);
            BuildCornerDressing(matIron, matSteel, matOlive, matEnamel, matBinderCover, matBinderPages);
            BuildCellAAtmosphere(litShader, matIron, matSteel);
        }

        // ------------------------------------------------------------ 1. Containment Interlock Hardware
        private void BuildContainmentInterlock(Shader litShader, Material matIron, Material matSteel, Material matBrass)
        {
            var root = new GameObject("ContainmentInterlock").transform;
            root.SetParent(_decorRoot.transform, false);

            // Mounted directly above the Cell A observation window top frame (y = 32.66) and below "CELL A // CONTAINMENT" (y = 33.0).
            // Completely clear of ObservationGlass (y = 30.95..32.60) so GlassShatterBurst is 100% unobstructed.
            var box = new GameObject("InterlockSensorBox").transform;
            box.SetParent(root, false);
            box.position = new Vector3(3.92f, Y0 + 2.74f, 0.40f);
            box.rotation = Quaternion.Euler(0f, 90f, 0f); // local -Z faces -X (into booth)

            // Armored cast-steel enclosure + side mounting flanges
            Part(PrimitiveType.Cube, "ArmorBody", box, new Vector3(0f, 0f, 0f), Vector3.zero, new Vector3(0.46f, 0.13f, 0.14f), matIron);
            Part(PrimitiveType.Cube, "MountBracketL", box, new Vector3(-0.255f, 0f, 0.04f), Vector3.zero, new Vector3(0.05f, 0.10f, 0.06f), matSteel);
            Part(PrimitiveType.Cube, "MountBracketR", box, new Vector3( 0.255f, 0f, 0.04f), Vector3.zero, new Vector3(0.05f, 0.10f, 0.06f), matSteel);
            foreach (float sx in new[] { -0.255f, 0.255f })
                foreach (float sy in new[] { -0.03f, 0.03f })
                    Part(PrimitiveType.Cylinder, "Bolt", box, new Vector3(sx, sy, 0.008f), new Vector3(90f, 0f, 0f), new Vector3(0.012f, 0.006f, 0.012f), matBrass);

            // Recessed LED indicator shroud + glass status dome on the booth-facing (-Z) front
            Part(PrimitiveType.Cylinder, "LedBezelBrass", box, new Vector3(-0.14f, 0f, -0.072f), new Vector3(90f, 0f, 0f), new Vector3(0.056f, 0.012f, 0.056f), matBrass);
            Part(PrimitiveType.Cube,     "LedVisorHood",  box, new Vector3(-0.14f, 0.030f, -0.088f), Vector3.zero, new Vector3(0.068f, 0.008f, 0.038f), matIron);

            _interlockLedMat = MakeMat(litShader, "InterlockStatusLed", new Color(0.12f, 0.05f, 0.04f), 0.1f, 0.72f);
            _interlockLedMat.EnableKeyword("_EMISSION");
            _interlockLedMat.SetColor("_EmissionColor", Color.black);
            Part(PrimitiveType.Sphere, "StatusLedDome", box, new Vector3(-0.14f, 0f, -0.078f), Vector3.zero, new Vector3(0.038f, 0.038f, 0.026f), _interlockLedMat);

            // Tiny shadowless indicator glow (LightShadows.None strictly!)
            var ledLightGo = new GameObject("InterlockLedLight");
            ledLightGo.transform.SetParent(box, false);
            ledLightGo.transform.localPosition = new Vector3(-0.14f, 0f, -0.14f);
            _interlockLedLight = ledLightGo.AddComponent<Light>();
            _interlockLedLight.type = LightType.Point;
            _interlockLedLight.color = InterlockRed;
            _interlockLedLight.intensity = 0f;
            _interlockLedLight.range = 0.85f;
            _interlockLedLight.shadows = LightShadows.None;
            _interlockLedLight.enabled = false;

            // Compact weathered stencil label on right side of sensor box
            CreatePlateText(box, "INTERLOCK\nCELL A", new Vector3(0.06f, 0f, -0.073f), 0.034f, new Vector2(0.28f, 0.09f), OffCream * 0.82f);

            // Armored steel conduit rising from sensor box to ceiling and routing cleanly to the scanner desk
            Part(PrimitiveType.Cylinder, "InterlockRisePipe", root, new Vector3(3.93f, Y0 + 3.12f, 0.40f), Vector3.zero, new Vector3(0.036f, 0.34f, 0.036f), matSteel);
            Part(PrimitiveType.Cylinder, "InterlockEastRun",  root, new Vector3(3.93f, Y0 + 3.43f, 1.57f), new Vector3(90f, 0f, 0f), new Vector3(0.036f, 1.19f, 0.036f), matSteel);
            Part(PrimitiveType.Cylinder, "InterlockNorthRun", root, new Vector3(2.19f, Y0 + 3.43f, 2.74f), new Vector3(0f, 0f, 90f), new Vector3(0.036f, 1.76f, 0.036f), matSteel);
            Part(PrimitiveType.Cylinder, "InterlockDeskDrop", root, new Vector3(0.45f, Y0 + 2.14f, 2.86f), Vector3.zero, new Vector3(0.034f, 1.30f, 0.034f), matSteel);
            Part(PrimitiveType.Cube,     "InterlockElbow",    root, new Vector3(3.92f, Y0 + 3.43f, 0.40f), Vector3.zero, new Vector3(0.075f, 0.075f, 0.075f), matIron);
        }

        private void ApplyInterlockVisuals(float t)
        {
            if (_interlockLedMat == null) return;

            switch (_interlockState)
            {
                case ContainmentInterlockState.Armed:
                    _interlockLedMat.SetColor("_BaseColor", InterlockRed * 0.85f);
                    _interlockLedMat.SetColor("_EmissionColor", InterlockRed * 1.35f);
                    if (_interlockLedLight != null)
                    {
                        _interlockLedLight.enabled = true;
                        _interlockLedLight.color = InterlockRed;
                        _interlockLedLight.intensity = 0.55f;
                    }
                    break;

                case ContainmentInterlockState.Incinerating:
                    float pulse = ((int)(t * 7.5f) & 1) == 0 ? 1.0f : 0.22f;
                    _interlockLedMat.SetColor("_BaseColor", WarmAmber * 0.80f);
                    _interlockLedMat.SetColor("_EmissionColor", WarmAmber * (1.45f * pulse));
                    if (_interlockLedLight != null)
                    {
                        _interlockLedLight.enabled = true;
                        _interlockLedLight.color = WarmAmber;
                        _interlockLedLight.intensity = 0.65f * pulse;
                    }
                    break;

                case ContainmentInterlockState.Disarmed:
                    // Switched completely OFF the instant CLEAR is pulled.
                    _interlockLedMat.SetColor("_BaseColor", new Color(0.07f, 0.06f, 0.06f));
                    _interlockLedMat.SetColor("_EmissionColor", Color.black);
                    if (_interlockLedLight != null)
                    {
                        _interlockLedLight.enabled = false;
                        _interlockLedLight.intensity = 0f;
                    }
                    break;

                default: // Standby
                    _interlockLedMat.SetColor("_BaseColor", new Color(0.14f, 0.09f, 0.06f));
                    _interlockLedMat.SetColor("_EmissionColor", new Color(0.08f, 0.04f, 0.02f));
                    if (_interlockLedLight != null)
                    {
                        _interlockLedLight.enabled = false;
                        _interlockLedLight.intensity = 0f;
                    }
                    break;
            }
        }

        // ------------------------------------------------------------ 2. Overhead Conduits, Junction Boxes & Power Cables
        private void BuildBoothConduitsAndCables(Material matIron, Material matSteel, Material matRubber)
        {
            var root = new GameObject("ConduitsAndCables").transform;
            root.SetParent(_decorRoot.transform, false);

            // Overhead north-wall conduit bank (high at y = 33.44, flush along north wall z = 2.80)
            Part(PrimitiveType.Cylinder, "NorthConduitMain", root, new Vector3(0.0f, Y0 + 3.44f, 2.82f), new Vector3(0f, 0f, 90f), new Vector3(0.044f, 3.92f, 0.044f), matSteel);
            Part(PrimitiveType.Cylinder, "NorthConduitAux",  root, new Vector3(-0.9f, Y0 + 3.36f, 2.88f), new Vector3(0f, 0f, 90f), new Vector3(0.028f, 3.00f, 0.028f), matIron);
            // West-wall high overhead conduit
            Part(PrimitiveType.Cylinder, "WestConduitMain",  root, new Vector3(-3.84f, Y0 + 3.44f, -0.95f), new Vector3(90f, 0f, 0f), new Vector3(0.040f, 3.85f, 0.040f), matSteel);

            // Three bolted cast-iron ceiling junction boxes
            Vector3[] jBoxPositions =
            {
                new Vector3(-3.72f, Y0 + 3.42f, 2.82f),
                new Vector3( 0.45f, Y0 + 3.42f, 2.82f),
                new Vector3( 3.74f, Y0 + 3.42f, 2.82f)
            };
            for (int i = 0; i < jBoxPositions.Length; i++)
            {
                var jb = new GameObject("JunctionBox_" + i).transform;
                jb.SetParent(root, false);
                jb.position = jBoxPositions[i];
                Part(PrimitiveType.Cube, "BoxShell", jb, Vector3.zero, Vector3.zero, new Vector3(0.24f, 0.16f, 0.18f), matIron);
                Part(PrimitiveType.Cube, "BoxLid",   jb, new Vector3(0f, 0f, -0.095f), Vector3.zero, new Vector3(0.21f, 0.13f, 0.015f), matSteel);
            }

            // Natural catenary matte-black power cables draping cleanly behind QuarantineDesk (z = 2.42..2.86, never in walkway)
            BuildHangingCable(root, "DeskPowerCable_A",
                new Vector3(0.38f, Y0 + 3.34f, 2.84f),
                new Vector3(0.18f, Y0 + 1.05f, 2.38f),
                0.24f, 0.013f, 10, matRubber);
            BuildHangingCable(root, "DeskPowerCable_B",
                new Vector3(0.52f, Y0 + 3.34f, 2.84f),
                new Vector3(-0.32f, Y0 + 0.92f, 2.42f),
                0.32f, 0.011f, 10, matRubber);
        }

        private static void BuildHangingCable(Transform parent, string name, Vector3 start, Vector3 end, float sag, float diameter, int segs, Material mat)
        {
            var cable = new GameObject(name).transform;
            cable.SetParent(parent, false);
            Vector3 prev = start;
            for (int i = 1; i <= segs; i++)
            {
                float u = i / (float)segs;
                Vector3 p = Vector3.Lerp(start, end, u);
                // Smooth catenary sag + slight outward wall bow toward -Z behind furniture
                float arc = 4f * u * (1f - u);
                p.y -= sag * arc;
                p.z -= 0.06f * arc;

                Vector3 delta = p - prev;
                float len = delta.magnitude;
                if (len > 0.001f)
                {
                    var seg = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    seg.name = "Seg_" + i;
                    var col = seg.GetComponent<Collider>();
                    if (col != null) DestroyImmediate(col);
                    seg.transform.SetParent(cable, false);
                    seg.transform.position = (prev + p) * 0.5f;
                    seg.transform.rotation = Quaternion.FromToRotation(Vector3.up, delta / len);
                    seg.transform.localScale = new Vector3(diameter, len * 0.51f, diameter);
                    var r = seg.GetComponent<MeshRenderer>();
                    if (r != null)
                    {
                        r.sharedMaterial = mat;
                        r.shadowCastingMode = ShadowCastingMode.Off;
                    }
                }
                prev = p;
            }
        }

        private static void CreatePlateText(Transform parent, string text, Vector3 localPos, float fontSize, Vector2 sizeDelta, Color col)
        {
            var g = new GameObject("StencilText");
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localRotation = Quaternion.identity;
            var tmp = g.AddComponent<TextMeshPro>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = fontSize * 0.5f;
            tmp.fontSizeMax = fontSize;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = col;
            tmp.characterSpacing = 5f;
            tmp.rectTransform.sizeDelta = sizeDelta;
            tmp.raycastTarget = false;
        }

        // ------------------------------------------------------------ 4. Working Analog Wall Clock
        private void BuildAnalogWallClock(Shader litShader, Material matIron, Material matBrass, Material matRubber, Material matRust)
        {
            var clock = new GameObject("BoothAnalogClock").transform;
            clock.SetParent(_decorRoot.transform, false);
            // Mounted clearly above the side instrument table on the north-west wall (facing south -Z, rotY = 0).
            clock.position = new Vector3(-2.35f, Y0 + 2.35f, 2.95f);
            clock.rotation = Quaternion.Euler(0f, 0f, 0f);

            // Matte dark cast-steel housing + tarnished brass inner bezel
            Part(PrimitiveType.Cylinder, "ClockRimOuter", clock, new Vector3(0f, 0f, 0.018f), new Vector3(90f, 0f, 0f), new Vector3(0.38f, 0.028f, 0.38f), matIron);
            Part(PrimitiveType.Cylinder, "ClockBezelBrass", clock, new Vector3(0f, 0f, -0.008f), new Vector3(90f, 0f, 0f), new Vector3(0.34f, 0.008f, 0.34f), matBrass);

            var faceTex = BuildWallClockFaceTexture(256);
            _ownedTextures.Add(faceTex);
            Material faceMat = MakeMat(litShader, "Clock_AgedFace", Color.white, 0.0f, 0.14f);
            faceMat.SetTexture("_BaseMap", faceTex);

            Part(PrimitiveType.Quad, "ClockFace", clock, new Vector3(0f, 0f, -0.015f), Vector3.zero, new Vector3(0.31f, 0.31f, 1f), faceMat);

            // Hour hand
            _clockHourPivot = new GameObject("HourHandPivot").transform;
            _clockHourPivot.SetParent(clock, false);
            _clockHourPivot.localPosition = new Vector3(0f, 0f, -0.018f);
            Part(PrimitiveType.Cube, "HourBlade", _clockHourPivot, new Vector3(0f, 0.038f, 0f), Vector3.zero, new Vector3(0.012f, 0.088f, 0.003f), matRubber);

            // Minute hand
            _clockMinutePivot = new GameObject("MinuteHandPivot").transform;
            _clockMinutePivot.SetParent(clock, false);
            _clockMinutePivot.localPosition = new Vector3(0f, 0f, -0.022f);
            Part(PrimitiveType.Cube, "MinuteBlade", _clockMinutePivot, new Vector3(0f, 0.056f, 0f), Vector3.zero, new Vector3(0.008f, 0.125f, 0.003f), matRubber);

            // Second hand (rust red, steps cleanly once per second)
            _clockSecondPivot = new GameObject("SecondHandPivot").transform;
            _clockSecondPivot.SetParent(clock, false);
            _clockSecondPivot.localPosition = new Vector3(0f, 0f, -0.026f);
            Part(PrimitiveType.Cube, "SecondBlade", _clockSecondPivot, new Vector3(0f, 0.052f, 0f), Vector3.zero, new Vector3(0.004f, 0.135f, 0.002f), matRust);
            Part(PrimitiveType.Cube, "SecondTail",  _clockSecondPivot, new Vector3(0f, -0.022f, 0f), Vector3.zero, new Vector3(0.009f, 0.026f, 0.002f), matRust);

            // Central brass cap pin
            Part(PrimitiveType.Cylinder, "ClockHubPin", clock, new Vector3(0f, 0f, -0.029f), new Vector3(90f, 0f, 0f), new Vector3(0.022f, 0.006f, 0.022f), matBrass);
        }

        private void UpdateWallClock(float elapsed)
        {
            if (_clockSecondPivot == null) return;
            float totalSec = _clockBaseSeconds + elapsed;
            float wholeSec = Mathf.Floor(totalSec);
            float frac = totalSec - wholeSec;

            // Discrete 1-second quartz/mechanical step with a tiny damped tick bounce at the start of each second.
            float tickBounce = frac < 0.12f ? Mathf.Sin((frac / 0.12f) * Mathf.PI) * 1.1f : 0f;
            float secDeg = (wholeSec % 60f) * 6f + tickBounce;
            float minDeg = ((totalSec / 60f) % 60f) * 6f;
            float hourDeg = ((totalSec / 3600f) % 12f) * 30f;

            // Facing -Z: clockwise rotation around viewer forward (+Z) is negative Z Euler angle.
            _clockSecondPivot.localRotation = Quaternion.Euler(0f, 0f, -secDeg);
            if (_clockMinutePivot != null) _clockMinutePivot.localRotation = Quaternion.Euler(0f, 0f, -minDeg);
            if (_clockHourPivot != null) _clockHourPivot.localRotation = Quaternion.Euler(0f, 0f, -hourDeg);
        }

        private static Texture2D BuildWallClockFaceTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "BoothClockFace",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color32 cream = new Color32(215, 206, 187, 255);    // aged #DDD6C5
            Color32 edge = new Color32(172, 162, 142, 255);     // subtle rim patina
            Color32 ink = new Color32(30, 29, 27, 255);         // dark enamel markers
            Color32 clear = new Color32(0, 0, 0, 0);

            float c = (size - 1) * 0.5f;
            float rMax = c * 0.96f;
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - c;
                    float dy = y - c;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > rMax)
                    {
                        pixels[y * size + x] = clear;
                        continue;
                    }

                    float rimT = Mathf.Clamp01((dist / rMax - 0.62f) / 0.38f);
                    Color32 col = Color32.Lerp(cream, edge, rimT * 0.65f);

                    if (dist > rMax * 0.92f)
                    {
                        pixels[y * size + x] = ink;
                        continue;
                    }

                    float deg = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
                    if (deg < 0f) deg += 360f;

                    // 12 hour markers (thick at 12/3/6/9) + 60 minute ticks
                    float nearestMin = Mathf.Round(deg / 6f) * 6f;
                    float errMin = Mathf.Abs(deg - nearestMin);
                    bool isHour = Mathf.Abs((nearestMin % 30f)) < 0.1f;
                    bool isCardinal = Mathf.Abs((nearestMin % 90f)) < 0.1f;

                    if (isHour && errMin <= (isCardinal ? 2.1f : 1.3f) && dist >= rMax * (isCardinal ? 0.66f : 0.72f) && dist <= rMax * 0.88f)
                        col = ink;
                    else if (!isHour && errMin <= 0.65f && dist >= rMax * 0.80f && dist <= rMax * 0.88f)
                        col = ink;

                    pixels[y * size + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        // ------------------------------------------------------------ 5. Corner Industrial Dressing (Outside Walkways)
        private void BuildCornerDressing(Material matIron, Material matSteel, Material matOlive, Material matEnamel, Material matBinderCover, Material matBinderPages)
        {
            var root = new GameObject("CornerDressing").transform;
            root.SetParent(_decorRoot.transform, false);

            // Riveted steel corner trim plates at all 4 booth wall corners
            Vector3[] corners =
            {
                new Vector3(-3.97f, Y0 + 1.80f,  2.97f),
                new Vector3( 3.97f, Y0 + 1.80f,  2.97f),
                new Vector3(-3.97f, Y0 + 1.80f, -4.97f),
                new Vector3( 3.97f, Y0 + 1.80f, -4.97f)
            };
            for (int i = 0; i < corners.Length; i++)
            {
                Part(PrimitiveType.Cube, "CornerTrim_" + i, root, corners[i], Vector3.zero, new Vector3(0.09f, 3.58f, 0.09f), matIron);
                for (int r = 0; r < 6; r++)
                {
                    float ry = Y0 + 0.35f + r * 0.58f;
                    float inwardX = corners[i].x < 0f ? 0.048f : -0.048f;
                    float inwardZ = corners[i].z < 0f ? 0.048f : -0.048f;
                    Part(PrimitiveType.Sphere, "CornerRivet", root, new Vector3(corners[i].x + inwardX, ry, corners[i].z + inwardZ), Vector3.zero, Vector3.one * 0.016f, matSteel);
                }
            }

            // Dead North-West corner (x = -3.55, z = 2.45 — tucked tightly beside side instrument table, zero walkway obstruction)
            var nwStack = new GameObject("ArchiveStack_NW").transform;
            nwStack.SetParent(root, false);
            nwStack.position = new Vector3(-3.55f, Y0, 2.45f);
            BuildArchiveBox(nwStack, "BoxBottom", new Vector3(0f, 0.16f, 0f), 6f, new Vector3(0.46f, 0.32f, 0.36f), matOlive, matSteel);
            BuildArchiveBox(nwStack, "BoxTop",    new Vector3(0.03f, 0.45f, -0.02f), -9f, new Vector3(0.42f, 0.26f, 0.34f), matEnamel, matSteel);
            // Small stack of heavy matte-charcoal/aged-tan ledger binders on top
            BuildLedgerBinder(nwStack, "Ledger_1", new Vector3(0.02f, 0.605f, 0.0f), 12f, matBinderCover, matBinderPages);
            BuildLedgerBinder(nwStack, "Ledger_2", new Vector3(0.04f, 0.650f, -0.01f), -4f, matEnamel, matBinderPages);

            // Dead North-East corner (x = 3.42, z = 2.52 — tucked tightly in corner right of desk, well clear of window & walkways)
            var neStack = new GameObject("ArchiveStack_NE").transform;
            neStack.SetParent(root, false);
            neStack.position = new Vector3(3.42f, Y0, 2.52f);
            BuildArchiveBox(neStack, "BoxNE_A", new Vector3(0f, 0.17f, 0f), -5f, new Vector3(0.50f, 0.34f, 0.38f), matEnamel, matSteel);
            BuildArchiveBox(neStack, "BoxNE_B", new Vector3(-0.04f, 0.48f, 0.02f), 8f, new Vector3(0.44f, 0.28f, 0.34f), matIron, matSteel);
            BuildLedgerBinder(neStack, "LedgerNE_1", new Vector3(-0.02f, 0.645f, 0.01f), -14f, matBinderCover, matBinderPages);
        }

        private static void BuildArchiveBox(Transform parent, string name, Vector3 localPos, float yaw, Vector3 size, Material boxMat, Material trimMat)
        {
            var b = new GameObject(name).transform;
            b.SetParent(parent, false);
            b.localPosition = localPos;
            b.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Part(PrimitiveType.Cube, "Body", b, Vector3.zero, Vector3.zero, size, boxMat);
            Part(PrimitiveType.Cube, "Lid",  b, new Vector3(0f, size.y * 0.5f - 0.02f, 0f), Vector3.zero, new Vector3(size.x + 0.016f, 0.042f, size.z + 0.016f), trimMat);
            Part(PrimitiveType.Cube, "LabelSlot", b, new Vector3(0f, 0.01f, -size.z * 0.5f - 0.004f), Vector3.zero, new Vector3(0.12f, 0.055f, 0.008f), trimMat);
        }

        private static void BuildLedgerBinder(Transform parent, string name, Vector3 localPos, float yaw, Material coverMat, Material pageMat)
        {
            var l = new GameObject(name).transform;
            l.SetParent(parent, false);
            l.localPosition = localPos;
            l.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Part(PrimitiveType.Cube, "CoverBottom", l, new Vector3(0f, -0.018f, 0f), Vector3.zero, new Vector3(0.26f, 0.006f, 0.34f), coverMat);
            Part(PrimitiveType.Cube, "Pages",       l, Vector3.zero, Vector3.zero, new Vector3(0.245f, 0.032f, 0.325f), pageMat);
            Part(PrimitiveType.Cube, "CoverTop",    l, new Vector3(0f,  0.018f, 0f), Vector3.zero, new Vector3(0.26f, 0.006f, 0.34f), coverMat);
            Part(PrimitiveType.Cube, "Spine",       l, new Vector3(-0.128f, 0f, 0f), Vector3.zero, new Vector3(0.010f, 0.042f, 0.34f), coverMat);
        }

        // ------------------------------------------------------------ 6. Cell A Atmospheric Details
        private void BuildCellAAtmosphere(Shader litShader, Material matIron, Material matSteel)
        {
            var root = new GameObject("CellAAtmosphere").transform;
            root.SetParent(_decorRoot.transform, false);

            // 1. Matte dark dry-ash / soot scorch ring baked cleanly around the incinerator grate at (8.5, Y0, 1.2)
            // Strictly charcoal/ash industrial scorch — ZERO red/blood tones.
            var scorchTex = BuildScorchRingTexture(256);
            _ownedTextures.Add(scorchTex);
            var unlitOrLit = Shader.Find("Universal Render Pipeline/Unlit") ?? litShader;
            Material scorchMat = MakeMat(unlitOrLit, "CellA_SootScorchRing", Color.white, 0f, 0f);
            scorchMat.SetTexture("_BaseMap", scorchTex);
            scorchMat.SetFloat("_Surface", 1f);
            scorchMat.SetFloat("_Blend", 0f);
            scorchMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            scorchMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            scorchMat.SetFloat("_ZWrite", 0f);
            scorchMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            scorchMat.SetOverrideTag("RenderType", "Transparent");
            scorchMat.renderQueue = (int)RenderQueue.Transparent - 50;

            var scorchQuad = Part(PrimitiveType.Quad, "IncineratorSootRing", root, new Vector3(8.5f, Y0 + 0.012f, 1.2f), new Vector3(90f, 0f, 0f), new Vector3(3.35f, 3.35f, 1f), scorchMat);
            if (scorchQuad != null) scorchQuad.GetComponent<MeshRenderer>().receiveShadows = true;

            // 2. Overhead Cell A industrial caged fluorescent fixture with subtle uneven ballast hum/flicker
            var fixture = new GameObject("CellFluorescentFixture").transform;
            fixture.SetParent(root, false);
            fixture.position = new Vector3(8.5f, Y0 + 3.53f, 1.2f);
            Part(PrimitiveType.Cube, "FixtureHousing", fixture, new Vector3(0f, 0.03f, 0f), Vector3.zero, new Vector3(0.28f, 0.08f, 1.56f), matIron);
            Part(PrimitiveType.Cube, "FixtureEndA",    fixture, new Vector3(0f, -0.02f, -0.76f), Vector3.zero, new Vector3(0.24f, 0.08f, 0.05f), matSteel);
            Part(PrimitiveType.Cube, "FixtureEndB",    fixture, new Vector3(0f, -0.02f,  0.76f), Vector3.zero, new Vector3(0.24f, 0.08f, 0.05f), matSteel);

            _cellTubeMat = MakeMat(litShader, "CellA_FluorescentTube", new Color(0.80f, 0.83f, 0.76f), 0.0f, 0.25f);
            _cellTubeMat.EnableKeyword("_EMISSION");
            _cellTubeMat.SetColor("_EmissionColor", new Color(0.70f, 0.76f, 0.68f)); // muted off-cream/industrial olive tint
            Part(PrimitiveType.Cylinder, "FluorescentTubeL", fixture, new Vector3(-0.055f, -0.035f, 0f), new Vector3(90f, 0f, 0f), new Vector3(0.034f, 0.73f, 0.034f), _cellTubeMat);
            Part(PrimitiveType.Cylinder, "FluorescentTubeR", fixture, new Vector3( 0.055f, -0.035f, 0f), new Vector3(90f, 0f, 0f), new Vector3(0.034f, 0.73f, 0.034f), _cellTubeMat);

            // Thin protective wire guard bars beneath the tubes
            for (int i = -2; i <= 2; i++)
                Part(PrimitiveType.Cube, "GuardBar_" + i, fixture, new Vector3(0f, -0.072f, i * 0.30f), Vector3.zero, new Vector3(0.24f, 0.008f, 0.010f), matSteel);
            Part(PrimitiveType.Cube, "GuardRailL", fixture, new Vector3(-0.115f, -0.072f, 0f), Vector3.zero, new Vector3(0.010f, 0.008f, 1.50f), matSteel);
            Part(PrimitiveType.Cube, "GuardRailR", fixture, new Vector3( 0.115f, -0.072f, 0f), Vector3.zero, new Vector3(0.010f, 0.008f, 1.50f), matSteel);

            // 3. Extremely faint drifting dust motes inside Cell A light beam (low alpha off-cream, zero glow)
            BuildCellDustMotes(root);
        }

        private void UpdateCellBallastFlicker(float t)
        {
            if (_cellTubeMat == null) return;
            // Very gentle uneven industrial ballast ripple (never harsh or distracting during triage).
            float slow = 0.96f + 0.03f * Mathf.Sin(t * 2.1f + _ballastSeed);
            float micro = Mathf.Sin(t * 37f) * Mathf.Sin(t * 11.3f);
            float dip = micro > 0.94f ? 0.86f : 1.0f;
            float level = slow * dip;
            _cellTubeMat.SetColor("_EmissionColor", new Color(0.70f, 0.76f, 0.68f) * level);
        }

        private void BuildCellDustMotes(Transform parent)
        {
            var dustGo = new GameObject("CellA_DustMotes");
            dustGo.transform.SetParent(parent, false);
            dustGo.transform.position = new Vector3(8.2f, Y0 + 1.85f, 1.2f);

            var ps = dustGo.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(6.5f, 11.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.06f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.014f, 0.032f);
            main.startColor = new Color(OffCream.r, OffCream.g, OffCream.b, 0.11f);
            main.maxParticles = 42;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.003f;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 4.5f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(3.6f, 2.3f, 3.4f);

            var colOverLife = ps.colorOverLifetime;
            colOverLife.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(OffCream, 0f), new GradientColorKey(OffCream, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
            colOverLife.color = new ParticleSystem.MinMaxGradient(grad);

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.045f;
            noise.frequency = 0.25f;

            var dustTex = BuildSoftDotTexture(32);
            _ownedTextures.Add(dustTex);
            var pShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var dustMat = MakeMat(pShader, "CellA_DustMoteMat", new Color(OffCream.r, OffCream.g, OffCream.b, 0.12f), 0f, 0f);
            dustMat.SetTexture("_BaseMap", dustTex);
            dustMat.SetFloat("_Surface", 1f);
            dustMat.SetFloat("_Blend", 0f);
            dustMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            dustMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            dustMat.SetFloat("_ZWrite", 0f);
            dustMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            dustMat.SetOverrideTag("RenderType", "Transparent");
            dustMat.renderQueue = (int)RenderQueue.Transparent;

            var renderer = dustGo.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = dustMat;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private static Texture2D BuildScorchRingTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "IncineratorSootRing",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            float c = (size - 1) * 0.5f;
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r >= 1f)
                    {
                        pixels[y * size + x] = new Color32(18, 17, 15, 0);
                        continue;
                    }

                    // Subtle deterministic ash mottling around the incinerator grate edge (r ~ 0.45..0.95)
                    float angle = Mathf.Atan2(dy, dx);
                    float lobe = 0.08f * Mathf.Sin(angle * 5f + 0.7f) + 0.05f * Mathf.Cos(angle * 9f - 1.2f)
                        + 0.04f * Mathf.Sin((x * 0.11f) + (y * 0.09f));
                    float rr = Mathf.Clamp01(r + lobe);

                    // Peak charcoal density just outside the grate rim (~0.52), fading softly to 0 at outer rim (~0.98)
                    float outerFade = 1f - Mathf.SmoothStep(0.50f, 0.96f, rr);
                    float innerCore = Mathf.SmoothStep(0.32f, 0.54f, rr) * 0.45f + 0.55f;
                    float alpha = Mathf.Clamp01(outerFade * innerCore * 0.76f);

                    // Dry matte charcoal/ash tint (zero red/blood)
                    byte v = (byte)Mathf.RoundToInt(Mathf.Lerp(17f, 34f, rr));
                    pixels[y * size + x] = new Color32(v, (byte)(v - 1), (byte)(v - 3), (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildSoftDotTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "SoftDustMote",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float c = (size - 1) * 0.5f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - Mathf.SmoothStep(0.15f, 1f, r));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        // ------------------------------------------------------------ Helpers
        private Material MakeMat(Shader shader, string name, Color color, float metallic, float smoothness)
        {
            var m = new Material(shader) { name = name };
            m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            _ownedMats.Add(m);
            return m;
        }

        private static GameObject Part(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
        {
            var g = GameObject.CreatePrimitive(type);
            g.name = name;
            var col = g.GetComponent<Collider>();
            if (col != null) DestroyImmediate(col);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localRotation = Quaternion.Euler(localEuler);
            g.transform.localScale = localScale;
            var r = g.GetComponent<MeshRenderer>();
            if (r != null && mat != null)
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            return g;
        }
    }
}
