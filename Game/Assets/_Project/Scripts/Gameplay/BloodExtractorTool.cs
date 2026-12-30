using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Handheld Vintage Stainless Vacutainer / Mechanical Syringe Gun wired onto the side-table
    /// <c>BloodExtractor</c> prop. Requires close range (~2.2 m) and unobstructed direct line of sight
    /// inside Cell A (blocked by observation glass and walls). Features an exposed frosted glass
    /// specimen vial in brass clamp rings with measurement ticks, a smooth mechanical brass plunger
    /// retraction, and live inner vial liquid fill (muted dark crimson-rust) during the ~0.8s draw.
    /// </summary>
    public class BloodExtractorTool : HandheldToolBase
    {
        [Header("Blood Draw Settings")]
        [SerializeField] private float directAccessRange = 2.2f;
        [SerializeField] private float promptCheckRange = 6.0f;
        [SerializeField] private float sphereCastRadius = 0.16f;
        [SerializeField] private float sampleDurationSeconds = 0.80f;
        [SerializeField] private float resultDisplaySeconds = 4.0f;
        [SerializeField] private float warningDisplaySeconds = 2.0f;

        /// <summary>Audio/telemetry hook raised when a close-range blood sample begins.</summary>
        public static event Action<BloodExtractorTool, MinerSubject> OnBloodSampleStart;
        /// <summary>Audio/telemetry hook raised when the ~0.8s blood panel readout completes.</summary>
        public static event Action<MinerSubject, BloodState> OnBloodSampleComplete;

        private static readonly Color CrtGreen = new Color(0.42f, 0.78f, 0.50f);
        private static readonly Color WarmAmber = new Color(0.847f, 0.608f, 0.235f); // #D89B3C
        private static readonly Color RustRed = new Color(0.76f, 0.25f, 0.19f);
        private static readonly Color Cream = new Color(0.867f, 0.839f, 0.773f);     // #DDD6C5

        private enum DisplayMode { None, Sampling, Result, BlockedOrFar }

        private readonly List<Material> _ownedMaterials = new List<Material>();

        // Animated vintage vacutainer parts (aligned along BloodExtractor barrel X axis: -X = needle, +X = rear plunger)
        private Transform _vialLiquid;
        private Renderer _vialLiquidRenderer;
        private Transform _plungerPivot;
        private Transform _vacuumNeedlePivot;
        private float _vialInletX;
        private float _vialMaxLength;
        private float _plungerRestX;
        private float _fillAmount01;

        private DisplayMode _mode = DisplayMode.None;
        private MinerSubject _samplingTarget;
        private float _sampleTimer;
        private float _displayTimer;
        private BloodState _lastResult = BloodState.Clear;
        private AudioSource _drawSource;
        private bool _drawPaused;

        private GUIStyle _readoutStyle;
        private static readonly GUIContent Gc = new GUIContent();

        public override string HeldControlHint => GameText.ToolHintBlood;
        public bool IsSampling => _mode == DisplayMode.Sampling;

        protected override void Awake()
        {
            base.Awake();
            EnsureDrawSource();
            if (!TryAttachThirdPartySyringeModel())
                BuildVintageVacutainerUpgrades();
            SetFillAndPlunger(0f);
        }

        private void EnsureDrawSource()
        {
            if (_drawSource != null) return;
            var g = new GameObject("SyringeDrawAudio");
            g.transform.SetParent(transform, false);
            _drawSource = g.AddComponent<AudioSource>();
            _drawSource.clip = ProceduralAudio.SyringeDraw();
            _drawSource.loop = false;
            _drawSource.playOnAwake = false;
            _drawSource.spatialBlend = 0f;
            _drawSource.volume = 0.38f;
        }

        private void StopDrawAudio()
        {
            _drawPaused = false;
            if (_drawSource != null) _drawSource.Stop();
        }

        protected override void Update()
        {
            base.Update();
            if (_drawSource == null) return;
            bool paused = PauseMenuOverlay.IsPaused || Time.timeScale <= 0.0001f;
            if (paused)
            {
                if (_drawSource.isPlaying)
                {
                    _drawSource.Pause();
                    _drawPaused = true;
                }
                return;
            }
            if (_drawPaused)
            {
                _drawPaused = false;
                if (IsHeld && _mode == DisplayMode.Sampling && !MainMenuOverlay.IsOpen && !NarrativeDocumentOverlay.IsOpen && !EndingSequenceController.IsEndingActive)
                    _drawSource.UnPause();
                else
                    _drawSource.Stop();
                return;
            }
            if (_drawSource.isPlaying && (!IsHeld || _mode != DisplayMode.Sampling || MainMenuOverlay.IsOpen || NarrativeDocumentOverlay.IsOpen || EndingSequenceController.IsEndingActive))
                StopDrawAudio();
        }

        private void OnEnable()
        {
            if (TestQuotaManager.Instance != null) TestQuotaManager.Instance.OnMinerCaseStarted += HandleNewMinerCase;
        }

        private void OnDisable()
        {
            if (TestQuotaManager.Instance != null) TestQuotaManager.Instance.OnMinerCaseStarted -= HandleNewMinerCase;
            StopDrawAudio();
        }

        private void OnDestroy()
        {
            for (int i = 0; i < _ownedMaterials.Count; i++)
                if (_ownedMaterials[i] != null) Destroy(_ownedMaterials[i]);
            _ownedMaterials.Clear();
        }

        private void HandleNewMinerCase(string characterId, int quotaLimit)
        {
            ResetState();
            SetFillAndPlunger(0f);
        }

        /// <summary>
        /// Automatically detects and mounts a manually dropped-in CC0/CC-BY vintage syringe <c>.fbx</c>/<c>.obj</c>
        /// placed in <c>Assets/_Project/ThirdParty/DiagnosticTools/Blood/Resources/</c> (or <c>Blood/</c>),
        /// normalizing scale to ~22 cm and binding URP Lit materials while preserving all draw &amp; quota hooks.
        /// </summary>
        private bool TryAttachThirdPartySyringeModel()
        {
            GameObject prefab = null;
            var resModels = Resources.LoadAll<GameObject>("Blood");
            if (resModels != null && resModels.Length > 0) prefab = resModels[0];
#if UNITY_EDITOR
            if (prefab == null && UnityEditor.AssetDatabase.IsValidFolder("Assets/_Project/ThirdParty/DiagnosticTools/Blood"))
            {
                string[] guids = UnityEditor.AssetDatabase.FindAssets("t:Model", new[] { "Assets/_Project/ThirdParty/DiagnosticTools/Blood" });
                if (guids != null && guids.Length > 0)
                    prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(UnityEditor.AssetDatabase.GUIDToAssetPath(guids[0]));
            }
#endif
            if (prefab == null) return false;

            foreach (var r in GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = false;

            var holder = new GameObject("ThirdPartyBloodSyringe").transform;
            holder.SetParent(transform, false);
            var inst = Instantiate(prefab, holder, false);
            foreach (var c in inst.GetComponentsInChildren<Collider>(true))
                if (c != null) DestroyImmediate(c);

            // Normalize longest dimension to ~22 cm and rest cleanly on table.
            var renderers = inst.GetComponentsInChildren<Renderer>(true);
            Bounds b = new Bounds(Vector3.zero, Vector3.zero);
            bool hasB = false;
            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                r.shadowCastingMode = ShadowCastingMode.Off;
                // Convert any Built-in Standard materials cleanly to URP Lit if needed.
                var mats = r.sharedMaterials;
                bool swapped = false;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null && mats[m].shader != null && mats[m].shader.name == "Standard")
                    {
                        var nm = MakeOwnedMat(lit, "URP_" + mats[m].name, mats[m].HasProperty("_Color") ? mats[m].GetColor("_Color") : Color.gray, 0.5f, 0.45f);
                        if (mats[m].HasProperty("_MainTex") && mats[m].GetTexture("_MainTex") != null)
                            nm.SetTexture("_BaseMap", mats[m].GetTexture("_MainTex"));
                        mats[m] = nm;
                        swapped = true;
                    }
                }
                if (swapped) r.sharedMaterials = mats;

                var wb = r.bounds;
                Vector3 c = wb.center, e = wb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                        for (int sz = -1; sz <= 1; sz += 2)
                        {
                            Vector3 lp = holder.InverseTransformPoint(c + new Vector3(sx * e.x, sy * e.y, sz * e.z));
                            if (!hasB) { b = new Bounds(lp, Vector3.zero); hasB = true; }
                            else b.Encapsulate(lp);
                        }
            }

            float maxDim = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            if (maxDim > 0.001f)
            {
                float s = 0.22f / maxDim;
                inst.transform.localScale = Vector3.one * s;
                inst.transform.localPosition = new Vector3(-b.center.x * s, -b.min.y * s + 0.01f, -b.center.z * s);
            }
            return true;
        }

        /// <summary>
        /// Upgrades the baked <c>BloodExtractor</c> prop at runtime into a vintage stainless vacutainer gun:
        /// hides the static baked <c>Body_ToolBlood</c>, bright <c>Body_ToolRed</c>, and oversized yellow
        /// <c>Tool_VacuumGauge</c> clutter, mounts a frosted glass specimen vial in brass clamp rings with
        /// volumetric tick marks, an animated crimson-rust liquid core, a retracting brass plunger rod, and
        /// a brushed-steel needle guard.
        /// </summary>
        private void BuildVintageVacutainerUpgrades()
        {
            if (transform.Find("VintageVacutainerUpgrades") != null) return;

            // Hide baked static blood fill and oversized yellow steampunk vacuum gauge so the fallback reads cleanly.
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (r.name.IndexOf("ToolBlood", StringComparison.OrdinalIgnoreCase) >= 0
                    || r.name.IndexOf("VacuumGauge", StringComparison.OrdinalIgnoreCase) >= 0
                    || r.name.IndexOf("ToolRed", StringComparison.OrdinalIgnoreCase) >= 0)
                    r.enabled = false;
            }

            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material matSteel = MakeOwnedMat(shader, "Vac_BrushedSteel", new Color(0.46f, 0.47f, 0.45f), 0.90f, 0.46f);
            Material matDarkSteel = MakeOwnedMat(shader, "Vac_DarkSteel", new Color(0.11f, 0.115f, 0.12f), 0.72f, 0.30f);
            Material matBrass = MakeOwnedMat(shader, "Vac_TarnishedBrass", new Color(0.51f, 0.38f, 0.16f), 0.86f, 0.44f);
            Material matInk = MakeOwnedMat(shader, "Vac_TickInk", new Color(0.14f, 0.13f, 0.12f), 0.05f, 0.20f);
            Material matLiquid = MakeOwnedMat(shader, "Vac_BloodLiquid", new Color(0.28f, 0.045f, 0.045f), 0.04f, 0.58f); // muted dark crimson-rust
            Material matNeedleTip = MakeOwnedMat(shader, "Vac_NeedlePin", new Color(0.66f, 0.18f, 0.13f), 0.25f, 0.34f);

            // Frosted translucent glass sleeve for the vacutainer vial.
            Material matFrostedGlass = MakeOwnedMat(shader, "Vac_FrostedGlass", new Color(0.76f, 0.80f, 0.77f, 0.26f), 0.0f, 0.52f);
            matFrostedGlass.SetFloat("_Surface", 1f);
            matFrostedGlass.SetFloat("_Blend", 0f);
            matFrostedGlass.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            matFrostedGlass.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            matFrostedGlass.SetFloat("_ZWrite", 0f);
            matFrostedGlass.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            matFrostedGlass.SetOverrideTag("RenderType", "Transparent");
            matFrostedGlass.renderQueue = (int)RenderQueue.Transparent;

            var root = new GameObject("VintageVacutainerUpgrades").transform;
            root.SetParent(transform, false);

            // ToolKit BloodExtractor barrel geometry (e = 0.00033):
            // Glass barrel center = (0.0007, 0.2233, 0.0), length = 0.0676 m (-0.033 .. +0.034), radius = 0.0205 m.
            const float barrelY = 0.2233f;
            _vialInletX = -0.0285f;
            _vialMaxLength = 0.057f;

            // 1. Inner frosted specimen vial + tarnished brass clamp collars
            MakePart(PrimitiveType.Cylinder, "FrostedVialTube", root, new Vector3(0.0f, barrelY, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.032f, 0.031f, 0.032f), matFrostedGlass);
            MakePart(PrimitiveType.Cylinder, "BrassClampFront", root, new Vector3(-0.029f, barrelY, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.039f, 0.0045f, 0.039f), matBrass);
            MakePart(PrimitiveType.Cylinder, "BrassClampRear",  root, new Vector3( 0.029f, barrelY, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.039f, 0.0045f, 0.039f), matBrass);
            MakePart(PrimitiveType.Cube,     "ClampBridgeTop",  root, new Vector3( 0.0f, barrelY + 0.0215f, 0f), Vector3.zero, new Vector3(0.062f, 0.0045f, 0.009f), matBrass);

            // Measurement tick marks along both sides of the frosted vial (1..6 mL graduations)
            for (int t = 0; t < 6; t++)
            {
                float tx = _vialInletX + 0.007f + t * 0.0085f;
                float tickH = (t % 2 == 0) ? 0.009f : 0.0055f;
                MakePart(PrimitiveType.Cube, "VialTickL_" + t, root, new Vector3(tx, barrelY + 0.004f, -0.0175f), Vector3.zero, new Vector3(0.0014f, tickH, 0.0012f), matInk);
                MakePart(PrimitiveType.Cube, "VialTickR_" + t, root, new Vector3(tx, barrelY + 0.004f,  0.0175f), Vector3.zero, new Vector3(0.0014f, tickH, 0.0012f), matInk);
            }

            // 2. Live animated inner blood liquid mesh (anchored at -X inlet, scales cleanly along +X as draw progresses)
            var liquidObj = MakePart(PrimitiveType.Cylinder, "VialLiquidFill", root, new Vector3(_vialInletX, barrelY, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.027f, 0.001f, 0.027f), matLiquid);
            _vialLiquid = liquidObj.transform;
            _vialLiquidRenderer = liquidObj.GetComponent<MeshRenderer>();

            // 3. Mechanical brass plunger rod & knurled thumb T-handle extending out rear (+X) of frame
            _plungerPivot = new GameObject("BrassPlungerPivot").transform;
            _plungerPivot.SetParent(root, false);
            _plungerRestX = 0.098f;
            _plungerPivot.localPosition = new Vector3(_plungerRestX, barrelY, 0f);
            // Inner rubber piston stopper inside the vial (retracks alongside the brass rod!)
            MakePart(PrimitiveType.Cylinder, "RubberPistonHead", _plungerPivot, new Vector3(-0.072f, 0f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.026f, 0.004f, 0.026f), matDarkSteel);
            // Brass plunger shaft
            MakePart(PrimitiveType.Cylinder, "BrassPlungerRod", _plungerPivot, new Vector3(0.016f, 0f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.0085f, 0.056f, 0.0085f), matBrass);
            // Rear machined brass thumb-pull ring / T-handle
            MakePart(PrimitiveType.Cylinder, "PlungerEndCap", _plungerPivot, new Vector3(0.070f, 0f, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.022f, 0.005f, 0.022f), matBrass);
            MakePart(PrimitiveType.Cube,     "PlungerTHandle", _plungerPivot, new Vector3(0.076f, 0f, 0f), Vector3.zero, new Vector3(0.008f, 0.012f, 0.044f), matDarkSteel);

            // 4. Fine brushed-steel needle guard shroud around the -X needle nose
            MakePart(PrimitiveType.Cylinder, "NeedleBrassFerrule", root, new Vector3(-0.095f, barrelY, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.014f, 0.008f, 0.014f), matBrass);
            MakePart(PrimitiveType.Cube, "NeedleGuardTop",    root, new Vector3(-0.125f, barrelY + 0.0075f, 0f), Vector3.zero, new Vector3(0.054f, 0.0022f, 0.005f), matSteel);
            MakePart(PrimitiveType.Cube, "NeedleGuardBottom", root, new Vector3(-0.125f, barrelY - 0.0075f, 0f), Vector3.zero, new Vector3(0.054f, 0.0022f, 0.005f), matSteel);
            MakePart(PrimitiveType.Cylinder, "NeedleGuardRing", root, new Vector3(-0.150f, barrelY, 0f), new Vector3(0f, 0f, 90f), new Vector3(0.017f, 0.0022f, 0.017f), matSteel);

            // 5. Only attach vacuum needle if Tool_VacuumGauge is visible (hidden by default to remove oversized yellow steampunk dial).
            Transform vacGauge = FindChildRecursive(transform, "Tool_VacuumGauge");
            if (vacGauge != null && vacGauge.TryGetComponent<Renderer>(out var vacRend) && vacRend.enabled)
            {
                _vacuumNeedlePivot = new GameObject("VacuumNeedlePivot").transform;
                _vacuumNeedlePivot.SetParent(vacGauge, false);
                _vacuumNeedlePivot.localPosition = new Vector3(0f, 0f, -0.0025f);
                _vacuumNeedlePivot.localRotation = Quaternion.Euler(0f, 0f, 120f);
                MakePart(PrimitiveType.Cube, "VacNeedleArm", _vacuumNeedlePivot, new Vector3(0f, 0.0075f, 0f), Vector3.zero, new Vector3(0.0018f, 0.016f, 0.001f), matNeedleTip);
                MakePart(PrimitiveType.Cylinder, "VacNeedlePin", vacGauge, new Vector3(0f, 0f, -0.003f), new Vector3(90f, 0f, 0f), new Vector3(0.0045f, 0.0014f, 0.0045f), matBrass);
            }
        }

        private void SetFillAndPlunger(float fill01)
        {
            _fillAmount01 = Mathf.Clamp01(fill01);

            if (_vialLiquid != null && _vialLiquidRenderer != null)
            {
                bool show = _fillAmount01 > 0.015f;
                _vialLiquidRenderer.enabled = show;
                if (show)
                {
                    float len = Mathf.Max(0.002f, _vialMaxLength * _fillAmount01);
                    // Unity primitive Cylinder has height 2.0 along its local Y (rotated 90 Z -> world/parent X).
                    Vector3 p = _vialLiquid.localPosition;
                    p.x = _vialInletX + len * 0.5f;
                    _vialLiquid.localPosition = p;
                    _vialLiquid.localScale = new Vector3(0.027f, len * 0.5f, 0.027f);
                }
            }

            if (_plungerPivot != null)
            {
                // Retract smoothly backward (+X) by 38 mm during the blood draw.
                Vector3 p = _plungerPivot.localPosition;
                p.x = _plungerRestX + _fillAmount01 * 0.038f;
                _plungerPivot.localPosition = p;
            }

            if (_vacuumNeedlePivot != null)
            {
                float angle = Mathf.Lerp(120f, -110f, _fillAmount01);
                _vacuumNeedlePivot.localRotation = Quaternion.Euler(0f, 0f, angle);
            }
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

        private static Transform FindChildRecursive(Transform root, string targetName)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == targetName) return t;
            return null;
        }

        protected override void OnPickedUp()
        {
            if (TestQuotaManager.Instance != null)
            {
                TestQuotaManager.Instance.OnMinerCaseStarted -= HandleNewMinerCase;
                TestQuotaManager.Instance.OnMinerCaseStarted += HandleNewMinerCase;
            }
            ResetState();
            SetFillAndPlunger(0f);
        }

        protected override void OnReturned()
        {
            ResetState();
            SetFillAndPlunger(0f);
        }

        private void ResetState()
        {
            StopDrawAudio();
            _mode = DisplayMode.None;
            _samplingTarget = null;
            _sampleTimer = 0f;
            _displayTimer = 0f;
        }

        public override void TickHeld(float dt, bool operatePressed, bool operateHeld, bool operateReleased)
        {
            if (IsTransitioning) return;

            if (_mode == DisplayMode.Sampling)
            {
                if (_samplingTarget == null || !HasDirectAccessTo(_samplingTarget, directAccessRange + 0.35f))
                {
                    ShowAccessWarning();
                    SetFillAndPlunger(0f);
                    return;
                }

                _sampleTimer += dt;
                float progress = Mathf.Clamp01(_sampleTimer / Mathf.Max(0.1f, sampleDurationSeconds));
                // Smooth mechanical suction fill & plunger retraction.
                SetFillAndPlunger(Mathf.SmoothStep(0f, 1f, progress));

                // Subtle syringe-draw micro-jitter during active extraction.
                float t = Time.time;
                transform.localPosition = holdLocalPosition + new Vector3(
                    Mathf.Sin(t * 58f) * 0.0007f,
                    Mathf.Cos(t * 64f) * 0.0007f,
                    0.016f * progress);
                transform.localRotation = Quaternion.Euler(holdLocalEuler + new Vector3(-2.5f * progress, 0f, 0f));

                if (_sampleTimer >= Mathf.Max(0.1f, sampleDurationSeconds))
                {
                    var profile = _samplingTarget.GetDiagnosticProfile();
                    _lastResult = profile != null ? profile.BloodState : BloodState.Clear;
                    var completedTarget = _samplingTarget;
                    _samplingTarget = null;
                    _mode = DisplayMode.Result;
                    _displayTimer = resultDisplaySeconds;
                    SetFillAndPlunger(1f);
                    transform.localPosition = holdLocalPosition;
                    transform.localRotation = Quaternion.Euler(holdLocalEuler);
                    ProceduralAudio.Play2D(ProceduralAudio.ThermalLockChime(), 0.22f);
                    if (Controller != null)
                        Controller.TriggerRecoil(new Vector3(0f, 0.005f, 0.010f), new Vector3(-3.2f, 0.8f, 0f));
                    OnBloodSampleComplete?.Invoke(completedTarget, _lastResult);
                }
                return;
            }

            // Smoothly return pose when not actively sampling.
            transform.localPosition = Vector3.Lerp(transform.localPosition, holdLocalPosition, 1f - Mathf.Exp(-10f * dt));
            transform.localRotation = Quaternion.Slerp(transform.localRotation, Quaternion.Euler(holdLocalEuler), 1f - Mathf.Exp(-10f * dt));

            if (_mode == DisplayMode.Result || _mode == DisplayMode.BlockedOrFar)
            {
                _displayTimer -= dt;
                if (_displayTimer <= 0f)
                {
                    _mode = DisplayMode.None;
                    SetFillAndPlunger(0f);
                }
            }

            if (operatePressed)
            {
                MinerSubject directMiner = FindMinerForBloodDraw(out bool blockedOrTooFar);
                if (directMiner != null)
                {
                    if (TestQuotaManager.Instance != null && !TestQuotaManager.Instance.TryUseTool(DiagnosticChannel.Blood))
                    {
                        return;
                    }
                    _samplingTarget = directMiner;
                    _sampleTimer = 0f;
                    _mode = DisplayMode.Sampling;
                    SetFillAndPlunger(0f);
                    EnsureDrawSource();
                    if (_drawSource != null) { _drawPaused = false; _drawSource.Stop(); _drawSource.Play(); }
                    if (Controller != null)
                        Controller.TriggerRecoil(new Vector3(0f, -0.005f, 0.012f), new Vector3(2.4f, 0f, -1.0f));
                    OnBloodSampleStart?.Invoke(this, directMiner);
                }
                else if (blockedOrTooFar)
                {
                    ShowAccessWarning();
                }
            }
        }

        private void ShowAccessWarning()
        {
            StopDrawAudio();
            _samplingTarget = null;
            _sampleTimer = 0f;
            _mode = DisplayMode.BlockedOrFar;
            _displayTimer = warningDisplaySeconds;
        }

        private MinerSubject FindMinerForBloodDraw(out bool blockedOrTooFar)
        {
            blockedOrTooFar = false;
            Transform cam = Controller != null ? Controller.CameraTransform : (Camera.main != null ? Camera.main.transform : transform);
            if (cam == null) return null;

            Vector3 origin = cam.position;
            Vector3 dir = cam.forward;

            float obstacleDist = FindNearestSolidObstacleDistance(origin, dir, promptCheckRange);

            MinerSubject aimedMiner = null;
            float minerDist = float.MaxValue;
            var hits = Physics.SphereCastAll(origin, sphereCastRadius, dir, promptCheckRange, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                if (h.collider == null) continue;
                var m = h.collider.GetComponentInParent<MinerSubject>();
                if (m != null && h.distance < minerDist)
                {
                    minerDist = h.distance;
                    aimedMiner = m;
                }
            }

            if (aimedMiner == null)
            {
                var sm = ShiftManager.Instance;
                var current = sm != null ? sm.CurrentMiner : null;
                if (current != null)
                {
                    Vector3 chest = current.transform.position + Vector3.up * 1.15f;
                    Vector3 toChest = chest - origin;
                    float dist = toChest.magnitude;
                    if (dist <= promptCheckRange && dist > 0.1f && Vector3.Dot(dir, toChest / dist) >= 0.92f)
                    {
                        aimedMiner = current;
                        minerDist = dist;
                    }
                }
            }

            if (aimedMiner == null)
            {
                if (ShiftManager.Instance != null && ShiftManager.Instance.CurrentMiner != null)
                    blockedOrTooFar = true;
                return null;
            }

            bool obstructed = obstacleDist < minerDist - 0.05f || !HasUnobstructedLineToMiner(origin, aimedMiner);
            if (minerDist > directAccessRange || obstructed)
            {
                blockedOrTooFar = true;
                return null;
            }

            return aimedMiner;
        }

        private bool HasDirectAccessTo(MinerSubject miner, float maxRange)
        {
            if (miner == null) return false;
            Transform cam = Controller != null ? Controller.CameraTransform : (Camera.main != null ? Camera.main.transform : transform);
            if (cam == null) return false;

            Vector3 chest = miner.transform.position + Vector3.up * 1.15f;
            float dist = Vector3.Distance(cam.position, chest);
            return dist <= maxRange && HasUnobstructedLineToMiner(cam.position, miner);
        }

        private bool HasUnobstructedLineToMiner(Vector3 origin, MinerSubject miner)
        {
            Vector3 targetPoint = miner.transform.position + Vector3.up * 1.15f;
            Vector3 delta = targetPoint - origin;
            float dist = delta.magnitude;
            if (dist <= 0.05f) return true;

            float obstacle = FindNearestSolidObstacleDistance(origin, delta / dist, dist);
            return obstacle >= dist - 0.08f;
        }

        private float FindNearestSolidObstacleDistance(Vector3 origin, Vector3 dir, float maxDist)
        {
            float nearest = maxDist;
            var solidHits = Physics.RaycastAll(origin, dir, maxDist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < solidHits.Length; i++)
            {
                var h = solidHits[i];
                if (h.collider == null || h.transform.IsChildOf(transform)) continue;
                if (h.collider.gameObject.layer == IgnoreRaycastLayer) continue;
                if (h.collider.GetComponentInParent<MinerSubject>() != null) continue;
                if (h.distance < nearest) nearest = h.distance;
            }
            return nearest;
        }

        public override void DrawToolGui(float W, float H, float px, float dim, Font hudFont)
        {
            if (_mode == DisplayMode.None) return;

            if (_readoutStyle == null)
            {
                _readoutStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = false,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    clipping = TextClipping.Overflow
                };
                if (hudFont != null) _readoutStyle.font = hudFont;
            }

            string text;
            Color col;
            float alpha = 1f;

            switch (_mode)
            {
                case DisplayMode.Sampling:
                    text = GameText.BloodSampling;
                    col = WarmAmber;
                    break;
                case DisplayMode.Result:
                    text = ResultLabel(_lastResult);
                    col = ResultColor(_lastResult);
                    alpha = Mathf.Clamp01(_displayTimer / 0.45f);
                    break;
                default:
                    text = GameText.BloodNeedDirectAccess;
                    col = Cream;
                    alpha = Mathf.Clamp01(_displayTimer / 0.35f) * 0.85f;
                    break;
            }

            float cx = W * 0.5f;
            float y = H * 0.5f + 54f;
            DrawFramelessLabel(new Rect(cx - 280f, y, 560f, 22f), text, _readoutStyle, new Color(col.r, col.g, col.b, alpha * 0.94f * dim), px);

            if (_mode == DisplayMode.Sampling)
            {
                float progress = Mathf.Clamp01(_sampleTimer / Mathf.Max(0.1f, sampleDurationSeconds));
                float bw = 124f;
                var track = new Rect(cx - bw * 0.5f, y + 26f, bw, 2f);
                GUI.color = new Color(Cream.r, Cream.g, Cream.b, 0.22f * dim);
                GUI.DrawTexture(track, Texture2D.whiteTexture);
                GUI.color = new Color(WarmAmber.r, WarmAmber.g, WarmAmber.b, 0.90f * dim);
                GUI.DrawTexture(new Rect(track.x, track.y, track.width * progress, track.height), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
        }

        private static string ResultLabel(BloodState state)
        {
            switch (state)
            {
                case BloodState.OccupationalTrace: return GameText.BloodOccupationalTrace;
                case BloodState.NeurotoxinPositive: return GameText.BloodNeurotoxinPositive;
                default: return GameText.BloodClear;
            }
        }

        private static Color ResultColor(BloodState state)
        {
            switch (state)
            {
                case BloodState.OccupationalTrace: return WarmAmber;
                case BloodState.NeurotoxinPositive: return RustRed;
                default: return CrtGreen;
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
    }
}
