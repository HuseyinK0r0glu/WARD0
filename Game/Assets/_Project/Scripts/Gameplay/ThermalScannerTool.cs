using System;
using System.Globalization;
using TMPro;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Handheld Thermal Scanner wired onto the side-table <c>BioScanner</c> model (model 7A).
    /// Adapts to <c>BioScanner</c>'s dedicated curved CRT screen (<c>Tool_Screen</c>) with a crisp
    /// world-space diegetic readout + CRT phosphor tinting, plus a minimal frameless monospace
    /// <c>OnGUI</c> telemetry readout only while actively scanning (<c>LMB</c>).
    /// </summary>
    public class ThermalScannerTool : HandheldToolBase
    {
        [Header("Thermal Scan Settings")]
        [SerializeField] private float maxScanRange = 5.5f;
        [SerializeField] private float scanSphereRadius = 0.14f;
        [SerializeField] private float lockOnSeconds = 0.60f;
        [SerializeField] private float ambientTemperatureCelsius = 14.2f;

        [Header("Aim Pose (While Holding LMB)")]
        [SerializeField] private Vector3 scanAimPositionOffset = new Vector3(-0.055f, 0.045f, -0.055f);
        [SerializeField] private Vector3 scanAimEulerOffset = new Vector3(-3f, 6f, -1f);
        [SerializeField] private float aimBlendSpeed = 9f;

        /// <summary>Audio/telemetry hook raised when the player begins holding LMB to scan.</summary>
        public static event Action<ThermalScannerTool> OnThermalScanStart;
        /// <summary>Audio/telemetry hook raised once the ~0.6s lock-on finishes on a miner.</summary>
        public static event Action<MinerSubject, float, ThermalState> OnThermalReadingLocked;

        private static readonly Color CrtGreen = new Color(0.42f, 0.78f, 0.50f);
        private static readonly Color CrtScreenIdle = new Color(0.07f, 0.15f, 0.09f);
        private static readonly Color CrtScreenNominal = new Color(0.11f, 0.25f, 0.14f);
        private static readonly Color CrtScreenHypo = new Color(0.14f, 0.22f, 0.30f);
        private static readonly Color CrtScreenZero = new Color(0.32f, 0.11f, 0.07f);
        private static readonly Color Amber = new Color(0.84f, 0.64f, 0.30f);
        private static readonly Color Rust = new Color(0.86f, 0.29f, 0.22f);
        private static readonly Color ColdSlate = new Color(0.54f, 0.74f, 0.84f);
        private static readonly Color Bone = new Color(0.84f, 0.82f, 0.76f);

        private Renderer _screenRenderer;
        private Material _screenMat;
        private TextMeshPro _screenHeaderTmp;
        private TextMeshPro _screenTempTmp;
        private TextMeshPro _screenStatusTmp;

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

        private GUIStyle _tempStyle, _subStyle;
        private static readonly GUIContent Gc = new GUIContent();

        public override string HeldControlHint => GameText.ToolHintThermal;
        public bool IsScanning => _isScanning;
        public bool IsReadingLocked => _isScanning && _locked && _hasMinerTarget;

        protected override void Awake()
        {
            base.Awake();
            SetupDiegeticScreen();
            UpdateDiegeticDisplay(false);
        }

        private void OnDestroy()
        {
            if (_screenMat != null) Destroy(_screenMat);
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
                // Clear the static bioscan graphic so the diegetic CRT temperature readout sits on clean dark phosphor glass.
                if (_screenMat.HasProperty("_BaseMap")) _screenMat.SetTexture("_BaseMap", null);
                if (_screenMat.HasProperty("_EmissionMap")) _screenMat.SetTexture("_EmissionMap", null);
                _screenMat.EnableKeyword("_EMISSION");
                _screenRenderer.sharedMaterial = _screenMat;
            }

            // Screen mesh bulges to z = -0.006 in local space facing -Z; place TMP at z = -0.0085 facing -Z.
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
            _screenTempTmp = CreateScreenTmp(mount, "Temp", new Vector3(0f, 0.000f, 0f), 0.165f, new Vector2(0.076f, 0.024f), Bone);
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
            UpdateDiegeticDisplay(true);
        }

        protected override void OnReturned()
        {
            ResetScanState();
            _aimBlend = 0f;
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
                ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.14f);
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

            // Smoothly raise the CRT slightly closer while scanning (only when equip/return transition is finished).
            if (!IsTransitioning)
            {
                _aimBlend = Mathf.MoveTowards(_aimBlend, _isScanning ? 1f : 0f, dt * aimBlendSpeed);
                float k = Mathf.SmoothStep(0f, 1f, _aimBlend);
                transform.localPosition = holdLocalPosition + scanAimPositionOffset * k;
                transform.localRotation = Quaternion.Euler(holdLocalEuler + scanAimEulerOffset * k);
            }

            if (_isScanning)
            {
                PerformThermalSample(dt);
            }

            UpdateDiegeticDisplay(true);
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
                // Analog stabilization flicker that converges toward the target temperature over ~0.6s.
                float flickerAmp = (1f - progress) * 14f;
                float flicker = Mathf.Sin(Time.time * 53f) * flickerAmp + Mathf.Cos(Time.time * 31f) * (flickerAmp * 0.45f);
                _displayedTemp = Mathf.Clamp(Mathf.Lerp(ambientTemperatureCelsius, targetTemp, progress) + flicker, 0f, 45f);

                if (_lockTimer >= lockOnSeconds)
                {
                    _locked = true;
                    _displayedTemp = targetTemp;
                    ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.22f);
                    OnThermalReadingLocked?.Invoke(_trackedMiner, targetTemp, targetState);
                }
            }
            else
            {
                _displayedTemp = targetTemp;
            }
        }

        /// <summary>
        /// Casts a spherecast from the player camera toward the miner inside the containment cell.
        /// Works both up close inside the cell and at short range through the observation glass,
        /// while solid opaque walls block the reading.
        /// </summary>
        private MinerSubject FindAimedMiner()
        {
            Transform cam = Controller != null ? Controller.CameraTransform : (Camera.main != null ? Camera.main.transform : transform);
            if (cam == null) return null;

            Vector3 origin = cam.position;
            Vector3 dir = cam.forward;

            // 1. Find nearest opaque blocking wall distance (ignoring triggers, player, and observation glass).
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

            // 2. Spherecast for a MinerSubject collider (including its trigger diagnostic capsule).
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

            // 3. Fallback geometric check against ShiftManager.CurrentMiner in case a custom prefab lacks a collider.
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
                _screenTempTmp.color = Bone;
                _screenStatusTmp.color = new Color(0.68f, 0.66f, 0.60f);
                SetScreenTint(CrtScreenIdle * 1.15f);
            }
            else if (!_locked)
            {
                _screenStatusTmp.text = GameText.ThermalLocking;
                _screenHeaderTmp.color = Amber;
                _screenTempTmp.color = Amber;
                _screenStatusTmp.color = Amber;
                float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 24f);
                SetScreenTint(new Color(0.24f, 0.18f, 0.07f) * pulse);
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
            _screenMat.SetColor("_EmissionColor", emissive * 1.4f);
        }

        /// <summary>
        /// Minimal, frameless monospace readout matching HudOverlay.cs (no white boxes), shown ONLY while actively scanning.
        /// </summary>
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
                ? Bone
                : (!_locked ? Amber : StateAccentColor(_displayedState));

            DrawFramelessLabel(new Rect(cx - 110f, baseY, 220f, 30f), tempStr, _tempStyle, new Color(col.r, col.g, col.b, 0.94f * dim), px);
            DrawFramelessLabel(new Rect(cx - 110f, baseY + 28f, 220f, 16f), subStr, _subStyle, new Color(col.r, col.g, col.b, 0.78f * dim), px);

            // Thin analog stabilization bar while locking on
            if (_hasMinerTarget && !_locked)
            {
                float progress = Mathf.Clamp01(_lockTimer / Mathf.Max(0.1f, lockOnSeconds));
                float bw = 96f;
                var track = new Rect(cx - bw * 0.5f, baseY + 48f, bw, 2f);
                GUI.color = new Color(Bone.r, Bone.g, Bone.b, 0.22f * dim);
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
