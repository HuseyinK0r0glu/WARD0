using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Minimal immediate-mode overlay: crosshair and prompt, torch / stamina / sanity bars, messages, optional objective and
    /// hints, and full-screen effects (fade, steam, damage flash, detection vignette). Everything diegetic lives in
    /// the world; this is only feedback. All text comes from <see cref="GameText"/>.
    /// In-game elements are frameless: thin bars on a faint track and labels with a soft drop shadow, no boxes. Only the
    /// result screen and the F1 debug panel still use plates. What is shown is chosen in the "HUD Visibility" block; the
    /// hidden data stays reachable through the read-only properties at the bottom (for a pause menu).
    /// </summary>
    public class HudOverlay : MonoBehaviour
    {
        /// <summary>Colour language of a message or hint.</summary>
        public enum Tone { Info, Warn, Danger, Good }

        private struct Msg { public string Text; public float Seconds; public bool Important; public Tone Tone; }

        /// <summary>One bar: smoothed fill, trailing ghost behind a drop, opacity, and how long it has been at rest.</summary>
        private struct Meter { public float Shown, Ghost, Alpha, Calm; public bool Ready; }

        /// <summary>Resources path of the HUD font (Resources/Fonts/HudMono.ttf). Loaded when the field is left empty; works in the editor and in a build.</summary>
        public const string HudFontResource = "Fonts/HudMono";
        /// <summary>Earlier location of the font, still honoured in the editor. A font left here is not included in a build.</summary>
        public const string HudFontPath = "Assets/_Project/Art/Fonts/HudMono.ttf";

        private const float MinScale = 0.8f;         // never render the UI smaller than this (smallest Game view stays readable)
        private const int MaxQueue = 5;
        private const float Edge = 24f, Bottom = 28f;                 // safe margins from the screen edges (reference pixels at 1080p)
        private const float MsgY = 92f, MsgMaxW = 640f, ObjMaxW = 420f;
        private const float HintMaxW = 880f, HintMaxFrac = 0.46f;    // hint line hugs its text, capped at this share of the screen width
        private const float PlateAlpha = 0.52f, LineAlpha = 0.18f, StripAlpha = 0.72f;   // result screen and debug panel only
        // bars (reference pixels; they scale with the screen height like the rest of the HUD)
        private const float BarW = 136f, SanityW = 164f, BarH = 3f, BarGap = 16f, LabelH = 12f, LabelGap = 4f;
        private const float TrackAlpha = 0.18f, GhostAlpha = 0.30f;
        private const float BarFollow = 12f, GhostFollow = 2.2f;      // exponential follow rates (1/s): fill, then the slower ghost
        private const float FadeIn = 0.20f, FadeOut = 0.75f, CalmSeconds = 2f, FullEps = 0.995f;
        private const float SanityRestAlpha = 0.32f, SanityActiveAlpha = 0.92f, SanityCalmSeconds = 1.5f;
        private const float LegendIntroSeconds = 14f, ObjectiveBriefSeconds = 6f;

        private static readonly Color Cream = new Color(0.90f, 0.87f, 0.79f), Amber = new Color(0.84f, 0.64f, 0.30f), Red = new Color(0.92f, 0.33f, 0.28f), Green = new Color(0.48f, 0.80f, 0.55f);
        private static readonly Color Bone = new Color(0.82f, 0.80f, 0.74f), Rust = new Color(0.78f, 0.24f, 0.20f), Sage = new Color(0.60f, 0.71f, 0.69f);
        private static readonly Color SteamTint = new Color(0.38f, 0.40f, 0.42f);
        private static readonly GUIContent Gc = new GUIContent();
        private static float _px = 1f;               // one screen pixel in GUI units, so hairlines survive the UI scale
        private static float _dim = 1f;              // opacity of the in-game elements (Label / Fill); below 1 only while the pause menu is up
        private readonly string[] _stageText = new string[4];

        [SerializeField] private Interactor interactor;
        [SerializeField] private PlayerController player;
        [SerializeField] private FlashlightController flashlight;

        [Header("HUD Visibility")]
        [Tooltip("Top-left OBJECTIVE line (e.g. 'Triage: 1 / 3 miners processed').")]
        [SerializeField] private bool showObjectiveCounter = false;
        [Tooltip("With the counter off: still show the objective for a few seconds whenever it changes.")]
        [SerializeField] private bool showObjectiveBrieflyOnChange = false;
        [Tooltip("Bottom-centre step guidance, control rings and elevator waypoint. H still toggles them when the key is allowed.")]
        [SerializeField] private bool showStepHintsByDefault = false;
        [Tooltip("'WASD move / Space jump ...' line during the first seconds of the shift. It also shows while hints are toggled on with H.")]
        [SerializeField] private bool showControlLegendByDefault = false;
        [Tooltip("Top-centre 'SHIFT 07 ...' message at the start of the shift.")]
        [SerializeField] private bool showShiftIntroBanner = false;
        [Tooltip("H shows / hides the step hints and the control legend.")]
        [SerializeField] private bool allowHintToggleKey = true;
        [Tooltip("Reactor countdown in the mine. Kept separate from the objective counter: the shift fails when it reaches zero.")]
        [SerializeField] private bool showReactorTimer = true;

        [Header("HUD Bars")]
        [Tooltip("Stamina fades out when full; the torch bar fades out when the torch is off and fully charged.")]
        [SerializeField] private bool autoFadeBarsWhenFull = true;
        [Tooltip("Off: the sanity bar rests at a low opacity. On: it disappears completely while sanity is stable.")]
        [SerializeField] private bool autoFadeSanityWhenStable = false;

        [Header("Font")]
        [Tooltip("Optional HUD font. Left empty, Resources/Fonts/HudMono.ttf is used (editor and build); without it the default GUI font.")]
        [SerializeField] private Font hudFont;

        private float _fade = 1f, _flash; private Color _flashColor = Color.red;
        private Msg _cur; private bool _curActive; private float _curT; private readonly List<Msg> _queue = new List<Msg>(MaxQueue + 2);
        private bool _end, _win; private string _endTitle = "", _endBody = "", _endNext = ""; private float _endT, _endBodyH = -1f, _endNextH;
        private Texture2D _vig, _ring, _arrow; private GUIStyle _msgS, _objS, _capS, _capRS, _promptS, _keyS, _tagS, _hintS, _badgeS, _noteS, _timerS, _titleS, _bodyS, _nextS, _ctrlS, _dbgS, _wpS; private float _t;
        private bool _debug; private HintDirector _hints;
        private Meter _stam, _torch, _san; private float _focusA, _legendA, _objChangedAt = -100f; private bool _objDirty;
        // cached text measurements (recomputed only when the text changes)
        private string _msgSrc, _objSrc = "", _promptRaw, _promptText, _hintSrc, _hintLabelSrc, _timerStr = "", _wpLabel = "", _ctrlSrc;
        private float _msgW, _msgH, _msgTextW, _objW, _objH, _promptW, _keyW, _tagW, _hintW, _hintH, _hintTextW, _hintLabelW, _hintNoteW, _hintTop, _ctrlW, _ctrlH, _ctrlTextW; private int _timerSec = -1, _wpMeters = -1;

        // ------------------------------------------------------------ read-only data for menus (pause screen)
        /// <summary>Caption of the objective block ("OBJECTIVE").</summary>
        public string ObjectiveTitle => GameText.ObjectiveCaption;
        /// <summary>Current objective line, whether or not the HUD draws it.</summary>
        public string ObjectiveText { get { var sm = ShiftManager.Instance; return sm != null ? sm.ObjectiveText : ""; } }
        /// <summary>Completed part of the current objective (miners processed in triage, systems restored in the mine), 0 otherwise.</summary>
        public int ObjectiveDone { get { var sm = ShiftManager.Instance; return sm == null ? 0 : sm.Phase == ShiftPhase.Triage ? sm.MinersProcessed : sm.Phase == ShiftPhase.Mine ? sm.Repairs : 0; } }
        /// <summary>Size of the current objective (miners to process, systems to restore); 0 when the phase has no counter.</summary>
        public int ObjectiveTotal { get { var sm = ShiftManager.Instance; return sm == null ? 0 : sm.Phase == ShiftPhase.Triage ? sm.MinersToProcess : sm.Phase == ShiftPhase.Mine ? sm.RepairsNeeded : 0; } }
        /// <summary>Reactor countdown line while it runs (mine and return), empty otherwise.</summary>
        public string ReactorTimeText { get { var sm = ShiftManager.Instance; return sm != null && TimerRuns(sm) ? TimerText(sm) : ""; } }
        /// <summary>Step badge of the current hint ("2/4"), empty outside the scanner flow.</summary>
        public string ActiveHintStep => _hints != null ? _hints.StepLabel : "";
        /// <summary>Current step instruction, kept up to date even while hints are hidden.</summary>
        public string ActiveHintText => _hints != null ? _hints.Instruction : "";
        /// <summary>The key legend ("WASD move   Space jump ...").</summary>
        public string ControlLegend => GameText.ControlsHint;
        /// <summary>True while the step hints are drawn on the HUD.</summary>
        public bool HintsVisible => HintDirector.HintsEnabled;
        /// <summary>Show or hide the step hints from a menu (same switch as the H key).</summary>
        public void SetHintsVisible(bool on) { HintDirector.SetHintsEnabled(on); }
        /// <summary>Index of the running stage in the shift log (0 triage, 1 descent, 2 mine, 3 return); -1 when no shift runs or it has ended.</summary>
        public int StageIndex { get { var sm = ShiftManager.Instance; return sm == null || sm.Phase > ShiftPhase.Return ? -1 : (int)sm.Phase; } }
        /// <summary>Objective line of an earlier, finished stage (index below <see cref="StageIndex"/>), counters shown complete.</summary>
        public string FinishedStageText(int stage)
        {
            var sm = ShiftManager.Instance; if (sm == null || stage < 0 || stage > (int)ShiftPhase.Return) return "";
            if (_stageText[stage] == null) _stageText[stage] = GameText.ObjectiveDone((ShiftPhase)stage, sm.MinersToProcess, sm.RepairsNeeded);
            return _stageText[stage];
        }
        /// <summary>The font the HUD draws with (null: the default GUI font).</summary>
        public Font HudFont => hudFont;
        /// <summary>The player this HUD reads from.</summary>
        public PlayerController Player => player;
        /// <summary>True while the win / fail result screen is up.</summary>
        public bool ResultScreenVisible => _end;
        /// <summary>True while the F1 debug panel is up.</summary>
        public bool DebugPanelVisible => _debug;
        /// <summary>True during a fade or while the player is frozen by a scripted sequence (intro, elevator ride, death).</summary>
        public bool TransitionActive => _fade > 0.02f || (player != null && player.Frozen);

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
            if (!showShiftIntroBanner && m == GameText.Intro) return;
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
            if (hudFont == null) hudFont = Resources.Load<Font>(HudFontResource);
#if UNITY_EDITOR
            if (hudFont == null) hudFont = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(HudFontPath);
#endif
            MakeVignette(); _ring = MakeShape(true); _arrow = MakeShape(false);
            HintDirector.Configure(showStepHintsByDefault, allowHintToggleKey);
            _hints = HintDirector.Create(interactor, player); _hints.transform.SetParent(transform, false);
            // the pause menu and main menu ride on the HUD object, so the generated scene needs no extra wiring (explicit null test: ?? skips Unity's destroyed-object check)
            if (GetComponent<PauseMenuOverlay>() == null) gameObject.AddComponent<PauseMenuOverlay>();
            MainMenuOverlay.EnsureInstance(gameObject);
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

        /// <summary>Soft white ring (crosshair focus, control marker) or upward-pointing arrow (off-screen pointer), tinted at draw time.</summary>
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
            float dt = Time.deltaTime;
            _t += dt; if (_flash > 0f) _flash = Mathf.MoveTowards(_flash, 0f, dt * 0.8f);
            if (_end) _endT += dt;
            if (!PauseMenuOverlay.IsPaused && !MainMenuOverlay.IsOpen && !WakeUpIntroSequence.IsPlaying
                && UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.f1Key.wasPressedThisFrame) _debug = !_debug;
            if (_curActive)
            {
                _curT += dt; bool done = _curT >= _cur.Seconds;
                // something is waiting: let the current one go as soon as it has been readable long enough (important ones wait for important ones only)
                if (!done && _queue.Count > 0 && (!_cur.Important || _queue[0].Important) && _curT >= Mathf.Min(_cur.Seconds, 1f + 0.03f * _cur.Text.Length)) done = true;
                if (done) { _curActive = false; if (_queue.Count > 0) { Show(_queue[0]); _queue.RemoveAt(0); } }
            }
            else if (_queue.Count > 0) { Show(_queue[0]); _queue.RemoveAt(0); }
            TickMeters(dt);
        }

        /// <summary>Smooths every bar toward its real value and decides, per bar, whether it should currently be visible.</summary>
        private void TickMeters(float dt)
        {
            if (player != null)
            {
                float s = Mathf.Clamp01(player.Stamina01);
                _stam.Calm = s >= FullEps ? _stam.Calm + dt : 0f;
                Tick(ref _stam, s, !autoFadeBarsWhenFull || _stam.Calm < CalmSeconds ? 1f : 0f, dt);
            }
            if (flashlight != null)
            {
                float c = Mathf.Clamp01(flashlight.Charge01);
                _torch.Calm = !flashlight.IsOn && c >= FullEps ? _torch.Calm + dt : 0f;   // off and full: nothing to tell
                Tick(ref _torch, c, !autoFadeBarsWhenFull || _torch.Calm < CalmSeconds ? 1f : 0f, dt);
            }
            var san = SanitySystem.Instance;
            if (san != null)
            {
                float e = san.Effective / 100f;
                bool active = san.InGas || san.Tier >= 3 || (_san.Ready && Mathf.Abs(_san.Shown - e) > 0.002f);
                _san.Calm = active ? 0f : _san.Calm + dt;
                Tick(ref _san, e, _san.Calm < SanityCalmSeconds ? SanityActiveAlpha : (autoFadeSanityWhenStable ? 0f : SanityRestAlpha), dt);
            }

            var sm = ShiftManager.Instance;
            if (sm != null) { string obj = sm.ObjectiveText; if (!ReferenceEquals(obj, _objSrc)) { _objSrc = obj; _objDirty = true; _objChangedAt = Time.unscaledTime; } }
            bool focus = interactor != null && interactor.Focus != null;
            _focusA = Mathf.MoveTowards(_focusA, focus ? 1f : 0f, dt / 0.12f);
            bool legend = (HintDirector.HintsEnabled && HintDirector.ChosenByUser) || (showControlLegendByDefault && _t < LegendIntroSeconds);
            _legendA = Mathf.MoveTowards(_legendA, legend ? 1f : 0f, dt / (legend ? FadeIn : FadeOut));
        }

        /// <summary>The fill follows the value smoothly; after a drop the ghost lags behind and melts into it; opacity fades in fast and out slowly.</summary>
        private static void Tick(ref Meter m, float target, float alphaGoal, float dt)
        {
            if (!m.Ready) { m.Ready = true; m.Shown = m.Ghost = target; m.Alpha = alphaGoal; return; }
            m.Shown = Mathf.Lerp(m.Shown, target, 1f - Mathf.Exp(-BarFollow * dt));
            if (Mathf.Abs(m.Shown - target) < 0.0005f) m.Shown = target;
            m.Ghost = m.Ghost <= m.Shown ? m.Shown : Mathf.Lerp(m.Ghost, m.Shown, 1f - Mathf.Exp(-GhostFollow * dt));
            m.Alpha = Mathf.MoveTowards(m.Alpha, alphaGoal, dt / (alphaGoal > m.Alpha ? FadeIn : FadeOut));
        }

        private static Color ToneColor(Tone t)
        {
            switch (t) { case Tone.Warn: return Amber; case Tone.Danger: return Red; case Tone.Good: return Green; default: return Cream; }
        }

        /// <summary>Text colour for a toned line: bone for plain info, otherwise pulled toward the tone colour.</summary>
        private static Color ToneText(Tone t, float a) { return A(t == Tone.Info ? Bone : Color.Lerp(Bone, ToneColor(t), 0.6f), a); }

        private static Color A(Color c, float a) { return new Color(c.r, c.g, c.b, a); }

        private GUIStyle Style(int size, FontStyle fs, TextAnchor al, bool wrap)
        {
            var st = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = fs, alignment = al, wordWrap = wrap, richText = true, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Overflow };
            if (hudFont != null) st.font = hudFont;
            return st;
        }

        private void Styles()
        {
            if (_msgS != null) return;
            _msgS = Style(16, FontStyle.Normal, TextAnchor.MiddleCenter, true);
            _objS = Style(16, FontStyle.Normal, TextAnchor.UpperLeft, true);
            _capS = Style(10, FontStyle.Bold, TextAnchor.UpperLeft, false);
            _capRS = Style(10, FontStyle.Bold, TextAnchor.UpperRight, false);
            _promptS = Style(15, FontStyle.Normal, TextAnchor.MiddleLeft, false);
            _keyS = Style(13, FontStyle.Bold, TextAnchor.MiddleLeft, false);
            _tagS = Style(10, FontStyle.Bold, TextAnchor.MiddleLeft, false);
            _hintS = Style(15, FontStyle.Normal, TextAnchor.UpperLeft, true);
            _badgeS = Style(13, FontStyle.Bold, TextAnchor.UpperLeft, false);
            _noteS = Style(10, FontStyle.Normal, TextAnchor.UpperLeft, false);
            _timerS = Style(13, FontStyle.Bold, TextAnchor.UpperLeft, false);
            _titleS = Style(64, FontStyle.Bold, TextAnchor.MiddleCenter, false);
            _bodyS = Style(30, FontStyle.Normal, TextAnchor.MiddleCenter, true);
            _nextS = Style(26, FontStyle.Normal, TextAnchor.UpperCenter, true);
            _ctrlS = Style(12, FontStyle.Normal, TextAnchor.MiddleCenter, true);
            _dbgS = Style(11, FontStyle.Normal, TextAnchor.UpperLeft, true);
            _wpS = Style(12, FontStyle.Bold, TextAnchor.MiddleCenter, false);
            _keyW = _keyS.CalcSize(C(GameText.KeyInteract)).x; _tagW = _tagS.CalcSize(C(GameText.KeyHold)).x;
            _hintNoteW = _noteS.CalcSize(C(GameText.HintHideNote)).x;
        }

        // ------------------------------------------------------------ drawing helpers
        private static GUIContent C(string s) { Gc.text = s; return Gc; }

        /// <summary>Frameless HUD text: the label over a thin, soft dark drop shadow (one tight copy, one fainter and lower).</summary>
        private static void Label(Rect r, string s, GUIStyle st, Color c)
        {
            c.a *= _dim; var content = C(s); var o = st.normal.textColor; GUI.color = Color.white; float d = Mathf.Max(1f, _px);
            st.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.70f); GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), content, st);
            st.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.28f); GUI.Label(new Rect(r.x, r.y + 2f * d, r.width, r.height), content, st);
            st.normal.textColor = c; GUI.Label(r, content, st); st.normal.textColor = o;
        }

        /// <summary>Text with a dark outline (four diagonal copies). Result screen and debug panel.</summary>
        private static void Txt(Rect r, string s, GUIStyle st, Color c)
        {
            var content = C(s); var o = st.normal.textColor; GUI.color = Color.white;
            st.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.8f); float d = st.fontSize >= 24 ? 1.6f : 1f;
            GUI.Label(new Rect(r.x - d, r.y - d, r.width, r.height), content, st); GUI.Label(new Rect(r.x + d, r.y - d, r.width, r.height), content, st);
            GUI.Label(new Rect(r.x - d, r.y + d, r.width, r.height), content, st); GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), content, st);
            st.normal.textColor = c; GUI.Label(r, content, st); st.normal.textColor = o;
        }

        private static void Fill(Rect r, Color c) { c.a *= _dim; GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); }

        /// <summary>
        /// Frameless bar: a faint track, the fill (0-1 of the width, from the left) and, right of it, the paler ghost of the
        /// value it just dropped from. <paramref name="a"/> is the opacity of the whole bar.
        /// </summary>
        private static void Bar(Rect r, float fill, float ghost, Color col, float a)
        {
            Fill(r, A(Bone, TrackAlpha * a));
            if (ghost > fill) Fill(new Rect(r.x + r.width * fill, r.y, r.width * (ghost - fill), r.height), A(col, col.a * GhostAlpha * a));
            if (fill > 0f) Fill(new Rect(r.x, r.y, r.width * fill, r.height), A(col, col.a * a));
        }

        /// <summary>Translucent anthracite card with a one-pixel hairline border and a thin accent strip on the left. Result screen and debug panel.</summary>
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

        /// <summary>Width and wrapped height of <paramref name="s"/> in <paramref name="st"/>, limited to <paramref name="maxW"/>.</summary>
        private static void Measure(string s, GUIStyle st, float maxW, out float w, out float h)
        {
            w = Mathf.Min(maxW, st.CalcSize(C(s)).x + 2f); h = st.CalcHeight(C(s), w);
        }

        private static bool TimerRuns(ShiftManager sm) { return sm.Phase == ShiftPhase.Mine || sm.Phase == ShiftPhase.Return; }

        private string TimerText(ShiftManager sm)
        {
            int sec = Mathf.CeilToInt(sm.TimeLeft); if (sec != _timerSec) { _timerSec = sec; _timerStr = GameText.Reactor(ShiftManager.FormatTime(sec)); }
            return _timerStr;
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
            if (cam != null)
            {
                float steamOpacity = SteamBurst.Occlusion(cam.transform.position);
                if (steamOpacity > 0.01f)
                    Fill(new Rect(0, 0, W, H), A(SteamTint, steamOpacity));
            }

            // bars, crosshair, prompts and hints fade out under the pause menu; hidden completely during Main Menu and Wake-Up intro
            _dim = 1f - PauseMenuOverlay.OpenAmount;
            if (!_end && sm != null && _dim > 0.01f
                && !MainMenuOverlay.IsOpen && !WakeUpIntroSequence.IsPlaying
                && !NarrativeDocumentOverlay.IsOpen && !EndingSequenceController.IsEndingActive)
            {
                DrawCrosshairAndPrompt(W, H);
                DrawObjective(sm);
                DrawTriageQuota(sm, W, H);
                DrawStaminaAndTorch(H);
                DrawSanity(W, H);
                DrawMessage(W);
                DrawHint(cam, sc, W, H);
                DrawControlsHint(W, H);
            }
            _dim = 1f;

            // fade to black
            if (_fade > 0.001f) Fill(new Rect(0, 0, W, H), new Color(0, 0, 0, _fade));

            if (_end) DrawEnd(W, H);

            if (_debug && sm != null)
            {
                var s = SanitySystem.Instance;
                var q = TestQuotaManager.Instance;
                var seed = RunSeedManager.Instance;
                string d = "phase " + sm.Phase + "  shift " + sm.CurrentShiftNumber + "/" + sm.TotalShifts + "  seed " + (seed != null ? seed.MasterSeed.ToString() : "-")
                    + "\nsanity " + (s != null ? s.Effective.ToString("0") + " (base " + s.Baseline.ToString("0") + ", decay " + s.Decay.ToString("0") + ", tier " + s.Tier + ")" : "-")
                    + (q != null && q.HasActiveMiner ? "  scans " + q.RemainingQuota + "/" + q.MaxQuota : "")
                    + "\nlight " + LightMeter.Level.ToString("0.00") + "  hidden " + (player != null && player.IsHidden)
                    + "\ndetect " + PatrolEnemy.MaxDetection.ToString("0.00");
                Plate(new Rect(W - Edge - 420f, Edge + 24f, 420f, 74f), Amber, 1f); Txt(new Rect(W - Edge - 408f, Edge + 30f, 400f, 64f), d, _dbgS, Amber);
            }
            GUI.matrix = m; GUI.color = Color.white;
        }

        /// <summary>
        /// Idle: a small, quiet dot. Looking at something usable: the dot opens into a thin ring and a boxless label
        /// ("E   Switch MAIN POWER on") appears under it. Hold actions get a thin amber line that fills up.
        /// </summary>
        private void DrawCrosshairAndPrompt(float W, float H)
        {
            var focus = interactor != null ? interactor.Focus : null;
            float cx = W / 2f, cy = H / 2f, f = _focusA;
            if (f < 0.99f)
            {
                Fill(new Rect(cx - 2f, cy - 2f, 4f, 4f), new Color(0f, 0f, 0f, 0.22f * (1f - f)));
                Fill(new Rect(cx - 1.25f, cy - 1.25f, 2.5f, 2.5f), A(Bone, 0.42f * (1f - f)));
            }
            if (f > 0.01f) { float s = Mathf.Lerp(8f, 18f, f); GUI.color = A(Bone, 0.78f * f * _dim); GUI.DrawTexture(new Rect(cx - s / 2f, cy - s / 2f, s, s), _ring); }
            if (focus == null) return;

            string raw = focus.Prompt; bool hold = focus.HoldSeconds > 0f;
            if (!ReferenceEquals(raw, _promptRaw) && raw != _promptRaw)
            {
                _promptRaw = raw; _promptText = raw;
                if (raw.StartsWith("Hold E: ", System.StringComparison.Ordinal)) _promptText = raw.Substring(8);
                else if (raw.StartsWith("E: ", System.StringComparison.Ordinal)) _promptText = raw.Substring(3);
                _promptW = _promptS.CalcSize(C(_promptText)).x;
            }
            const float lh = 20f;
            string keyCap = !string.IsNullOrEmpty(focus.KeyLabel) ? focus.KeyLabel : GameText.KeyInteract;
            float curKeyW = keyCap == GameText.KeyInteract ? _keyW : _keyS.CalcSize(C(keyCap)).x;
            float tagW = hold ? _tagW + 6f : 0f, total = tagW + curKeyW + 12f + _promptW, x = cx - total / 2f, y = cy + 20f;
            if (hold) { Label(new Rect(x, y, tagW, lh), GameText.KeyHold, _tagS, A(Amber, 0.85f * f)); x += tagW; }
            Label(new Rect(x, y, curKeyW + 2f, lh), keyCap, _keyS, A(Amber, f)); x += curKeyW + 12f;
            Label(new Rect(x, y, _promptW + 4f, lh), _promptText, _promptS, A(Bone, 0.95f * f));
            if (!hold) return;
            float hp = Mathf.Clamp01(interactor.HoldProgress), lw = Mathf.Max(total, 72f);
            var line = new Rect(cx - lw / 2f, y + lh + 4f, lw, 2f);
            Fill(line, A(Bone, TrackAlpha * f));
            if (hp > 0f) Fill(new Rect(line.x, line.y, line.width * hp, line.height), A(Color.Lerp(Amber, Green, Mathf.SmoothStep(0f, 1f, (hp - 0.7f) / 0.3f)), f));
        }

        /// <summary>
        /// Top-left, no box. The objective line follows the visibility flags (always, briefly after a change, or never);
        /// the reactor countdown has its own flag because the shift fails when it runs out.
        /// </summary>
        private void DrawObjective(ShiftManager sm)
        {
            float y = Edge, a = 0f;
            if (showObjectiveCounter) a = 1f;
            else if (showObjectiveBrieflyOnChange) { float age = Time.unscaledTime - _objChangedAt; a = Mathf.Clamp01(Mathf.Min(age / FadeIn, (ObjectiveBriefSeconds - age) / FadeOut)); }
            if (a > 0.01f && _objSrc.Length > 0)
            {
                if (_objDirty) { _objDirty = false; Measure(_objSrc, _objS, ObjMaxW, out _objW, out _objH); }
                Label(new Rect(Edge, y, ObjMaxW, LabelH), GameText.ObjectiveCaption, _capS, A(Bone, 0.55f * a));
                Label(new Rect(Edge, y + LabelH + 2f, _objW + 4f, _objH), _objSrc, _objS, A(Bone, a));
                y += LabelH + 2f + _objH + 4f;
            }
            if (!showReactorTimer || !TimerRuns(sm)) return;
            bool low = sm.TimeLeft < 90f;
            Label(new Rect(Edge, y, 240f, 16f), TimerText(sm), _timerS, low ? A(Rust, 0.75f + 0.25f * Mathf.Sin(_t * 8f)) : A(Amber, 0.9f));
        }

        /// <summary>
        /// Minimal frameless triage-only scan quota indicator (top-right) and brief depleted warning.
        /// Hidden automatically during Descent, Mine, Return, Complete, and Failed phases.
        /// </summary>
        private void DrawTriageQuota(ShiftManager sm, float W, float H)
        {
            if (sm == null || sm.Phase != ShiftPhase.Triage) return;
            var q = TestQuotaManager.Instance;
            if (q == null || !q.HasActiveMiner) return;

            int rem = q.RemainingQuota;
            int max = q.MaxQuota;
            Color col = rem <= 0 ? A(Rust, 0.88f) : (rem == 1 ? A(Amber, 0.90f) : A(Bone, 0.78f));
            string txt = GameText.ScansRemaining(rem, max);
            Label(new Rect(W - Edge - 180f, Edge, 180f, 16f), txt, _capRS, col);

            float blockedA = q.BlockedNoticeAlpha;
            if (blockedA > 0.01f)
            {
                float bw = Mathf.Min(460f, Mathf.Max(120f, W - 48f));
                float bx = Mathf.Max(24f, (W - bw) * 0.5f);
                Label(new Rect(bx, H * 0.5f + 86f, bw, 22f), GameText.QuotaDepleted, _msgS, A(Rust, 0.92f * blockedA));
            }
        }

        /// <summary>
        /// Bottom-left: two separate thin bars, STAMINA above TORCH, each with its own small label and its own fade.
        /// No container: only a faint track behind each fill.
        /// </summary>
        private void DrawStaminaAndTorch(float H)
        {
            float torchY = H - Bottom - BarH, stamY = torchY - LabelGap - LabelH - BarGap - BarH;
            if (flashlight != null && _torch.Alpha > 0.01f)
            {
                float a = _torch.Alpha, c = _torch.Shown;
                var col = Color.Lerp(Rust, Amber, Mathf.InverseLerp(0.15f, 0.25f, c));
                if (c < 0.2f) col.a = 0.72f + 0.28f * Mathf.Sin(_t * 6f);            // nearly empty: rust, gently pulsing
                else if (!flashlight.IsOn) col.a = 0.7f;
                var label = new Rect(Edge, torchY - LabelGap - LabelH, BarW, LabelH);
                Label(label, GameText.TorchCaption, _capS, A(Bone, 0.85f * a));
                Label(label, GameText.KeyTorch, _capRS, A(Bone, 0.35f * a));
                Bar(new Rect(Edge, torchY, BarW, BarH), c, _torch.Ghost, col, a);
            }
            if (player != null && _stam.Alpha > 0.01f)
            {
                float a = _stam.Alpha, s = _stam.Shown;
                var col = A(Bone, Mathf.Lerp(0.5f, 1f, Mathf.InverseLerp(0.05f, 0.25f, s)));   // washed out when exhausted
                Label(new Rect(Edge, stamY - LabelGap - LabelH, BarW, LabelH), GameText.StaminaLabel, _capS, A(Bone, 0.85f * a));
                Bar(new Rect(Edge, stamY, BarW, BarH), s, _stam.Ghost, col, a);
            }
        }

        /// <summary>
        /// Bottom-right sanity bar, on the same baseline as the torch bar. Filled left to right, so the permanent ceiling
        /// reads as a notch toward the right end: fill = effective sanity, the faint band up to the notch = temporary gas
        /// decay (recoverable), the empty track right of the notch = permanent loss. Dark cuts mark the tier thresholds.
        /// Colour runs sage (stable) to amber (strained) to rust (critical); it pulses in gas and in the critical tier.
        /// </summary>
        private void DrawSanity(float W, float H)
        {
            var san = SanitySystem.Instance; if (san == null || _san.Alpha < 0.01f) return;
            float t1 = san.Tier1Threshold / 100f, t2 = san.Tier2Threshold / 100f, t3 = san.Tier3Threshold / 100f;
            float e = _san.Shown, bas = Mathf.Clamp01(san.Baseline / 100f), a = _san.Alpha;
            Color col = e >= t1 ? Sage : e >= t2 ? Color.Lerp(Amber, Sage, Mathf.InverseLerp(t2, t1, e)) : e >= t3 ? Color.Lerp(Rust, Amber, Mathf.InverseLerp(t3, t2, e)) : Rust;
            if (san.InGas || san.Tier >= 3) a *= 0.84f + 0.16f * Mathf.Sin(_t * 4.5f);
            var r = new Rect(W - Edge - SanityW, H - Bottom - BarH, SanityW, BarH);
            Label(new Rect(r.x, r.y - LabelGap - LabelH, r.width, LabelH), GameText.SanityLabel, _capRS, A(Bone, 0.85f * a));
            bool lowered = bas < FullEps;
            Fill(r, A(Bone, TrackAlpha * a));
            if (lowered) Fill(new Rect(r.x, r.y, r.width * bas, r.height), A(col, 0.2f * a));
            if (_san.Ghost > e) Fill(new Rect(r.x + r.width * e, r.y, r.width * (_san.Ghost - e), r.height), A(col, GhostAlpha * a));
            if (e > 0f) Fill(new Rect(r.x, r.y, r.width * e, r.height), A(col, a));
            Cut(r, t1, a); Cut(r, t2, a); Cut(r, t3, a);
            if (lowered) Fill(new Rect(r.x + r.width * bas - _px * 0.5f, r.y - 2f, _px, r.height + 4f), A(Bone, 0.8f * a));
        }

        /// <summary>Two-pixel dark gap across a bar at <paramref name="at"/> (0-1): a segment break, not a drawn tick.</summary>
        private static void Cut(Rect r, float at, float a)
        {
            if (at <= 0f || at >= 1f) return;
            Fill(new Rect(r.x + r.width * at - _px, r.y, 2f * _px, r.height), new Color(0f, 0f, 0f, 0.85f * a));
        }

        private void DrawMessage(float W)
        {
            if (!_curActive) return;
            float a = Mathf.Clamp01(Mathf.Min(_curT / 0.2f, (_cur.Seconds - _curT) / 0.45f));
            float maxW = Mathf.Max(120f, Mathf.Min(MsgMaxW, W - 48f));
            if (!ReferenceEquals(_msgSrc, _cur.Text) || _msgW != maxW)
            {
                _msgSrc = _cur.Text; _msgW = maxW; float tw; Measure(_cur.Text, _msgS, maxW, out tw, out _msgH); _msgTextW = Mathf.Min(tw, maxW);
            }
            float mx = Mathf.Max(24f, (W - _msgTextW) * 0.5f);
            Label(new Rect(mx, MsgY, _msgTextW, _msgH), _cur.Text, _msgS, ToneText(_cur.Tone, a));
        }

        private void DrawHint(Camera cam, float sc, float W, float H)
        {
            var hd = _hints; if (hd == null || !HintDirector.HintsEnabled) return;
            DrawMarkers(cam, sc, W, H, hd);
            if (hd.Text.Length == 0) return;
            // one boxless line that hugs its content: step label, hint text, then the faint [H] Hide note; it sits on the bottom safe margin
            string label = hd.StepLabel.Length > 0 ? hd.StepLabel : GameText.HintCaption;
            if (!ReferenceEquals(_hintLabelSrc, label)) { _hintLabelSrc = label; _hintLabelW = _badgeS.CalcSize(C(label)).x; }
            float noteW = allowHintToggleKey ? 16f + _hintNoteW : 0f, chrome = _hintLabelW + 12f + noteW;
            float maxTotalW = Mathf.Max(160f, Mathf.Min(HintMaxW, Mathf.Min(W * HintMaxFrac, W - 48f)));
            float inner = Mathf.Max(80f, maxTotalW - chrome);
            if (!ReferenceEquals(_hintSrc, hd.Text) || _hintW != inner) { _hintSrc = hd.Text; _hintW = inner; Measure(hd.Text, _hintS, inner, out _hintTextW, out _hintH); }
            float pw = Mathf.Min(chrome + _hintTextW, W - 48f), ph = _hintH, a = Mathf.Clamp01((Time.unscaledTime - hd.ChangedAt) / 0.25f);
            float x = Mathf.Max(24f, (W - pw) * 0.5f), y = H - Bottom - ph; _hintTop = y;
            Label(new Rect(x, y + 2f, _hintLabelW + 2f, 18f), label, _badgeS, A(Amber, a)); x += _hintLabelW + 12f;
            Label(new Rect(x, y, _hintTextW + 2f, ph), hd.Text, _hintS, ToneText(hd.Tone, a)); x += _hintTextW + 16f;
            if (allowHintToggleKey) Label(new Rect(x, y + 5f, _hintNoteW + 2f, 14f), GameText.HintHideNote, _noteS, A(Bone, 0.4f * a));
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
            var col = new Color(Amber.r, Amber.g, Amber.b, (0.4f + 0.4f * pulse) * _dim);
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
            float lw = _wpS.CalcSize(C(_wpLabel)).x + 4f, lh = 18f;
            float lx = Mathf.Clamp(x - lw / 2f, Edge, W - lw - Edge), ly = on ? y - 20f - lh : (y < H / 2f ? y + 20f : y - 20f - lh);
            Label(new Rect(lx, ly, lw, lh), _wpLabel, _wpS, A(Amber, 0.95f));
        }

        /// <summary>Key legend, boxless, stacked just above the hint line (or on the bottom margin when no hint is showing).</summary>
        private void DrawControlsHint(float W, float H)
        {
            if (_legendA < 0.01f) return;
            float maxW = Mathf.Max(120f, Mathf.Min(W - 48f, W * 0.62f));
            if (!ReferenceEquals(_ctrlSrc, GameText.ControlsHint) || _ctrlW != maxW) { _ctrlSrc = GameText.ControlsHint; _ctrlW = maxW; Measure(GameText.ControlsHint, _ctrlS, maxW, out _ctrlTextW, out _ctrlH); }
            float cw = Mathf.Min(_ctrlTextW, W - 48f);
            float y = _hintTop - (_hintTop < H - Bottom ? 8f : 0f) - _ctrlH;
            Label(new Rect(Mathf.Max(24f, (W - cw) * 0.5f), y, cw, _ctrlH), GameText.ControlsHint, _ctrlS, A(Bone, 0.7f * _legendA));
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
