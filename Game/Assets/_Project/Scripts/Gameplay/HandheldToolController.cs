using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Manages the player's FPS hand socket, weighted breathing sway / footsteps walk bob / mouse
    /// inertia lag / trigger recoil, pickup/swap/return (<c>E</c> / <c>LMB</c> / <c>Q</c>), and
    /// runtime auto-wiring of the vintage side-table Thermal Scanner (<c>BioScanner</c>),
    /// Mine Inspection Wood's UV Lamp (<c>UVScanner</c>), and Stainless Vacutainer (<c>BloodExtractor</c>).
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

        [Header("Hand Motion (Weighted Analog Feel)")]
        [SerializeField] private float walkBobAmountY = 0.0095f;
        [SerializeField] private float walkBobAmountX = 0.0070f;
        [SerializeField] private float walkBobSpeed = 7.4f;
        [SerializeField] private float lookSwayAmount = 0.010f;
        [SerializeField] private float lookSwayMax = 0.022f;
        [SerializeField] private float lookRotSwayMax = 3.2f;
        [SerializeField] private float swaySmooth = 8.5f;

        private HandheldToolBase _heldTool;
        private Vector3 _swayPos;
        private Vector3 _swayEuler;
        private Vector3 _recoilPos;
        private Vector3 _recoilPosVel;
        private Vector3 _recoilEuler;
        private Vector3 _recoilEulerVel;
        private float _bobPhase;
        private float _breathPhase;

        private Font _hudFont;
        private GUIStyle _hintStyle;
        private static readonly GUIContent Gc = new GUIContent();
        private static readonly Color Cream = new Color(0.867f, 0.839f, 0.773f); // #DDD6C5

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

        /// <summary>Applies a small damped mechanical recoil kick when operating triggers, switches, or syringes.</summary>
        public void TriggerRecoil(Vector3 posKick, Vector3 eulerKick)
        {
            // Keep Z strictly >= 0 so recoil never pulls a tool into the camera near clip plane.
            posKick.z = Mathf.Max(0f, posKick.z);
            _recoilPosVel += posKick * 16f;
            _recoilEulerVel += eulerKick * 16f;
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

            _recoilPos = Vector3.zero;
            _recoilPosVel = Vector3.zero;
            _recoilEuler = Vector3.zero;
            _recoilEulerVel = Vector3.zero;

            _heldTool = tool;
            _heldTool.BeginEquip(this, handSocket);
            ProceduralAudio.Play2D(ProceduralAudio.ToolHandle(true), 0.34f);
        }

        /// <summary>Returns the currently held tool cleanly back to its side-table dock.</summary>
        public void ReturnHeldTool(bool instant = false)
        {
            if (_heldTool == null) return;
            var prev = _heldTool;
            _heldTool = null;
            prev.BeginReturn(instant);
            if (!instant) ProceduralAudio.Play2D(ProceduralAudio.ToolHandle(false), 0.36f);
        }

        private void Update()
        {
            if (PauseMenuOverlay.IsPaused || Time.timeScale <= 0.0001f) return;
            if (MainMenuOverlay.IsOpen || WakeUpIntroSequence.IsPlaying || NarrativeDocumentOverlay.IsOpen || NarrativeDocumentOverlay.ClosedFrame == Time.frameCount || EndingSequenceController.IsEndingActive) return;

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
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 0f) return;

            // 1. Subtle breathing sway (always present, gentle analog wrist drift)
            _breathPhase += dt * 1.45f;
            Vector3 breathPos = new Vector3(
                Mathf.Cos(_breathPhase * 0.5f) * 0.0012f,
                Mathf.Sin(_breathPhase) * 0.0020f,
                0f);
            Vector3 breathEuler = new Vector3(
                Mathf.Sin(_breathPhase) * 0.35f,
                0f,
                Mathf.Cos(_breathPhase * 0.5f) * 0.45f);

            // 2. Footsteps walk bob (synced with crouch / walk / sprint)
            Vector3 bobPos = Vector3.zero;
            Vector3 bobEuler = Vector3.zero;
            if (player != null && player.IsMoving && !player.IsAirborne)
            {
                float speedScale = player.IsSprinting ? 1.32f : (player.IsCrouched ? 0.52f : 1.0f);
                _bobPhase += dt * walkBobSpeed * speedScale;
                float sinB = Mathf.Sin(_bobPhase);
                float cosB = Mathf.Cos(_bobPhase);
                bobPos.x = cosB * walkBobAmountX * speedScale;
                bobPos.y = -Mathf.Abs(sinB) * walkBobAmountY * speedScale;
                bobEuler.z = -cosB * 1.15f * speedScale;
                bobEuler.x = Mathf.Abs(sinB) * 0.65f * speedScale;
            }

            // 3. Mouse inertia lag (positional + subtle rotational wrist lag)
            Vector3 lagPos = Vector3.zero;
            Vector3 lagEuler = Vector3.zero;
            var mouse = Mouse.current;
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked && (player == null || !player.Frozen))
            {
                Vector2 md = mouse.delta.ReadValue();
                lagPos.x = Mathf.Clamp(-md.x * lookSwayAmount * 0.025f, -lookSwayMax, lookSwayMax);
                lagPos.y = Mathf.Clamp(-md.y * lookSwayAmount * 0.025f, -lookSwayMax, lookSwayMax);
                lagEuler.y = Mathf.Clamp(-md.x * 0.08f, -lookRotSwayMax, lookRotSwayMax);
                lagEuler.x = Mathf.Clamp(md.y * 0.07f, -lookRotSwayMax * 0.8f, lookRotSwayMax * 0.8f);
                lagEuler.z = Mathf.Clamp(md.x * 0.06f, -lookRotSwayMax * 0.9f, lookRotSwayMax * 0.9f);
            }

            float k = 1f - Mathf.Exp(-swaySmooth * dt);
            _swayPos = Vector3.Lerp(_swayPos, breathPos + bobPos + lagPos, k);
            _swayEuler = Vector3.Lerp(_swayEuler, breathEuler + bobEuler + lagEuler, k);

            // 4. Critically-damped spring recoil recovery
            const float stiffness = 180f;
            const float damping = 22f;
            _recoilPosVel += (-_recoilPos * stiffness - _recoilPosVel * damping) * dt;
            _recoilPos += _recoilPosVel * dt;
            _recoilEulerVel += (-_recoilEuler * stiffness - _recoilEulerVel * damping) * dt;
            _recoilEuler += _recoilEulerVel * dt;

            // Strict clamp so no sway or recoil can ever push any tool into the camera near clip plane (0.04 m).
            Vector3 finalPos = _swayPos + _recoilPos;
            finalPos.x = Mathf.Clamp(finalPos.x, -0.036f, 0.036f);
            finalPos.y = Mathf.Clamp(finalPos.y, -0.036f, 0.036f);
            finalPos.z = Mathf.Clamp(finalPos.z, 0f, 0.042f);

            Vector3 finalEuler = _swayEuler + _recoilEuler;
            finalEuler.x = Mathf.Clamp(finalEuler.x, -8f, 8f);
            finalEuler.y = Mathf.Clamp(finalEuler.y, -8f, 8f);
            finalEuler.z = Mathf.Clamp(finalEuler.z, -8f, 8f);

            handSocket.localPosition = finalPos;
            handSocket.localRotation = Quaternion.Euler(finalEuler);
        }

        private void OnGUI()
        {
            if (_heldTool == null || Event.current.type != EventType.Repaint) return;
            if (MainMenuOverlay.IsOpen || WakeUpIntroSequence.IsPlaying || NarrativeDocumentOverlay.IsOpen || NarrativeDocumentOverlay.ClosedFrame == Time.frameCount || EndingSequenceController.IsEndingActive) return;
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

            float safeMargin = Mathf.Max(24f, 24f / sc);
            _heldTool.DrawToolGui(W, H, px, dim, _hudFont);
            DrawHeldControlHint(W, H, safeMargin, px, dim);

            GUI.matrix = savedMatrix;
            GUI.color = Color.white;
        }

        private void DrawHeldControlHint(float W, float H, float safeMargin, float px, float dim)
        {
            if (_hintStyle == null)
            {
                _hintStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 11,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0),
                    clipping = TextClipping.Overflow
                };
                if (_hudFont != null) _hintStyle.font = _hudFont;
            }

            string hint = _heldTool.HeldControlHint;
            if (string.IsNullOrEmpty(hint)) return;

            Gc.text = hint;
            float maxW = Mathf.Max(120f, W - safeMargin * 2f);
            float tw = Mathf.Min(_hintStyle.CalcSize(Gc).x + 8f, maxW);
            float th = Mathf.Max(18f, _hintStyle.CalcHeight(Gc, tw));
            float x = Mathf.Max(safeMargin, (W - tw) * 0.5f);
            float y = H - BottomMargin - 46f - Mathf.Max(0f, th - 18f);
            var r = new Rect(x, y, tw, th);

            var old = _hintStyle.normal.textColor;
            GUI.color = Color.white;
            float d = Mathf.Max(1f, px);
            _hintStyle.normal.textColor = new Color(0f, 0f, 0f, 0.65f * dim);
            GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), Gc, _hintStyle);
            _hintStyle.normal.textColor = new Color(Cream.r, Cream.g, Cream.b, 0.72f * dim);
            GUI.Label(r, Gc, _hintStyle);
            _hintStyle.normal.textColor = old;
        }

        // ------------------------------------------------------------ Side-table runtime auto-wiring
        /// <summary>
        /// Ensures the side-table Thermal Scanner (<c>BioScanner</c>), Vintage Wood's UV Lamp (<c>UVScanner</c>),
        /// and Stainless Vacutainer (<c>BloodExtractor</c>) are interactable in <c>Ward0_Map.unity</c>
        /// while preserving clean, non-overlapping table dock positions.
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
                if (thermal.UsingThirdPartyMultimeter)
                {
                    thermal.ConfigureBase(
                        HandheldToolKind.ThermalScanner,
                        "Thermal Scanner",
                        new Vector3(0.19f, -0.22f, 0.40f),
                        new Vector3(8f, -14f, 1f),
                        Vector3.one);
                }
                else
                {
                    thermal.ConfigureBase(
                        HandheldToolKind.ThermalScanner,
                        "Thermal Scanner",
                        new Vector3(0.18f, -0.34f, 0.44f),
                        new Vector3(6f, -18f, 2f),
                        Vector3.one * 0.80f);
                }
                thermal.CaptureDockPose(true);
                thermal.RefreshDockColliders();
            }

            // 2. Build the vintage Mine Inspection / Wood's UV Lamp beside BioScanner on the side table.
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
        /// Spawns the handheld UV Inspection Lamp on the side table cleanly between <c>BioScanner</c>
        /// and <c>BloodExtractor</c>, prioritizing the downloaded CC0 Poly Haven <c>signal_flashlight_2k.fbx</c>
        /// (with 2K URP Lit PBR textures, animated slide switch, and muted violet Wood's lens emission),
        /// falling back cleanly to the procedural ribbed cast-metal lamp if the FBX is absent.
        /// </summary>
        private static void SpawnIndustrialUVLamp(GameObject bioScanner)
        {
            if (TrySpawnThirdPartyUVFlashlight(bioScanner))
                return;

            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material matCastIron = CreateMat(shader, "UV_CastIron",      new Color(0.11f, 0.115f, 0.12f), 0.72f, 0.28f);
            Material matOlive    = CreateMat(shader, "UV_WornOlive",     new Color(0.21f, 0.22f, 0.18f),  0.30f, 0.24f);
            Material matRubber   = CreateMat(shader, "UV_KnurledRubber", new Color(0.055f, 0.055f, 0.06f),0.05f, 0.18f);
            Material matSteel    = CreateMat(shader, "UV_DarkSteelWire", new Color(0.24f, 0.25f, 0.25f),  0.88f, 0.38f);
            Material matBrass    = CreateMat(shader, "UV_TarnishedBrass",new Color(0.50f, 0.37f, 0.16f),  0.86f, 0.42f);
            Material matToggle   = CreateMat(shader, "UV_SwitchMetal",   new Color(0.55f, 0.54f, 0.50f),  0.92f, 0.48f);
            Material matUVLens   = CreateMat(shader, "UV_WoodsGlass",    new Color(0.12f, 0.05f, 0.26f),  0.12f, 0.68f);

            var root = new GameObject("UVScanner");
            if (bioScanner != null)
            {
                root.transform.SetParent(bioScanner.transform.parent, false);
                Vector3 basePos = bioScanner.transform.position;
                // Rests cleanly on the table between BioScanner (-2.65) and BloodExtractor (-2.07), slightly forward.
                root.transform.position = new Vector3(basePos.x + 0.30f, basePos.y + 0.044f, basePos.z - 0.13f);
                root.transform.rotation = Quaternion.Euler(0f, 22f, 0f);
            }
            else
            {
                root.transform.position = new Vector3(-2.35f, 30.870f, 1.35f);
                root.transform.rotation = Quaternion.Euler(0f, 22f, 0f);
            }

            var body = new GameObject("Body").transform;
            body.SetParent(root.transform, false);

            // 1. Heavy cast-metal cylinder body + worn olive mid-barrel sleeve (oriented with lens along +Z)
            MakePart(PrimitiveType.Cylinder, "CastBarrelRear", body, new Vector3(0f, 0f, -0.048f), new Vector3(90f, 0f, 0f), new Vector3(0.066f, 0.066f, 0.066f), matOlive);
            MakePart(PrimitiveType.Cylinder, "CastBarrelFront", body, new Vector3(0f, 0f, 0.044f), new Vector3(90f, 0f, 0f), new Vector3(0.074f, 0.042f, 0.074f), matCastIron);

            // 6 raised machined cooling/grip ribs around the barrel
            for (int r = 0; r < 6; r++)
            {
                float rz = -0.095f + r * 0.022f;
                MakePart(PrimitiveType.Cylinder, "BarrelRib_" + r, body, new Vector3(0f, 0f, rz), new Vector3(90f, 0f, 0f), new Vector3(0.072f, 0.0045f, 0.072f), matCastIron);
            }

            // Rear heavy knurled battery cap + brass lanyard loop
            MakePart(PrimitiveType.Cylinder, "BatteryEndCap", body, new Vector3(0f, 0f, -0.118f), new Vector3(90f, 0f, 0f), new Vector3(0.070f, 0.011f, 0.070f), matCastIron);
            MakePart(PrimitiveType.Cylinder, "BatteryCapBrass", body, new Vector3(0f, 0f, -0.131f), new Vector3(90f, 0f, 0f), new Vector3(0.048f, 0.005f, 0.048f), matBrass);
            MakePart(PrimitiveType.Cube,     "LanyardLoop", body, new Vector3(0f, -0.016f, -0.139f), Vector3.zero, new Vector3(0.018f, 0.004f, 0.012f), matSteel);

            // Subtle flat rubber stabilizer feet underneath so it rests naturally on the side table
            MakePart(PrimitiveType.Cube, "RestFootRear",  body, new Vector3(0f, -0.036f, -0.068f), Vector3.zero, new Vector3(0.044f, 0.010f, 0.016f), matRubber);
            MakePart(PrimitiveType.Cube, "RestFootFront", body, new Vector3(0f, -0.038f,  0.048f), Vector3.zero, new Vector3(0.050f, 0.010f, 0.016f), matRubber);

            // 2. Top knurled carry/grip handle (stanchions + arched bridge + ribbed rubber grip)
            MakePart(PrimitiveType.Cube,     "HandlePostRear",  body, new Vector3(0f, 0.050f, -0.078f), new Vector3(-12f, 0f, 0f), new Vector3(0.016f, 0.040f, 0.014f), matCastIron);
            MakePart(PrimitiveType.Cube,     "HandlePostFront", body, new Vector3(0f, 0.052f,  0.026f), new Vector3( 12f, 0f, 0f), new Vector3(0.016f, 0.038f, 0.014f), matCastIron);
            MakePart(PrimitiveType.Cylinder, "HandleBarCore",   body, new Vector3(0f, 0.070f, -0.026f), new Vector3(90f, 0f, 0f),  new Vector3(0.020f, 0.058f, 0.020f), matRubber);
            for (int k = 0; k < 5; k++)
            {
                float kz = -0.060f + k * 0.017f;
                MakePart(PrimitiveType.Cylinder, "HandleKnurl_" + k, body, new Vector3(0f, 0.070f, kz), new Vector3(90f, 0f, 0f), new Vector3(0.023f, 0.004f, 0.023f), matCastIron);
            }
            // Brass mounting bolts on stanchions
            MakePart(PrimitiveType.Cylinder, "PostBoltRear",  body, new Vector3(0f, 0.034f, -0.080f), new Vector3(0f, 0f, 90f), new Vector3(0.008f, 0.011f, 0.008f), matBrass);
            MakePart(PrimitiveType.Cylinder, "PostBoltFront", body, new Vector3(0f, 0.036f,  0.028f), new Vector3(0f, 0f, 90f), new Vector3(0.008f, 0.011f, 0.008f), matBrass);

            // 3. Tarnished brass lens collar + recessed dark-violet Wood's glass tube
            MakePart(PrimitiveType.Cylinder, "BrassLensCollar", body, new Vector3(0f, 0f, 0.088f), new Vector3(90f, 0f, 0f), new Vector3(0.084f, 0.012f, 0.084f), matBrass);
            MakePart(PrimitiveType.Cylinder, "LensHoodCup",     body, new Vector3(0f, 0f, 0.100f), new Vector3(90f, 0f, 0f), new Vector3(0.080f, 0.008f, 0.080f), matCastIron);
            var lensGo = MakePart(PrimitiveType.Cylinder, "UVLens", body, new Vector3(0f, 0f, 0.098f), new Vector3(90f, 0f, 0f), new Vector3(0.062f, 0.005f, 0.062f), matUVLens);

            // 4. Thin dark-steel wire protective cage around the front UV lens (6 wire ribs + 2 concentric guard rings)
            var cage = new GameObject("WireProtectiveCage").transform;
            cage.SetParent(body, false);
            const int wireCount = 6;
            const float cageRadius = 0.037f;
            for (int w = 0; w < wireCount; w++)
            {
                float ang = (w / (float)wireCount) * Mathf.PI * 2f + Mathf.PI / 6f;
                float wx = Mathf.Cos(ang) * cageRadius;
                float wy = Mathf.Sin(ang) * cageRadius;
                MakePart(PrimitiveType.Cylinder, "CageWire_" + w, cage, new Vector3(wx, wy, 0.114f), new Vector3(90f, 0f, 0f), new Vector3(0.0024f, 0.017f, 0.0024f), matSteel);
                // Front angled cross-rib toward the center ring
                float midX = wx * 0.62f;
                float midY = wy * 0.62f;
                float deg = ang * Mathf.Rad2Deg;
                MakePart(PrimitiveType.Cube, "CageSpoke_" + w, cage, new Vector3(midX, midY, 0.130f), new Vector3(0f, 0f, deg), new Vector3(0.028f, 0.0022f, 0.0022f), matSteel);
            }
            // Front octagonal guard rings built from thin steel segments
            BuildWireRing(cage, "CageRingOuter", 0.129f, cageRadius, 12, 0.0022f, matSteel);
            BuildWireRing(cage, "CageRingInner", 0.131f, 0.015f,     10, 0.0020f, matSteel);

            // 5. Physical mechanical toggle switch on top (between front stanchion and brass collar)
            MakePart(PrimitiveType.Cube,     "SwitchHousing", body, new Vector3(0f, 0.039f, 0.056f), Vector3.zero, new Vector3(0.022f, 0.010f, 0.026f), matCastIron);
            MakePart(PrimitiveType.Cylinder, "SwitchHexNut",  body, new Vector3(0f, 0.046f, 0.056f), Vector3.zero, new Vector3(0.011f, 0.004f, 0.011f), matBrass);
            var switchPivot = new GameObject("ToggleSwitchPivot").transform;
            switchPivot.SetParent(body, false);
            switchPivot.localPosition = new Vector3(0f, 0.048f, 0.056f);
            MakePart(PrimitiveType.Cylinder, "SwitchBatLever", switchPivot, new Vector3(0f, 0.009f, 0f), Vector3.zero, new Vector3(0.0038f, 0.009f, 0.0038f), matToggle);
            MakePart(PrimitiveType.Sphere,   "SwitchBatTip",   switchPivot, new Vector3(0f, 0.018f, 0f), Vector3.zero, new Vector3(0.0062f, 0.0062f, 0.0062f), matToggle);

            // Emitter anchor at nozzle (+Z, clear of wire cage)
            var nozzle = new GameObject("UVNozzle");
            nozzle.transform.SetParent(root.transform, false);
            nozzle.transform.localPosition = new Vector3(0f, 0f, 0.136f);
            nozzle.transform.localRotation = Quaternion.identity;

            // Pickup collider on root
            var bc = root.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, 0.018f, -0.004f);
            bc.size = new Vector3(0.11f, 0.13f, 0.29f);

            var uvTool = root.AddComponent<UVScannerTool>();
            uvTool.ConfigureBase(
                HandheldToolKind.UVLight,
                "UV Light",
                new Vector3(0.21f, -0.19f, 0.37f),
                new Vector3(4f, -7f, 0f),
                Vector3.one);
            uvTool.BindRuntimeParts(nozzle.transform, lensGo.GetComponent<MeshRenderer>(), switchPivot);
            uvTool.CaptureDockPose(true);
            uvTool.RefreshDockColliders();
        }

        private static bool TrySpawnThirdPartyUVFlashlight(GameObject bioScanner)
        {
            GameObject prefab = Resources.Load<GameObject>("signal_flashlight_2k");
#if UNITY_EDITOR
            if (prefab == null)
                prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/signal_flashlight_2k.fbx");
#endif
            if (prefab == null) return false;

            var root = new GameObject("UVScanner");
            if (bioScanner != null)
            {
                root.transform.SetParent(bioScanner.transform.parent, false);
                Vector3 basePos = bioScanner.transform.position;
                // Stands upright on side table cleanly between Thermal (-2.65) and Blood (-2.07).
                root.transform.position = new Vector3(basePos.x + 0.30f, basePos.y + 0.002f, basePos.z - 0.11f);
                root.transform.rotation = Quaternion.Euler(0f, 18f, 0f);
            }
            else
            {
                root.transform.position = new Vector3(-2.35f, 30.828f, 1.37f);
                root.transform.rotation = Quaternion.Euler(0f, 18f, 0f);
            }

            var model = Instantiate(prefab, root.transform, false);
            model.name = "SignalFlashlight_CC0";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;

            foreach (var c in model.GetComponentsInChildren<Collider>(true))
                if (c != null) DestroyImmediate(c);

            // Build URP Lit PBR materials for the CC0 Signal Flashlight.
            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Texture2D diff = LoadTex("textures/signal_flashlight_diff_2k", "Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_diff_2k.png");
            Texture2D norm = LoadTex("textures/signal_flashlight_nor_gl_2k", "Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_nor_gl_2k.png");
            Texture2D metS = LoadTex("textures/signal_flashlight_met_smooth_2k", "Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_met_smooth_2k.png");
            Texture2D ao   = LoadTex("textures/signal_flashlight_ao_2k", "Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_ao_2k.png");

            Material bodyMat = CreateMat(lit, "URP_SignalFlashlight", Color.white, 1.0f, 0.72f);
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
                bodyMat.SetFloat("_Metallic", 0.20f);
                bodyMat.SetFloat("_Smoothness", 0.42f);
            }
            if (ao != null)
            {
                bodyMat.SetTexture("_OcclusionMap", ao);
                bodyMat.SetFloat("_OcclusionStrength", 0.85f);
            }

            Material glassMat = CreateMat(lit, "URP_SignalFlashlightGlass", new Color(0.16f, 0.10f, 0.30f, 0.28f), 0.05f, 0.80f);
            glassMat.SetFloat("_Surface", 1f);
            glassMat.SetFloat("_Blend", 0f);
            glassMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            glassMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            glassMat.SetFloat("_ZWrite", 0f);
            glassMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            glassMat.SetOverrideTag("RenderType", "Transparent");
            glassMat.renderQueue = (int)RenderQueue.Transparent;

            Material uvEmitterMat = CreateMat(lit, "URP_SignalFlashlightUVLight", new Color(0.14f, 0.06f, 0.30f), 0.10f, 0.65f);
            uvEmitterMat.EnableKeyword("_EMISSION");
            uvEmitterMat.SetColor("_EmissionColor", new Color(0.03f, 0.015f, 0.07f));

            Renderer mainRenderer = null;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                r.shadowCastingMode = ShadowCastingMode.Off;
                var shared = r.sharedMaterials;
                var next = new Material[shared.Length];
                for (int i = 0; i < shared.Length; i++)
                {
                    string mn = shared[i] != null ? shared[i].name : "";
                    if (mn.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0 && mn.IndexOf("flashlight", StringComparison.OrdinalIgnoreCase) >= 0 && mn.EndsWith("light", StringComparison.OrdinalIgnoreCase) && !mn.EndsWith("flashlight", StringComparison.OrdinalIgnoreCase))
                    {
                        next[i] = uvEmitterMat;
                        mainRenderer = r;
                    }
                    else if (mn.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        next[i] = glassMat;
                    }
                    else
                    {
                        next[i] = bodyMat;
                    }
                }
                r.sharedMaterials = next;
            }

            // Normalize height to ~18.5 cm (solid vintage handheld mine inspection torch).
            Bounds b = ComputeModelLocalBounds(root.transform, model);
            if (b.size.y > 0.001f)
            {
                float scale = 0.185f / b.size.y;
                model.transform.localScale = Vector3.one * scale;
                b = ComputeModelLocalBounds(root.transform, model);
            }

            // Ensure front lens (signal filter side) faces +Z forward away from the camera in FPS hand.
            Transform frontMarker = FindRecursive(model.transform, "signal_flashlight_signal_b");
            Transform rearMarker  = FindRecursive(model.transform, "signal_flashlight_clip");
            if (frontMarker != null && rearMarker != null)
            {
                float fz = root.transform.InverseTransformPoint(frontMarker.position).z;
                float rz = root.transform.InverseTransformPoint(rearMarker.position).z;
                if (fz < rz)
                {
                    model.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    b = ComputeModelLocalBounds(root.transform, model);
                }
            }

            // Center XZ and rest bottom squarely on table at localY = 0.
            model.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
            b = ComputeModelLocalBounds(root.transform, model);

            // Emitter anchor just outside the front lens face (+Z).
            var nozzle = new GameObject("UVNozzle");
            nozzle.transform.SetParent(root.transform, false);
            nozzle.transform.localPosition = new Vector3(0f, b.min.y + b.size.y * 0.45f, b.max.z + 0.012f);
            nozzle.transform.localRotation = Quaternion.identity;

            // Pickup collider sized snugly to the flashlight housing.
            var bc = root.AddComponent<BoxCollider>();
            bc.center = b.center;
            bc.size = new Vector3(Mathf.Max(0.09f, b.size.x + 0.02f), Mathf.Max(0.18f, b.size.y + 0.02f), Mathf.Max(0.09f, b.size.z + 0.02f));

            Transform switchT = FindRecursive(model.transform, "signal_flashlight_switch");

            var uvTool = root.AddComponent<UVScannerTool>();
            uvTool.ConfigureBase(
                HandheldToolKind.UVLight,
                "UV Light",
                new Vector3(0.21f, -0.25f, 0.37f),
                new Vector3(4f, -7f, 0f),
                Vector3.one);
            uvTool.BindRuntimeParts(nozzle.transform, mainRenderer, switchT, uvEmitterMat, true);
            uvTool.CaptureDockPose(true);
            uvTool.RefreshDockColliders();
            return true;
        }

        private static Texture2D LoadTex(string resKey, string editorAssetPath)
        {
            var tex = Resources.Load<Texture2D>(resKey);
#if UNITY_EDITOR
            if (tex == null) tex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(editorAssetPath);
#endif
            return tex;
        }

        private static Transform FindRecursive(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static Bounds ComputeModelLocalBounds(Transform space, GameObject target)
        {
            var renderers = target.GetComponentsInChildren<Renderer>(false);
            Bounds b = new Bounds(Vector3.zero, Vector3.zero);
            bool hasAny = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null || !r.enabled) continue;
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

        private static void BuildWireRing(Transform parent, string namePrefix, float z, float radius, int segs, float thickness, Material mat)
        {
            float segLen = 2f * radius * Mathf.Sin(Mathf.PI / segs) + thickness * 0.5f;
            for (int i = 0; i < segs; i++)
            {
                float a = ((i + 0.5f) / segs) * Mathf.PI * 2f;
                Vector3 pos = new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, z);
                float deg = a * Mathf.Rad2Deg + 90f;
                MakePart(PrimitiveType.Cube, namePrefix + "_" + i, parent, pos, new Vector3(0f, 0f, deg), new Vector3(segLen, thickness, thickness), mat);
            }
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
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            return g;
        }

        private static Material CreateMat(Shader shader, string name, Color color, float metal, float smooth)
        {
            var m = new Material(shader) { name = name };
            m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
            return m;
        }
    }
}
