using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Minimal immediate-mode overlay: prompts, objective, timer, battery / stamina, messages, hints and full-screen effects
    /// (fade, steam white-out, damage flash, detection vignette). Everything diegetic lives in the world; this is only feedback
    /// and instructions. All text comes from <see cref="GameText"/>. Colour language: cream = info, amber = warning,
    /// red = danger, green = success. Plates are kept small and quiet (thin translucent card, hairline border, 2 px accent
    /// strip) and sit on the screen edges so the middle of the view stays clear.
    /// </summary>
    public class HudOverlay : MonoBehaviour
    {
        /// <summary>Colour language of a message or hint plate.</summary>
        public enum Tone { Info, Warn, Danger, Good }

        private struct Msg { public string Text; public float Seconds; public bool Important; public Tone Tone; }

        private const float MinScale = 0.8f;         // never render the UI smaller than this (smallest Game view stays readable)
        private const int MaxQueue = 5;
        private const float Edge = 24f, Bottom = 28f;                 // safe margins from the screen edges (reference pixels at 1080p)
        private const float MsgY = 92f, MsgMaxW = 640f, ObjMaxW = 420f;
        private const float HintMaxW = 880f, HintMaxFrac = 0.46f;    // hint strip hugs its text, capped at this share of the screen width
        private const float PlateAlpha = 0.52f, LineAlpha = 0.18f, StripAlpha = 0.72f;
        private static readonly Color Cream = new Color(0.90f, 0.87f, 0.79f), Amber = new Color(0.82f, 0.62f, 0.30f), Red = new Color(0.92f, 0.33f, 0.28f), Green = new Color(0.48f, 0.80f, 0.55f);
        private static readonly GUIContent Gc = new GUIContent();
        private static float _px = 1f;               // one screen pixel in GUI units, so hairlines survive the UI scale

        [SerializeField] private Interactor interactor;
        [SerializeField] private PlayerController player;
        [SerializeField] private FlashlightController flashlight;

        private float _fade = 1f, _flash; private Color _flashColor = Color.red;
        private Msg _cur; private bool _curActive; private float _curT; private readonly List<Msg> _queue = new List<Msg>(MaxQueue + 2);
        private bool _end, _win; private string _endTitle = "", _endBody = "", _endNext = ""; private float _endT, _endBodyH = -1f, _endNextH;
        private Texture2D _vig, _ring, _arrow; private GUIStyle _msgS, _objS, _capS, _promptS, _keyS, _tagS, _hintS, _badgeS, _noteS, _timerS, _titleS, _bodyS, _nextS, _ctrlS, _dbgS, _wpS; private float _t;
        private bool _debug; private HintDirector _hints;
        private float _sanShown = 100f, _sanPulse;
        // cached text measurements (recomputed only when the text changes)
        private string _msgSrc, _objSrc, _promptRaw, _promptText, _hintSrc, _hintLabelSrc, _timerStr = "", _wpLabel = "", _ctrlSrc;
        private float _msgW, _msgH, _msgTextW, _objW, _objH, _promptW, _hintW, _hintH, _hintTextW, _hintLabelW, _hintNoteW = -1f, _hintTop, _ctrlW, _ctrlH; private int _timerSec = -1, _wpMeters = -1;

        public void SetFade(float f) { _fade = f; }
        /// <summary>Queue a routine message (kept short; routine messages can be dropped when many arrive at once).</summary>
        public void Say(string m, float seconds) { Say(m, seconds, false, Tone.Info); }

        /// <summary>
        /// Queue a message. Messages never overwrite each other: a new one waits until the current one has been readable
        /// long enough. Important messages jump ahead of routine ones and are never dropped in their favour.
        /// </summary>
        public void Say(string m, float seconds, bool important, Tone tone)
        {
            if (string.IsNullOrEmpty(m) || _end) return;
            if (_curActive && _cur.Text == m) { _curT = 0f; _cur.Seconds = Mathf.Max(_cur.Seconds, seconds); return; }
            for (int i = 0; i < _queue.Count; i++) if (_queue[i].Text == m) return;
            var msg = new Msg { Text = m, Seconds = seconds, Important = important, Tone = tone };
            if (!_curActive && _queue.Count == 0) { Show(msg); return; }
            if (important) { int at = 0; while (at < _queue.Count && _queue[at].Important) at++; _queue.Insert(at, msg); }
            else _queue.Add(msg);
            while (_queue.Count > MaxQueue) { int drop = _queue.FindIndex(q => !q.Important); if (drop < 0) break; _queue.RemoveAt(drop); }
        }

        public void Flash(Color c, float strength) { _flashColor = c; _flash = strength; }
        /// <summary>Show the result screen with a generic title and advice.</summary>
        public void ShowEnd(bool win, string text) { ShowEnd(win, win ? GameText.WinTitle : GameText.FailTitleDeath, text, win ? GameText.WinNext : GameText.FailNext(FailCause.Other)); }
        /// <summary>Show the result screen: title, what happened, and what to do next.</summary>
        public void ShowEnd(bool win, string title, string body, string next)
        {
            _end = true; _win = win; _endTitle = title; _endBody = body; _endNext = next; _endT = 0f; _endBodyH = -1f; _curActive = false; _queue.Clear();
        }
        public IEnumerator Fade(float to, float seconds)
        {
            float from = _fade, t = 0f;
            while (t < seconds) { t += Time.deltaTime; _fade = Mathf.Lerp(from, to, t / seconds); yield return null; }
            _fade = to;
        }

        private void Awake()
        {
            MakeVignette(); _ring = MakeShape(true); _arrow = MakeShape(false);
            _hints = HintDirector.Create(interactor, player); _hints.transform.SetParent(transform, false);
        }

        private void OnDestroy() { if (_vig != null) Destroy(_vig); if (_ring != null) Destroy(_ring); if (_arrow != null) Destroy(_arrow); }

        private void MakeVignette()
        {
            int n = 128; _vig = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float u = (x / (float)(n - 1)) * 2f - 1f, v = (y / (float)(n - 1)) * 2f - 1f; float d = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.SmoothStep(0.45f, 1.35f, d); _vig.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            _vig.Apply();
        }

        /// <summary>Soft white ring (control marker) or upward-pointing arrow (off-screen pointer), tinted at draw time.</summary>
        private static Texture2D MakeShape(bool ring)
        {
            int n = 64; var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float u = x / (float)(n - 1), v = y / (float)(n - 1), a;
                    if (ring) { float d = Mathf.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f; a = Mathf.Clamp01(1f - Mathf.Abs(d - 0.78f) / 0.1f); }
                    else { float half = (0.92f - v) / 0.82f * 0.38f; a = v < 0.1f || v > 0.92f ? 0f : Mathf.Clamp01((half - Mathf.Abs(u - 0.5f)) / 0.04f); }
                    tex.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            tex.Apply(); return tex;
        }

        private void Show(Msg m) { _cur = m; _curActive = true; _curT = 0f; }

        private void Update()
        {
            _t += Time.deltaTime; if (_flash > 0f) _flash = Mathf.MoveTowards(_flash, 0f, Time.deltaTime * 0.8f);
            if (_end) _endT += Time.deltaTime;
            if (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.f1Key.wasPressedThisFrame) _debug = !_debug;
            if (_curActive)
            {
                _curT += Time.deltaTime; bool done = _curT >= _cur.Seconds;
                // something is waiting: let the current one go as soon as it has been readable long enough (important ones wait for important ones only)
                if (!done && _queue.Count > 0 && (!_cur.Important || _queue[0].Important) && _curT >= Mathf.Min(_cur.Seconds, 1f + 0.03f * _cur.Text.Length)) done = true;
                if (done) { _curActive = false; if (_queue.Count > 0) { Show(_queue[0]); _queue.RemoveAt(0); } }
            }
            else if (_queue.Count > 0) { Show(_queue[0]); _queue.RemoveAt(0); }
        }

        private static Color ToneColor(Tone t)
        {
            switch (t) { case Tone.Warn: return Amber; case Tone.Danger: return Red; case Tone.Good: return Green; default: return Cream; }
        }

        private static GUIStyle Style(int size, FontStyle fs, TextAnchor al, bool wrap)
        {
            return new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = fs, alignment = al, wordWrap = wrap, richText = true, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Overflow };
        }

        private void Styles()
        {
            if (_msgS != null) return;
            _msgS = Style(16, FontStyle.Normal, TextAnchor.MiddleCenter, true);
            _objS = Style(16, FontStyle.Normal, TextAnchor.UpperLeft, true);
            _capS = Style(10, FontStyle.Bold, TextAnchor.UpperLeft, false);
            _promptS = Style(15, FontStyle.Normal, TextAnchor.MiddleLeft, false);
            _keyS = Style(13, FontStyle.Bold, TextAnchor.MiddleCenter, false);
            _tagS = Style(10, FontStyle.Bold, TextAnchor.MiddleLeft, false);
            _hintS = Style(15, FontStyle.Normal, TextAnchor.MiddleLeft, true);
            _badgeS = Style(13, FontStyle.Bold, TextAnchor.MiddleLeft, false);
            _noteS = Style(10, FontStyle.Normal, TextAnchor.MiddleLeft, false);
            _timerS = Style(13, FontStyle.Bold, TextAnchor.UpperLeft, false);
            _titleS = Style(64, FontStyle.Bold, TextAnchor.MiddleCenter, false);
            _bodyS = Style(30, FontStyle.Normal, TextAnchor.MiddleCenter, true);
            _nextS = Style(26, FontStyle.Normal, TextAnchor.UpperCenter, true);
            _ctrlS = Style(12, FontStyle.Normal, TextAnchor.MiddleCenter, true);
            _dbgS = Style(11, FontStyle.Normal, TextAnchor.UpperLeft, true);
            _wpS = Style(12, FontStyle.Bold, TextAnchor.MiddleCenter, false);
        }

        // ------------------------------------------------------------ drawing helpers
        private static GUIContent C(string s) { Gc.text = s; return Gc; }

        /// <summary>Text with a dark outline (four diagonal copies) so it stays readable on any background.</summary>
        private static void Txt(Rect r, string s, GUIStyle st, Color c)
        {
            var content = C(s); var o = st.normal.textColor; GUI.color = Color.white;
            st.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.8f); float d = st.fontSize >= 24 ? 1.6f : 1f;
            GUI.Label(new Rect(r.x - d, r.y - d, r.width, r.height), content, st); GUI.Label(new Rect(r.x + d, r.y - d, r.width, r.height), content, st);
            GUI.Label(new Rect(r.x - d, r.y + d, r.width, r.height), content, st); GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), content, st);
            st.normal.textColor = c; GUI.Label(r, content, st); st.normal.textColor = o;
        }

        private static void Fill(Rect r, Color c) { GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); }

        /// <summary>Translucent anthracite card with a one-pixel hairline border and a thin accent strip on the left (the only place the accent colour shows).</summary>
        private static void Plate(Rect r, Color accent, float a, float boost = 0f)
        {
            Fill(r, new Color(0.02f, 0.025f, 0.03f, PlateAlpha * a));
            Frame(r, new Color(Cream.r, Cream.g, Cream.b, Mathf.Clamp01(LineAlpha + boost * 0.5f) * a));
            Fill(new Rect(r.x, r.y, 2f, r.height), new Color(accent.r, accent.g, accent.b, Mathf.Clamp01(StripAlpha + boost) * a));
        }

        /// <summary>One-screen-pixel outline just inside <paramref name="r"/>.</summary>
        private static void Frame(Rect r, Color c)
        {
            float p = _px;
            Fill(new Rect(r.x, r.y, r.width, p), c); Fill(new Rect(r.x, r.yMax - p, r.width, p), c);
            Fill(new Rect(r.x, r.y + p, p, r.height - 2f * p), c); Fill(new Rect(r.xMax - p, r.y + p, p, r.height - 2f * p), c);
        }

        /// <summary>Width and wrapped height of <paramref name="s"/> in <paramref name="st"/>, limited to <paramref name="maxW"/> (plate padding included by the caller).</summary>
        private static void Measure(string s, GUIStyle st, float maxW, out float w, out float h)
        {
            w = Mathf.Min(maxW, st.CalcSize(C(s)).x + 2f); h = st.CalcHeight(C(s), w);
        }

        // ------------------------------------------------------------ main draw
        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            Styles();
            float sc = Mathf.Max(MinScale, Screen.height / 1080f); var m = GUI.matrix; GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));
            float W = Screen.width / sc, H = Screen.height / sc; _px = 1f / sc; _hintTop = H - Bottom;
            var sm = ShiftManager.Instance; var cam = Camera.main;

            // detection vignette (red edges when a patrol is spotting you)
            float det = PatrolEnemy.MaxDetection;
            if (det > 0.02f && !_end)
            {
                float pulse = 0.75f + 0.25f * Mathf.Sin(_t * (6f + det * 10f));
                GUI.color = new Color(0.9f, 0.05f, 0.02f, Mathf.Clamp01(det * 0.95f) * pulse); GUI.DrawTexture(new Rect(0, 0, W, H), _vig);
            }
            if (_flash > 0f) Fill(new Rect(0, 0, W, H), new Color(_flashColor.r, _flashColor.g, _flashColor.b, _flash * 0.55f));
            if (cam != null) { float o = SteamBurst.Occlusion(cam.transform.position); if (o > 0.01f) Fill(new Rect(0, 0, W, H), new Color(0.82f, 0.86f, 0.88f, o * 0.98f)); }

            if (!_end && sm != null)
            {
                DrawCrosshairAndPrompt(W, H);
                DrawObjective(sm);
                DrawSanity(H);
                DrawTorchAndStamina(H);
                DrawMessage(W);
                DrawHint(cam, sc, W, H);
                DrawControlsHint(W, H);
            }

            // fade to black
            if (_fade > 0.001f) Fill(new Rect(0, 0, W, H), new Color(0, 0, 0, _fade));

            if (_end) DrawEnd(W, H);

            if (_debug && sm != null)
            {
                var s = SanitySystem.Instance;
                string d = "phase " + sm.Phase + "\nsanity " + (s != null ? s.Effective.ToString("0") + " (base " + s.Baseline.ToString("0") + ", decay " + s.Decay.ToString("0") + ", tier " + s.Tier + ")" : "-") + "\nlight " + LightMeter.Level.ToString("0.00") + "  hidden " + (player != null && player.IsHidden) + "\ndetect " + PatrolEnemy.MaxDetection.ToString("0.00");
                Plate(new Rect(W - Edge - 400f, Edge, 400f, 70f), Amber, 1f); Txt(new Rect(W - Edge - 388f, Edge + 6f, 380f, 60f), d, _dbgS, Amber);
            }
            GUI.matrix = m; GUI.color = Color.white;
        }

        private void DrawCrosshairAndPrompt(float W, float H)
        {
            var focus = interactor != null ? interactor.Focus : null;
            Fill(new Rect(W / 2 - 4, H / 2 - 4, 8, 8), new Color(0, 0, 0, focus != null ? 0.6f : 0.35f));
            Fill(new Rect(W / 2 - 2, H / 2 - 2, 4, 4), new Color(1, 1, 1, focus != null ? 0.95f : 0.45f));
            if (focus == null) return;

            string raw = focus.Prompt; bool hold = focus.HoldSeconds > 0f;
            if (!ReferenceEquals(raw, _promptRaw) && raw != _promptRaw)
            {
                _promptRaw = raw; _promptText = raw;
                if (raw.StartsWith("Hold E: ", System.StringComparison.Ordinal)) _promptText = raw.Substring(8);
                else if (raw.StartsWith("E: ", System.StringComparison.Ordinal)) _promptText = raw.Substring(3);
                _promptW = _promptS.CalcSize(C(_promptText)).x;
            }
            float tagW = hold ? 38f : 0f, keyW = 22f, pw = 12f + tagW + keyW + 9f + _promptW + 12f, ph = 32f;
            var r = new Rect((W - pw) / 2f, H / 2f + 30f, pw, ph); Plate(r, hold ? Amber : Cream, 1f);
            float x = r.x + 12f;
            if (hold) { Txt(new Rect(x, r.y, tagW, ph), GameText.KeyHold, _tagS, Amber); x += tagW; }
            // key cap: faint fill and hairline outline instead of a bright block
            var key = new Rect(x, r.y + 6f, keyW, ph - 12f);
            Fill(key, new Color(Cream.r, Cream.g, Cream.b, 0.12f)); Frame(key, new Color(Cream.r, Cream.g, Cream.b, 0.5f));
            Txt(key, GameText.KeyInteract, _keyS, Cream);
            Txt(new Rect(key.xMax + 9f, r.y, _promptW + 6f, ph), _promptText, _promptS, Cream);
            float hp = interactor.HoldProgress;
            if (hold)
            {
                var bar = new Rect(r.x, r.yMax + 4f, pw, 5f); Fill(bar, new Color(0.02f, 0.025f, 0.03f, 0.6f));
                if (hp > 0f) Fill(new Rect(bar.x, bar.y, bar.width * hp, bar.height), Color.Lerp(Amber, Green, Mathf.SmoothStep(0f, 1f, (hp - 0.7f) / 0.3f)));
                Frame(bar, new Color(Cream.r, Cream.g, Cream.b, LineAlpha));
            }
        }

        private void DrawObjective(ShiftManager sm)
        {
            string obj = sm.ObjectiveText; bool timer = sm.Phase == ShiftPhase.Mine || sm.Phase == ShiftPhase.Return;
            if (!ReferenceEquals(obj, _objSrc)) { _objSrc = obj; Measure(obj, _objS, ObjMaxW, out _objW, out _objH); }
            float w = Mathf.Max(_objW + 26f, timer ? 180f : 150f), h = 6f + 13f + _objH + (timer ? 19f : 0f) + 7f;
            var r = new Rect(Edge, Edge, w, h); Plate(r, Amber, 1f);
            Txt(new Rect(r.x + 13f, r.y + 6f, w - 26f, 12f), GameText.ObjectiveCaption, _capS, new Color(Cream.r, Cream.g, Cream.b, 0.5f));
            Txt(new Rect(r.x + 13f, r.y + 19f, _objW + 4f, _objH), obj, _objS, Cream);
            if (!timer) return;
            int sec = Mathf.CeilToInt(sm.TimeLeft); if (sec != _timerSec) { _timerSec = sec; _timerStr = GameText.Reactor(ShiftManager.FormatTime(sec)); }
            bool low = sm.TimeLeft < 90f;
            Txt(new Rect(r.x + 13f, r.y + 19f + _objH + 3f, w - 26f, 16f), _timerStr, _timerS, low ? new Color(Red.r, 0.3f + 0.2f * Mathf.Sin(_t * 8f), 0.2f) : Amber);
        }

        /// <summary>
        /// Sanity meter. Bright fill = effective sanity. The dim band right of it is temporary gas decay (recovers upstairs);
        /// the dark red band at the far end is the permanent loss from incinerating innocents. Colour follows the tier, the
        /// bar shakes at tier 3 and pulses whenever sanity drops.
        /// </summary>
        private void DrawSanity(float H)
        {
            var san = SanitySystem.Instance; if (san == null) return;
            float eff = san.Effective, bas = san.Baseline;
            if (eff < _sanShown - 0.05f) _sanPulse = Mathf.Min(1f, _sanPulse + (_sanShown - eff) * 0.12f + 0.15f);
            _sanShown = Mathf.MoveTowards(_sanShown, eff, Time.deltaTime * (eff > _sanShown ? 12f : 40f));
            _sanPulse = Mathf.MoveTowards(_sanPulse, 0f, Time.deltaTime * 1.2f);
            int tier = san.Tier;
            Color col = tier == 0 ? Green : tier == 1 ? Cream : tier == 2 ? Amber : Red;
            float shake = tier >= 3 ? Mathf.Sin(_t * 47f) * 1.5f : 0f;
            float low = tier >= 2 ? 0.6f + 0.4f * Mathf.Sin(_t * (tier >= 3 ? 9f : 4f)) : 1f;
            float top = H - (flashlight != null ? (player != null && player.Stamina01 < 0.99f ? 170f : 154f) : 100f);
            const float x = 42f, w = 160f;
            var plate = new Rect(24f + shake, top, 196f, 52f);
            Plate(plate, _sanPulse > 0.05f ? Red : col, 0.85f, _sanPulse);
            Txt(new Rect(x + shake, top + 4f, 170f, 20f), GameText.SanityLabel + "  " + Mathf.RoundToInt(_sanShown), _capS, new Color(col.r, col.g, col.b, low));
            float by = top + 28f;
            Fill(new Rect(x + shake, by, w, 10f), new Color(0, 0, 0, 0.6f));
            float baseW = w * Mathf.Clamp01(bas / 100f), effW = w * Mathf.Clamp01(_sanShown / 100f);
            Fill(new Rect(x + 1f + shake, by + 1f, baseW - 2f > 0f ? baseW - 2f : 0f, 8f), new Color(col.r, col.g, col.b, 0.22f));   // gas decay (recoverable)
            if (baseW < w) Fill(new Rect(x + baseW + shake, by + 1f, w - baseW - 1f, 8f), new Color(0.35f, 0.04f, 0.04f, 0.9f));       // permanent loss
            Fill(new Rect(x + 1f + shake, by + 1f, Mathf.Max(0f, effW - 2f), 8f), new Color(col.r, col.g, col.b, low));
            if (san.InGas) Fill(new Rect(x + shake, by + 12f, w, 2f), new Color(0.55f, 0.95f, 0.35f, 0.6f + 0.4f * Mathf.Sin(_t * 6f)));
        }

        private void DrawTorchAndStamina(float H)
        {
            if (flashlight == null) return;
            bool stam = player != null && player.Stamina01 < 0.99f;
            const float w = 128f, barW = w - 24f; float h = stam ? 35f : 28f, x = Edge + 12f, y = H - Bottom - h;
            Plate(new Rect(Edge, y, w, h), Amber, 0.85f);
            Txt(new Rect(x, y + 5f, barW, 12f), GameText.TorchLabel, _capS, new Color(Cream.r, Cream.g, Cream.b, 0.55f));
            Fill(new Rect(x, y + 19f, barW, 4f), new Color(0, 0, 0, 0.55f));
            Fill(new Rect(x, y + 19f, barW * flashlight.Charge01, 4f), flashlight.IsOn ? new Color(0.86f, 0.70f, 0.36f) : new Color(0.50f, 0.45f, 0.33f));
            if (!stam) return;
            Fill(new Rect(x, y + 26f, barW, 3f), new Color(0, 0, 0, 0.55f));
            Fill(new Rect(x, y + 26f, barW * player.Stamina01, 3f), new Color(0.52f, 0.68f, 0.78f));
        }

        private void DrawMessage(float W)
        {
            if (!_curActive) return;
            float a = Mathf.Clamp01(Mathf.Min(_curT / 0.2f, (_cur.Seconds - _curT) / 0.45f));
            float maxW = Mathf.Min(MsgMaxW, W - 2f * Edge);
            if (!ReferenceEquals(_msgSrc, _cur.Text) || _msgW != maxW)
            {
                _msgSrc = _cur.Text; _msgW = maxW; float tw; Measure(_cur.Text, _msgS, maxW - 28f, out tw, out _msgH); _msgTextW = tw;
            }
            float w = _msgTextW + 28f, h = _msgH + 14f; var r = new Rect((W - w) / 2f, MsgY, w, h);
            var tone = ToneColor(_cur.Tone); Plate(r, tone, a);
            Txt(new Rect(r.x + 14f, r.y + 7f, _msgTextW + 2f, _msgH), _cur.Text, _msgS, new Color(Cream.r, Cream.g, Cream.b, a));
        }

        private void DrawHint(Camera cam, float sc, float W, float H)
        {
            var hd = _hints; if (hd == null || !HintDirector.HintsEnabled) return;
            DrawMarkers(cam, sc, W, H, hd);
            if (hd.Text.Length == 0) return;
            // one low strip that hugs its content: [step label | hint text ... [H] Hide], sitting on the bottom safe margin
            string label = hd.StepLabel.Length > 0 ? hd.StepLabel : GameText.HintCaption;
            if (!ReferenceEquals(_hintLabelSrc, label)) { _hintLabelSrc = label; _hintLabelW = _badgeS.CalcSize(C(label)).x; }
            if (_hintNoteW < 0f) _hintNoteW = _noteS.CalcSize(C(GameText.HintHideNote)).x;
            float chrome = 12f + _hintLabelW + 19f + 16f + _hintNoteW + 10f;
            float inner = Mathf.Max(160f, Mathf.Min(HintMaxW, W * HintMaxFrac) - chrome);
            if (!ReferenceEquals(_hintSrc, hd.Text) || _hintW != inner) { _hintSrc = hd.Text; _hintW = inner; Measure(hd.Text, _hintS, inner, out _hintTextW, out _hintH); }
            float pw = chrome + _hintTextW, ph = Mathf.Max(30f, _hintH + 12f), age = Time.unscaledTime - hd.ChangedAt, a = Mathf.Clamp01(age / 0.25f);
            var r = new Rect((W - pw) / 2f, H - Bottom - ph, pw, ph); var tone = ToneColor(hd.Tone); _hintTop = r.y;
            Plate(r, tone, a, Mathf.Clamp01(1f - age / 0.9f) * 0.2f);
            float x = r.x + 12f;
            Txt(new Rect(x, r.y, _hintLabelW + 2f, ph), label, _badgeS, new Color(Amber.r, Amber.g, Amber.b, a)); x += _hintLabelW + 9f;
            Fill(new Rect(x, r.y + 8f, _px, ph - 16f), new Color(Cream.r, Cream.g, Cream.b, LineAlpha * a)); x += 10f;
            Txt(new Rect(x, r.y, _hintTextW + 2f, ph), hd.Text, _hintS, new Color(Cream.r, Cream.g, Cream.b, a));
            Txt(new Rect(r.xMax - 10f - _hintNoteW, r.y, _hintNoteW + 2f, ph), GameText.HintHideNote, _noteS, new Color(Cream.r, Cream.g, Cream.b, 0.45f * a));
        }

        /// <summary>Pulsing rings on the desk controls to use next; an elevator waypoint (label + distance) in the Descent and Return phases. Off-screen targets get an edge arrow.</summary>
        private void DrawMarkers(Camera cam, float sc, float W, float H, HintDirector hd)
        {
            if (cam == null) return;
            for (int i = 0; i < hd.ControlCount; i++) Marker(cam, sc, W, H, hd.ControlPos(i), false);
            if (hd.HasWaypoint) Marker(cam, sc, W, H, hd.WaypointPos, true);
        }

        private void Marker(Camera cam, float sc, float W, float H, Vector3 world, bool waypoint)
        {
            float dist = Vector3.Distance(cam.transform.position, world);
            if (waypoint && dist < 2.2f) return;
            Vector3 sp = cam.WorldToScreenPoint(world); bool behind = sp.z <= 0f;
            float x = sp.x / sc, y = (Screen.height - sp.y) / sc;
            if (behind) { x = W - x; y = H - y; }
            bool on = !behind && x > 24f && x < W - 24f && y > 24f && y < H - 24f;
            float pulse = 0.5f + 0.5f * Mathf.Sin(_t * 5f);
            var col = new Color(Amber.r, Amber.g, Amber.b, 0.4f + 0.4f * pulse);
            if (on)
            {
                float s = 34f + 7f * pulse; GUI.color = col; GUI.DrawTexture(new Rect(x - s / 2f, y - s / 2f, s, s), _ring);
            }
            else
            {
                float dx = x - W / 2f, dy = y - H / 2f, k = Mathf.Min((W / 2f - 48f) / Mathf.Max(Mathf.Abs(dx), 0.01f), (H / 2f - 48f) / Mathf.Max(Mathf.Abs(dy), 0.01f));
                x = W / 2f + dx * k; y = H / 2f + dy * k;
                var saved = GUI.matrix; GUIUtility.RotateAroundPivot(Mathf.Atan2(dx, -dy) * Mathf.Rad2Deg, new Vector2(x, y));
                GUI.color = col; GUI.DrawTexture(new Rect(x - 15f, y - 15f, 30f, 30f), _arrow); GUI.matrix = saved;
            }
            if (!waypoint) return;
            int metres = Mathf.RoundToInt(dist); if (metres != _wpMeters) { _wpMeters = metres; _wpLabel = GameText.Waypoint(GameText.WaypointElevator, metres); }
            float lw = _wpS.CalcSize(C(_wpLabel)).x + 20f, lh = 22f;
            float lx = Mathf.Clamp(x - lw / 2f, Edge, W - lw - Edge), ly = on ? y - 18f - lh - 3f : (y < H / 2f ? y + 21f : y - 21f - lh);
            var r = new Rect(lx, ly, lw, lh); Plate(r, Amber, 0.9f); Txt(new Rect(r.x + 1f, r.y, lw, lh), _wpLabel, _wpS, Amber);
        }

        private void DrawControlsHint(float W, float H)
        {
            if (_t >= 14f) return;
            float a = Mathf.Clamp01((14f - _t) / 2f) * Mathf.Clamp01(_t / 0.6f), maxW = Mathf.Min(W - 2f * Edge, W * 0.62f);
            if (!ReferenceEquals(_ctrlSrc, GameText.ControlsHint) || _ctrlW != maxW) { _ctrlSrc = GameText.ControlsHint; _ctrlW = maxW; _ctrlH = _ctrlS.CalcHeight(C(GameText.ControlsHint), maxW - 24f); }
            float tw = Mathf.Min(maxW - 24f, _ctrlS.CalcSize(C(GameText.ControlsHint)).x + 4f), w = tw + 24f, h = _ctrlH + 10f;
            // stacks just above the hint strip (or on the bottom margin when no hint is showing)
            var r = new Rect((W - w) / 2f, _hintTop - (_hintTop < H - Bottom ? 6f : 0f) - h, w, h); Plate(r, Cream, 0.85f * a);
            Txt(new Rect(r.x + 12f, r.y + 5f, tw, _ctrlH), GameText.ControlsHint, _ctrlS, new Color(Cream.r, Cream.g, Cream.b, 0.8f * a));
        }

        private void DrawEnd(float W, float H)
        {
            float a = Mathf.Clamp01(_endT / 1.6f);
            Fill(new Rect(0, 0, W, H), new Color(_win ? 0f : 0.12f, 0f, 0f, a * 0.92f));
            var accent = _win ? Green : Red;
            Txt(new Rect(0, H * 0.16f, W, 90f), _endTitle, _titleS, new Color(accent.r, accent.g, accent.b, a));
            float pw = Mathf.Min(900f, W - 120f), inner = pw - 64f;
            if (_endBodyH < 0f) { _endBodyH = _bodyS.CalcHeight(C(_endBody), inner); _endNextH = _nextS.CalcHeight(C(_endNext), inner); }
            float x = (W - pw) / 2f, y = H * 0.16f + 104f, bh = _endBodyH + 40f;
            Plate(new Rect(x, y, pw, bh), accent, a);
            Txt(new Rect(x + 32f, y + 20f, inner, _endBodyH), _endBody, _bodyS, new Color(Cream.r, Cream.g, Cream.b, a));
            y += bh + 14f; float nh = 24f + _endNextH + 22f;
            Plate(new Rect(x, y, pw, nh), Amber, a);
            Txt(new Rect(x + 32f, y + 10f, 200f, 20f), GameText.NextCaption, _capS, new Color(Amber.r, Amber.g, Amber.b, a));
            Txt(new Rect(x + 32f, y + 30f, inner, _endNextH), _endNext, _nextS, new Color(Cream.r, Cream.g, Cream.b, a));
            if (_endT > 2f) Txt(new Rect(0, y + nh + 28f, W, 40f), GameText.Restart, _bodyS, new Color(1, 1, 1, 0.65f + 0.3f * Mathf.Sin(_t * 3f)));
        }
    }
}
