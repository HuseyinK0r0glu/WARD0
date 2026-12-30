using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Diegetic Chamber Containment Security System mounted on the booth-side frame of the Cell A observation glass.
    /// Explains visually and audibly why infected subjects are held safely behind the observation pane during triage,
    /// and why flipping <c>CLEAR</c> immediately shuts down containment and allows an infected subject to breach:
    /// <list type="bullet">
    ///   <item><b>Armed / Standby (Default):</b> Beacon + flanking containment emitter bars glow steady <b>GREEN</b> (<c>CONTAINMENT: ACTIVE</c>).</item>
    ///   <item><b>Disarmed (On CLEAR):</b> Beacon immediately switches to pulsing <b>RED</b> (<c>CONTAINMENT: OFF // UNLOCKED</c>), green emitter bars power down, and mag-lock power-down SFX plays.</item>
    ///   <item><b>Incinerating (On INCINERATE):</b> Containment stays locked (<c>CONTAINMENT: LOCKED // PURGE</c>) with heavy amber-red lock pulse.</item>
    /// </list>
    /// Zero colliders and <see cref="LightShadows.None"/> so <see cref="GlassShatterBurst"/> and URP shadow atlas remain untouched.
    /// </summary>
    [DisallowMultipleComponent]
    public class ChamberSecurityIndicator : MonoBehaviour
    {
        public static ChamberSecurityIndicator Instance { get; private set; }

        // Default upper-checkpoint window coordinates matching MapBuilder (ObservationGlass at (4.20, 31.78, 0.40), 4.10m x 1.65m).
        private const float DefaultBoothWallX = 3.888f;
        private const float DefaultWindowCenterY = 31.78f;
        private const float DefaultWindowCenterZ = 0.40f;
        private const float DefaultWindowHalfW = 2.05f;
        private const float DefaultWindowHalfH = 0.825f;

        private static readonly Color CastIronCol   = new Color(0.10f, 0.105f, 0.11f);
        private static readonly Color WornSteelCol  = new Color(0.23f, 0.24f, 0.235f);
        private static readonly Color BrassCol      = new Color(0.49f, 0.36f, 0.155f);
        private static readonly Color PanelFaceCol  = new Color(0.045f, 0.052f, 0.048f, 0.98f);

        private static readonly Color ActiveGreenBase = new Color(0.12f, 0.56f, 0.26f);
        private static readonly Color ActiveGreenEmit = new Color(0.20f, 1.45f, 0.52f);
        private static readonly Color ActiveGreenText = new Color(0.44f, 0.96f, 0.62f);

        private static readonly Color DisarmedRedBase = new Color(0.68f, 0.12f, 0.10f);
        private static readonly Color DisarmedRedEmit = new Color(2.15f, 0.22f, 0.14f);
        private static readonly Color DisarmedRedText = new Color(0.98f, 0.34f, 0.28f);

        private static readonly Color PurgeAmberBase  = new Color(0.72f, 0.38f, 0.10f);
        private static readonly Color PurgeAmberEmit  = new Color(1.85f, 0.82f, 0.18f);
        private static readonly Color PurgeAmberText  = new Color(0.96f, 0.72f, 0.30f);

        private static readonly Color EmitterOffBase  = new Color(0.07f, 0.075f, 0.075f);

        private readonly List<Material> _ownedMats = new List<Material>();
        private GameObject _assemblyRoot;
        private Material _beaconMat;
        private Material _emitterMat;
        private Light _beaconLight;
        private Light _deskSideEmitterLight;
        private Text _statusLabel;
        private Text _subStatusLabel;
        private Image _statusStripBorder;

        private ShiftManager _subscribedShift;
        private ContainmentInterlockState _state = ContainmentInterlockState.Armed;
        private bool _hasReceivedInitialState;
        private Vector3 _housingWorldPos;

        public ContainmentInterlockState CurrentVisualState => _state;

        /// <summary>Spawns and binds the diegetic Chamber Security Indicator onto the Cell A observation frame.</summary>
        public static ChamberSecurityIndicator EnsureOnChamber(Transform cellGlass, ShiftManager shiftManager)
        {
            if (Instance != null)
            {
                Instance.Bind(shiftManager);
                return Instance;
            }
            var existing = FindFirstObjectByType<ChamberSecurityIndicator>();
            if (existing != null)
            {
                Instance = existing;
                existing.Bind(shiftManager);
                return existing;
            }

            var go = new GameObject("ChamberSecuritySystem");
            var ind = go.AddComponent<ChamberSecurityIndicator>();
            Instance = ind;
            ind.BuildGeometry(cellGlass);
            ind.Bind(shiftManager);
            return ind;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            if (_assemblyRoot == null)
            {
                var sm = ShiftManager.Instance != null ? ShiftManager.Instance : FindFirstObjectByType<ShiftManager>();
                Transform glass = null;
                var glassGo = GameObject.Find("ObservationGlass");
                if (glassGo != null) glass = glassGo.transform;
                BuildGeometry(glass);
                Bind(sm);
            }
        }

        private void OnDestroy()
        {
            Unbind();
            if (_assemblyRoot != null) Destroy(_assemblyRoot);
            for (int i = 0; i < _ownedMats.Count; i++)
                if (_ownedMats[i] != null) Destroy(_ownedMats[i]);
            _ownedMats.Clear();
            if (Instance == this) Instance = null;
        }

        public void Bind(ShiftManager sm)
        {
            if (sm == null) sm = ShiftManager.Instance != null ? ShiftManager.Instance : FindFirstObjectByType<ShiftManager>();
            if (sm == null || _subscribedShift == sm) return;
            Unbind();
            _subscribedShift = sm;
            _subscribedShift.OnInterlockStateChanged += HandleInterlockStateChanged;
            _state = _subscribedShift.InterlockState;
            _hasReceivedInitialState = true;
            ApplyVisualState(Time.time);
        }

        private void Unbind()
        {
            if (_subscribedShift != null)
            {
                _subscribedShift.OnInterlockStateChanged -= HandleInterlockStateChanged;
                _subscribedShift = null;
            }
        }

        private void HandleInterlockStateChanged(ContainmentInterlockState next)
        {
            var prev = _state;
            _state = next;

            if (_hasReceivedInitialState)
            {
                if (next == ContainmentInterlockState.Disarmed && prev != ContainmentInterlockState.Disarmed)
                {
                    // CLEAR clicked -> containment shuts off with heavy electromagnetic relay clunk + coil power-down drop.
                    ProceduralAudio.PlayAt(ProceduralAudio.InterlockDisarm(), _housingWorldPos, 0.82f, 20f, 1.0f);
                }
                else if (next == ContainmentInterlockState.Armed && prev == ContainmentInterlockState.Disarmed)
                {
                    // Next miner enters after a CLEAR -> crisp mag-lock re-arm click + suppressor charge hum.
                    ProceduralAudio.PlayAt(ProceduralAudio.InterlockArm(), _housingWorldPos, 0.56f, 18f, 1.0f);
                }
                else if (next == ContainmentInterlockState.Armed && prev == ContainmentInterlockState.Standby)
                {
                    // Miner enters cell from Standby -> subtle mag-lock seal confirmation click.
                    ProceduralAudio.PlayAt(ProceduralAudio.InterlockArm(), _housingWorldPos, 0.42f, 18f, 1.04f);
                }
            }

            _hasReceivedInitialState = true;
            ApplyVisualState(Time.time);
        }

        private void Update()
        {
            if (_subscribedShift == null && ShiftManager.Instance != null)
                Bind(ShiftManager.Instance);
            ApplyVisualState(Time.time);
        }

        // ------------------------------------------------------------ Procedural Industrial Assembly
        private void BuildGeometry(Transform cellGlass)
        {
            if (_assemblyRoot != null) return;

            float wallX = DefaultBoothWallX;
            float centerY = DefaultWindowCenterY;
            float centerZ = DefaultWindowCenterZ;
            float halfW = DefaultWindowHalfW;
            float halfH = DefaultWindowHalfH;

            if (cellGlass != null)
            {
                Vector3 gp = cellGlass.position;
                Vector3 ls = cellGlass.lossyScale;
                wallX = gp.x - 0.312f; // flush on booth-facing side of the x = 3.90..4.50 steel window frame
                centerY = gp.y;
                centerZ = gp.z;
                if (ls.x > 1.0f) halfW = ls.x * 0.5f;
                if (ls.y > 0.5f) halfH = ls.y * 0.5f;
            }

            _assemblyRoot = new GameObject("ChamberSecurityAssembly");
            _assemblyRoot.transform.SetParent(transform, false);
            // Local frame at window centre facing into booth (-X): local +X = North (+Z world), local +Y = Up, local -Z = Into Booth (-X world).
            _assemblyRoot.transform.position = new Vector3(wallX, centerY, centerZ);
            _assemblyRoot.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material matIron  = MakeMat(lit, "Sec_CastIron", CastIronCol, 0.74f, 0.28f);
            Material matSteel = MakeMat(lit, "Sec_WornSteel", WornSteelCol, 0.82f, 0.36f);
            Material matBrass = MakeMat(lit, "Sec_Brass", BrassCol, 0.86f, 0.42f);

            _beaconMat = MakeMat(lit, "Sec_BeaconLens", ActiveGreenBase, 0.08f, 0.78f);
            _beaconMat.EnableKeyword("_EMISSION");
            _beaconMat.SetColor("_EmissionColor", ActiveGreenEmit);

            _emitterMat = MakeMat(lit, "Sec_EmitterBar", ActiveGreenBase, 0.12f, 0.68f);
            _emitterMat.EnableKeyword("_EMISSION");
            _emitterMat.SetColor("_EmissionColor", ActiveGreenEmit * 0.65f);

            // 1. Upper Mag-Lock / Security Suppressor Housing above top lintel (unmistakably visible from desk, clear of glass)
            float housingY = halfH + 0.125f; // y ~= 32.73 (above lintel 32.66, below "CELL A // CONTAINMENT" at 33.00)
            // Shift slightly toward the desk (+Z world = -X local in Euler(0,90,0)! Wait: Euler(0,90,0) maps local +X -> world -Z, local -X -> world +Z, local +Z -> world +X, local -Z -> world -X!)
            // Verify: Quaternion.Euler(0, 90, 0) * (0, 0, -1) = (-1, 0, 0) (into booth -X!).
            // Quaternion.Euler(0, 90, 0) * (-1, 0, 0) = (0, 0, +1) (North +Z, toward desk at z = 1.7!).
            float housingLocalX = -0.32f; // world z = 0.40 + 0.32 = 0.72 (biased subtly toward desk sightline while staying centered under wall header)
            var housing = new GameObject("SuppressorHousing").transform;
            housing.SetParent(_assemblyRoot.transform, false);
            housing.localPosition = new Vector3(housingLocalX, housingY, 0f);
            _housingWorldPos = housing.position;

            // Armored cast-iron body + top/bottom steel mounting rails + corner bolts
            Part(PrimitiveType.Cube, "MainChassis", housing, Vector3.zero, Vector3.zero, new Vector3(0.92f, 0.17f, 0.13f), matIron);
            Part(PrimitiveType.Cube, "FrontBezelFrame", housing, new Vector3(0f, 0f, -0.064f), Vector3.zero, new Vector3(0.88f, 0.145f, 0.012f), matSteel);
            Part(PrimitiveType.Cube, "MountFlangeL", housing, new Vector3(-0.49f, 0f, 0.02f), Vector3.zero, new Vector3(0.06f, 0.13f, 0.07f), matSteel);
            Part(PrimitiveType.Cube, "MountFlangeR", housing, new Vector3( 0.49f, 0f, 0.02f), Vector3.zero, new Vector3(0.06f, 0.13f, 0.07f), matSteel);
            foreach (float bx in new[] { -0.49f, 0.49f })
                foreach (float by in new[] { -0.042f, 0.042f })
                    Part(PrimitiveType.Cylinder, "FlangeBolt", housing, new Vector3(bx, by, -0.018f), new Vector3(90f, 0f, 0f), new Vector3(0.016f, 0.008f, 0.016f), matBrass);

            // Prominent Status Beacon Lamp on the desk-near side (-X local = North/+Z world) of the housing
            Vector3 beaconOffset = new Vector3(-0.31f, 0f, -0.072f);
            Part(PrimitiveType.Cylinder, "BeaconCollar", housing, beaconOffset, new Vector3(90f, 0f, 0f), new Vector3(0.118f, 0.016f, 0.118f), matBrass);
            Part(PrimitiveType.Cube, "BeaconHood", housing, beaconOffset + new Vector3(0f, 0.056f, -0.022f), new Vector3(12f, 0f, 0f), new Vector3(0.126f, 0.010f, 0.062f), matIron);
            Part(PrimitiveType.Sphere, "BeaconLens", housing, beaconOffset + new Vector3(0f, 0f, -0.014f), Vector3.zero, new Vector3(0.088f, 0.088f, 0.054f), _beaconMat);
            // Protective steel cross-guard bars over the beacon dome
            Part(PrimitiveType.Cube, "BeaconGuardH", housing, beaconOffset + new Vector3(0f, 0f, -0.042f), Vector3.zero, new Vector3(0.104f, 0.007f, 0.007f), matSteel);
            Part(PrimitiveType.Cube, "BeaconGuardV", housing, beaconOffset + new Vector3(0f, 0f, -0.042f), Vector3.zero, new Vector3(0.007f, 0.104f, 0.007f), matSteel);

            // Real-time shadowless beacon spill light casting unmistakable green/red glow onto the upper window frame
            var lightGo = new GameObject("SecurityBeaconLight");
            lightGo.transform.SetParent(housing, false);
            lightGo.transform.localPosition = beaconOffset + new Vector3(0f, -0.03f, -0.16f);
            _beaconLight = lightGo.AddComponent<Light>();
            _beaconLight.type = LightType.Point;
            _beaconLight.shadows = LightShadows.None;
            _beaconLight.range = 2.85f;
            _beaconLight.intensity = 1.15f;
            _beaconLight.color = ActiveGreenText;

            // Diegetic World-Space Status Strip ("CONTAINMENT: ACTIVE" / "CONTAINMENT: OFF")
            BuildWorldStatusStrip(housing, new Vector3(0.12f, 0f, -0.072f));

            // 2. Two Flanking Emissive Containment Emitter Bars + Mag-Coil Nodes framing the observation window
            float jambOffset = halfW - 0.035f; // world z ~= +2.415 (desk-side) and -1.615 (airlock-side)
            float barHeight = Mathf.Max(1.10f, halfH * 2f - 0.24f);
            BuildFlankingEmitterBar("EmitterBar_DeskSide",    -jambOffset, barHeight, matIron, matSteel, matBrass, true);
            BuildFlankingEmitterBar("EmitterBar_AirlockSide",  jambOffset, barHeight, matIron, matSteel, matBrass, false);

            // Thin horizontal upper containment emitter strip running under the lintel lip (clear of glass pane)
            float lintelBarY = halfH + 0.012f;
            Part(PrimitiveType.Cube, "UpperLintelRail", _assemblyRoot.transform, new Vector3(0f, lintelBarY, -0.018f), Vector3.zero, new Vector3(jambOffset * 2f, 0.026f, 0.026f), matIron);
            Part(PrimitiveType.Cube, "UpperLintelEmitter", _assemblyRoot.transform, new Vector3(0f, lintelBarY, -0.032f), Vector3.zero, new Vector3(jambOffset * 1.92f, 0.011f, 0.008f), _emitterMat);
        }

        private void BuildFlankingEmitterBar(string name, float localX, float barHeight, Material matIron, Material matSteel, Material matBrass, bool addSubtleSpillLight)
        {
            var barRoot = new GameObject(name).transform;
            barRoot.SetParent(_assemblyRoot.transform, false);
            barRoot.localPosition = new Vector3(localX, 0f, -0.018f);

            // Armored vertical channel + glowing inner emitter strip + top/bottom magnetic field coils
            Part(PrimitiveType.Cube, "ChannelHousing", barRoot, Vector3.zero, Vector3.zero, new Vector3(0.058f, barHeight + 0.10f, 0.042f), matIron);
            Part(PrimitiveType.Cube, "EmitterCore", barRoot, new Vector3(0f, 0f, -0.022f), Vector3.zero, new Vector3(0.018f, barHeight - 0.04f, 0.010f), _emitterMat);

            foreach (float sy in new[] { -1f, 1f })
            {
                float cy = sy * (barHeight * 0.5f + 0.02f);
                Part(PrimitiveType.Cube, "CoilCap", barRoot, new Vector3(0f, cy, -0.006f), Vector3.zero, new Vector3(0.074f, 0.068f, 0.056f), matSteel);
                Part(PrimitiveType.Cylinder, "CoilNode", barRoot, new Vector3(0f, cy, -0.036f), new Vector3(90f, 0f, 0f), new Vector3(0.032f, 0.008f, 0.032f), _emitterMat);
                Part(PrimitiveType.Cylinder, "CoilRing", barRoot, new Vector3(0f, cy, -0.032f), new Vector3(90f, 0f, 0f), new Vector3(0.044f, 0.006f, 0.044f), matBrass);
            }

            // Three horizontal clamp brackets across the emitter strip so it reads as heavy 1970s containment hardware
            for (int i = -1; i <= 1; i++)
                Part(PrimitiveType.Cube, "EmitterClamp_" + i, barRoot, new Vector3(0f, i * (barHeight * 0.30f), -0.024f), Vector3.zero, new Vector3(0.062f, 0.018f, 0.012f), matSteel);

            if (addSubtleSpillLight)
            {
                var lg = new GameObject("DeskSideEmitterSpill");
                lg.transform.SetParent(barRoot, false);
                lg.transform.localPosition = new Vector3(0.06f, 0.10f, -0.14f);
                _deskSideEmitterLight = lg.AddComponent<Light>();
                _deskSideEmitterLight.type = LightType.Point;
                _deskSideEmitterLight.shadows = LightShadows.None;
                _deskSideEmitterLight.range = 1.65f;
                _deskSideEmitterLight.intensity = 0.45f;
                _deskSideEmitterLight.color = ActiveGreenText;
            }
        }

        private void BuildWorldStatusStrip(Transform housing, Vector3 localOffset)
        {
            var canvasGo = new GameObject("StatusStripCanvas");
            canvasGo.transform.SetParent(housing, false);
            canvasGo.transform.localPosition = localOffset;
            // Face -Z local (into booth -X): rotate 180 around Y so UI front (+Z -> -Z of canvas) faces viewer cleanly without mirroring!
            // Verify: Unity WorldSpace Canvas text is readable when camera looks along Canvas +Z!
            // Since viewer in booth looks toward +X world (which is +Z local of housing!), Canvas localRotation = Quaternion.identity makes viewer look straight along Canvas +Z!
            canvasGo.transform.localRotation = Quaternion.identity;
            canvasGo.transform.localScale = new Vector3(0.001f, 0.001f, 0.001f);

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 2;
            var rt = canvas.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(600f, 118f);

            Font font = Resources.Load<Font>(HudOverlay.HudFontResource);
#if UNITY_EDITOR
            if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(HudOverlay.HudFontPath);
#endif
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Outer hairline border
            var borderGo = new GameObject("Border");
            borderGo.transform.SetParent(canvasGo.transform, false);
            _statusStripBorder = borderGo.AddComponent<Image>();
            _statusStripBorder.color = new Color(ActiveGreenText.r, ActiveGreenText.g, ActiveGreenText.b, 0.42f);
            _statusStripBorder.raycastTarget = false;
            var borderRt = _statusStripBorder.rectTransform;
            borderRt.anchorMin = Vector2.zero;
            borderRt.anchorMax = Vector2.one;
            borderRt.offsetMin = Vector2.zero;
            borderRt.offsetMax = Vector2.zero;

            // Recessed dark screen plate
            var bgGo = new GameObject("Plate");
            bgGo.transform.SetParent(canvasGo.transform, false);
            var bg = bgGo.AddComponent<Image>();
            bg.color = PanelFaceCol;
            bg.raycastTarget = false;
            var bgRt = bg.rectTransform;
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = new Vector2(3f, 3f);
            bgRt.offsetMax = new Vector2(-3f, -3f);

            // Primary readout ("CONTAINMENT: ACTIVE" / "CONTAINMENT: OFF")
            var mainGo = new GameObject("StatusMain");
            mainGo.transform.SetParent(bgGo.transform, false);
            _statusLabel = mainGo.AddComponent<Text>();
            _statusLabel.font = font;
            _statusLabel.fontSize = 38;
            _statusLabel.fontStyle = FontStyle.Bold;
            _statusLabel.alignment = TextAnchor.MiddleCenter;
            _statusLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            _statusLabel.verticalOverflow = VerticalWrapMode.Overflow;
            _statusLabel.raycastTarget = false;
            _statusLabel.text = "CONTAINMENT: ACTIVE";
            _statusLabel.color = ActiveGreenText;
            var mainRt = _statusLabel.rectTransform;
            mainRt.anchorMin = new Vector2(0f, 0.34f);
            mainRt.anchorMax = new Vector2(1f, 0.96f);
            mainRt.offsetMin = new Vector2(10f, 0f);
            mainRt.offsetMax = new Vector2(-10f, 0f);

            // Secondary sub-caption ("SUPPRESSOR FIELD ENGAGED" / "CHAMBER SEAL RELEASED")
            var subGo = new GameObject("StatusSub");
            subGo.transform.SetParent(bgGo.transform, false);
            _subStatusLabel = subGo.AddComponent<Text>();
            _subStatusLabel.font = font;
            _subStatusLabel.fontSize = 20;
            _subStatusLabel.fontStyle = FontStyle.Bold;
            _subStatusLabel.alignment = TextAnchor.MiddleCenter;
            _subStatusLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            _subStatusLabel.verticalOverflow = VerticalWrapMode.Overflow;
            _subStatusLabel.raycastTarget = false;
            _subStatusLabel.text = "MAG-SEAL LOCKED  //  BOOTH PROTECTED";
            _subStatusLabel.color = new Color(ActiveGreenText.r, ActiveGreenText.g, ActiveGreenText.b, 0.72f);
            var subRt = _subStatusLabel.rectTransform;
            subRt.anchorMin = new Vector2(0f, 0.04f);
            subRt.anchorMax = new Vector2(1f, 0.38f);
            subRt.offsetMin = new Vector2(10f, 0f);
            subRt.offsetMax = new Vector2(-10f, 0f);
        }

        // ------------------------------------------------------------ Live State Visuals
        private void ApplyVisualState(float t)
        {
            if (_beaconMat == null || _emitterMat == null) return;

            switch (_state)
            {
                case ContainmentInterlockState.Disarmed:
                {
                    // CLEAR verdict pulled -> Beacon pulses alert RED, status strip reads CONTAINMENT: OFF, green emitter bars power OFF!
                    float pulse = 0.62f + 0.38f * (0.5f + 0.5f * Mathf.Sin(t * 9.5f));
                    _beaconMat.SetColor("_BaseColor", DisarmedRedBase);
                    _beaconMat.SetColor("_EmissionColor", DisarmedRedEmit * pulse);

                    _emitterMat.SetColor("_BaseColor", EmitterOffBase);
                    _emitterMat.SetColor("_EmissionColor", Color.black);

                    if (_beaconLight != null)
                    {
                        _beaconLight.enabled = true;
                        _beaconLight.color = DisarmedRedText;
                        _beaconLight.intensity = 1.45f * pulse;
                    }
                    if (_deskSideEmitterLight != null)
                    {
                        _deskSideEmitterLight.enabled = false;
                        _deskSideEmitterLight.intensity = 0f;
                    }
                    if (_statusLabel != null)
                    {
                        _statusLabel.text = "CONTAINMENT: OFF";
                        _statusLabel.color = Color.Lerp(DisarmedRedText * 0.75f, DisarmedRedText, pulse);
                    }
                    if (_subStatusLabel != null)
                    {
                        _subStatusLabel.text = "MAG-SEAL UNLOCKED  //  SUBJECT RELEASE";
                        _subStatusLabel.color = new Color(DisarmedRedText.r, DisarmedRedText.g, DisarmedRedText.b, 0.80f);
                    }
                    if (_statusStripBorder != null)
                        _statusStripBorder.color = new Color(DisarmedRedText.r, DisarmedRedText.g, DisarmedRedText.b, 0.55f * pulse);
                    break;
                }

                case ContainmentInterlockState.Incinerating:
                {
                    // INCINERATE verdict -> Security stays LOCKED! Heavy purge warning pulse on beacon while emitters stay energized.
                    float pulse = 0.55f + 0.45f * (0.5f + 0.5f * Mathf.Sin(t * 11.0f));
                    _beaconMat.SetColor("_BaseColor", PurgeAmberBase);
                    _beaconMat.SetColor("_EmissionColor", PurgeAmberEmit * pulse);

                    _emitterMat.SetColor("_BaseColor", ActiveGreenBase);
                    _emitterMat.SetColor("_EmissionColor", ActiveGreenEmit * 0.75f);

                    if (_beaconLight != null)
                    {
                        _beaconLight.enabled = true;
                        _beaconLight.color = PurgeAmberText;
                        _beaconLight.intensity = 1.25f * pulse;
                    }
                    if (_deskSideEmitterLight != null)
                    {
                        _deskSideEmitterLight.enabled = true;
                        _deskSideEmitterLight.color = ActiveGreenText;
                        _deskSideEmitterLight.intensity = 0.42f;
                    }
                    if (_statusLabel != null)
                    {
                        _statusLabel.text = "CONTAINMENT: LOCKED";
                        _statusLabel.color = PurgeAmberText;
                    }
                    if (_subStatusLabel != null)
                    {
                        _subStatusLabel.text = "THERMAL PURGE ACTIVE  //  SEAL ENGAGED";
                        _subStatusLabel.color = new Color(PurgeAmberText.r, PurgeAmberText.g, PurgeAmberText.b, 0.80f);
                    }
                    if (_statusStripBorder != null)
                        _statusStripBorder.color = new Color(PurgeAmberText.r, PurgeAmberText.g, PurgeAmberText.b, 0.50f);
                    break;
                }

                default: // Armed & Standby (steady GREEN containment active)
                {
                    float hum = 0.94f + 0.06f * Mathf.Sin(t * 2.4f);
                    _beaconMat.SetColor("_BaseColor", ActiveGreenBase);
                    _beaconMat.SetColor("_EmissionColor", ActiveGreenEmit * hum);

                    _emitterMat.SetColor("_BaseColor", ActiveGreenBase);
                    _emitterMat.SetColor("_EmissionColor", ActiveGreenEmit * (0.68f * hum));

                    if (_beaconLight != null)
                    {
                        _beaconLight.enabled = true;
                        _beaconLight.color = ActiveGreenText;
                        _beaconLight.intensity = 1.10f * hum;
                    }
                    if (_deskSideEmitterLight != null)
                    {
                        _deskSideEmitterLight.enabled = true;
                        _deskSideEmitterLight.color = ActiveGreenText;
                        _deskSideEmitterLight.intensity = 0.42f * hum;
                    }
                    if (_statusLabel != null)
                    {
                        _statusLabel.text = "CONTAINMENT: ACTIVE";
                        _statusLabel.color = ActiveGreenText;
                    }
                    if (_subStatusLabel != null)
                    {
                        _subStatusLabel.text = _state == ContainmentInterlockState.Armed
                            ? "MAG-SEAL LOCKED  //  SUBJECT CONTAINED"
                            : "MAG-SEAL ARMED  //  BOOTH PROTECTED";
                        _subStatusLabel.color = new Color(ActiveGreenText.r, ActiveGreenText.g, ActiveGreenText.b, 0.72f);
                    }
                    if (_statusStripBorder != null)
                        _statusStripBorder.color = new Color(ActiveGreenText.r, ActiveGreenText.g, ActiveGreenText.b, 0.40f);
                    break;
                }
            }
        }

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
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localRotation = Quaternion.Euler(localEuler);
            g.transform.localScale = localScale;
            var r = g.GetComponent<MeshRenderer>();
            if (r != null)
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            return g;
        }
    }
}
