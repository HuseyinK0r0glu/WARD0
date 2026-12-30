using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Handheld Thermal Scanner wired onto the side-table <c>BioScanner</c> model (vintage 1970s–80s
    /// industrial IR pyrometer / medical thermograph). Adapts to <c>Tool_Screen</c> with a recessed
    /// bakelite bezel and crisp CRT readout, mounts a physical tarnished-brass analog dial gauge
    /// (<c>0°C–42°C</c>) with a live spring-damped rotating needle, heavy rubber-rimmed brass IR
    /// objective lens, side ventilation slots, coiled grip cable stub, and an animated trigger switch
    /// with subtle lock-on vibration.
    /// </summary>
    public class ThermalScannerTool : HandheldToolBase
    {
        [Header("Thermal Scan Settings")]
        [SerializeField] private float maxScanRange = 5.5f;
        [SerializeField] private float scanSphereRadius = 0.14f;
        [SerializeField] private float lockOnSeconds = 0.60f;
        [SerializeField] private float ambientTemperatureCelsius = 14.2f;

        [Header("Aim Pose (While Holding LMB)")]
        [SerializeField] private Vector3 scanAimPositionOffset = new Vector3(-0.055f, 0.045f, -0.042f);
        [SerializeField] private Vector3 scanAimEulerOffset = new Vector3(-3f, 6f, -1f);
        [SerializeField] private float aimBlendSpeed = 9f;

        /// <summary>Audio/telemetry hook raised when the player begins holding LMB to scan.</summary>
        public static event Action<ThermalScannerTool> OnThermalScanStart;
        /// <summary>Audio/telemetry hook raised once the ~0.6s lock-on finishes on a miner.</summary>
        public static event Action<MinerSubject, float, ThermalState> OnThermalReadingLocked;

        private static readonly Color CrtGreen = new Color(0.42f, 0.78f, 0.50f);
        private static readonly Color CrtScreenIdle = new Color(0.06f, 0.13f, 0.08f);
        private static readonly Color CrtScreenNominal = new Color(0.10f, 0.22f, 0.13f);
        private static readonly Color CrtScreenHypo = new Color(0.13f, 0.20f, 0.27f);
        private static readonly Color CrtScreenZero = new Color(0.28f, 0.10f, 0.06f);
        private static readonly Color Amber = new Color(0.847f, 0.608f, 0.235f); // #D89B3C
        private static readonly Color Rust = new Color(0.76f, 0.25f, 0.19f);
        private static readonly Color ColdSlate = new Color(0.52f, 0.70f, 0.79f);
        private static readonly Color Cream = new Color(0.867f, 0.839f, 0.773f); // #DDD6C5

        private readonly List<Material> _ownedMaterials = new List<Material>();
        private Texture2D _dialFaceTexture;

        private Renderer _screenRenderer;
        private Material _screenMat;
        private TextMeshPro _screenHeaderTmp;
        private TextMeshPro _screenTempTmp;
        private TextMeshPro _screenStatusTmp;

        // Animated vintage hardware sub-parts (either Poly Haven CC0 retro_multimeter or fallback)
        private Transform _dialNeedlePivot;
        private Quaternion _dialNeedleBaseRot = Quaternion.identity;
        private bool _usingThirdPartyMultimeter;
        private Transform _triggerPivot;
        private Vector3 _triggerRestPos;
        private float _needleTemp;
        private float _needleVel;
        private float _triggerDepress;

        private bool _isScanning;
        private bool _quotaBlockedThisHold;
        private float _aimBlend;
        private float _lockTimer;
        private bool _locked;
        private MinerSubject _trackedMiner;
        private MinerDiagnosticProfile _trackedProfile;
        private float _displayedTemp;
        private ThermalState _displayedState;
        private bool _hasMinerTarget;
        private AudioSource _humSource;

        private GUIStyle _tempStyle, _subStyle;
        private static readonly GUIContent Gc = new GUIContent();

        public override string HeldControlHint => GameText.ToolHintThermal;
        public bool IsScanning => _isScanning;
        public bool IsReadingLocked => _isScanning && _locked && _hasMinerTarget;
        public bool UsingThirdPartyMultimeter => _usingThirdPartyMultimeter;

        protected override void Awake()
        {
            base.Awake();
            _displayedTemp = ambientTemperatureCelsius;
            _needleTemp = ambientTemperatureCelsius;
            EnsureHumSource();
            if (!TryAttachThirdPartyMultimeter())
            {
                BuildVintageHardwareUpgrades();
                SetupDiegeticScreen();
            }
            UpdateDiegeticDisplay(false);
            UpdateNeedleRotation();
        }

        private void EnsureHumSource()
        {
            if (_humSource != null) return;
            var g = new GameObject("ThermalScanHumAudio");
            g.transform.SetParent(transform, false);
            _humSource = g.AddComponent<AudioSource>();
            _humSource.clip = ProceduralAudio.ThermalScanHum();
            _humSource.loop = true;
            _humSource.playOnAwake = false;
            _humSource.spatialBlend = 0f;
            _humSource.volume = 0f;
        }

        private void StopScanHumImmediate()
        {
            if (_humSource != null)
            {
                _humSource.volume = 0f;
                if (_humSource.isPlaying) _humSource.Stop();
            }
        }

        private void OnDisable()
        {
            StopScanHumImmediate();
        }

        protected override void Update()
        {
            base.Update();
            if (_humSource != null && _humSource.isPlaying
                && (PauseMenuOverlay.IsPaused || Time.timeScale <= 0.0001f
                    || MainMenuOverlay.IsOpen || NarrativeDocumentOverlay.IsOpen || EndingSequenceController.IsEndingActive
                    || !IsHeld || !_isScanning))
                StopScanHumImmediate();
        }

        private void OnDestroy()
        {
            if (_screenMat != null) Destroy(_screenMat);
            if (_dialFaceTexture != null) Destroy(_dialFaceTexture);
            for (int i = 0; i < _ownedMaterials.Count; i++)
                if (_ownedMaterials[i] != null) Destroy(_ownedMaterials[i]);
            _ownedMaterials.Clear();
        }

        /// <summary>
        /// Replaces the legacy <c>BioScanner</c> mesh with the downloaded CC0 Poly Haven <c>retro_multimeter_2k.fbx</c>
        /// (with URP Lit 2K PBR textures), hides tabletop probe cables, normalizes scale to ~23 cm facing -Z toward
        /// the player, binds the real <c>retro_multimeter_needle_LOD0</c> and <c>retro_multimeter_buttons_LOD0</c>
        /// meshes for live animation, and mounts a compact diegetic temperature readout strip on the meter front.
        /// </summary>
        private bool TryAttachThirdPartyMultimeter()
        {
            GameObject prefab = Resources.Load<GameObject>("retro_multimeter_2k");
#if UNITY_EDITOR
            if (prefab == null)
                prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/retro_multimeter_2k.fbx");
#endif
            if (prefab == null) return false;

            // Hide all legacy BioScanner visual renderers cleanly (preserve root colliders & dock transform).
            foreach (var r in GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = false;

            var holder = new GameObject("ThirdPartyThermalModel").transform;
            holder.SetParent(transform, false);
            holder.localPosition = Vector3.zero;
            holder.localRotation = Quaternion.identity;
            holder.localScale = Vector3.one;

            var inst = Instantiate(prefab, holder, false);
            inst.name = "RetroMultimeter_CC0";
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one;

            // Remove any extra colliders on the visual model and hide loose tabletop probe cables.
            foreach (var c in inst.GetComponentsInChildren<Collider>(true))
                if (c != null) DestroyImmediate(c);

            Transform cables = FindChildRecursive(inst.transform, "retro_multimeter_cables_LOD0");
            if (cables != null) cables.gameObject.SetActive(false);

            // Apply URP Lit PBR materials loaded from ThirdParty/DiagnosticTools/Thermal/Resources/textures/.
            ApplyMultimeterUrpMaterials(inst);

            // Compute local bounds of the handheld meter body (excluding hidden cables) to normalize size & resting base.
            Bounds b = ComputeLocalBounds(holder, inst);
            if (b.size.y > 0.001f)
            {
                float targetHeight = 0.23f; // 23 cm realistic handheld vintage multimeter
                float scale = targetHeight / b.size.y;
                inst.transform.localScale = Vector3.one * scale;
                b = ComputeLocalBounds(holder, inst);
            }

            // Ensure front face (dial/needle) faces -Z toward the camera & player.
            Transform dialT = FindChildRecursive(inst.transform, "retro_multimeter_dial_LOD0");
            if (dialT != null)
            {
                Vector3 dialLocal = holder.InverseTransformPoint(dialT.position);
                if (dialLocal.z > b.center.z)
                {
                    inst.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    b = ComputeLocalBounds(holder, inst);
                }
            }

            // Center XZ on the tool dock and rest bottom cleanly on the table surface (localY = 0).
            inst.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
            b = ComputeLocalBounds(holder, inst);

            // Bind real analog needle & push buttons for live runtime animation.
            Transform needleT = FindChildRecursive(inst.transform, "retro_multimeter_needle_LOD0");
            if (needleT != null)
            {
                _dialNeedlePivot = needleT;
                _dialNeedleBaseRot = needleT.localRotation;
            }
            Transform buttonsT = FindChildRecursive(inst.transform, "retro_multimeter_buttons_LOD0");
            if (buttonsT != null)
            {
                _triggerPivot = buttonsT;
                _triggerRestPos = buttonsT.localPosition;
            }

            // Mount a compact low-contrast diegetic temperature strip right on the lower front face (-Z).
            var badge = new GameObject("ThermalDiegeticBadge").transform;
            badge.SetParent(holder, false);
            badge.localPosition = new Vector3(0f, b.min.y + b.size.y * 0.44f, b.min.z - 0.004f);
            badge.localRotation = Quaternion.identity;

            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _screenMat = MakeOwnedMat(lit, "Thermal_MiniReadoutBacking", CrtScreenIdle * 0.45f, 0.05f, 0.18f);
            _screenMat.EnableKeyword("_EMISSION");
            var backing = MakePart(PrimitiveType.Cube, "ReadoutPlate", badge, new Vector3(0f, 0f, 0.002f), Vector3.zero, new Vector3(0.068f, 0.032f, 0.003f), _screenMat);
            _screenRenderer = backing != null ? backing.GetComponent<MeshRenderer>() : null;

            _screenHeaderTmp = CreateScreenTmp(badge, "Header", new Vector3(0f,  0.010f, -0.001f), 0.052f, new Vector2(0.064f, 0.010f), CrtGreen);
            _screenTempTmp   = CreateScreenTmp(badge, "Temp",   new Vector3(0f,  0.000f, -0.001f), 0.105f, new Vector2(0.064f, 0.016f), Cream);
            _screenStatusTmp = CreateScreenTmp(badge, "Status", new Vector3(0f, -0.010f, -0.001f), 0.048f, new Vector2(0.064f, 0.010f), Amber);

            // Tune FPS pose specifically for the 23 cm multimeter so the analog window sits comfortably in view.
            holdLocalPosition = new Vector3(0.19f, -0.22f, 0.40f);
            holdLocalEuler = new Vector3(8f, -14f, 1f);
            holdLocalScale = Vector3.one;

            _usingThirdPartyMultimeter = true;
            return true;
        }

        private void ApplyMultimeterUrpMaterials(GameObject root)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Texture2D diff = LoadToolTex("textures/retro_multimeter_diff_2k", "Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_diff_2k.png");
            Texture2D norm = LoadToolTex("textures/retro_multimeter_nor_gl_2k", "Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_nor_gl_2k.png");
            Texture2D metS = LoadToolTex("textures/retro_multimeter_met_smooth_2k", "Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_met_smooth_2k.png");
            Texture2D ao   = LoadToolTex("textures/retro_multimeter_ao_2k", "Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_ao_2k.png");

            Material bodyMat = MakeOwnedMat(lit, "URP_RetroMultimeter", Color.white, 1.0f, 0.72f);
            if (diff != null) bodyMat.SetTexture("_BaseMap", diff);
            if (norm != null)
            {
                bodyMat.SetTexture("_BumpMap", norm);
                bodyMat.SetFloat("_BumpScale", 0.85f);
                bodyMat.EnableKeyword("_NORMALMAP");
            }
            if (metS != null)
            {
                bodyMat.SetTexture("_MetallicGlossMap", metS);
                bodyMat.EnableKeyword("_METALLICSPECGLOSSMAP");
            }
            else
            {
                bodyMat.SetFloat("_Metallic", 0.25f);
                bodyMat.SetFloat("_Smoothness", 0.34f);
            }
            if (ao != null)
            {
                bodyMat.SetTexture("_OcclusionMap", ao);
                bodyMat.SetFloat("_OcclusionStrength", 0.85f);
            }

            Material glassMat = MakeOwnedMat(lit, "URP_RetroMultimeterGlass", new Color(0.76f, 0.80f, 0.76f, 0.16f), 0.05f, 0.82f);
            glassMat.SetFloat("_Surface", 1f);
            glassMat.SetFloat("_Blend", 0f);
            glassMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            glassMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            glassMat.SetFloat("_ZWrite", 0f);
            glassMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            glassMat.SetOverrideTag("RenderType", "Transparent");
            glassMat.renderQueue = (int)RenderQueue.Transparent;

            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                r.shadowCastingMode = ShadowCastingMode.Off;
                var shared = r.sharedMaterials;
                var next = new Material[shared.Length];
                for (int i = 0; i < shared.Length; i++)
                {
                    string mn = shared[i] != null ? shared[i].name : "";
                    next[i] = mn.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0 ? glassMat : bodyMat;
                }
                r.sharedMaterials = next;
            }
        }

        private static Texture2D LoadToolTex(string resKey, string editorAssetPath)
        {
            var tex = Resources.Load<Texture2D>(resKey);
#if UNITY_EDITOR
            if (tex == null) tex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(editorAssetPath);
#endif
            return tex;
        }

        private static Bounds ComputeLocalBounds(Transform space, GameObject target)
        {
            var renderers = target.GetComponentsInChildren<Renderer>(false);
            Bounds b = new Bounds(Vector3.zero, Vector3.zero);
            bool hasAny = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                var wb = r.bounds;
                Vector3 c = wb.center, e = wb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 lp = space.InverseTransformPoint(c + new Vector3(sx * e.x, sy * e.y, sz * e.z));
                            if (!hasAny) { b = new Bounds(lp, Vector3.zero); hasAny = true; }
                            else b.Encapsulate(lp);
                        }
            }
            return b;
        }

        /// <summary>
        /// Fallback vintage upgrade when the CC0 FBX is absent: transforms the baked <c>BioScanner</c> prop.
        /// </summary>
        private void BuildVintageHardwareUpgrades()
        {
            if (transform.Find("VintageThermalUpgrades") != null) return;

            // 1. Ground existing BioScanner materials (instanced locally) to worn olive-bakelite & dark cast-iron.
            ApplyVintageMaterialPatina();

            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material matBakelite = MakeOwnedMat(shader, "Thermal_Bakelite", new Color(0.16f, 0.17f, 0.14f), 0.12f, 0.24f);
            Material matCastIron = MakeOwnedMat(shader, "Thermal_CastIron", new Color(0.10f, 0.105f, 0.11f), 0.62f, 0.28f);
            Material matRubber   = MakeOwnedMat(shader, "Thermal_Rubber",   new Color(0.055f, 0.055f, 0.058f), 0.04f, 0.16f);
            Material matBrass    = MakeOwnedMat(shader, "Thermal_Brass",    new Color(0.50f, 0.37f, 0.16f), 0.84f, 0.42f);
            Material matSteel    = MakeOwnedMat(shader, "Thermal_Steel",    new Color(0.38f, 0.39f, 0.38f), 0.85f, 0.44f);
            Material matIrGlass  = MakeOwnedMat(shader, "Thermal_IRGlass",  new Color(0.18f, 0.11f, 0.05f), 0.25f, 0.78f);
            Material matNeedle   = MakeOwnedMat(shader, "Thermal_Needle",   new Color(0.68f, 0.17f, 0.12f), 0.20f, 0.32f);

            var root = new GameObject("VintageThermalUpgrades").transform;
            root.SetParent(transform, false);

            // 2. Recessed CRT hood around Tool_Screen (preserves Tool_Screen and TMP cleanly).
            Transform screenT = FindChildRecursive(transform, "Tool_Screen");
            if (screenT != null)
            {
                var hood = new GameObject("CRTBezelHood").transform;
                hood.SetParent(screenT, false);
                // Screen faces -Z (0.082 x 0.068). Frame edges extend forward (-Z) by 12 mm to create deep CRT recess.
                MakePart(PrimitiveType.Cube, "HoodTop",    hood, new Vector3(0f,  0.038f, -0.006f), Vector3.zero, new Vector3(0.092f, 0.007f, 0.014f), matBakelite);
                MakePart(PrimitiveType.Cube, "HoodBottom", hood, new Vector3(0f, -0.038f, -0.006f), Vector3.zero, new Vector3(0.092f, 0.007f, 0.014f), matBakelite);
                MakePart(PrimitiveType.Cube, "HoodLeft",   hood, new Vector3(-0.045f, 0f, -0.006f), Vector3.zero, new Vector3(0.007f, 0.080f, 0.014f), matBakelite);
                MakePart(PrimitiveType.Cube, "HoodRight",  hood, new Vector3( 0.045f, 0f, -0.006f), Vector3.zero, new Vector3(0.007f, 0.080f, 0.014f), matBakelite);
                // Subtle brass corner rivets on CRT bezel
                foreach (float sx in new[] { -0.044f, 0.044f })
                    foreach (float sy in new[] { -0.036f, 0.036f })
                        MakePart(PrimitiveType.Cylinder, "BezelRivet", hood, new Vector3(sx, sy, -0.013f), new Vector3(90f, 0f, 0f), new Vector3(0.004f, 0.002f, 0.004f), matBrass);
            }

            // 3. Physical tarnished-brass analog dial gauge (0°C–42°C) with live rotating needle on Tool_Gauge.
            Transform gaugeT = FindChildRecursive(transform, "Tool_Gauge");
            Vector3 gaugeAnchorPos = gaugeT != null
                ? gaugeT.localPosition
                : (screenT != null ? screenT.localPosition + new Vector3(0.118f, 0.028f, -0.004f) : new Vector3(0.122f, 0.320f, -0.062f));

            var dialRoot = new GameObject("AnalogTempDial").transform;
            dialRoot.SetParent(root, false);
            dialRoot.localPosition = gaugeAnchorPos + new Vector3(0f, 0f, -0.0025f);
            dialRoot.localRotation = Quaternion.identity;

            // Tarnished brass stepped bezel collar around dial
            MakePart(PrimitiveType.Cylinder, "DialOuterBrass", dialRoot, new Vector3(0f, 0f, 0.003f), new Vector3(90f, 0f, 0f), new Vector3(0.046f, 0.005f, 0.046f), matBrass);
            MakePart(PrimitiveType.Cylinder, "DialInnerRing",  dialRoot, new Vector3(0f, 0f, -0.001f), new Vector3(90f, 0f, 0f), new Vector3(0.041f, 0.003f, 0.041f), matCastIron);

            // Procedural aged-cream dial face (0°C–42°C scale with color zones)
            _dialFaceTexture = BuildTemperatureDialTexture(256);
            Material dialFaceMat = MakeOwnedMat(shader, "Thermal_DialFace", Color.white, 0.02f, 0.18f);
            dialFaceMat.SetTexture("_BaseMap", _dialFaceTexture);
            dialFaceMat.EnableKeyword("_EMISSION");
            dialFaceMat.SetTexture("_EmissionMap", _dialFaceTexture);
            dialFaceMat.SetColor("_EmissionColor", new Color(0.16f, 0.14f, 0.10f)); // soft warm instrument backlight

            var faceQuad = MakePart(PrimitiveType.Quad, "DialFace", dialRoot, new Vector3(0f, 0f, -0.0042f), Vector3.zero, new Vector3(0.036f, 0.036f, 1f), dialFaceMat);
            if (faceQuad != null) faceQuad.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;

            // Live rotating needle pivot (rotates around local Z; facing -Z)
            _dialNeedlePivot = new GameObject("DialNeedlePivot").transform;
            _dialNeedlePivot.SetParent(dialRoot, false);
            _dialNeedlePivot.localPosition = new Vector3(0f, 0f, -0.0052f);
            _dialNeedlePivot.localRotation = Quaternion.identity;

            // Pointer arm extending upward (+Y) from pivot
            MakePart(PrimitiveType.Cube, "NeedleBlade", _dialNeedlePivot, new Vector3(0f, 0.0068f, 0f), Vector3.zero, new Vector3(0.0016f, 0.015f, 0.001f), matNeedle);
            MakePart(PrimitiveType.Cube, "NeedleCounterweight", _dialNeedlePivot, new Vector3(0f, -0.0028f, 0f), Vector3.zero, new Vector3(0.0028f, 0.0045f, 0.0012f), matCastIron);
            MakePart(PrimitiveType.Cylinder, "NeedleHubPin", dialRoot, new Vector3(0f, 0f, -0.0058f), new Vector3(90f, 0f, 0f), new Vector3(0.0048f, 0.0015f, 0.0048f), matBrass);

            // 4. Heavy rubber-rimmed brass IR objective lens on the front (+Z, away from player)
            // BioScanner main box center in ToolKit: P(512, 230, 0) = (0, 0.286, 0), depth 0.085 (front = +0.0425).
            var lensRoot = new GameObject("IRObjectiveLens").transform;
            lensRoot.SetParent(root, false);
            lensRoot.localPosition = new Vector3(-0.042f, 0.292f, 0.044f);
            MakePart(PrimitiveType.Cylinder, "LensMountPlate", lensRoot, new Vector3(0f, 0f, 0.004f), new Vector3(90f, 0f, 0f), new Vector3(0.072f, 0.008f, 0.072f), matCastIron);
            MakePart(PrimitiveType.Cylinder, "LensBrassBarrel", lensRoot, new Vector3(0f, 0f, 0.020f), new Vector3(90f, 0f, 0f), new Vector3(0.056f, 0.020f, 0.056f), matBrass);
            MakePart(PrimitiveType.Cylinder, "LensRubberRim", lensRoot, new Vector3(0f, 0f, 0.036f), new Vector3(90f, 0f, 0f), new Vector3(0.062f, 0.010f, 0.062f), matRubber);
            MakePart(PrimitiveType.Cylinder, "LensIRGlass", lensRoot, new Vector3(0f, 0f, 0.039f), new Vector3(90f, 0f, 0f), new Vector3(0.046f, 0.003f, 0.046f), matIrGlass);
            // Secondary brass sensor hood beside main IR barrel
            MakePart(PrimitiveType.Cylinder, "AuxSensorHood", lensRoot, new Vector3(0.078f, 0.006f, 0.012f), new Vector3(90f, 0f, 0f), new Vector3(0.026f, 0.014f, 0.026f), matBrass);
            MakePart(PrimitiveType.Cylinder, "AuxSensorLens", lensRoot, new Vector3(0.078f, 0.006f, 0.020f), new Vector3(90f, 0f, 0f), new Vector3(0.018f, 0.002f, 0.018f), matIrGlass);

            // 5. Side ventilation louver slots (left & right flanks of housing: +/-0.169 m on X)
            for (int side = -1; side <= 1; side += 2)
            {
                float sx = side * 0.171f;
                for (int slot = 0; slot < 5; slot++)
                {
                    float sy = 0.256f + slot * 0.014f;
                    MakePart(PrimitiveType.Cube, "VentSlot", root, new Vector3(sx, sy, 0f), new Vector3(0f, 0f, side * 12f), new Vector3(0.005f, 0.006f, 0.054f), matCastIron);
                }
            }

            // 6. Top steel protective rail & chassis reinforcement strap
            MakePart(PrimitiveType.Cube, "TopStrap", root, new Vector3(0f, 0.361f, 0f), Vector3.zero, new Vector3(0.24f, 0.008f, 0.055f), matCastIron);
            MakePart(PrimitiveType.Cylinder, "TopCalibrationCap", root, new Vector3(-0.085f, 0.371f, 0f), Vector3.zero, new Vector3(0.022f, 0.008f, 0.022f), matBrass);

            // 7. Animated physical trigger switch in front of the tilted grip
            // Grip sits around x = +0.064, y = 0.135; trigger cutout is around x = 0.003, y = 0.196.
            _triggerPivot = new GameObject("TriggerSwitchPivot").transform;
            _triggerPivot.SetParent(root, false);
            _triggerPivot.localPosition = new Vector3(0.008f, 0.205f, -0.002f);
            _triggerRestPos = _triggerPivot.localPosition;
            MakePart(PrimitiveType.Cube, "TriggerShoe", _triggerPivot, new Vector3(-0.004f, -0.015f, 0f), new Vector3(0f, 0f, 16f), new Vector3(0.013f, 0.036f, 0.018f), matBrass);
            MakePart(PrimitiveType.Cube, "TriggerGuard", root, new Vector3(0.012f, 0.170f, -0.002f), Vector3.zero, new Vector3(0.058f, 0.006f, 0.024f), matSteel);

            // 8. Short coiled rubber cable stub tucked neatly beneath the grip collar
            var coilRoot = new GameObject("CoiledCableStub").transform;
            coilRoot.SetParent(root, false);
            coilRoot.localPosition = new Vector3(0.088f, 0.052f, 0.022f);
            MakePart(PrimitiveType.Cylinder, "CableStrainRelief", coilRoot, new Vector3(0f, 0.006f, 0f), Vector3.zero, new Vector3(0.018f, 0.014f, 0.018f), matBrass);
            for (int c = 0; c < 6; c++)
            {
                float t = c / 5f;
                float angle = c * 1.15f;
                Vector3 ringPos = new Vector3(Mathf.Cos(angle) * 0.005f, -0.006f - t * 0.034f, Mathf.Sin(angle) * 0.005f + t * 0.018f);
                MakePart(PrimitiveType.Cylinder, "CableCoil_" + c, coilRoot, ringPos, new Vector3(22f, 0f, 12f), new Vector3(0.015f, 0.0035f, 0.015f), matRubber);
            }
        }

        private void ApplyVintageMaterialPatina()
        {
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.name == "Tool_Screen" || r.name == "Tool_Gauge") continue;
                var shared = r.sharedMaterials;
                if (shared == null || shared.Length == 0) continue;

                bool changed = false;
                var instanced = new Material[shared.Length];
                for (int i = 0; i < shared.Length; i++)
                {
                    var src = shared[i];
                    if (src == null) continue;
                    string mn = src.name;
                    if (mn.Contains("ToolUV") || mn.Contains("ToolLens"))
                    {
                        var m = new Material(src);
                        m.SetColor("_BaseColor", new Color(0.11f, 0.115f, 0.105f));
                        if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", new Color(0.03f, 0.02f, 0.01f));
                        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.35f);
                        _ownedMaterials.Add(m);
                        instanced[i] = m;
                        changed = true;
                    }
                    else if (mn.Contains("ToolShell") && !mn.Contains("Dark"))
                    {
                        var m = new Material(src);
                        m.SetColor("_BaseColor", new Color(0.24f, 0.25f, 0.21f)); // worn olive-bakelite
                        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.25f);
                        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.24f);
                        _ownedMaterials.Add(m);
                        instanced[i] = m;
                        changed = true;
                    }
                    else if (mn.Contains("ToolBrass"))
                    {
                        var m = new Material(src);
                        m.SetColor("_BaseColor", new Color(0.50f, 0.37f, 0.15f)); // tarnished brass
                        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.42f);
                        _ownedMaterials.Add(m);
                        instanced[i] = m;
                        changed = true;
                    }
                    else
                    {
                        instanced[i] = src;
                    }
                }
                if (changed) r.sharedMaterials = instanced;
            }
        }

        private static Texture2D BuildTemperatureDialTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "ThermalDialFace",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color32 bgCream = new Color32(216, 207, 188, 255);     // aged off-cream
            Color32 vignette = new Color32(174, 164, 144, 255);    // worn edge darkening
            Color32 inkDark = new Color32(34, 32, 29, 255);        // dark enamel ticks
            Color32 rustZone = new Color32(158, 52, 42, 255);      // 0-10 C ZeroCore alert band
            Color32 slateZone = new Color32(84, 118, 134, 255);    // 28-35 C Hypothermia band
            Color32 greenZone = new Color32(88, 128, 86, 255);     // 36-38 C Nominal band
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

                    float edgeT = Mathf.Clamp01((dist / rMax - 0.65f) / 0.35f);
                    Color32 col = Color32.Lerp(bgCream, vignette, edgeT * 0.7f);

                    // Outer dark ring border
                    if (dist > rMax * 0.91f)
                    {
                        pixels[y * size + x] = inkDark;
                        continue;
                    }

                    // Angle in degrees where 0 = top (+Y), positive = clockwise (-130 deg = 0 C, +130 deg = 42 C)
                    float cwDeg = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;

                    // Colored diagnostic arc band
                    if (dist >= rMax * 0.68f && dist <= rMax * 0.77f && cwDeg >= -130f && cwDeg <= 130f)
                    {
                        float temp = ((cwDeg + 130f) / 260f) * 42f;
                        if (temp <= 10f) col = rustZone;
                        else if (temp >= 28f && temp <= 35f) col = slateZone;
                        else if (temp >= 35.8f && temp <= 38.4f) col = greenZone;
                    }

                    // Major and minor scale tick marks across 0..42 C (every 2 C minor, every 6 C major)
                    if (cwDeg >= -131f && cwDeg <= 131f)
                    {
                        float temp = ((cwDeg + 130f) / 260f) * 42f;
                        float nearest2 = Mathf.Round(temp / 2f) * 2f;
                        bool major = Mathf.Abs(Mathf.Round(nearest2 / 6f) * 6f - nearest2) < 0.01f;
                        float degErr = Mathf.Abs(temp - nearest2) * (260f / 42f);
                        float tickHalfDeg = major ? 1.8f : 0.95f;
                        float innerR = major ? rMax * 0.56f : rMax * 0.67f;
                        if (degErr <= tickHalfDeg && dist >= innerR && dist <= rMax * 0.87f)
                            col = inkDark;
                    }

                    pixels[y * size + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        private Material MakeOwnedMat(Shader shader, string matName, Color baseColor, float metallic, float smoothness)
        {
            var m = new Material(shader) { name = matName };
            m.SetColor("_BaseColor", baseColor);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            _ownedMaterials.Add(m);
            return m;
        }

        private static GameObject MakePart(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localEuler, Vector3 localScale, Material mat)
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

        /// <summary>
        /// Mounts crisp world-space TMP readouts onto BioScanner's dedicated <c>Tool_Screen</c> bezel
        /// (82mm x 68mm curved screen facing -Z) and instances its material for phosphor tinting.
        /// </summary>
        private void SetupDiegeticScreen()
        {
            Transform screenT = FindChildRecursive(transform, "Tool_Screen");
            if (screenT == null) return;

            _screenRenderer = screenT.GetComponent<MeshRenderer>();
            if (_screenRenderer != null && _screenRenderer.sharedMaterial != null)
            {
                _screenMat = new Material(_screenRenderer.sharedMaterial);
                if (_screenMat.HasProperty("_BaseMap")) _screenMat.SetTexture("_BaseMap", null);
                if (_screenMat.HasProperty("_EmissionMap")) _screenMat.SetTexture("_EmissionMap", null);
                _screenMat.EnableKeyword("_EMISSION");
                _screenRenderer.sharedMaterial = _screenMat;
            }

            var mount = screenT.Find("ThermalReadoutMount");
            if (mount == null)
            {
                var g = new GameObject("ThermalReadoutMount");
                g.transform.SetParent(screenT, false);
                g.transform.localPosition = new Vector3(0f, 0f, -0.0088f);
                g.transform.localRotation = Quaternion.identity;
                g.transform.localScale = Vector3.one;
                mount = g.transform;
            }

            _screenHeaderTmp = CreateScreenTmp(mount, "Header", new Vector3(0f, 0.020f, 0f), 0.085f, new Vector2(0.074f, 0.014f), CrtGreen);
            _screenTempTmp = CreateScreenTmp(mount, "Temp", new Vector3(0f, 0.000f, 0f), 0.165f, new Vector2(0.076f, 0.024f), Cream);
            _screenStatusTmp = CreateScreenTmp(mount, "Status", new Vector3(0f, -0.020f, 0f), 0.082f, new Vector2(0.074f, 0.014f), Amber);
        }

        private static TextMeshPro CreateScreenTmp(Transform parent, string name, Vector3 localPos, float fontSize, Vector2 sizeDelta, Color color)
        {
            var g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localRotation = Quaternion.identity;
            var tmp = g.AddComponent<TextMeshPro>();
            tmp.fontSize = fontSize;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = fontSize * 0.45f;
            tmp.fontSizeMax = fontSize;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = color;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = sizeDelta;
            tmp.raycastTarget = false;
            tmp.characterSpacing = 3f;
            return tmp;
        }

        protected override void OnPickedUp()
        {
            ResetScanState();
            _aimBlend = 0f;
            _needleVel = 0f;
            UpdateDiegeticDisplay(true);
        }

        protected override void OnReturned()
        {
            ResetScanState();
            StopScanHumImmediate();
            _aimBlend = 0f;
            _triggerDepress = 0f;
            ApplyTriggerPose();
            UpdateDiegeticDisplay(false);
        }

        private void ResetScanState()
        {
            _isScanning = false;
            _lockTimer = 0f;
            _locked = false;
            _trackedMiner = null;
            _trackedProfile = null;
            _hasMinerTarget = false;
            _displayedTemp = ambientTemperatureCelsius;
        }

        public override void TickHeld(float dt, bool operatePressed, bool operateHeld, bool operateReleased)
        {
            bool wasScanning = _isScanning;
            _isScanning = operateHeld && !IsTransitioning;

            if (_isScanning && !wasScanning)
            {
                _lockTimer = 0f;
                _locked = false;
                _trackedMiner = null;
                _trackedProfile = null;
                _quotaBlockedThisHold = false;
                OnThermalScanStart?.Invoke(this);
                ProceduralAudio.Play2D(ProceduralAudio.IntercomClick(), 0.14f);
                if (Controller != null)
                    Controller.TriggerRecoil(new Vector3(0f, -0.004f, 0.006f), new Vector3(-2.2f, 0.6f, 0.8f));
            }
            else if (!_isScanning && wasScanning)
            {
                _lockTimer = 0f;
                _locked = false;
                _trackedMiner = null;
                _trackedProfile = null;
                _hasMinerTarget = false;
                _quotaBlockedThisHold = false;
            }

            // Smooth subtle analog transformer hum while holding LMB.
            if (_humSource != null)
            {
                float wantVol = _isScanning ? 0.14f : 0f;
                if (wantVol > 0.001f && !_humSource.isPlaying) { _humSource.volume = 0f; _humSource.Play(); }
                _humSource.volume = Mathf.MoveTowards(_humSource.volume, wantVol, dt * 1.4f);
                if (wantVol <= 0.001f && _humSource.volume <= 0.001f && _humSource.isPlaying) _humSource.Stop();
            }

            // Animate physical trigger depression on LMB.
            _triggerDepress = Mathf.MoveTowards(_triggerDepress, _isScanning ? 1f : 0f, dt * 16f);
            ApplyTriggerPose();

            // Smoothly raise the CRT closer while scanning + subtle mechanical vibration while locking on (0.6s).
            if (!IsTransitioning)
            {
                _aimBlend = Mathf.MoveTowards(_aimBlend, _isScanning ? 1f : 0f, dt * aimBlendSpeed);
                float k = Mathf.SmoothStep(0f, 1f, _aimBlend);
                Vector3 vib = Vector3.zero;
                if (_isScanning && _hasMinerTarget && !_locked)
                {
                    float t = Time.time;
                    vib = new Vector3(
                        Mathf.Sin(t * 78f) * 0.00085f,
                        Mathf.Cos(t * 93f) * 0.00085f,
                        0f);
                }
                transform.localPosition = holdLocalPosition + scanAimPositionOffset * k + vib;
                transform.localRotation = Quaternion.Euler(holdLocalEuler + scanAimEulerOffset * k);
            }

            if (_isScanning)
            {
                PerformThermalSample(dt);
            }
            else
            {
                _displayedTemp = Mathf.Lerp(_displayedTemp, ambientTemperatureCelsius, 1f - Mathf.Exp(-3.5f * dt));
            }

            // Spring-damped analog dial needle physics (authentic slight overshoot & settle).
            StepNeedleSpring(dt, _isScanning ? _displayedTemp : ambientTemperatureCelsius);
            UpdateNeedleRotation();
            UpdateDiegeticDisplay(true);
        }

        private void ApplyTriggerPose()
        {
            if (_triggerPivot == null) return;
            if (_usingThirdPartyMultimeter)
            {
                // Depress multimeter push-buttons slightly inward along local Y/Z on LMB.
                _triggerPivot.localPosition = _triggerRestPos + new Vector3(0f, 0f, _triggerDepress * 0.003f);
                return;
            }
            Vector3 p = _triggerPivot.localPosition;
            p.x = _triggerRestPos.x + _triggerDepress * 0.0085f;
            _triggerPivot.localPosition = p;
            _triggerPivot.localRotation = Quaternion.Euler(0f, 0f, -_triggerDepress * 16f);
        }

        private void StepNeedleSpring(float dt, float targetCelsius)
        {
            float clampedTarget = Mathf.Clamp(targetCelsius, 0f, 42f);
            const float stiffness = 110f;
            const float damping = 12.5f;
            float force = (clampedTarget - _needleTemp) * stiffness - _needleVel * damping;
            _needleVel += force * dt;
            _needleTemp = Mathf.Clamp(_needleTemp + _needleVel * dt, -1.5f, 43.5f);
        }

        private void UpdateNeedleRotation()
        {
            if (_dialNeedlePivot == null) return;
            float norm = Mathf.Clamp01(_needleTemp / 42f);
            if (_usingThirdPartyMultimeter)
            {
                // Retro multimeter analog arc spans ~ +/-44 deg across the upper meter window.
                // Auto-detect whether FBX local Y or local Z aligns with the meter face normal.
                float angle = Mathf.Lerp(44f, -44f, norm);
                bool yIsFaceNormal = _dialNeedlePivot.parent != null
                    && Mathf.Abs(Vector3.Dot(_dialNeedlePivot.parent.InverseTransformDirection(_dialNeedlePivot.up), Vector3.forward)) > 0.7f;
                Vector3 axis = yIsFaceNormal ? new Vector3(0f, angle, 0f) : new Vector3(0f, 0f, angle);
                _dialNeedlePivot.localRotation = _dialNeedleBaseRot * Quaternion.Euler(axis);
                return;
            }
            // Facing -Z (viewer looking along +Z): clockwise sweep from bottom-left (-X) to bottom-right (+X)
            // maps to Unity Z Euler angles +130° (0°C) -> -130° (42°C).
            float angleDeg = Mathf.Lerp(130f, -130f, norm);
            _dialNeedlePivot.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
        }

        private void PerformThermalSample(float dt)
        {
            MinerSubject hitMiner = FindAimedMiner();
            if (hitMiner == null)
            {
                _trackedMiner = null;
                _trackedProfile = null;
                _hasMinerTarget = false;
                _lockTimer = 0f;
                _locked = false;
                float jitter = Mathf.Sin(Time.time * 6.5f) * 0.15f;
                _displayedTemp = ambientTemperatureCelsius + jitter;
                _displayedState = ThermalState.Normal;
                return;
            }

            if (hitMiner != _trackedMiner)
            {
                var quota = TestQuotaManager.Instance;
                if (quota != null && !quota.TryUseTool(DiagnosticChannel.Thermal, !_quotaBlockedThisHold))
                {
                    _quotaBlockedThisHold = true;
                    _trackedMiner = null;
                    _trackedProfile = null;
                    _hasMinerTarget = false;
                    _lockTimer = 0f;
                    _locked = false;
                    _displayedTemp = ambientTemperatureCelsius;
                    return;
                }
                _quotaBlockedThisHold = false;
                _trackedMiner = hitMiner;
                _trackedProfile = hitMiner.GetDiagnosticProfile();
                _lockTimer = 0f;
                _locked = false;
            }

            _hasMinerTarget = true;
            if (_trackedProfile == null) _trackedProfile = hitMiner.GetDiagnosticProfile();

            float targetTemp = _trackedProfile != null ? _trackedProfile.SampleTemperatureCelsius(Time.time) : 36.6f;
            ThermalState targetState = _trackedProfile != null ? _trackedProfile.ThermalState : ThermalState.Normal;
            _displayedState = targetState;

            if (!_locked)
            {
                _lockTimer += dt;
                float progress = Mathf.Clamp01(_lockTimer / Mathf.Max(0.1f, lockOnSeconds));
                float flickerAmp = (1f - progress) * 14f;
                float flicker = Mathf.Sin(Time.time * 53f) * flickerAmp + Mathf.Cos(Time.time * 31f) * (flickerAmp * 0.45f);
                _displayedTemp = Mathf.Clamp(Mathf.Lerp(ambientTemperatureCelsius, targetTemp, progress) + flicker, 0f, 45f);

                if (_lockTimer >= lockOnSeconds)
                {
                    _locked = true;
                    _displayedTemp = targetTemp;
                    ProceduralAudio.Play2D(ProceduralAudio.ThermalLockChime(), 0.28f);
                    if (Controller != null)
                        Controller.TriggerRecoil(new Vector3(0f, 0.002f, 0.004f), new Vector3(-1.4f, 0f, 0f));
                    OnThermalReadingLocked?.Invoke(_trackedMiner, targetTemp, targetState);
                }
            }
            else
            {
                _displayedTemp = targetTemp;
            }
        }

        private MinerSubject FindAimedMiner()
        {
            Transform cam = Controller != null ? Controller.CameraTransform : (Camera.main != null ? Camera.main.transform : transform);
            if (cam == null) return null;

            Vector3 origin = cam.position;
            Vector3 dir = cam.forward;

            float wallDist = maxScanRange;
            var solidHits = Physics.RaycastAll(origin, dir, maxScanRange, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < solidHits.Length; i++)
            {
                var h = solidHits[i];
                if (h.collider == null || h.transform.IsChildOf(transform)) continue;
                if (h.collider.gameObject.layer == IgnoreRaycastLayer) continue;
                if (h.collider.name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (h.collider.GetComponentInParent<MinerSubject>() != null) continue;
                if (h.distance < wallDist) wallDist = h.distance;
            }

            var hits = Physics.SphereCastAll(origin, scanSphereRadius, dir, wallDist + 0.1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            MinerSubject best = null;
            float bestDist = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.collider == null || h.distance > wallDist) continue;
                var m = h.collider.GetComponentInParent<MinerSubject>();
                if (m != null && h.distance < bestDist)
                {
                    bestDist = h.distance;
                    best = m;
                }
            }
            if (best != null) return best;

            var sm = ShiftManager.Instance;
            var current = sm != null ? sm.CurrentMiner : null;
            if (current != null)
            {
                Vector3 chest = current.transform.position + Vector3.up * 1.15f;
                Vector3 toChest = chest - origin;
                float dist = toChest.magnitude;
                if (dist <= wallDist && dist > 0.1f)
                {
                    float dot = Vector3.Dot(dir, toChest / dist);
                    if (dot >= 0.94f) return current;
                }
            }
            return null;
        }

        private void UpdateDiegeticDisplay(bool activeInHand)
        {
            if (_screenHeaderTmp == null || _screenTempTmp == null || _screenStatusTmp == null) return;

            if (!activeInHand)
            {
                _screenHeaderTmp.text = GameText.ThermalHeader;
                _screenTempTmp.text = "--.-°C";
                _screenStatusTmp.text = "DOCKED";
                _screenHeaderTmp.color = new Color(0.35f, 0.50f, 0.38f, 0.55f);
                _screenTempTmp.color = new Color(0.45f, 0.56f, 0.46f, 0.50f);
                _screenStatusTmp.color = new Color(0.45f, 0.50f, 0.44f, 0.45f);
                SetScreenTint(CrtScreenIdle * 0.45f);
                return;
            }

            if (!_isScanning)
            {
                _screenHeaderTmp.text = GameText.ThermalHeader;
                _screenTempTmp.text = "--.-°C";
                _screenStatusTmp.text = GameText.ThermalStandby;
                _screenHeaderTmp.color = CrtGreen;
                _screenTempTmp.color = new Color(0.66f, 0.80f, 0.68f);
                _screenStatusTmp.color = Amber;
                SetScreenTint(CrtScreenIdle);
                return;
            }

            _screenHeaderTmp.text = GameText.ThermalHeader;
            _screenTempTmp.text = FormatTemp(_displayedTemp);

            if (!_hasMinerTarget)
            {
                _screenStatusTmp.text = GameText.ThermalNoSubject;
                _screenHeaderTmp.color = CrtGreen;
                _screenTempTmp.color = Cream;
                _screenStatusTmp.color = new Color(0.68f, 0.66f, 0.60f);
                SetScreenTint(CrtScreenIdle * 1.15f);
            }
            else if (!_locked)
            {
                _screenStatusTmp.text = GameText.ThermalLocking;
                _screenHeaderTmp.color = Amber;
                _screenTempTmp.color = Amber;
                _screenStatusTmp.color = Amber;
                float pulse = 0.78f + 0.22f * Mathf.Sin(Time.time * 24f);
                SetScreenTint(new Color(0.22f, 0.16f, 0.06f) * pulse);
            }
            else
            {
                Color accent = StateAccentColor(_displayedState);
                _screenStatusTmp.text = StateLabel(_displayedState);
                _screenHeaderTmp.color = accent;
                _screenTempTmp.color = accent;
                _screenStatusTmp.color = accent;
                SetScreenTint(StateScreenTint(_displayedState));
            }
        }

        private void SetScreenTint(Color emissive)
        {
            if (_screenMat == null) return;
            _screenMat.SetColor("_BaseColor", emissive * 0.4f);
            _screenMat.SetColor("_EmissionColor", emissive * 1.25f);
        }

        public override void DrawToolGui(float W, float H, float px, float dim, Font hudFont)
        {
            if (!_isScanning) return;

            if (_tempStyle == null)
            {
                _tempStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 24,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = false,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    clipping = TextClipping.Overflow
                };
                _subStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = false,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    clipping = TextClipping.Overflow
                };
                if (hudFont != null) { _tempStyle.font = hudFont; _subStyle.font = hudFont; }
            }

            float cx = W * 0.5f;
            float baseY = H * 0.5f + 46f;
            string tempStr = FormatTemp(_displayedTemp);
            string subStr = !_hasMinerTarget
                ? GameText.ThermalNoSubject
                : (!_locked ? GameText.ThermalLocking : StateLabel(_displayedState));

            Color col = !_hasMinerTarget
                ? Cream
                : (!_locked ? Amber : StateAccentColor(_displayedState));

            DrawFramelessLabel(new Rect(cx - 110f, baseY, 220f, 30f), tempStr, _tempStyle, new Color(col.r, col.g, col.b, 0.94f * dim), px);
            DrawFramelessLabel(new Rect(cx - 110f, baseY + 28f, 220f, 16f), subStr, _subStyle, new Color(col.r, col.g, col.b, 0.78f * dim), px);

            if (_hasMinerTarget && !_locked)
            {
                float progress = Mathf.Clamp01(_lockTimer / Mathf.Max(0.1f, lockOnSeconds));
                float bw = 96f;
                var track = new Rect(cx - bw * 0.5f, baseY + 48f, bw, 2f);
                GUI.color = new Color(Cream.r, Cream.g, Cream.b, 0.22f * dim);
                GUI.DrawTexture(track, Texture2D.whiteTexture);
                GUI.color = new Color(Amber.r, Amber.g, Amber.b, 0.90f * dim);
                GUI.DrawTexture(new Rect(track.x, track.y, track.width * progress, track.height), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
        }

        private static void DrawFramelessLabel(Rect r, string text, GUIStyle style, Color c, float px)
        {
            Gc.text = text;
            var old = style.normal.textColor;
            GUI.color = Color.white;
            float d = Mathf.Max(1f, px);
            style.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.72f);
            GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), Gc, style);
            style.normal.textColor = c;
            GUI.Label(r, Gc, style);
            style.normal.textColor = old;
        }

        private static string FormatTemp(float celsius)
        {
            return celsius.ToString("0.0", CultureInfo.InvariantCulture) + " °C";
        }

        private static string StateLabel(ThermalState state)
        {
            switch (state)
            {
                case ThermalState.Hypothermia: return GameText.ThermalHypothermia;
                case ThermalState.ZeroCore: return GameText.ThermalZeroCore;
                default: return GameText.ThermalNominal;
            }
        }

        private static Color StateAccentColor(ThermalState state)
        {
            switch (state)
            {
                case ThermalState.Hypothermia: return ColdSlate;
                case ThermalState.ZeroCore: return Rust;
                default: return CrtGreen;
            }
        }

        private static Color StateScreenTint(ThermalState state)
        {
            switch (state)
            {
                case ThermalState.Hypothermia: return CrtScreenHypo;
                case ThermalState.ZeroCore: return CrtScreenZero;
                default: return CrtScreenNominal;
            }
        }

        private static Transform FindChildRecursive(Transform root, string targetName)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == targetName) return t;
            return null;
        }
    }
}
