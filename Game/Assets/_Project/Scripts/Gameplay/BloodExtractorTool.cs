using System;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Lightweight handheld Blood Extractor wired onto the existing side-table <c>BloodExtractor</c> prop.
    /// Text-readout only (no animations, blood shaders, or particles). Requires close range (~2.2 m)
    /// and unobstructed direct line of sight inside Cell A (blocked by observation glass and walls).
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
        private static readonly Color RustRed = new Color(0.86f, 0.29f, 0.22f);
        private static readonly Color Bone = new Color(0.82f, 0.80f, 0.74f);

        private enum DisplayMode { None, Sampling, Result, BlockedOrFar }

        private DisplayMode _mode = DisplayMode.None;
        private MinerSubject _samplingTarget;
        private float _sampleTimer;
        private float _displayTimer;
        private BloodState _lastResult = BloodState.Clear;

        private GUIStyle _readoutStyle;
        private static readonly GUIContent Gc = new GUIContent();

        public override string HeldControlHint => GameText.ToolHintBlood;
        public bool IsSampling => _mode == DisplayMode.Sampling;

        protected override void OnPickedUp()
        {
            ResetState();
        }

        protected override void OnReturned()
        {
            ResetState();
        }

        private void ResetState()
        {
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
                    return;
                }

                _sampleTimer += dt;
                if (_sampleTimer >= Mathf.Max(0.1f, sampleDurationSeconds))
                {
                    var profile = _samplingTarget.GetDiagnosticProfile();
                    _lastResult = profile != null ? profile.BloodState : BloodState.Clear;
                    var completedTarget = _samplingTarget;
                    _samplingTarget = null;
                    _mode = DisplayMode.Result;
                    _displayTimer = resultDisplaySeconds;
                    ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.20f);
                    OnBloodSampleComplete?.Invoke(completedTarget, _lastResult);
                }
                return;
            }

            if (_mode == DisplayMode.Result || _mode == DisplayMode.BlockedOrFar)
            {
                _displayTimer -= dt;
                if (_displayTimer <= 0f) _mode = DisplayMode.None;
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
                    ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.14f);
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
            _samplingTarget = null;
            _sampleTimer = 0f;
            _mode = DisplayMode.BlockedOrFar;
            _displayTimer = warningDisplaySeconds;
        }

        /// <summary>
        /// Checks for a miner directly in front of the camera within <see cref="directAccessRange"/> with no
        /// glass or wall between camera and subject. Sets <paramref name="blockedOrTooFar"/> if a miner is
        /// visible/aimed at through observation glass or beyond close range.
        /// </summary>
        private MinerSubject FindMinerForBloodDraw(out bool blockedOrTooFar)
        {
            blockedOrTooFar = false;
            Transform cam = Controller != null ? Controller.CameraTransform : (Camera.main != null ? Camera.main.transform : transform);
            if (cam == null) return null;

            Vector3 origin = cam.position;
            Vector3 dir = cam.forward;

            // Find the nearest solid obstacle (INCLUDING observation glass and walls).
            float obstacleDist = FindNearestSolidObstacleDistance(origin, dir, promptCheckRange);

            // Search for a miner along the aim ray up to promptCheckRange.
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

            // Fallback check against ShiftManager.CurrentMiner if no collider hit within spherecast.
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
                // If clicking right at the observation glass while a miner is in the cell, still give the direct-access hint.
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
                // Observation glass, walls, and closed doors ALL block blood draw.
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
                    col = Bone;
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
                GUI.color = new Color(Bone.r, Bone.g, Bone.b, 0.22f * dim);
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
