using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Manages the player's FPS hand socket, smooth walk bob / look sway, pickup/swap/return
    /// (<c>E</c> / <c>LMB</c> / <c>Q</c>), and runtime auto-wiring of the side-table Thermal Scanner
    /// (<c>BioScanner</c>) and UV Inspection Light (<c>UVScanner</c>) without modifying the blood extractor.
    /// </summary>
    [DisallowMultipleComponent]
    public class HandheldToolController : MonoBehaviour
    {
        private const float MinScale = 0.8f;
        private const float BottomMargin = 28f;

        public static HandheldToolController Active { get; private set; }

        [Header("References")]
        [SerializeField] private PlayerController player;
        [SerializeField] private Transform handSocket;

        [Header("Hand Motion (Subtle Analog Feel)")]
        [SerializeField] private float walkBobAmountY = 0.008f;
        [SerializeField] private float walkBobAmountX = 0.006f;
        [SerializeField] private float walkBobSpeed = 7.5f;
        [SerializeField] private float lookSwayAmount = 0.009f;
        [SerializeField] private float lookSwayMax = 0.022f;
        [SerializeField] private float swaySmooth = 9f;

        private HandheldToolBase _heldTool;
        private Vector3 _swayOffset;
        private float _bobPhase;
        private Font _hudFont;
        private GUIStyle _hintStyle;
        private static readonly GUIContent Gc = new GUIContent();
        private static readonly Color Bone = new Color(0.82f, 0.80f, 0.74f);
        private static readonly Color Amber = new Color(0.84f, 0.64f, 0.30f);

        public HandheldToolBase HeldTool => _heldTool;
        public PlayerController Player => player;
        public Transform CameraTransform => player != null && player.CameraRoot != null ? player.CameraRoot : (Camera.main != null ? Camera.main.transform : transform);
        public Transform HandSocket => handSocket;

        /// <summary>Gets or attaches the controller on the player object.</summary>
        public static HandheldToolController GetOrAttach(PlayerController pc)
        {
            if (pc == null) return Active;
            var ctrl = pc.GetComponent<HandheldToolController>();
            if (ctrl == null) ctrl = pc.gameObject.AddComponent<HandheldToolController>();
            return ctrl;
        }

        private void Awake()
        {
            Active = this;
            if (player == null) player = GetComponent<PlayerController>();
            if (player == null) player = GetComponentInParent<PlayerController>();
            EnsureHandSocket();
            LoadFont();
            // Ensure global UV uniforms start completely zeroed (100% invisible when UV is off).
            UVScannerTool.ResetGlobalUVUniforms();
        }

        private void Start()
        {
            BootstrapSideTableTools();
        }

        private void OnDestroy()
        {
            if (Active == this) Active = null;
            UVScannerTool.ResetGlobalUVUniforms();
        }

        private void EnsureHandSocket()
        {
            if (handSocket != null) return;
            Transform cam = CameraTransform;
            var existing = cam != null ? cam.Find("ToolHandSocket") : null;
            if (existing != null)
            {
                handSocket = existing;
                return;
            }
            var go = new GameObject("ToolHandSocket");
            if (cam != null) go.transform.SetParent(cam, false);
            else go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            handSocket = go.transform;
        }

        private void LoadFont()
        {
            _hudFont = Resources.Load<Font>(HudOverlay.HudFontResource);
#if UNITY_EDITOR
            if (_hudFont == null) _hudFont = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(HudOverlay.HudFontPath);
#endif
        }

        /// <summary>
        /// Picks up <paramref name="tool"/> from the side table. If another tool is currently held,
        /// docks the current tool cleanly back to its exact table slot first.
        /// </summary>
        public void PickUp(HandheldToolBase tool)
        {
            if (tool == null || tool == _heldTool) return;
            EnsureHandSocket();

            if (_heldTool != null)
            {
                var previous = _heldTool;
                _heldTool = null;
                previous.BeginReturn(false);
            }

            _heldTool = tool;
            _heldTool.BeginEquip(this, handSocket);
            ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.14f);
        }

        /// <summary>Returns the currently held tool cleanly back to its side-table dock.</summary>
        public void ReturnHeldTool(bool instant = false)
        {
            if (_heldTool == null) return;
            var prev = _heldTool;
            _heldTool = null;
            prev.BeginReturn(instant);
            if (!instant) ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.12f);
        }

        private void Update()
        {
            if (PauseMenuOverlay.IsPaused || Time.timeScale <= 0.0001f) return;
            if (MainMenuOverlay.IsOpen || WakeUpIntroSequence.IsPlaying || NarrativeDocumentOverlay.IsOpen || EndingSequenceController.IsEndingActive) return;

            UpdateHandSocketMotion();

            if (_heldTool == null) return;
            if (player != null && player.Frozen)
            {
                _heldTool.TickHeld(Time.deltaTime, false, false, true);
                return;
            }

            var kb = Keyboard.current;
            var mouse = Mouse.current;

            if (kb != null && kb.qKey.wasPressedThisFrame && !_heldTool.IsTransitioning)
            {
                ReturnHeldTool();
                return;
            }

            bool locked = Cursor.lockState == CursorLockMode.Locked;
            bool pressed = locked && mouse != null && mouse.leftButton.wasPressedThisFrame;
            bool held = locked && mouse != null && mouse.leftButton.isPressed;
            bool released = !locked || (mouse != null && mouse.leftButton.wasReleasedThisFrame);

            _heldTool.TickHeld(Time.deltaTime, pressed, held, released);
        }

        private void UpdateHandSocketMotion()
        {
            if (handSocket == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 targetBob = Vector3.zero;
            if (player != null && player.IsMoving && !player.IsAirborne)
            {
                float speedScale = player.IsSprinting ? 1.35f : (player.IsCrouched ? 0.55f : 1.0f);
                _bobPhase += dt * walkBobSpeed * speedScale;
                targetBob.x = Mathf.Cos(_bobPhase) * walkBobAmountX * speedScale;
                targetBob.y = Mathf.Abs(Mathf.Sin(_bobPhase)) * -walkBobAmountY * speedScale;
            }
            else
            {
                // Subtle idle breathing drift
                _bobPhase += dt * 1.4f;
                targetBob.y = Mathf.Sin(_bobPhase) * 0.0018f;
            }

            Vector3 targetSway = Vector3.zero;
            var mouse = Mouse.current;
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked && (player == null || !player.Frozen))
            {
                Vector2 md = mouse.delta.ReadValue();
                targetSway.x = Mathf.Clamp(-md.x * lookSwayAmount * 0.025f, -lookSwayMax, lookSwayMax);
                targetSway.y = Mathf.Clamp(-md.y * lookSwayAmount * 0.025f, -lookSwayMax, lookSwayMax);
            }

            _swayOffset = Vector3.Lerp(_swayOffset, targetBob + targetSway, 1f - Mathf.Exp(-swaySmooth * dt));
            // Keep Z strictly >= 0 so the held tool can never sway backwards into the camera near clip plane.
            _swayOffset.z = 0f;
            handSocket.localPosition = _swayOffset;
        }

        private void OnGUI()
        {
            if (_heldTool == null || Event.current.type != EventType.Repaint) return;
            if (MainMenuOverlay.IsOpen || WakeUpIntroSequence.IsPlaying || NarrativeDocumentOverlay.IsOpen || EndingSequenceController.IsEndingActive) return;
            float dim = 1f - PauseMenuOverlay.OpenAmount;
            if (dim <= 0.01f) return;

            var sm = ShiftManager.Instance;
            if (sm != null && (sm.Phase == ShiftPhase.Complete || sm.Phase == ShiftPhase.Failed)) return;

            float sc = Mathf.Max(MinScale, Screen.height / 1080f);
            var savedMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));
            float W = Screen.width / sc;
            float H = Screen.height / sc;
            float px = 1f / sc;

            _heldTool.DrawToolGui(W, H, px, dim, _hudFont);
            DrawHeldControlHint(W, H, px, dim);

            GUI.matrix = savedMatrix;
            GUI.color = Color.white;
        }

        private void DrawHeldControlHint(float W, float H, float px, float dim)
        {
            if (_hintStyle == null)
            {
                _hintStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = false,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    clipping = TextClipping.Overflow
                };
                if (_hudFont != null) _hintStyle.font = _hudFont;
            }

            string hint = _heldTool.HeldControlHint;
            if (string.IsNullOrEmpty(hint)) return;

            Gc.text = hint;
            float tw = _hintStyle.CalcSize(Gc).x + 8f;
            float x = (W - tw) * 0.5f;
            float y = H - BottomMargin - 46f;
            var r = new Rect(x, y, tw, 18f);

            var old = _hintStyle.normal.textColor;
            GUI.color = Color.white;
            float d = Mathf.Max(1f, px);
            _hintStyle.normal.textColor = new Color(0f, 0f, 0f, 0.65f * dim);
            GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), Gc, _hintStyle);
            _hintStyle.normal.textColor = new Color(Bone.r, Bone.g, Bone.b, 0.72f * dim);
            GUI.Label(r, Gc, _hintStyle);
            _hintStyle.normal.textColor = old;
        }

        // ------------------------------------------------------------ Side-table runtime auto-wiring
        /// <summary>
        /// Ensures the side-table Thermal Scanner (<c>BioScanner</c>), UV Inspection Light (<c>UVScanner</c>),
        /// and Blood Extractor (<c>BloodExtractor</c>) are interactable in <c>Ward0_Map.unity</c>
        /// while preserving their exact table dock transforms.
        /// </summary>
        private void BootstrapSideTableTools()
        {
            GameObject bioScanner = GameObject.Find("BioScanner");

            // 1. Wire ThermalScannerTool onto existing BioScanner if not already present.
            var existingThermal = FindFirstObjectByType<ThermalScannerTool>();
            if (existingThermal == null && bioScanner != null)
            {
                EnsurePickupCollider(bioScanner, new Vector3(0.02f, 0.22f, -0.01f), new Vector3(0.36f, 0.42f, 0.18f));
                var thermal = bioScanner.AddComponent<ThermalScannerTool>();
                thermal.ConfigureBase(
                    HandheldToolKind.ThermalScanner,
                    "Thermal Scanner",
                    new Vector3(0.18f, -0.34f, 0.44f),
                    new Vector3(6f, -18f, 2f),
                    Vector3.one * 0.80f);
                thermal.CaptureDockPose(true);
                thermal.RefreshDockColliders();
            }

            // 2. Ensure a dedicated handheld UV Inspection Light rests on the side table beside BioScanner.
            var existingUV = FindFirstObjectByType<UVScannerTool>();
            if (existingUV == null)
            {
                SpawnIndustrialUVLamp(bioScanner);
            }

            // 3. Wire BloodExtractorTool onto existing side-table BloodExtractor if not already present.
            GameObject bloodExtractor = GameObject.Find("BloodExtractor");
            var existingBlood = FindFirstObjectByType<BloodExtractorTool>();
            if (existingBlood == null && bloodExtractor != null)
            {
                EnsurePickupCollider(bloodExtractor, new Vector3(0.02f, 0.15f, 0.0f), new Vector3(0.38f, 0.30f, 0.20f));
                var blood = bloodExtractor.AddComponent<BloodExtractorTool>();
                blood.ConfigureBase(
                    HandheldToolKind.BloodExtractor,
                    "Blood Extractor",
                    new Vector3(0.22f, -0.30f, 0.42f),
                    new Vector3(4f, 82f, 0f),
                    Vector3.one * 0.85f);
                blood.CaptureDockPose(true);
                blood.RefreshDockColliders();
            }
        }

        private static void EnsurePickupCollider(GameObject go, Vector3 center, Vector3 size)
        {
            if (go.GetComponentInChildren<Collider>(true) != null) return;
            var bc = go.AddComponent<BoxCollider>();
            bc.center = center;
            bc.size = size;
        }

        /// <summary>
        /// Builds a compact analog-industrial handheld UV Inspection Lamp on the side table beside
        /// <c>BioScanner</c> (at x = -2.35, z = 1.36, leaving <c>BloodExtractor</c> untouched),
        /// reusing the existing <c>Tool*</c> materials from <c>BioScanner</c> so it matches the booth aesthetic.
        /// </summary>
        private static void SpawnIndustrialUVLamp(GameObject bioScanner)
        {
            var matMap = CollectToolMaterials(bioScanner);
            Material matShellDark = GetOrFallbackMat(matMap, "ToolShellDark", new Color(0.09f, 0.09f, 0.095f), 0.7f, 0.4f);
            Material matBlack = GetOrFallbackMat(matMap, "ToolBlack", new Color(0.03f, 0.03f, 0.035f), 0.1f, 0.3f);
            Material matSteel = GetOrFallbackMat(matMap, "ToolSteel", new Color(0.45f, 0.45f, 0.43f), 0.9f, 0.55f);
            Material matBrass = GetOrFallbackMat(matMap, "ToolBrass", new Color(0.50f, 0.37f, 0.15f), 0.85f, 0.5f);
            Material matRed = GetOrFallbackMat(matMap, "ToolRed", new Color(0.50f, 0.05f, 0.04f), 0.4f, 0.4f);
            Material matUV = GetOrFallbackMat(matMap, "ToolUV", new Color(0.14f, 0.06f, 0.32f), 0.2f, 0.7f);

            var root = new GameObject("UVScanner");
            if (bioScanner != null)
            {
                root.transform.SetParent(bioScanner.transform.parent, false);
                // Side table surface is at y = bioScanner.position.y (30.826). Place UV lamp cleanly between BioScanner (-2.65) and BloodExtractor (-2.07), slightly forward on the table.
                Vector3 basePos = bioScanner.transform.position;
                root.transform.position = new Vector3(basePos.x + 0.30f, basePos.y + 0.038f, basePos.z - 0.13f);
                root.transform.rotation = Quaternion.Euler(0f, 22f, 0f);
            }
            else
            {
                root.transform.position = new Vector3(-2.35f, 30.864f, 1.35f);
                root.transform.rotation = Quaternion.Euler(0f, 22f, 0f);
            }

            // Build compact industrial inspection torch oriented with emitter along +Z.
            var body = new GameObject("Body");
            body.transform.SetParent(root.transform, false);

            // Handle barrel (ribbed matte black rubber)
            MakePart(PrimitiveType.Cylinder, "Grip", body.transform, new Vector3(0f, 0f, -0.045f), new Vector3(90f, 0f, 0f), new Vector3(0.038f, 0.078f, 0.038f), matBlack);
            // Grip end cap (dark steel)
            MakePart(PrimitiveType.Cylinder, "EndCap", body.transform, new Vector3(0f, 0f, -0.126f), new Vector3(90f, 0f, 0f), new Vector3(0.042f, 0.012f, 0.042f), matShellDark);
            // Steel collar ring
            MakePart(PrimitiveType.Cylinder, "Collar", body.transform, new Vector3(0f, 0f, 0.036f), new Vector3(90f, 0f, 0f), new Vector3(0.048f, 0.014f, 0.048f), matSteel);
            // Lamp head housing (dark steel)
            MakePart(PrimitiveType.Cylinder, "HeadHousing", body.transform, new Vector3(0f, 0f, 0.074f), new Vector3(90f, 0f, 0f), new Vector3(0.068f, 0.034f, 0.068f), matShellDark);
            // Brass retaining bezel
            MakePart(PrimitiveType.Cylinder, "BrassBezel", body.transform, new Vector3(0f, 0f, 0.106f), new Vector3(90f, 0f, 0f), new Vector3(0.072f, 0.008f, 0.072f), matBrass);
            // Recessed UV lens disc (renderer assigned to UVScannerTool to toggle emission!)
            var lensGo = MakePart(PrimitiveType.Cylinder, "UVLens", body.transform, new Vector3(0f, 0f, 0.109f), new Vector3(90f, 0f, 0f), new Vector3(0.056f, 0.004f, 0.056f), matUV);
            // Top switch housing + red thumb toggle
            MakePart(PrimitiveType.Cube, "SwitchGuard", body.transform, new Vector3(0f, 0.024f, 0.012f), Vector3.zero, new Vector3(0.022f, 0.014f, 0.034f), matShellDark);
            MakePart(PrimitiveType.Cube, "ToggleButton", body.transform, new Vector3(0f, 0.032f, 0.012f), Vector3.zero, new Vector3(0.012f, 0.009f, 0.016f), matRed);

            // Emitter anchor at nozzle (+Z)
            var nozzle = new GameObject("UVNozzle");
            nozzle.transform.SetParent(root.transform, false);
            nozzle.transform.localPosition = new Vector3(0f, 0f, 0.116f);
            nozzle.transform.localRotation = Quaternion.identity;

            // Pickup collider on root
            var bc = root.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, 0.004f, -0.005f);
            bc.size = new Vector3(0.10f, 0.09f, 0.28f);

            var uvTool = root.AddComponent<UVScannerTool>();
            uvTool.ConfigureBase(
                HandheldToolKind.UVLight,
                "UV Light",
                new Vector3(0.20f, -0.17f, 0.36f),
                new Vector3(4f, -6f, 0f),
                Vector3.one);
            uvTool.BindRuntimeParts(nozzle.transform, lensGo.GetComponent<MeshRenderer>());
            uvTool.CaptureDockPose(true);
            uvTool.RefreshDockColliders();
        }

        private static GameObject MakePart(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
        {
            var g = GameObject.CreatePrimitive(type);
            g.name = name;
            var col = g.GetComponent<Collider>();
            if (col != null) DestroyImmediate(col);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localRotation = Quaternion.Euler(euler);
            g.transform.localScale = scale;
            var r = g.GetComponent<MeshRenderer>();
            if (r != null && mat != null)
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.On;
            }
            return g;
        }

        private static Dictionary<string, Material> CollectToolMaterials(GameObject bioScanner)
        {
            var map = new Dictionary<string, Material>();
            if (bioScanner == null) return map;
            foreach (var r in bioScanner.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials)
                    if (m != null && !map.ContainsKey(m.name)) map[m.name] = m;
            }
            return map;
        }

        private static Material GetOrFallbackMat(Dictionary<string, Material> map, string name, Color color, float metal, float smooth)
        {
            if (map.TryGetValue(name, out var found) && found != null) return found;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var m = new Material(shader) { name = name };
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Smoothness", smooth);
            return m;
        }
    }
}
