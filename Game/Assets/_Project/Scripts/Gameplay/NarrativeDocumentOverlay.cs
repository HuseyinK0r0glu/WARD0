using UnityEngine;
using UnityEngine.InputSystem;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Shared weathered analog document reader overlay (<c>OnGUI</c>, <c>HudMono.ttf</c>) for both
    /// the in-booth Personnel Dossier clipboard and physical Mine Notes found during Descents 1 &amp; 2.
    /// Runs at execution order -550 (before <see cref="PauseMenuOverlay"/> at -500) so closing with
    /// <c>ESC</c> or <c>E</c> consumes the keypress cleanly and never opens the pause menu.
    /// </summary>
    [DefaultExecutionOrder(-550)]
    [DisallowMultipleComponent]
    public class NarrativeDocumentOverlay : MonoBehaviour
    {
        public static NarrativeDocumentOverlay Instance { get; private set; }
        public static bool IsOpen { get; private set; }
        public static int ClosedFrame { get; private set; } = -1;

        private enum DocMode { None, Dossier, MineNote }

        private static readonly Color BackdropCol = new Color(0.035f, 0.038f, 0.036f, 0.74f);
        private static readonly Color CardBgCol = new Color(0.095f, 0.098f, 0.092f, 0.96f);
        private static readonly Color PaperTintCol = new Color(0.135f, 0.128f, 0.112f, 0.94f);
        private static readonly Color Amber = new Color(0.847f, 0.608f, 0.235f);     // #D89B3C
        private static readonly Color Cream = new Color(0.867f, 0.839f, 0.773f);     // #DDD6C5
        private static readonly Color Muted = new Color(0.66f, 0.64f, 0.58f);
        private static readonly Color Rust = new Color(0.78f, 0.26f, 0.20f);
        private static readonly Color Hairline = new Color(0.78f, 0.75f, 0.68f);
        private static readonly GUIContent Gc = new GUIContent();

        private DocMode _mode = DocMode.None;
        private CharacterProfileDto _dossierProfile;
        private MineNoteDto _mineNote;
        private int _openedFrame = -1;
        private bool _savedPlayerFrozen;
        private PlayerController _player;
        private Font _font;

        private GUIStyle _overS, _titleS, _metaS, _lblS, _valS, _bodyS, _hintS, _footS;
        private int _styledHeight = -1;
        private float _s = 1f;

        public static NarrativeDocumentOverlay EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<NarrativeDocumentOverlay>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            if (host == null) host = new GameObject("Narrative Document Overlay");
            var comp = host.GetComponent<NarrativeDocumentOverlay>();
            if (comp == null) comp = host.AddComponent<NarrativeDocumentOverlay>();
            Instance = comp;
            return comp;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            IsOpen = false;
            ClosedFrame = -1;
            _font = Resources.Load<Font>(HudOverlay.HudFontResource);
#if UNITY_EDITOR
            if (_font == null) _font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(HudOverlay.HudFontPath);
#endif
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                IsOpen = false;
                Instance = null;
            }
        }

        public void OpenDossier(CharacterProfileDto profile, PlayerController player)
        {
            _dossierProfile = profile;
            _mineNote = null;
            OpenInternal(DocMode.Dossier, player);
        }

        public void OpenMineNote(MineNoteDto note, PlayerController player)
        {
            if (note == null) return;
            _mineNote = note;
            _dossierProfile = null;
            OpenInternal(DocMode.MineNote, player);
        }

        private void OpenInternal(DocMode mode, PlayerController player)
        {
            _mode = mode;
            _player = player != null ? player : FindFirstObjectByType<PlayerController>();
            if (!IsOpen && _player != null)
            {
                _savedPlayerFrozen = _player.Frozen;
                _player.Frozen = true;
            }
            IsOpen = true;
            _openedFrame = Time.frameCount;
            ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.10f);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            _mode = DocMode.None;
            ClosedFrame = Time.frameCount;
            if (_player != null) _player.Frozen = _savedPlayerFrozen;
            if (!PauseMenuOverlay.IsPaused && !EndingSequenceController.IsEndingActive)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.08f);
        }

        private void Update()
        {
            if (!IsOpen) return;
            if (Time.frameCount == _openedFrame) return;

            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.escapeKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame)
            {
                Close();
            }
        }

        private void EnsureStyles()
        {
            if (_overS != null && _styledHeight == Screen.height) return;
            _styledHeight = Screen.height;
            _s = Mathf.Clamp(Screen.height / 1080f, 0.72f, 1.40f);
            _overS = MkStyle(11f, FontStyle.Bold, false);
            _titleS = MkStyle(22f, FontStyle.Bold, true);
            _metaS = MkStyle(12f, FontStyle.Bold, true);
            _lblS = MkStyle(11f, FontStyle.Bold, false);
            _valS = MkStyle(14f, FontStyle.Normal, true);
            _bodyS = MkStyle(16f, FontStyle.Normal, true);
            _hintS = MkStyle(12f, FontStyle.Italic, true);
            _footS = MkStyle(11f, FontStyle.Bold, false);
        }

        private GUIStyle MkStyle(float pt, FontStyle fs, bool wrap)
        {
            var st = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(10, Mathf.RoundToInt(pt * _s)),
                fontStyle = fs,
                wordWrap = wrap,
                alignment = TextAnchor.UpperLeft,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                clipping = TextClipping.Overflow
            };
            if (_font != null) st.font = _font;
            return st;
        }

        private void OnGUI()
        {
            if (!IsOpen || _mode == DocMode.None || Event.current.type != EventType.Repaint) return;
            GUI.depth = -60;
            GUI.matrix = Matrix4x4.identity;
            EnsureStyles();

            float W = Screen.width;
            float H = Screen.height;
            float s = _s;

            // Dark matte charcoal backdrop
            Fill(0f, 0f, W, H, BackdropCol);

            float cardW = Mathf.Round(Mathf.Clamp(W * 0.44f, 480f * s, 720f * s));
            float pad = Mathf.Round(30f * s);
            float innerW = cardW - pad * 2f;

            float contentH = MeasureContent(innerW);
            float cardH = Mathf.Round(contentH + pad * 2f);
            float x = Mathf.Round((W - cardW) * 0.5f);
            float y = Mathf.Round((H - cardH) * 0.5f);

            // Soft drop shadow
            Fill(x - 6f * s, y + 6f * s, cardW + 12f * s, cardH + 10f * s, new Color(0f, 0f, 0f, 0.42f));
            // Card body (matte weathered charcoal / aged paper)
            Fill(x, y, cardW, cardH, _mode == DocMode.MineNote ? PaperTintCol : CardBgCol);
            // Outer hairline + warm amber corner ticks
            Hair(x, y, cardW, 1f, Hairline, 0.18f);
            Hair(x, y + cardH - 1f, cardW, 1f, Hairline, 0.18f);
            Hair(x, y, 1f, cardH, Hairline, 0.18f);
            Hair(x + cardW - 1f, y, 1f, cardH, Hairline, 0.18f);
            float tick = Mathf.Round(12f * s);
            Hair(x, y, tick, 2f, Amber, 0.85f);
            Hair(x, y, 2f, tick, Amber, 0.85f);
            Hair(x + cardW - tick, y, tick, 2f, Amber, 0.85f);
            Hair(x + cardW - 2f, y, 2f, tick, Amber, 0.85f);
            Hair(x, y + cardH - 2f, tick, 2f, Amber, 0.45f);
            Hair(x + cardW - tick, y + cardH - 2f, tick, 2f, Amber, 0.45f);

            DrawContent(x + pad, y + pad, innerW);
            GUI.color = Color.white;
        }

        private float MeasureContent(float innerW)
        {
            return LayoutContent(0f, 0f, innerW, false);
        }

        private void DrawContent(float x, float y, float innerW)
        {
            LayoutContent(x, y, innerW, true);
        }

        private float LayoutContent(float x, float y, float w, bool draw)
        {
            float s = _s;
            float cy = y;

            if (_mode == DocMode.Dossier)
            {
                if (draw) Label(new Rect(x, cy, w, _overS.lineHeight + 2f), "WARD 0  //  PERSONNEL DOSSIER", _overS, Amber);
                cy += _overS.lineHeight + 6f * s;

                if (_dossierProfile == null || _dossierProfile.dossier == null)
                {
                    if (draw) Label(new Rect(x, cy, w, _titleS.lineHeight + 4f), "NO SUBJECT IN CELL A", _titleS, Muted);
                    cy += _titleS.lineHeight + 14f * s;
                    if (draw) Hair(x, cy, w, 1f, Hairline, 0.16f);
                    cy += 16f * s;
                    string emptyMsg = "Wait for the next miner to enter Containment Cell A before reviewing their file.";
                    float eh = _bodyS.CalcHeight(C(emptyMsg), w);
                    if (draw) Label(new Rect(x, cy, w, eh + 4f), emptyMsg, _bodyS, Muted);
                    cy += eh + 24f * s;
                }
                else
                {
                    var d = _dossierProfile.dossier;
                    string nameStr = (_dossierProfile.fullName ?? "UNKNOWN").ToUpperInvariant();
                    float th = _titleS.CalcHeight(C(nameStr), w);
                    if (draw) Label(new Rect(x, cy, w, th + 4f), nameStr, _titleS, Cream);
                    cy += th + 10f * s;
                    if (draw) { Hair(x, cy, w, 1f, Hairline, 0.18f); Hair(x, cy, 48f * s, 2f, Amber, 0.85f); }
                    cy += 16f * s;

                    cy = DossierRow(x, cy, w, "ID", d.id, Cream, draw);
                    cy = DossierRow(x, cy, w, "ROLE", d.role, Cream, draw);
                    cy = DossierRow(x, cy, w, "SECTOR", d.sector, Cream, draw);
                    cy = DossierRow(x, cy, w, "MED FLAG", d.medFlag, Amber, draw);
                    cy = DossierRow(x, cy, w, "FILE NOTE", d.note, Muted, draw);
                    cy += 10f * s;
                }
            }
            else if (_mode == DocMode.MineNote && _mineNote != null)
            {
                string header = "RECOVERED MINE DOCUMENT  //  DESCENT " + (_mineNote.descent > 0 ? _mineNote.descent : _mineNote.descentIndex);
                if (draw) Label(new Rect(x, cy, w, _overS.lineHeight + 2f), header, _overS, Amber);
                cy += _overS.lineHeight + 6f * s;

                string title = !string.IsNullOrEmpty(_mineNote.title) ? _mineNote.title : _mineNote.id;
                float th = _titleS.CalcHeight(C(title), w);
                if (draw) Label(new Rect(x, cy, w, th + 4f), title, _titleS, Cream);
                cy += th + 6f * s;

                string loc = !string.IsNullOrEmpty(_mineNote.location) ? _mineNote.location : _mineNote.mineLocation;
                string meta = "AUTHOR: " + (_mineNote.author ?? "UNKNOWN").ToUpperInvariant() + "   //   LOCATION: " + (loc ?? "MINE").ToUpperInvariant();
                float mh = _metaS.CalcHeight(C(meta), w);
                if (draw) Label(new Rect(x, cy, w, mh + 2f), meta, _metaS, Muted);
                cy += mh + 12f * s;

                if (draw) { Hair(x, cy, w, 1f, Hairline, 0.20f); Hair(x, cy, 52f * s, 2f, Amber, 0.85f); }
                cy += 18f * s;

                string body = _mineNote.body ?? "";
                float bh = _bodyS.CalcHeight(C(body), w);
                if (draw) Label(new Rect(x, cy, w, bh + 6f), body, _bodyS, Cream);
                cy += bh + 22f * s;
            }

            if (draw) Hair(x, cy, w, 1f, Hairline, 0.14f);
            cy += 12f * s;
            if (draw) Label(new Rect(x, cy, w, _footS.lineHeight + 2f), GameText.DocumentCloseHint, _footS, Muted);
            cy += _footS.lineHeight;

            return cy - y;
        }

        private float DossierRow(float x, float cy, float w, string key, string value, Color valCol, bool draw)
        {
            float s = _s;
            float keyW = Mathf.Round(110f * s);
            float valW = w - keyW - 10f * s;
            string v = string.IsNullOrEmpty(value) ? "-" : value;
            float vh = Mathf.Max(_lblS.lineHeight, _valS.CalcHeight(C(v), valW));
            if (draw)
            {
                Label(new Rect(x, cy + 2f * s, keyW, _lblS.lineHeight + 2f), key, _lblS, Muted);
                Label(new Rect(x + keyW + 10f * s, cy, valW, vh + 4f), v, _valS, valCol);
            }
            return cy + vh + 11f * s;
        }

        private static GUIContent C(string text) { Gc.text = text; return Gc; }

        private static void Fill(float x, float y, float w, float h, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
        }

        private static void Hair(float x, float y, float w, float h, Color c, float a)
        {
            Fill(Mathf.Round(x), Mathf.Round(y), Mathf.Max(1f, Mathf.Round(w)), Mathf.Max(1f, Mathf.Round(h)), new Color(c.r, c.g, c.b, a));
        }

        private static void Label(Rect r, string s, GUIStyle st, Color c)
        {
            if (string.IsNullOrEmpty(s)) return;
            var content = C(s);
            var old = st.normal.textColor;
            GUI.color = Color.white;
            st.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.70f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), content, st);
            st.normal.textColor = c;
            GUI.Label(r, content, st);
            st.normal.textColor = old;
        }
    }
}
