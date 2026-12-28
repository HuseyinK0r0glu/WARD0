using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Ward0.Gameplay
{
    /// <summary>
    /// First-person Wake-Up intro sequence triggered on NEW GAME (~4.8s total, skippable via [SPACE] after 1.5s).
    /// Starts with the FPS CameraRoot low near the cold steel booth floor (-1.15m Y, ~18 deg roll, slight upward/side tilt),
    /// smoothly rises to standing eye height with a heavy mid-rise pause, and draws a procedural 256x256 soft oval
    /// eyelid blink overlay in immediate mode with zero external sprite dependencies.
    /// </summary>
    [DisallowMultipleComponent]
    public class WakeUpIntroSequence : MonoBehaviour
    {
        public static WakeUpIntroSequence Instance { get; private set; }
        public static bool IsPlaying { get; private set; }

        private const float TotalDuration = 4.8f;
        private const float SkipAllowedAfter = 1.5f;
        private const float FloorDropY = -1.15f;
        private const float FloorSideX = 0.06f;
        private const float FloorPitch = -14f;
        private const float FloorYaw = 11f;
        private const float FloorRoll = 18f;

        private static readonly Color LidBlack = new Color(0.020f, 0.020f, 0.020f, 1f); // #050505
        private static readonly Color HintCream = new Color(0.867f, 0.839f, 0.773f);    // #DDD6C5
        private static readonly GUIContent Gc = new GUIContent();

        private Texture2D _ovalMask;
        private Font _font;
        private GUIStyle _skipStyle;
        private int _styledHeight = -1;

        private PlayerController _player;
        private Transform _camRoot;
        private Vector3 _standingLocalPos;
        private float _elapsed;
        private float _openAmount;
        private float _riseAmount;
        private bool _skipRequested;
        private Coroutine _routine;

        public static WakeUpIntroSequence EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<WakeUpIntroSequence>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            if (host == null) host = new GameObject("Wake Up Intro Sequence");
            var seq = host.GetComponent<WakeUpIntroSequence>();
            if (seq == null) seq = host.AddComponent<WakeUpIntroSequence>();
            Instance = seq;
            return seq;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            IsPlaying = false;
            _ovalMask = BuildOvalEyelidMask(256);
            _font = Resources.Load<Font>(HudOverlay.HudFontResource);
#if UNITY_EDITOR
            if (_font == null) _font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(HudOverlay.HudFontPath);
#endif
        }

        private void OnDestroy()
        {
            if (_ovalMask != null) Destroy(_ovalMask);
            if (Instance == this)
            {
                IsPlaying = false;
                Instance = null;
            }
        }

        /// <summary>Starts the ~4.8s first-person wake-up sequence and invokes <paramref name="onComplete"/> when finished.</summary>
        public void Play(PlayerController player, Action onComplete)
        {
            if (_routine != null) StopCoroutine(_routine);
            _player = player != null ? player : FindFirstObjectByType<PlayerController>();
            _camRoot = _player != null ? _player.CameraRoot : null;
            _standingLocalPos = _camRoot != null ? _camRoot.localPosition : new Vector3(0f, 1.6f, 0f);
            if (_standingLocalPos.y < 0.8f) _standingLocalPos = new Vector3(0f, 1.6f, 0f);

            _elapsed = 0f;
            _openAmount = 0f;
            _riseAmount = 0f;
            _skipRequested = false;
            IsPlaying = true;

            if (_player != null) _player.Frozen = true;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            ApplyCameraPose(0f, 0f);
            _routine = StartCoroutine(RunSequence(onComplete));
        }

        private void Update()
        {
            if (!IsPlaying) return;
            var kb = Keyboard.current;
            if (_elapsed >= SkipAllowedAfter && kb != null && kb.spaceKey.wasPressedThisFrame)
                _skipRequested = true;
        }

        private void LateUpdate()
        {
            if (!IsPlaying) return;
            ApplyCameraPose(_riseAmount, _elapsed);
        }

        private IEnumerator RunSequence(Action onComplete)
        {
            bool rustlePlayed = false;
            while (_elapsed < TotalDuration && !_skipRequested)
            {
                _elapsed += Time.deltaTime;
                if (!rustlePlayed && _elapsed >= 1.15f)
                {
                    rustlePlayed = true;
                    ProceduralAudio.Play2D(ProceduralAudio.WakeUpRustle(), 0.28f);
                }
                _openAmount = EvaluateEyelidOpen(_elapsed);
                _riseAmount = EvaluateRise(_elapsed);
                ApplyCameraPose(_riseAmount, _elapsed);
                yield return null;
            }

            // Smooth quick settle on skip or completion
            _openAmount = 1f;
            _riseAmount = 1f;
            if (_camRoot != null)
            {
                _camRoot.localPosition = _standingLocalPos;
                _camRoot.localRotation = Quaternion.identity;
            }

            IsPlaying = false;
            _routine = null;
            if (_player != null) _player.Frozen = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            onComplete?.Invoke();
        }

        /// <summary>
        /// Exact wake-up eyelid curve:
        /// 0.0-0.8s: 0 -> 0.35 (cracks open into narrow oval slit)
        /// 0.8-1.3s: 0.35 -> 0.05 (heavy blink shut)
        /// 1.3-2.4s: 0.05 -> 0.72 (opens wider pushing off floor)
        /// 2.4-2.8s: 0.72 -> 0.15 (quick second blink)
        /// 2.8-4.5s: 0.15 -> 1.0 (full standing wake-up)
        /// </summary>
        private static float EvaluateEyelidOpen(float t)
        {
            if (t <= 0f) return 0f;
            if (t < 0.8f) return Mathf.SmoothStep(0f, 0.35f, t / 0.8f);
            if (t < 1.3f) return Mathf.SmoothStep(0.35f, 0.05f, (t - 0.8f) / 0.5f);
            if (t < 2.4f) return Mathf.SmoothStep(0.05f, 0.72f, (t - 1.3f) / 1.1f);
            if (t < 2.8f) return Mathf.SmoothStep(0.72f, 0.15f, (t - 2.4f) / 0.4f);
            if (t < 4.5f) return Mathf.SmoothStep(0.15f, 1.0f, (t - 2.8f) / 1.7f);
            return 1f;
        }

        /// <summary>
        /// Smooth floor-to-standing rise curve with a heavy mid-rise pause between 2.3s and 2.8s.
        /// </summary>
        private static float EvaluateRise(float t)
        {
            if (t <= 0.35f) return 0f;
            if (t < 1.25f) return Mathf.SmoothStep(0f, 0.08f, (t - 0.35f) / 0.90f);
            if (t < 2.30f) return Mathf.SmoothStep(0.08f, 0.48f, (t - 1.25f) / 1.05f);
            if (t < 2.80f) return Mathf.SmoothStep(0.48f, 0.52f, (t - 2.30f) / 0.50f); // heavy pause mid-rise
            if (t < 4.55f) return Mathf.SmoothStep(0.52f, 1.0f, (t - 2.80f) / 1.75f);
            return 1f;
        }

        private void ApplyCameraPose(float rise, float t)
        {
            if (_camRoot == null) return;
            float inv = 1f - Mathf.Clamp01(rise);

            // Subtle disoriented sway that damps out as the technician stands upright
            float sway = Mathf.Sin(t * 2.1f) * 0.015f * inv;
            float yOff = FloorDropY * inv;
            float xOff = FloorSideX * inv + sway;

            _camRoot.localPosition = _standingLocalPos + new Vector3(xOff, yOff, 0f);

            float pitch = FloorPitch * inv + Mathf.Sin(t * 1.6f) * 1.4f * inv;
            float yaw = FloorYaw * inv;
            float roll = FloorRoll * inv + Mathf.Cos(t * 1.3f) * 1.2f * inv;
            _camRoot.localRotation = Quaternion.Euler(pitch, yaw, roll);
        }

        private void OnGUI()
        {
            if (!IsPlaying || Event.current.type != EventType.Repaint) return;
            GUI.depth = -180;
            GUI.matrix = Matrix4x4.identity;

            float W = Screen.width;
            float H = Screen.height;

            DrawOvalEyelids(W, H, _openAmount);

            if (_elapsed >= SkipAllowedAfter)
            {
                EnsureSkipStyle();
                float s = Mathf.Clamp(H / 1080f, 0.72f, 1.40f);
                float a = Mathf.Clamp01((_elapsed - SkipAllowedAfter) / 0.45f) * 0.52f;
                string hint = "[SPACE]  SKIP";
                Gc.text = hint;
                float tw = _skipStyle.CalcSize(Gc).x + 8f;
                var r = new Rect(W - tw - 32f * s, H - 36f * s, tw, 24f * s);
                var old = _skipStyle.normal.textColor;
                GUI.color = Color.white;
                _skipStyle.normal.textColor = new Color(0f, 0f, 0f, a * 0.7f);
                GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), Gc, _skipStyle);
                _skipStyle.normal.textColor = new Color(HintCream.r, HintCream.g, HintCream.b, a);
                GUI.Label(r, Gc, _skipStyle);
                _skipStyle.normal.textColor = old;
            }

            GUI.color = Color.white;
        }

        private void DrawOvalEyelids(float W, float H, float open)
        {
            if (open >= 0.998f) return;

            if (open <= 0.006f || _ovalMask == null)
            {
                GUI.color = LidBlack;
                GUI.DrawTexture(new Rect(0f, 0f, W, H), Texture2D.whiteTexture);
                return;
            }

            // Oval aperture grows vertically from a narrow slit into a wide clear field of view.
            float apH = Mathf.Lerp(0.05f, 2.25f, Mathf.Pow(open, 1.18f)) * H;
            float apW = Mathf.Lerp(0.92f, 2.35f, open) * W;

            float left = (W - apW) * 0.5f;
            float top = (H - apH) * 0.5f;
            float right = left + apW;
            float bottom = top + apH;

            // Subtle dim drowsy haze inside the slit while eyelids are still mostly closed.
            float dimVeil = Mathf.Pow(1f - open, 1.6f) * 0.58f;
            if (dimVeil > 0.004f)
            {
                GUI.color = new Color(LidBlack.r, LidBlack.g, LidBlack.b, dimVeil);
                GUI.DrawTexture(new Rect(0f, 0f, W, H), Texture2D.whiteTexture);
            }

            // Draw the soft feathered oval mask centered on screen.
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(left, top, apW, apH), _ovalMask);

            // Seal the 4 matte-black regions outside the oval rect with 1px overlap so no seam ever shows.
            GUI.color = LidBlack;
            if (top > 0f)
                GUI.DrawTexture(new Rect(0f, 0f, W, top + 1f), Texture2D.whiteTexture);
            if (bottom < H)
                GUI.DrawTexture(new Rect(0f, bottom - 1f, W, H - bottom + 1f), Texture2D.whiteTexture);
            if (left > 0f)
                GUI.DrawTexture(new Rect(0f, Mathf.Max(0f, top), left + 1f, Mathf.Min(H, bottom) - Mathf.Max(0f, top)), Texture2D.whiteTexture);
            if (right < W)
                GUI.DrawTexture(new Rect(right - 1f, Mathf.Max(0f, top), W - right + 1f, Mathf.Min(H, bottom) - Mathf.Max(0f, top)), Texture2D.whiteTexture);
        }

        private void EnsureSkipStyle()
        {
            if (_skipStyle != null && _styledHeight == Screen.height) return;
            _styledHeight = Screen.height;
            float s = Mathf.Clamp(Screen.height / 1080f, 0.72f, 1.40f);
            _skipStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(10, Mathf.RoundToInt(11f * s)),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight,
                wordWrap = false,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                clipping = TextClipping.Overflow
            };
            if (_font != null) _skipStyle.font = _font;
        }

        /// <summary>
        /// Generates a 256x256 procedural soft radial/oval eyelid mask texture (clear center, feathered matte-black #050505 perimeter).
        /// </summary>
        private static Texture2D BuildOvalEyelidMask(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var px = new Color32[size * size];
            byte r = 5, g = 5, b = 5; // #050505 matte black
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    // Slightly flattened anatomical eyelid oval with soft feathered lash-edge blur
                    float d = Mathf.Sqrt(nx * nx * 0.95f + ny * ny * 1.05f);
                    float a = Mathf.SmoothStep(0.42f, 0.96f, d);
                    a = Mathf.Pow(a, 1.15f);
                    px[y * size + x] = new Color32(r, g, b, (byte)(Mathf.Clamp01(a) * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
