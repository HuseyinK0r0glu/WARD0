using UnityEngine;
using UnityEngine.InputSystem;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Shared weathered analog document reader &amp; click-to-zoom inspection overlay (<c>OnGUI</c>, <c>HudMono.ttf</c>)
    /// for both the diegetic desk Miner Personnel Card / Dossier and physical Mine Notes found during Descents 1 &amp; 2.
    /// <list type="bullet">
    ///   <item>Runs at execution order -550 (before <see cref="PauseMenuOverlay"/> at -500) so closing with <c>ESC</c> consumes the keypress cleanly and never opens the pause menu.</item>
    ///   <item>Smooth cubic scale/fade zoom-in around screen center, free mouse cursor while inspecting, and clean dismissal via <b>Left-Click outside</b>, <b>Right-Click</b>, <b>ESC / E</b>, or the top-right <b>[X]</b> button.</item>
    ///   <item>Strictly non-spoiler personnel card layout: displays Full Name, Badge ID, Role &amp; Tenure, Assigned Sector, and File/Personnel Notes from JSON — never infection, syndrome, or bluff state.</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(-550)]
    [DisallowMultipleComponent]
    public class NarrativeDocumentOverlay : MonoBehaviour
    {
        public static NarrativeDocumentOverlay Instance { get; private set; }
        public static bool IsOpen { get; private set; }
        public static int ClosedFrame { get; private set; } = -1;

        private enum DocMode { None, Dossier, MineNote }

        private const float ZoomInSeconds = 0.18f;

        private static readonly Color BackdropCol = new Color(0.030f, 0.033f, 0.031f, 0.76f);
        private static readonly Color CardBgCol = new Color(0.092f, 0.096f, 0.090f, 0.97f);
        private static readonly Color HeaderBandCol = new Color(0.062f, 0.065f, 0.061f, 0.98f);
        private static readonly Color PaperTintCol = new Color(0.135f, 0.128f, 0.112f, 0.95f);
        private static readonly Color Amber = new Color(0.847f, 0.608f, 0.235f);     // #D89B3C
        private static readonly Color Cream = new Color(0.867f, 0.839f, 0.773f);     // #DDD6C5
        private static readonly Color Muted = new Color(0.66f, 0.64f, 0.58f);
        private static readonly Color Rust = new Color(0.76f, 0.23f, 0.18f);
        private static readonly Color Sage = new Color(0.46f, 0.74f, 0.54f);
        private static readonly Color Hairline = new Color(0.78f, 0.75f, 0.68f);
        private static readonly GUIContent Gc = new GUIContent();

        private DocMode _mode = DocMode.None;
        private CharacterProfileDto _dossierProfile;
        private MineNoteDto _mineNote;
        private int _openedFrame = -1;
        private float _zoomLinear;
        private bool _savedPlayerFrozen;
        private CursorLockMode _savedCursorLock = CursorLockMode.Locked;
        private bool _savedCursorVisible;
        private PlayerController _player;
        private Font _font;

        private Rect _cardScreenRect;
        private Rect _closeBtnScreenRect;
        private bool _closeBtnHovered;

        private GUIStyle _overS, _titleS, _subRoleS, _badgeS, _metaS, _lblS, _valS, _bodyS, _closeBtnS, _footS;
        private int _styledHeight = -1;
        private float _s = 1f;

        public bool IsShowingDossier => IsOpen && _mode == DocMode.Dossier;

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

        /// <summary>Automatically closes the zoomed view if the miner dossier is currently open (called when a miner leaves or ending begins).</summary>
        public void CloseIfShowingDossier()
        {
            if (IsOpen && _mode == DocMode.Dossier)
                Close(silent: true);
        }

        private void OpenInternal(DocMode mode, PlayerController player)
        {
            _player = player != null ? player : FindFirstObjectByType<PlayerController>();
            if (!IsOpen)
            {
                if (_player != null)
                {
                    _savedPlayerFrozen = _player.Frozen;
                    _player.Frozen = true;
                }
                _savedCursorLock = Cursor.lockState;
                _savedCursorVisible = Cursor.visible;
                _zoomLinear = 0f;
            }

            _mode = mode;
            IsOpen = true;
            _openedFrame = Time.frameCount;
            _closeBtnHovered = false;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            ProceduralAudio.Play2D(ProceduralAudio.PaperRustle(true), 0.32f);
        }

        public void Close(bool silent = false)
        {
            if (!IsOpen) return;
            IsOpen = false;
            _mode = DocMode.None;
            _closeBtnHovered = false;
            ClosedFrame = Time.frameCount;
            if (_player != null) _player.Frozen = _savedPlayerFrozen;

            if (!PauseMenuOverlay.IsPaused && !EndingSequenceController.IsEndingActive && !MainMenuOverlay.IsOpen)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
            else
            {
                Cursor.lockState = _savedCursorLock;
                Cursor.visible = _savedCursorVisible;
            }

            if (!silent)
                ProceduralAudio.Play2D(ProceduralAudio.PaperRustle(false), 0.26f);
        }

        private void Update()
        {
            if (!IsOpen) return;

            // Auto-close if ending or main menu takes over
            if (EndingSequenceController.IsEndingActive || MainMenuOverlay.IsOpen)
            {
                Close(silent: true);
                return;
            }

            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            _zoomLinear = Mathf.MoveTowards(_zoomLinear, 1f, dt / ZoomInSeconds);

            var mouse = Mouse.current;
            if (mouse != null)
            {
                Vector2 mp = mouse.position.ReadValue();
                Vector2 guiPos = new Vector2(mp.x, Screen.height - mp.y);
                _closeBtnHovered = _closeBtnScreenRect.width > 1f && _closeBtnScreenRect.Contains(guiPos);

                if (Time.frameCount != _openedFrame)
                {
                    if (mouse.rightButton.wasPressedThisFrame)
                    {
                        Close();
                        return;
                    }
                    if (mouse.leftButton.wasPressedThisFrame)
                    {
                        if (_closeBtnHovered || (_cardScreenRect.width > 1f && !_cardScreenRect.Contains(guiPos)))
                        {
                            Close();
                            return;
                        }
                    }
                }
            }

            if (Time.frameCount == _openedFrame) return;

            var kb = Keyboard.current;
            if (kb != null && (kb.escapeKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame))
            {
                Close();
            }
        }

        private static float OutCubic(float t)
        {
            float u = 1f - Mathf.Clamp01(t);
            return 1f - u * u * u;
        }

        private void EnsureStyles()
        {
            if (_overS != null && _styledHeight == Screen.height) return;
            _styledHeight = Screen.height;
            _s = Mathf.Clamp(Screen.height / 1080f, 0.72f, 1.40f);
            _overS = MkStyle(11f, FontStyle.Bold, false, TextAnchor.UpperLeft);
            _titleS = MkStyle(24f, FontStyle.Bold, true, TextAnchor.UpperLeft);
            _subRoleS = MkStyle(13f, FontStyle.Bold, true, TextAnchor.UpperLeft);
            _badgeS = MkStyle(12f, FontStyle.Bold, false, TextAnchor.MiddleCenter);
            _metaS = MkStyle(12f, FontStyle.Bold, true, TextAnchor.UpperLeft);
            _lblS = MkStyle(11f, FontStyle.Bold, false, TextAnchor.UpperLeft);
            _valS = MkStyle(14f, FontStyle.Normal, true, TextAnchor.UpperLeft);
            _bodyS = MkStyle(16f, FontStyle.Normal, true, TextAnchor.UpperLeft);
            _closeBtnS = MkStyle(12f, FontStyle.Bold, false, TextAnchor.MiddleCenter);
            _footS = MkStyle(11f, FontStyle.Bold, false, TextAnchor.UpperLeft);
        }

        private GUIStyle MkStyle(float pt, FontStyle fs, bool wrap, TextAnchor align)
        {
            var st = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(10, Mathf.RoundToInt(pt * _s)),
                fontStyle = fs,
                wordWrap = wrap,
                alignment = align,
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
            EnsureStyles();

            float W = Screen.width;
            float H = Screen.height;
            float s = _s;
            float ease = OutCubic(_zoomLinear);
            float scale = Mathf.Lerp(0.88f, 1.00f, ease);
            float alpha = Mathf.Clamp01(ease);

            GUI.matrix = Matrix4x4.identity;
            Fill(0f, 0f, W, H, new Color(BackdropCol.r, BackdropCol.g, BackdropCol.b, BackdropCol.a * alpha));

            float cardW = Mathf.Round(Mathf.Clamp(W * 0.44f, 490f * s, 720f * s));
            float pad = Mathf.Round(28f * s);
            float innerW = cardW - pad * 2f;

            float contentH = LayoutContent(0f, 0f, innerW, 1f, false);
            float cardH = Mathf.Round(contentH + pad * 2f);
            float x = Mathf.Round((W - cardW) * 0.5f);
            float y = Mathf.Round((H - cardH) * 0.5f);

            // Store real screen-space card & close-button bounds for mouse hit-testing in Update()
            float cx = W * 0.5f, cy = H * 0.5f;
            float scaledW = cardW * scale, scaledH = cardH * scale;
            _cardScreenRect = new Rect(cx - scaledW * 0.5f, cy - scaledH * 0.5f, scaledW, scaledH);

            float closeW = Mathf.Round(34f * s), closeH = Mathf.Round(26f * s);
            Rect localCloseRect = new Rect(x + cardW - pad - closeW, y + Mathf.Round(18f * s), closeW, closeH);
            _closeBtnScreenRect = new Rect(
                cx + (localCloseRect.x - cx) * scale,
                cy + (localCloseRect.y - cy) * scale,
                localCloseRect.width * scale,
                localCloseRect.height * scale);

            // Apply smooth zoom scale around screen center
            var prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(cx, cy, 0f), Quaternion.identity, new Vector3(scale, scale, 1f))
                * Matrix4x4.TRS(new Vector3(-cx, -cy, 0f), Quaternion.identity, Vector3.one);

            // Soft drop shadow
            Fill(x - 8f * s, y + 8f * s, cardW + 16f * s, cardH + 14f * s, new Color(0f, 0f, 0f, 0.46f * alpha));
            // Card body
            Color bodyCol = _mode == DocMode.MineNote ? PaperTintCol : CardBgCol;
            Fill(x, y, cardW, cardH, WithAlpha(bodyCol, bodyCol.a * alpha));

            if (_mode == DocMode.Dossier)
                Fill(x, y, cardW, Mathf.Round(62f * s), WithAlpha(HeaderBandCol, HeaderBandCol.a * alpha));

            // Outer hairline + warm amber corner brackets
            Hair(x, y, cardW, 1f, Hairline, 0.20f * alpha);
            Hair(x, y + cardH - 1f, cardW, 1f, Hairline, 0.20f * alpha);
            Hair(x, y, 1f, cardH, Hairline, 0.20f * alpha);
            Hair(x + cardW - 1f, y, 1f, cardH, Hairline, 0.20f * alpha);

            float tick = Mathf.Round(13f * s);
            Hair(x, y, tick, 2f, Amber, 0.88f * alpha);
            Hair(x, y, 2f, tick, Amber, 0.88f * alpha);
            Hair(x + cardW - tick, y, tick, 2f, Amber, 0.88f * alpha);
            Hair(x + cardW - 2f, y, 2f, tick, Amber, 0.88f * alpha);
            Hair(x, y + cardH - 2f, tick, 2f, Amber, 0.48f * alpha);
            Hair(x + cardW - tick, y + cardH - 2f, tick, 2f, Amber, 0.48f * alpha);

            DrawCloseButton(localCloseRect, alpha);
            LayoutContent(x + pad, y + pad, innerW, alpha, true);

            GUI.matrix = prevMatrix;
            GUI.color = Color.white;
        }

        private void DrawCloseButton(Rect r, float alpha)
        {
            Color border = _closeBtnHovered ? Amber : Hairline;
            float bAlpha = (_closeBtnHovered ? 0.90f : 0.24f) * alpha;
            Fill(r.x, r.y, r.width, r.height, new Color(0.12f, 0.125f, 0.12f, (_closeBtnHovered ? 0.92f : 0.45f) * alpha));
            Hair(r.x, r.y, r.width, 1f, border, bAlpha);
            Hair(r.x, r.yMax - 1f, r.width, 1f, border, bAlpha);
            Hair(r.x, r.y, 1f, r.height, border, bAlpha);
            Hair(r.xMax - 1f, r.y, 1f, r.height, border, bAlpha);
            Label(r, "[X]", _closeBtnS, WithAlpha(_closeBtnHovered ? Amber : Cream, (_closeBtnHovered ? 1.0f : 0.82f) * alpha));
        }

        private float LayoutContent(float x, float y, float w, float alpha, bool draw)
        {
            float s = _s;
            float cy = y;
            float headerRightReserve = 46f * s;

            if (_mode == DocMode.Dossier)
            {
                if (draw)
                    Label(new Rect(x, cy - 4f * s, w - headerRightReserve, _overS.lineHeight + 2f),
                        "WARD 0  //  CHECKPOINT 07 PERSONNEL DOSSIER", _overS, WithAlpha(Amber, alpha));
                cy += _overS.lineHeight + 18f * s;

                if (_dossierProfile == null)
                {
                    if (draw) Label(new Rect(x, cy, w, _titleS.lineHeight + 4f), "AWAITING NEXT SUBJECT", _titleS, WithAlpha(Muted, alpha));
                    cy += _titleS.lineHeight + 12f * s;
                    if (draw) Hair(x, cy, w, 1f, Hairline, 0.16f * alpha);
                    cy += 16f * s;
                    string emptyMsg = "Containment Cell A is currently on standby. The desk personnel file automatically populates as soon as the next subject enters the booth window.";
                    float eh = _bodyS.CalcHeight(C(emptyMsg), w);
                    if (draw) Label(new Rect(x, cy, w, eh + 4f), emptyMsg, _bodyS, WithAlpha(Muted, alpha));
                    cy += eh + 22f * s;
                }
                else
                {
                    var d = _dossierProfile.dossier;
                    string badgeCode = PersonnelDossierInteractable.ResolveBadgeCode(_dossierProfile);
                    string nameStr = (!string.IsNullOrEmpty(_dossierProfile.fullName) ? _dossierProfile.fullName : _dossierProfile.id).ToUpperInvariant();
                    string roleStr = (d != null && !string.IsNullOrEmpty(d.role) ? d.role : (_dossierProfile.role ?? "MINER")).ToUpperInvariant();
                    string sectorStr = (d != null && !string.IsNullOrEmpty(d.sector) ? d.sector : (_dossierProfile.mineLocation ?? "SECTOR 7")).ToUpperInvariant();
                    string medFlagStr = d != null ? d.medFlag : "";
                    string noteStr = d != null && !string.IsNullOrEmpty(d.note) ? d.note : "No additional personnel remarks on file.";

                    // Badge stamp pill on right + prominent Full Name on left
                    float badgeW = Mathf.Round(126f * s);
                    float badgeH = Mathf.Round(28f * s);
                    float nameW = Mathf.Max(160f * s, w - badgeW - 14f * s);
                    float th = _titleS.CalcHeight(C(nameStr), nameW);

                    if (draw)
                    {
                        Label(new Rect(x, cy, nameW, th + 4f), nameStr, _titleS, WithAlpha(Cream, alpha));

                        Rect badgeRect = new Rect(x + w - badgeW, cy + 2f * s, badgeW, badgeH);
                        Fill(badgeRect.x, badgeRect.y, badgeRect.width, badgeRect.height, new Color(Rust.r * 0.35f, Rust.g * 0.20f, Rust.b * 0.18f, 0.85f * alpha));
                        Hair(badgeRect.x, badgeRect.y, badgeRect.width, 1f, Amber, 0.65f * alpha);
                        Hair(badgeRect.x, badgeRect.yMax - 1f, badgeRect.width, 1f, Amber, 0.65f * alpha);
                        Hair(badgeRect.x, badgeRect.y, 2f, badgeRect.height, Amber, 0.85f * alpha);
                        Hair(badgeRect.xMax - 1f, badgeRect.y, 1f, badgeRect.height, Amber, 0.65f * alpha);
                        Label(badgeRect, "ID  " + badgeCode, _badgeS, WithAlpha(Amber, alpha));
                    }
                    cy += Mathf.Max(th, badgeH) + 6f * s;

                    string roleSectorLine = roleStr + "   •   " + sectorStr;
                    float rsh = _subRoleS.CalcHeight(C(roleSectorLine), w);
                    if (draw) Label(new Rect(x, cy, w, rsh + 2f), roleSectorLine, _subRoleS, WithAlpha(Sage, 0.92f * alpha));
                    cy += rsh + 12f * s;

                    if (draw) { Hair(x, cy, w, 1f, Hairline, 0.18f * alpha); Hair(x, cy, 56f * s, 2f, Amber, 0.85f * alpha); }
                    cy += 16f * s;

                    cy = DossierRow(x, cy, w, "BADGE CODE", badgeCode, Cream, alpha, draw);
                    cy = DossierRow(x, cy, w, "OCCUPATION", roleStr, Cream, alpha, draw);
                    cy = DossierRow(x, cy, w, "SECTOR", sectorStr, Cream, alpha, draw);
                    if (!string.IsNullOrEmpty(medFlagStr))
                        cy = DossierRow(x, cy, w, "PRIOR RECORD", medFlagStr, Amber, alpha, draw);
                    cy = DossierRow(x, cy, w, "PERSONNEL NOTE", noteStr, Muted, alpha, draw);
                    cy += 8f * s;
                }
            }
            else if (_mode == DocMode.MineNote && _mineNote != null)
            {
                string header = "RECOVERED MINE DOCUMENT  //  DESCENT " + (_mineNote.descent > 0 ? _mineNote.descent : _mineNote.descentIndex);
                if (draw) Label(new Rect(x, cy, w - headerRightReserve, _overS.lineHeight + 2f), header, _overS, WithAlpha(Amber, alpha));
                cy += _overS.lineHeight + 8f * s;

                string title = !string.IsNullOrEmpty(_mineNote.title) ? _mineNote.title : _mineNote.id;
                float th = _titleS.CalcHeight(C(title), w);
                if (draw) Label(new Rect(x, cy, w, th + 4f), title, _titleS, WithAlpha(Cream, alpha));
                cy += th + 6f * s;

                string loc = !string.IsNullOrEmpty(_mineNote.location) ? _mineNote.location : _mineNote.mineLocation;
                string meta = "AUTHOR: " + (_mineNote.author ?? "UNKNOWN").ToUpperInvariant() + "   //   LOCATION: " + (loc ?? "MINE").ToUpperInvariant();
                float mh = _metaS.CalcHeight(C(meta), w);
                if (draw) Label(new Rect(x, cy, w, mh + 2f), meta, _metaS, WithAlpha(Muted, alpha));
                cy += mh + 12f * s;

                if (draw) { Hair(x, cy, w, 1f, Hairline, 0.20f * alpha); Hair(x, cy, 52f * s, 2f, Amber, 0.85f * alpha); }
                cy += 18f * s;

                string body = _mineNote.body ?? "";
                float bh = _bodyS.CalcHeight(C(body), w);
                if (draw) Label(new Rect(x, cy, w, bh + 6f), body, _bodyS, WithAlpha(Cream, alpha));
                cy += bh + 22f * s;
            }

            if (draw) Hair(x, cy, w, 1f, Hairline, 0.14f * alpha);
            cy += 12f * s;
            if (draw) Label(new Rect(x, cy, w, _footS.lineHeight + 2f), GameText.DocumentCloseHintInteractive, _footS, WithAlpha(Muted, 0.85f * alpha));
            cy += _footS.lineHeight;

            return cy - y;
        }

        private float DossierRow(float x, float cy, float w, string key, string value, Color valCol, float alpha, bool draw)
        {
            float s = _s;
            float keyW = Mathf.Round(134f * s);
            float valW = w - keyW - 12f * s;
            string v = string.IsNullOrEmpty(value) ? "-" : value;
            float vh = Mathf.Max(_lblS.lineHeight, _valS.CalcHeight(C(v), valW));
            if (draw)
            {
                Label(new Rect(x, cy + 2f * s, keyW, _lblS.lineHeight + 2f), key, _lblS, WithAlpha(Muted, 0.82f * alpha));
                Label(new Rect(x + keyW + 12f * s, cy, valW, vh + 4f), v, _valS, WithAlpha(valCol, alpha));
            }
            return cy + vh + 11f * s;
        }

        private static Color WithAlpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        private static GUIContent C(string text) { Gc.text = text; return Gc; }

        private static void Fill(float x, float y, float w, float h, Color c)
        {
            if (c.a <= 0.002f) return;
            GUI.color = c;
            GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
        }

        private static void Hair(float x, float y, float w, float h, Color c, float a)
        {
            Fill(Mathf.Round(x), Mathf.Round(y), Mathf.Max(1f, Mathf.Round(w)), Mathf.Max(1f, Mathf.Round(h)), new Color(c.r, c.g, c.b, a));
        }

        private static void Label(Rect r, string s, GUIStyle st, Color c)
        {
            if (string.IsNullOrEmpty(s) || c.a <= 0.003f) return;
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
