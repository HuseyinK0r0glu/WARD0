using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Ward0.Gameplay
{
    /// <summary>
    /// ESC pause screen, drawn in immediate mode on top of <see cref="HudOverlay"/> (which adds this component to its own
    /// object, so the generated scene needs no wiring). The frozen scene stays visible behind a charcoal veil; a steel
    /// panel on the left holds the menu and the settings, a worn shift slip (objective, step, sanity tier) and the key
    /// list float on the right. Every word comes from <see cref="GameText"/>, every number from the HUD's read-only data.
    /// Pausing sets <c>Time.timeScale</c> to 0, frees the cursor, ducks and low-passes the game audio and fades in a
    /// quiet drone; closing puts everything back exactly as it was. All animation runs on unscaled time.
    /// Runs before the gameplay scripts so they see <see cref="IsPaused"/> on the same frame the key was pressed.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    [DisallowMultipleComponent]
    public class PauseMenuOverlay : MonoBehaviour
    {
        private enum RootRow { Resume, Restart, Settings, MainMenu, Quit }
        private enum SetRow { Master, Ambience, Sensitivity, Hints, Advanced, Back }

        /// <summary>One letter-spaced line: its characters and where each one starts.</summary>
        private sealed class Run { public string[] Ch; public float[] X; public float Width; }

        public const string MasterVolumeKey = "ward0_master_vol", AmbienceVolumeKey = "ward0_pause_amb_vol", MouseSensitivityKey = "ward0_mouse_sens", StepHintsKey = "ward0_step_hints";

        private const float OpenSeconds = 0.24f, CloseSeconds = 0.16f, ViewSeconds = 0.16f, CardDelay = 0.04f, ControlsDelay = 0.08f;
        private const float ConfirmSeconds = 3f, HoverRate = 12f, GrainFps = 15f;
        private const float VeilAlpha = 0.56f, VignetteAlpha = 0.84f, GrungeAlpha = 0.13f, PaperAlpha = 0.18f, GrainAlpha = 0.042f, ScanAlpha = 0.030f;
        private const float DuckLevel = 0.18f, DuckInSeconds = 0.35f, DuckOutSeconds = 0.28f, OpenCutoff = 22000f, PausedCutoff = 620f;
        private const float DroneLevel = 0.42f, DroneInSeconds = 0.45f, DroneOutSeconds = 0.25f;
        private const float SensMin = 0.25f, SensMax = 2.5f, SensStep = 0.125f, VolumeStep = 0.05f, DefaultAmbience = 0.70f;

        private static readonly Color Veil = new Color(0.025f, 0.030f, 0.028f), VignetteCol = new Color(0.010f, 0.012f, 0.012f);
        private static readonly Color PanelCol = new Color(0.055f, 0.060f, 0.058f, 0.91f), CardCol = new Color(0.105f, 0.097f, 0.084f, 0.88f), ControlsCol = new Color(0.045f, 0.049f, 0.047f, 0.48f);
        private static readonly Color Main = new Color(0.85f, 0.83f, 0.77f), Second = new Color(0.76f, 0.74f, 0.68f), Done = new Color(0.72f, 0.70f, 0.64f);
        private static readonly Color Amber = new Color(0.84f, 0.64f, 0.30f), Rust = new Color(0.78f, 0.24f, 0.20f), Sage = new Color(0.60f, 0.71f, 0.69f);
        private static readonly Color Line = new Color(0.82f, 0.80f, 0.74f), Shade = new Color(0f, 0f, 0f);
        private static readonly GUIContent Gc = new GUIContent();
        private static readonly string[] LegendSeparator = { "   " };

        /// <summary>True from the frame the menu opens until the end of the frame it closes. Gameplay input checks this.</summary>
        public static bool IsPaused { get; private set; }
        /// <summary>How far the menu is open (0 closed .. 1 open, eased). The HUD fades its in-game elements with it.</summary>
        public static float OpenAmount { get; private set; }

        private HudOverlay _hud; private PlayerController _player;
        private RootRow[] _rootRows; private SetRow[] _setRows; private float[] _rootHover, _setHover;
        private int _menuScene = -1;

        // state
        private bool _opening, _unpauseLate; private int _openFrame = -1;
        private float _lin, _vis, _sinceOpen, _cardV, _ctrlV, _viewT; private int _view;
        private int _sel = -1, _confirm = -1, _drag = -1; private bool _selByMouse; private float _confirmT; private Vector2 _lastMouse;
        private float _savedTimeScale = 1f; private CursorLockMode _savedLock; private bool _savedCursor;
        // right-hand narrative card tabs (0 = Shift Log, 1 = Notes, 2 = Dossier)
        private int _cardTab = 0;
        private int _expandedMineNote = -1;
        private float _notesScroll = 0f;
        private readonly Rect[] _tabRects = new Rect[3];
        private readonly List<Rect> _mineNoteRects = new List<Rect>(10);

        // settings
        private float _master = 1f, _amb = DefaultAmbience, _sens = 1f; private string _masterStr = "", _ambStr = "", _sensStr = "";

        // advanced settings (custom seed input & seeded restart)
        private bool _advExpanded;
        private bool _seedInputFocused;
        private string _seedInputText = "";
        private float _copiedFlashTimer;
        private float _backspaceRepeatTimer;
        private int _hoverAdvBtn = -1; // 0 = copy, 1 = input field, 2 = random, 3 = apply & restart
        private Rect _advCopyRect, _advInputRect, _advRandomRect, _advApplyRect;
        private Keyboard _subscribedKb;

        // layout (real pixels)
        private float _W, _H, _s = 1f, _mx, _my, _pad, _pw, _cw, _rowH, _rowGap, _rowsY, _ga = 1f; private int _styledFor = -1;

        // drawing resources
        private Texture2D _grunge, _paper, _edgeShade, _vignette, _grain, _scan, _edgeFade; private bool _ownGrunge, _ownPaper;
        private GUIStyle _overS, _titleS, _subS, _btnS, _lblS, _valS, _footS, _logTitleS, _stampS, _taskS, _doneS, _hintS, _statS, _keyS, _actS;
        private readonly Dictionary<GUIStyle, Dictionary<string, Run>> _runs = new Dictionary<GUIStyle, Dictionary<string, Run>>();
        private readonly System.Random _grainRng = new System.Random(1907); private Rect _grainUV = new Rect(0f, 0f, 1f, 1f); private float _grainT;

        // cached text
        private readonly string[] _doneSrc = new string[4], _doneTrim = new string[4];
        private string _stepSrc, _stepText = "", _legendSrc; private readonly List<string> _keys = new List<string>(10), _actions = new List<string>(10); private float _keyColW;

        // audio
        private AudioSource _drone, _sfx; private AudioClip _hoverClip, _clickClip; private bool _droneStarted;
        private readonly Dictionary<AudioSource, float> _ducked = new Dictionary<AudioSource, float>();
        private float _duckT, _duckApplied = -1f; private AudioLowPassFilter _lp; private bool _lpOurs, _lpActive, _lpWasEnabled; private float _lpCutoff = OpenCutoff;

        // ------------------------------------------------------------ life cycle
        private void Awake()
        {
            _hud = GetComponent<HudOverlay>(); if (_hud == null) _hud = FindFirstObjectByType<HudOverlay>();
            _player = _hud != null ? _hud.Player : null; if (_player == null) _player = FindFirstObjectByType<PlayerController>();
            IsPaused = false; OpenAmount = 0f;
            FindMenuScene(); BuildRows(); LoadSettings(); MakeTextures(); MakeAudio(); Metrics();
        }

        private void OnEnable()
        {
            BindTextInput(true);
        }

        private void OnDisable()
        {
            BindTextInput(false);
        }

        private void OnDestroy()
        {
            BindTextInput(false);
            if (IsPaused) Release();
            EndDuck();
            if (_lpOurs && _lp != null) Destroy(_lp);
            if (_ownGrunge) Destroy(_grunge); if (_ownPaper) Destroy(_paper);
            Destroy(_edgeShade); Destroy(_vignette); Destroy(_grain); Destroy(_scan); Destroy(_edgeFade);
        }

        private void BindTextInput(bool attach)
        {
            if (_subscribedKb != null)
            {
                _subscribedKb.onTextInput -= HandleSeedCharInput;
                _subscribedKb = null;
            }
            if (attach && Keyboard.current != null)
            {
                _subscribedKb = Keyboard.current;
                _subscribedKb.onTextInput += HandleSeedCharInput;
            }
        }

        private void HandleSeedCharInput(char ch)
        {
            if (!IsPaused || _view != 1 || !_advExpanded || !_seedInputFocused) return;
            if (char.IsControl(ch)) return;
            if (_seedInputText.Length >= 28) return;
            _seedInputText += ch;
        }

        /// <summary>A main-menu row exists only when the build really contains another scene that looks like one.</summary>
        private void FindMenuScene()
        {
            int active = SceneManager.GetActiveScene().buildIndex;
            for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
            {
                if (i == active) continue;
                string n = System.IO.Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i)).ToLowerInvariant();
                if (n.Contains("menu") || n.Contains("title")) { _menuScene = i; return; }
            }
        }

        private void BuildRows()
        {
            _rootRows = new[] { RootRow.Resume, RootRow.Restart, RootRow.Settings, RootRow.MainMenu, RootRow.Quit };
            // the sensitivity slider is only offered when there is a look script to drive
            _setRows = _player != null
                ? new[] { SetRow.Master, SetRow.Ambience, SetRow.Sensitivity, SetRow.Hints, SetRow.Advanced, SetRow.Back }
                : new[] { SetRow.Master, SetRow.Ambience, SetRow.Hints, SetRow.Advanced, SetRow.Back };
            _rootHover = new float[_rootRows.Length]; _setHover = new float[_setRows.Length];
        }

        /// <summary>Stored preferences apply at start-up, whether or not the menu is ever opened.</summary>
        private void LoadSettings()
        {
            _master = Mathf.Clamp01(PlayerPrefs.GetFloat(MasterVolumeKey, 1f));
            _amb = Mathf.Clamp01(PlayerPrefs.GetFloat(AmbienceVolumeKey, DefaultAmbience));
            _sens = Mathf.Clamp(PlayerPrefs.GetFloat(MouseSensitivityKey, 1f), SensMin, SensMax);
            if (PlayerPrefs.HasKey(MasterVolumeKey)) AudioListener.volume = _master; else _master = Mathf.Clamp01(AudioListener.volume);
            if (_player != null) _player.LookSensitivityScale = _sens;
            // the H key outranks the stored value for the rest of the session (the choice survives a restart in HintDirector)
            if (PlayerPrefs.HasKey(StepHintsKey) && !HintDirector.ChosenByUser) HintDirector.SetHintsEnabled(PlayerPrefs.GetInt(StepHintsKey) != 0);
            RefreshValueText();
        }

        private void RefreshValueText()
        {
            _masterStr = Mathf.RoundToInt(_master * 100f).ToString(CultureInfo.InvariantCulture) + "%";
            _ambStr = Mathf.RoundToInt(_amb * 100f).ToString(CultureInfo.InvariantCulture) + "%";
            _sensStr = _sens.ToString("0.00", CultureInfo.InvariantCulture) + "x";
        }

        // ------------------------------------------------------------ update
        private void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            var kb = Keyboard.current; var mouse = Mouse.current;
            Metrics();

            if (_subscribedKb != Keyboard.current) BindTextInput(true);
            if (_copiedFlashTimer > 0f) _copiedFlashTimer = Mathf.Max(0f, _copiedFlashTimer - dt);

            bool toggle = kb != null && kb.escapeKey.wasPressedThisFrame;
#if UNITY_EDITOR
            // the Game view can swallow the first Escape to release the cursor; P is otherwise unused (except while typing a text seed!)
            if (!_seedInputFocused && kb != null && kb.pKey.wasPressedThisFrame) toggle = true;
#endif
            if (toggle)
            {
                if (!IsPaused) { if (CanOpen()) Open(); }
                else if (_seedInputFocused) { _seedInputFocused = false; Sfx(_clickClip, 0.55f); }
                else if (_confirm >= 0) _confirm = -1;
                else if (_view == 1) SetView(0);
                else Close();
            }
            else if (IsPaused && !_unpauseLate && Time.frameCount != _openFrame) HandleInput(kb, mouse);

            Animate(dt);
            TickAudio(dt);
        }

        // gameplay scripts that ran this frame still saw the menu as open, so the key that closed it does nothing in the world
        private void LateUpdate() { if (_unpauseLate) { _unpauseLate = false; IsPaused = false; } }

        private bool CanOpen()
        {
            if (MainMenuOverlay.IsOpen || WakeUpIntroSequence.IsPlaying) return false;
            if (NarrativeDocumentOverlay.IsOpen || NarrativeDocumentOverlay.ClosedFrame == Time.frameCount) return false;
            if (EndingSequenceController.IsEndingActive) return false;
            if (_hud != null && (_hud.ResultScreenVisible || _hud.DebugPanelVisible || _hud.TransitionActive)) return false;
            var sm = ShiftManager.Instance;
            return sm == null || sm.Phase < ShiftPhase.Complete;
        }

        private void Open()
        {
            LoadSettings();
            BindTextInput(true);
            _savedTimeScale = Time.timeScale; _savedLock = Cursor.lockState; _savedCursor = Cursor.visible;
            Time.timeScale = 0f; Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            IsPaused = true; _unpauseLate = false; _opening = true; _openFrame = Time.frameCount;
            _lin = 1f - Mathf.Pow(1f - _vis, 1f / 3f); _sinceOpen = _lin * OpenSeconds;
            _view = 0; _viewT = 0f; _sel = 0; _selByMouse = false; _confirm = -1; _drag = -1;
            _seedInputFocused = false; _hoverAdvBtn = -1;
            var seedMgr = RunSeedManager.Instance;
            _seedInputText = seedMgr != null ? seedMgr.MasterSeed.ToString(CultureInfo.InvariantCulture) : "";
            for (int i = 0; i < _rootHover.Length; i++) _rootHover[i] = 0f;
            for (int i = 0; i < _setHover.Length; i++) _setHover[i] = 0f;
            if (Mouse.current != null) _lastMouse = MousePos(Mouse.current);
            BeginDuck(); Sfx(_clickClip, 0.8f);
        }

        private void Close()
        {
            _seedInputFocused = false;
            Time.timeScale = _savedTimeScale; Cursor.lockState = _savedLock; Cursor.visible = _savedCursor;
            _unpauseLate = true; _opening = false; _confirm = -1; _drag = -1;
            _lin = 1f - Mathf.Sqrt(1f - _vis);
            PlayerPrefs.Save(); Sfx(_clickClip, 0.8f);
        }

        /// <summary>Hard reset before the scene goes away (restart, main menu, quit, destroy): time runs, audio is back.</summary>
        private void Release()
        {
            _seedInputFocused = false;
            Time.timeScale = 1f; IsPaused = false; _unpauseLate = false; _opening = false; OpenAmount = 0f; _vis = 0f; _lin = 0f;
            _duckT = 0f; EndDuck();
            if (_drone != null) { _drone.Stop(); _drone.volume = 0f; _droneStarted = false; }
            PlayerPrefs.Save();
        }

        private void SetView(int view)
        {
            _view = view; _confirm = -1; _drag = -1; _selByMouse = false; _seedInputFocused = false; _hoverAdvBtn = -1;
            if (view == 1 && string.IsNullOrEmpty(_seedInputText) && RunSeedManager.Instance != null)
                _seedInputText = RunSeedManager.Instance.MasterSeed.ToString(CultureInfo.InvariantCulture);
            _sel = view == 1 ? 0 : System.Array.IndexOf(_rootRows, RootRow.Settings);
            if (view == 0) PlayerPrefs.Save();
            Sfx(_clickClip);
        }

        private static Vector2 MousePos(Mouse m) { var p = m.position.ReadValue(); return new Vector2(p.x, Screen.height - p.y); }

        private void HandleInput(Keyboard kb, Mouse mouse)
        {
            int n = _view == 0 ? _rootRows.Length : _setRows.Length, prev = _sel, hit = -1;
            if (mouse != null)
            {
                var mp = MousePos(mouse); bool moved = (mp - _lastMouse).sqrMagnitude > 0.25f; _lastMouse = mp;

                // Track hover over Advanced Settings interactive sub-controls when expanded
                _hoverAdvBtn = -1;
                if (_view == 1 && _advExpanded)
                {
                    if (_advCopyRect.width > 1f && _advCopyRect.Contains(mp)) _hoverAdvBtn = 0;
                    else if (_advInputRect.width > 1f && _advInputRect.Contains(mp)) _hoverAdvBtn = 1;
                    else if (_advRandomRect.width > 1f && _advRandomRect.Contains(mp)) _hoverAdvBtn = 2;
                    else if (_advApplyRect.width > 1f && _advApplyRect.Contains(mp)) _hoverAdvBtn = 3;
                }

                for (int i = 0; i < n; i++) if (RowRect(i).Contains(mp)) { hit = i; break; }
                if (_drag >= 0)
                {
                    if (mouse.leftButton.isPressed) SetSlider(_drag, Mathf.InverseLerp(_pad, _pw - _pad, mp.x), true);
                    else { _drag = -1; PlayerPrefs.Save(); }
                    return;
                }
                if (moved) { if (hit >= 0) { _sel = hit; _selByMouse = true; } else if (_selByMouse) _sel = -1; }
                if (mouse.leftButton.wasPressedThisFrame)
                {
                    // Handle Advanced Settings sub-panel clicks first so clicking inside the drawer doesn't collapse it
                    if (_view == 1 && _advExpanded && _hoverAdvBtn >= 0)
                    {
                        if (_hoverAdvBtn == 0) CopyCurrentSeedToClipboard();
                        else if (_hoverAdvBtn == 1) { _seedInputFocused = true; Sfx(_clickClip, 0.65f); }
                        else if (_hoverAdvBtn == 2) { _seedInputFocused = false; RollRandomCustomSeedInput(); }
                        else if (_hoverAdvBtn == 3) { _seedInputFocused = false; ApplyCustomSeedAndRestartRun(); }
                        return;
                    }
                    _seedInputFocused = false;

                    // Check right-hand card tab clicks (SHIFT LOG / NOTES / DOSSIER)
                    for (int t = 0; t < _tabRects.Length; t++)
                    {
                        if (_tabRects[t].width > 1f && _tabRects[t].Contains(mp))
                        {
                            if (_cardTab != t) { _cardTab = t; _notesScroll = 0f; Sfx(_clickClip, 0.7f); }
                            return;
                        }
                    }
                    // Check expandable collected Mine Note clicks inside NOTES tab
                    if (_cardTab == 1)
                    {
                        for (int m = 0; m < _mineNoteRects.Count; m++)
                        {
                            if (_mineNoteRects[m].Contains(mp))
                            {
                                _expandedMineNote = _expandedMineNote == m ? -1 : m;
                                Sfx(_clickClip, 0.65f);
                                return;
                            }
                        }
                    }
                    if (hit >= 0)
                    {
                        _sel = hit; _selByMouse = true;
                        if (_view == 1 && IsSlider(_setRows[hit])) { _drag = hit; Sfx(_clickClip, 0.7f); SetSlider(hit, Mathf.InverseLerp(_pad, _pw - _pad, mp.x), true); }
                        else Activate(hit);
                        return;
                    }
                }
                if (_cardTab == 1)
                {
                    float wheel = mouse.scroll.ReadValue().y;
                    if (Mathf.Abs(wheel) > 0.01f)
                        _notesScroll = Mathf.Max(0f, _notesScroll - Mathf.Sign(wheel) * 34f * _s);
                }
            }
            if (kb != null)
            {
                if (_view == 1 && _advExpanded && _seedInputFocused)
                {
                    HandleFocusedSeedKeyboard(kb);
                    return;
                }
                if (kb.tabKey.wasPressedThisFrame) { _cardTab = (_cardTab + 1) % 3; _notesScroll = 0f; Sfx(_clickClip, 0.65f); }
                if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) { _sel = _sel < 0 ? 0 : (_sel + 1) % n; _selByMouse = false; }
                if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) { _sel = _sel < 0 ? n - 1 : (_sel + n - 1) % n; _selByMouse = false; }
                int dir = (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame ? 1 : 0) - (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame ? 1 : 0);
                if (dir != 0 && _view == 1 && _sel >= 0) Nudge(_sel, dir);
                if (_sel >= 0 && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)) { Activate(_sel); return; }
            }
            if (_sel != prev && _sel >= 0) Sfx(_hoverClip);
        }

        private void HandleFocusedSeedKeyboard(Keyboard kb)
        {
            bool ctrl = kb.leftCtrlKey.isPressed || kb.rightCtrlKey.isPressed;
            if (ctrl && kb.vKey.wasPressedThisFrame)
            {
                string clip = GUIUtility.systemCopyBuffer;
                if (!string.IsNullOrEmpty(clip))
                {
                    for (int i = 0; i < clip.Length && _seedInputText.Length < 28; i++)
                        if (!char.IsControl(clip[i])) _seedInputText += clip[i];
                    Sfx(_hoverClip);
                }
                return;
            }
            if ((ctrl && kb.backspaceKey.wasPressedThisFrame) || kb.deleteKey.wasPressedThisFrame)
            {
                _seedInputText = "";
                Sfx(_hoverClip);
                return;
            }
            if (kb.backspaceKey.wasPressedThisFrame)
            {
                if (_seedInputText.Length > 0) _seedInputText = _seedInputText.Substring(0, _seedInputText.Length - 1);
                _backspaceRepeatTimer = 0.36f;
            }
            else if (kb.backspaceKey.isPressed)
            {
                _backspaceRepeatTimer -= Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                if (_backspaceRepeatTimer <= 0f)
                {
                    if (_seedInputText.Length > 0) _seedInputText = _seedInputText.Substring(0, _seedInputText.Length - 1);
                    _backspaceRepeatTimer = 0.045f;
                }
            }
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                _seedInputFocused = false;
                ApplyCustomSeedAndRestartRun();
            }
        }

        private void CopyCurrentSeedToClipboard()
        {
            int cur = RunSeedManager.Instance != null ? RunSeedManager.Instance.MasterSeed : 0;
            if (cur > 0) GUIUtility.systemCopyBuffer = cur.ToString(CultureInfo.InvariantCulture);
            _copiedFlashTimer = 1.6f;
            Sfx(_clickClip, 0.8f);
        }

        private void RollRandomCustomSeedInput()
        {
            int rnd = RunSeedManager.GenerateRandomSeed() % 100000000;
            if (rnd < 100000) rnd += 100000;
            _seedInputText = rnd.ToString(CultureInfo.InvariantCulture);
            Sfx(_clickClip, 0.75f);
        }

        private void ApplyCustomSeedAndRestartRun()
        {
            int resolved = RunSeedManager.ParseSeedInput(_seedInputText);
            RunSeedManager.SetPendingCustomSeed(resolved);
            ExecuteRestartSceneReload();
        }

        private void ExecuteRestartSceneReload()
        {
            Sfx(_clickClip);
            RunSaveStore.Clear();
            MainMenuOverlay.SkipMenuOnNextLoad = true;
            if (NarrativeLogStore.Instance != null) NarrativeLogStore.Instance.ResetFullRun();
            if (SanitySystem.Instance != null) SanitySystem.Instance.ResetFullRun();
            Release();
            var sc = SceneManager.GetActiveScene();
            if (sc.buildIndex >= 0) SceneManager.LoadScene(sc.buildIndex);
            else SceneManager.LoadScene(sc.name);
        }

        private static bool IsSlider(SetRow r) { return r == SetRow.Master || r == SetRow.Ambience || r == SetRow.Sensitivity; }

        private void Activate(int i)
        {
            if (_view == 1)
            {
                var row = _setRows[i];
                if (row == SetRow.Hints) ToggleHints();
                else if (row == SetRow.Advanced)
                {
                    _advExpanded = !_advExpanded;
                    _seedInputFocused = false;
                    if (_advExpanded && string.IsNullOrEmpty(_seedInputText) && RunSeedManager.Instance != null)
                        _seedInputText = RunSeedManager.Instance.MasterSeed.ToString(CultureInfo.InvariantCulture);
                    Sfx(_clickClip);
                }
                else if (row == SetRow.Back) SetView(0);
                return;
            }
            var id = _rootRows[i];
            bool needsConfirm = id == RootRow.Restart || id == RootRow.MainMenu || id == RootRow.Quit;
            if (needsConfirm && _confirm != i) { _confirm = i; _confirmT = ConfirmSeconds; Sfx(_clickClip); return; }
            _confirm = -1;
            switch (id)
            {
                case RootRow.Resume: Close(); break;
                case RootRow.Settings: SetView(1); break;
                case RootRow.Restart:
                    RunSeedManager.ClearPendingCustomSeed();
                    ExecuteRestartSceneReload();
                    break;
                case RootRow.MainMenu:
                    {
                        Sfx(_clickClip);
                        MainMenuOverlay.SkipMenuOnNextLoad = false;
                        Release();
                        if (_menuScene >= 0) SceneManager.LoadScene(_menuScene);
                        else
                        {
                            var sc = SceneManager.GetActiveScene();
                            if (sc.buildIndex >= 0) SceneManager.LoadScene(sc.buildIndex);
                            else SceneManager.LoadScene(sc.name);
                        }
                        break;
                    }
                case RootRow.Quit:
                    Release();
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                    break;
            }
        }

        private void Nudge(int i, int dir)
        {
            switch (_setRows[i])
            {
                case SetRow.Master: SetSlider(i, _master + dir * VolumeStep, false); break;
                case SetRow.Ambience: SetSlider(i, _amb + dir * VolumeStep, false); break;
                case SetRow.Sensitivity: SetSlider(i, Mathf.InverseLerp(SensMin, SensMax, _sens + dir * SensStep), false); break;
                case SetRow.Hints: ToggleHints(); return;
                default: return;
            }
            Sfx(_hoverClip);
        }

        /// <summary>Set slider row <paramref name="i"/> from a 0-1 position, apply it to the game and store it.</summary>
        private void SetSlider(int i, float v01, bool fromMouse)
        {
            v01 = Mathf.Clamp01(v01);
            switch (_setRows[i])
            {
                case SetRow.Master:
                    _master = Mathf.Round(v01 * 100f) / 100f; AudioListener.volume = _master; PlayerPrefs.SetFloat(MasterVolumeKey, _master); break;
                case SetRow.Ambience:
                    _amb = Mathf.Round(v01 * 100f) / 100f; PlayerPrefs.SetFloat(AmbienceVolumeKey, _amb); break;
                case SetRow.Sensitivity:
                    float step = fromMouse ? 0.05f : SensStep;
                    _sens = Mathf.Clamp(Mathf.Round(Mathf.Lerp(SensMin, SensMax, v01) / step) * step, SensMin, SensMax);
                    if (_player != null) _player.LookSensitivityScale = _sens;
                    PlayerPrefs.SetFloat(MouseSensitivityKey, _sens); break;
            }
            RefreshValueText();
        }

        private bool HintsOn => _hud != null ? _hud.HintsVisible : HintDirector.HintsEnabled;

        private void ToggleHints()
        {
            bool on = !HintsOn;
            if (_hud != null) _hud.SetHintsVisible(on); else HintDirector.SetHintsEnabled(on);
            PlayerPrefs.SetInt(StepHintsKey, on ? 1 : 0); Sfx(_clickClip);
        }

        private void Animate(float dt)
        {
            if (_opening)
            {
                _lin = Mathf.MoveTowards(_lin, 1f, dt / OpenSeconds); _vis = OutCubic(_lin); _sinceOpen += dt;
                _cardV = OutCubic(Mathf.Clamp01((_sinceOpen - CardDelay) / OpenSeconds));
                _ctrlV = OutCubic(Mathf.Clamp01((_sinceOpen - ControlsDelay) / OpenSeconds));
            }
            else if (_vis > 0f)
            {
                _lin = Mathf.MoveTowards(_lin, 0f, dt / CloseSeconds); float p = 1f - _lin; _vis = 1f - p * p;   // quadratic ease-in of the way out
                _cardV = Mathf.Min(_cardV, _vis); _ctrlV = Mathf.Min(_ctrlV, _vis);
            }
            OpenAmount = _vis;
            if (_vis <= 0f) return;

            _viewT = Mathf.MoveTowards(_viewT, _view, dt / ViewSeconds);
            float k = Mathf.Min(1f, HoverRate * dt);
            for (int i = 0; i < _rootHover.Length; i++) _rootHover[i] += ((_view == 0 && IsPaused && (i == _sel || i == _confirm) ? 1f : 0f) - _rootHover[i]) * k;
            for (int i = 0; i < _setHover.Length; i++) _setHover[i] += ((_view == 1 && IsPaused && (i == _sel || i == _drag) ? 1f : 0f) - _setHover[i]) * k;
            if (_confirm >= 0) { _confirmT -= dt; if (_confirmT <= 0f) _confirm = -1; }
            _grainT += dt;
            if (_grainT >= 1f / GrainFps) { _grainT = 0f; _grainUV.x = (float)_grainRng.NextDouble(); _grainUV.y = (float)_grainRng.NextDouble(); }
        }

        private static float OutCubic(float t) { float u = 1f - t; return 1f - u * u * u; }
        private static float Smooth(float t) { return t * t * (3f - 2f * t); }

        // ------------------------------------------------------------ layout
        private void Metrics()
        {
            _W = Screen.width; _H = Screen.height;
            _s = Mathf.Clamp(_H / 1080f, 0.72f, 1.40f);
            _mx = 48f * _s; _my = 44f * _s; _pad = 42f * _s;
            _pw = Mathf.Round(Mathf.Clamp(_W * 0.255f, 290f * _s, 410f * _s));
            _cw = Mathf.Round(Mathf.Clamp(_W * 0.245f, 280f * _s, 380f * _s));
            _rowH = 48f * _s; _rowGap = 6f * _s;
            int n = _rootRows.Length; float block = n * _rowH + (n - 1) * _rowGap + 16f * _s;
            _rowsY = Mathf.Round(Mathf.Max(_H * 0.13f + 128f * _s, _H * 0.455f - block * 0.5f));
        }

        private Rect RowRect(int i) { return _view == 0 ? RootRect(i) : SetRect(i); }

        private Rect RootRect(int i)
        {
            float y = _rowsY + i * (_rowH + _rowGap) + (_rootRows[i] == RootRow.Quit ? 16f * _s : 0f);
            return new Rect(0f, y, _pw, _rowH);
        }

        private float SettingsStartY()
        {
            float minTop = _H * 0.13f + (_advExpanded ? 112f * _s : 128f * _s);
            return _advExpanded ? Mathf.Round(minTop) : _rowsY;
        }

        private float AdvancedDrawerHeight => _advExpanded ? 156f * _s : 0f;

        private float SetHeight(SetRow r)
        {
            if (IsSlider(r)) return 56f * _s;
            if (r == SetRow.Advanced) return 44f * _s;
            return _rowH;
        }

        private Rect SetRect(int i)
        {
            float y = SettingsStartY();
            for (int k = 0; k < i; k++)
            {
                y += SetHeight(_setRows[k]) + _rowGap;
                if (_setRows[k] == SetRow.Advanced && _advExpanded)
                    y += AdvancedDrawerHeight + _rowGap;
            }
            if (_setRows[i] == SetRow.Back) y += (_advExpanded ? 10f : 16f) * _s;
            return new Rect(0f, y, _pw, SetHeight(_setRows[i]));
        }

        // ------------------------------------------------------------ styles and text
        private GUIStyle Style(float pt, FontStyle fs, bool wrap)
        {
            var st = new GUIStyle(GUI.skin.label) { fontSize = Mathf.Max(9, Mathf.RoundToInt(pt * _s)), fontStyle = fs, alignment = TextAnchor.UpperLeft, wordWrap = wrap, richText = false, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Overflow };
            if (_hud != null && _hud.HudFont != null) st.font = _hud.HudFont;
            return st;
        }

        /// <summary>Styles are built once and rebuilt only when the screen height (and with it the scale) changes.</summary>
        private void Styles()
        {
            if (_overS != null && _styledFor == Screen.height) return;
            _styledFor = Screen.height; _runs.Clear(); _legendSrc = null;
            _overS = Style(10.5f, FontStyle.Bold, false); _titleS = Style(36f, FontStyle.Bold, false); _subS = Style(11f, FontStyle.Bold, false);
            _btnS = Style(18f, FontStyle.Normal, false); _lblS = Style(11f, FontStyle.Bold, false); _valS = Style(11f, FontStyle.Normal, false);
            _footS = Style(10.5f, FontStyle.Normal, false); _logTitleS = Style(12f, FontStyle.Bold, false); _stampS = Style(10f, FontStyle.Bold, false);
            _taskS = Style(14f, FontStyle.Normal, true); _doneS = Style(13f, FontStyle.Normal, false); _doneS.clipping = TextClipping.Clip;
            _hintS = Style(12f, FontStyle.Normal, true); _statS = Style(10f, FontStyle.Bold, false);
            _keyS = Style(12f, FontStyle.Bold, false); _actS = Style(12f, FontStyle.Normal, false);
        }

        private static GUIContent C(string s) { Gc.text = s; return Gc; }

        private Color Col(Color c, float a) { return new Color(c.r, c.g, c.b, c.a * a * _ga); }

        private void Fill(float x, float y, float w, float h, Color c, float a = 1f)
        {
            var col = Col(c, a); if (col.a < 0.003f) return;
            GUI.color = col; GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
        }

        /// <summary>One-pixel line on whole pixels, so hairlines stay sharp at every scale.</summary>
        private void Hair(float x, float y, float w, float h, Color c, float a) { Fill(Mathf.Round(x), Mathf.Round(y), Mathf.Max(1f, Mathf.Round(w)), Mathf.Max(1f, Mathf.Round(h)), c, a); }

        private void Tex(Texture2D t, Rect r, Color c, float a) { if (t == null) return; GUI.color = Col(c, a); GUI.DrawTexture(r, t); }

        private void Tiled(Texture2D t, Rect r, float tile, Color c, float a, float u = 0f, float v = 0f)
        {
            if (t == null) return;
            GUI.color = Col(c, a); GUI.DrawTextureWithTexCoords(r, t, new Rect(u, v, r.width / tile, r.height / tile));
        }

        /// <summary>Text over one thin, soft dark drop shadow.</summary>
        private void Text(Rect r, string s, GUIStyle st, Color c, float a)
        {
            var col = Col(c, a); if (col.a < 0.004f || string.IsNullOrEmpty(s)) return;
            var content = C(s); var old = st.normal.textColor; GUI.color = new Color(1f, 1f, 1f, 1f);   // neutral multiplier: the style carries the colour
            st.normal.textColor = new Color(0f, 0f, 0f, col.a * 0.62f); GUI.Label(new Rect(r.x + 1f, r.y + ShadowY, r.width, r.height), content, st);
            st.normal.textColor = col; GUI.Label(r, content, st); st.normal.textColor = old;
        }

        private float ShadowY => _s >= 1.15f ? 2f : 1f;

        private float TextRight(float xRight, float y, string s, GUIStyle st, Color c, float a)
        {
            float w = st.CalcSize(C(s)).x; Text(new Rect(Mathf.Round(xRight - w), y, w + 2f, st.lineHeight + 2f), s, st, c, a); return w;
        }

        /// <summary>Measures a letter-spaced line once per style (cleared when the scale changes).</summary>
        private Run GetRun(string s, GUIStyle st, float em)
        {
            if (!_runs.TryGetValue(st, out var map)) { map = new Dictionary<string, Run>(); _runs[st] = map; }
            if (map.TryGetValue(s, out var run)) return run;
            float track = st.fontSize * em, x = 0f;
            float space = Mathf.Max(st.fontSize * 0.25f, st.CalcSize(C("n n")).x - st.CalcSize(C("nn")).x);
            run = new Run { Ch = new string[s.Length], X = new float[s.Length] };
            for (int i = 0; i < s.Length; i++)
            {
                run.X[i] = x;
                if (s[i] == ' ') { x += space + track; continue; }
                run.Ch[i] = s[i].ToString(); x += st.CalcSize(C(run.Ch[i])).x + track;
            }
            run.Width = Mathf.Max(0f, x - track); map[s] = run; return run;
        }

        /// <summary>
        /// Short upper-case line with extra space between the letters (titles, labels, buttons): each character is placed
        /// on its own. Not for wrapped text. Returns the width; <paramref name="right"/> makes x the right edge.
        /// </summary>
        private float Tracked(float x, float y, string s, GUIStyle st, float em, Color c, float a, bool right = false)
        {
            var run = GetRun(s, st, em); var col = Col(c, a); if (col.a < 0.004f) return run.Width;
            if (right) x -= run.Width;
            x = Mathf.Round(x); y = Mathf.Round(y);
            float w = st.fontSize * 2f, h = st.lineHeight + 2f, sy = ShadowY; var old = st.normal.textColor; GUI.color = new Color(1f, 1f, 1f, 1f);
            st.normal.textColor = new Color(0f, 0f, 0f, col.a * 0.62f);
            for (int i = 0; i < run.Ch.Length; i++) if (run.Ch[i] != null) GUI.Label(new Rect(x + run.X[i] + 1f, y + sy, w, h), C(run.Ch[i]), st);
            st.normal.textColor = col;
            for (int i = 0; i < run.Ch.Length; i++) if (run.Ch[i] != null) GUI.Label(new Rect(x + run.X[i], y, w, h), C(run.Ch[i]), st);
            st.normal.textColor = old; return run.Width;
        }

        // ------------------------------------------------------------ draw
        private void OnGUI()
        {
            if (_vis <= 0.001f || Event.current.type != EventType.Repaint) return;
            GUI.depth = -100;                              // above the HUD (depth 0)
            GUI.matrix = Matrix4x4.identity;
            Metrics(); Styles();

            // layer 1: the frozen scene behind a charcoal veil, faint scanlines and a soft vignette
            _ga = _vis;
            Fill(0f, 0f, _W, _H, Veil, VeilAlpha);
            Tiled(_scan, new Rect(0f, 0f, _W, _H), 4f * Mathf.Max(1f, Mathf.Round(_s)), Shade, ScanAlpha);
            Tex(_vignette, new Rect(0f, 0f, _W, _H), VignetteCol, VignetteAlpha);

            DrawPanel();
            float colX = _W - _mx - _cw;
            if (colX > _pw + 16f * _s)                     // very narrow windows keep only the menu
            {
                _ga = _cardV; float cardBottom = DrawShiftLog(Mathf.Round(colX + 18f * _s * (1f - _cardV)), Mathf.Round(_my));
                _ga = _ctrlV; DrawControls(Mathf.Round(colX + 14f * _s * (1f - _ctrlV)), cardBottom);
            }

            // slow film grain over everything
            _ga = _vis; float cell = 128f * Mathf.Max(1f, Mathf.Round(1.5f * _s));
            Tiled(_grain, new Rect(0f, 0f, _W, _H), cell, new Color(1f, 1f, 1f, 1f), GrainAlpha, _grainUV.x, _grainUV.y);
            GUI.color = new Color(1f, 1f, 1f, 1f);
        }

        private void DrawPanel()
        {
            float s = _s, vis = _vis, px = Mathf.Round(-_pw * 0.22f * (1f - vis));
            _ga = vis;
            Fill(px, 0f, _pw, _H, PanelCol);
            Tiled(_grunge, new Rect(px, 0f, _pw, _H), 256f * 1.5f * s, new Color(1f, 1f, 1f, 1f), GrungeAlpha);
            Hair(px + _pw - 1f, 0f, 1f, _H, Line, 0.14f);
            Tex(_edgeFade, new Rect(px + _pw, 0f, 28f * s, _H), Shade, 0.5f);

            float x0 = px + _pad, inner = _pw - 2f * _pad, y = Mathf.Round(_H * 0.13f), vt = Smooth(_viewT);
            Tracked(x0, y, GameText.PauseOverline, _overS, 0.16f, Second, 0.54f);
            Tracked(x0, y + 20f * s, GameText.PauseTitle, _titleS, 0.14f, Main, 1f);
            Tracked(x0, y + 70f * s, GameText.PauseStatePaused, _subS, 0.18f, Amber, 0.72f * (1f - vt));
            Tracked(x0, y + 70f * s, GameText.PauseStateSettings, _subS, 0.18f, Amber, 0.72f * vt);
            Hair(x0, y + 96f * s, inner, 1f, Line, 0.15f);
            Hair(x0, y + 96f * s, 38f * s, 1f, Amber, 0.78f);

            if (vt < 0.995f) { _ga = vis * (1f - vt); DrawRoot(x0 - 10f * s * vt, inner); }
            if (vt > 0.005f) { _ga = vis * vt; DrawSettings(x0 + 10f * s * (1f - vt), inner); }

            _ga = vis; float fy = _H - _my - _footS.lineHeight;
            Tracked(x0, fy, GameText.PauseFootResume, _footS, 0.12f, Second, 0.38f * (1f - vt));
            Tracked(x0, fy, GameText.PauseFootBack, _footS, 0.12f, Second, 0.38f * vt);
        }

        /// <summary>Boxless menu line: on hover the text slides right, a thin bar grows beside it and a faint glow fades out to the right.</summary>
        private void ButtonRow(Rect r, float x0, float inner, string label, float h, Color accent, Color hot, float rest)
        {
            float s = _s;
            Tex(_edgeFade, new Rect(x0 - 14f * s, r.y, inner + 14f * s, r.height), Line, 0.045f * h);
            float bh = r.height * 0.56f * h;
            if (bh > 0.5f) Fill(x0 - 12f * s, r.y + (r.height - bh) * 0.5f, 2.5f * s, bh, accent, 0.95f);
            var c = Color.Lerp(Main, hot, h);
            Tracked(x0 + 9f * s * h, r.y + (r.height - _btnS.lineHeight) * 0.5f, label, _btnS, 0.10f, c, Mathf.Lerp(rest, 1f, h));
        }

        private void DrawRoot(float x0, float inner)
        {
            float s = _s;
            for (int i = 0; i < _rootRows.Length; i++)
            {
                var id = _rootRows[i]; var r = RootRect(i); float h = _rootHover[i]; bool confirm = i == _confirm;
                string label; Color accent = Amber, hot = Main;
                switch (id)
                {
                    case RootRow.Resume: label = GameText.PauseResume; break;
                    case RootRow.Restart: label = confirm ? GameText.PauseRestartConfirm : GameText.PauseRestart; break;
                    case RootRow.Settings: label = GameText.PauseSettings; break;
                    case RootRow.MainMenu: label = confirm ? GameText.PauseMainMenuConfirm : GameText.PauseMainMenu; break;
                    default: label = confirm ? GameText.PauseQuitConfirm : GameText.PauseQuit; accent = Rust; hot = Rust; break;
                }
                if (confirm && id != RootRow.Quit) { accent = Color.Lerp(Amber, Rust, 0.55f); hot = accent; }
                if (id == RootRow.Quit) Hair(x0, r.y - 8f * s - _rowGap * 0.5f, 24f * s, 1f, Line, 0.16f);
                ButtonRow(r, x0, inner, label, h, accent, hot, 0.80f);
                // the confirmation runs out along a thin line under the label
                if (confirm) Hair(x0 + 9f * s * h, r.yMax - 8f * s, inner * 0.5f * Mathf.Clamp01(_confirmT / ConfirmSeconds), 1f, accent, 0.55f);
            }
        }

        private void DrawSettings(float x0, float inner)
        {
            float s = _s;
            for (int i = 0; i < _setRows.Length; i++)
            {
                var id = _setRows[i]; var r = SetRect(i); float h = _setHover[i];
                switch (id)
                {
                    case SetRow.Master: SliderRow(r, x0, inner, GameText.PauseMasterVolume, _masterStr, _master, h); break;
                    case SetRow.Ambience: SliderRow(r, x0, inner, GameText.PauseAmbience, _ambStr, _amb, h); break;
                    case SetRow.Sensitivity: SliderRow(r, x0, inner, GameText.PauseSensitivity, _sensStr, Mathf.InverseLerp(SensMin, SensMax, _sens), h); break;
                        case SetRow.Hints:
                        {
                            bool on = HintsOn; float ty = r.y + (r.height - _lblS.lineHeight) * 0.5f, bh = r.height * 0.5f * h;
                            Tex(_edgeFade, new Rect(x0 - 14f * s, r.y, inner + 14f * s, r.height), Line, 0.045f * h);
                            if (bh > 0.5f) Fill(x0 - 12f * s, r.y + (r.height - bh) * 0.5f, 2.5f * s, bh, Amber, 0.95f);
                            Tracked(x0, ty, GameText.PauseStepHints, _lblS, 0.14f, Color.Lerp(Second, Main, h), Mathf.Lerp(0.62f, 0.95f, h));
                            float xr = x0 + inner;
                            xr -= Tracked(xr, ty, GameText.PauseOn, _lblS, 0.14f, on ? Amber : Second, on ? 0.95f : 0.34f, true) + 9f * s;
                            Hair(xr, ty + 1f, 1f, _lblS.lineHeight, Line, 0.18f); xr -= 9f * s;
                            Tracked(xr, ty, GameText.PauseOff, _lblS, 0.14f, on ? Second : Amber, on ? 0.34f : 0.95f, true);
                            break;
                        }
                        case SetRow.Advanced:
                        {
                            float ty = r.y + (r.height - _lblS.lineHeight) * 0.5f, bh = r.height * 0.5f * h;
                            Tex(_edgeFade, new Rect(x0 - 14f * s, r.y, inner + 14f * s, r.height), Line, 0.045f * h);
                            if (bh > 0.5f) Fill(x0 - 12f * s, r.y + (r.height - bh) * 0.5f, 2.5f * s, bh, Amber, 0.95f);
                            Color hdrCol = _advExpanded ? Amber : Color.Lerp(Second, Main, h);
                            Tracked(x0, ty, GameText.PauseAdvancedSettings, _lblS, 0.14f, hdrCol, _advExpanded ? 0.96f : Mathf.Lerp(0.66f, 0.95f, h));
                            TextRight(x0 + inner, ty, _advExpanded ? "[-]" : "[+]", _lblS, _advExpanded ? Amber : Second, 0.88f);
                            if (_advExpanded)
                                DrawAdvancedSeedDrawer(x0, r.yMax + 2f * s, inner);
                            break;
                        }
                        default:
                            Hair(x0, r.y - 8f * s - _rowGap * 0.5f, 24f * s, 1f, Line, 0.16f);
                            ButtonRow(r, x0, inner, GameText.PauseBack, h, Amber, Main, 0.80f); break;
                }
            }
        }

        private void DrawAdvancedSeedDrawer(float x0, float topY, float inner)
        {
            float s = _s;
            float drawerH = AdvancedDrawerHeight;
            float padX = 12f * s;
            float ix = x0 + padX;
            float iw = inner - padX * 2f;

            // Recessed industrial sub-panel with left amber accent bar
            Fill(x0, topY, inner, drawerH, new Color(0.032f, 0.036f, 0.034f, 0.88f));
            Hair(x0, topY, inner, 1f, Line, 0.14f);
            Hair(x0, topY + drawerH - 1f, inner, 1f, Line, 0.14f);
            Fill(x0, topY, Mathf.Max(2f, Mathf.Round(2f * s)), drawerH, Amber, 0.72f);

            float cy = topY + 10f * s;

            // 1. Current Run Seed + COPY button
            int curSeed = RunSeedManager.Instance != null ? RunSeedManager.Instance.MasterSeed : 0;
            string curSeedStr = curSeed > 0 ? curSeed.ToString(CultureInfo.InvariantCulture) : "-";
            float copyW = Mathf.Round(66f * s);
            float copyH = Mathf.Round(24f * s);
            _advCopyRect = new Rect(Mathf.Round(ix + iw - copyW), Mathf.Round(cy - 1f * s), copyW, copyH);

            Tracked(ix, cy + 4f * s, GameText.PauseCurrentSeed, _statS, 0.12f, Second, 0.62f);
            Text(new Rect(ix + 114f * s, cy + 3f * s, iw - copyW - 118f * s, _valS.lineHeight + 2f), curSeedStr, _valS, Main, 0.95f);

            bool copied = _copiedFlashTimer > 0f;
            DrawSmallIndustrialButton(_advCopyRect, copied ? GameText.PauseCopied : GameText.PauseCopy, _hoverAdvBtn == 0, copied ? Sage : Amber);

            cy += copyH + 10f * s;

            // 2. Custom Seed Label + resolved preview (when alphanumeric seed text is entered)
            Tracked(ix, cy, GameText.PauseCustomSeed, _statS, 0.12f, Second, 0.62f);
            if (!string.IsNullOrWhiteSpace(_seedInputText)
                && !long.TryParse(_seedInputText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                && RunSeedManager.TryParseSeedInput(_seedInputText, out int previewHash))
            {
                TextRight(ix + iw, cy, "#" + previewHash.ToString(CultureInfo.InvariantCulture), _statS, Amber, 0.75f);
            }
            cy += _statS.lineHeight + 5f * s;

            // 3. Input Box + RANDOM button
            float rndW = Mathf.Round(74f * s);
            float boxH = Mathf.Round(30f * s);
            float gap = Mathf.Round(8f * s);
            float inputW = iw - rndW - gap;
            _advInputRect = new Rect(Mathf.Round(ix), Mathf.Round(cy), Mathf.Round(inputW), boxH);
            _advRandomRect = new Rect(Mathf.Round(ix + inputW + gap), Mathf.Round(cy), rndW, boxH);

            bool inputHot = _seedInputFocused || _hoverAdvBtn == 1;
            Fill(_advInputRect.x, _advInputRect.y, _advInputRect.width, _advInputRect.height, new Color(0.018f, 0.020f, 0.019f, 0.95f));
            Color borderCol = _seedInputFocused ? Amber : (inputHot ? Main : Line);
            float borderA = _seedInputFocused ? 0.90f : (inputHot ? 0.40f : 0.20f);
            Hair(_advInputRect.x, _advInputRect.y, _advInputRect.width, 1f, borderCol, borderA);
            Hair(_advInputRect.x, _advInputRect.yMax - 1f, _advInputRect.width, 1f, borderCol, borderA);
            Hair(_advInputRect.x, _advInputRect.y, 1f, _advInputRect.height, borderCol, borderA);
            Hair(_advInputRect.xMax - 1f, _advInputRect.y, 1f, _advInputRect.height, borderCol, borderA);

            string shown = _seedInputText;
            bool isPlaceholder = string.IsNullOrEmpty(shown) && !_seedInputFocused;
            if (isPlaceholder) shown = curSeedStr;
            if (_seedInputFocused && ((int)(Time.unscaledTime * 2.4f) & 1) == 0) shown += "_";

            Text(
                new Rect(_advInputRect.x + 8f * s, _advInputRect.y + (boxH - _valS.lineHeight) * 0.5f, _advInputRect.width - 14f * s, _valS.lineHeight + 2f),
                shown,
                _valS,
                isPlaceholder ? Second : (_seedInputFocused ? Amber : Main),
                isPlaceholder ? 0.42f : 0.96f);

            DrawSmallIndustrialButton(_advRandomRect, GameText.PauseRandom, _hoverAdvBtn == 2, Main);
            cy += boxH + 10f * s;

            // 4. Full-width APPLY & RESTART RUN button
            float applyH = Mathf.Round(32f * s);
            _advApplyRect = new Rect(Mathf.Round(ix), Mathf.Round(cy), Mathf.Round(iw), applyH);
            DrawSmallIndustrialButton(_advApplyRect, GameText.PauseApplySeedRestart, _hoverAdvBtn == 3, Amber, true);
        }

        private void DrawSmallIndustrialButton(Rect r, string label, bool hovered, Color accent, bool prominent = false)
        {
            float bgA = hovered ? 0.92f : (prominent ? 0.24f : 0.52f);
            Color bgCol = prominent && !hovered ? new Color(accent.r * 0.22f, accent.g * 0.18f, accent.b * 0.08f, 1f) : new Color(0.075f, 0.082f, 0.078f, 1f);
            Fill(r.x, r.y, r.width, r.height, bgCol, bgA);

            Color bCol = hovered || prominent ? accent : Line;
            float bA = hovered ? 0.92f : (prominent ? 0.58f : 0.22f);
            Hair(r.x, r.y, r.width, 1f, bCol, bA);
            Hair(r.x, r.yMax - 1f, r.width, 1f, bCol, bA);
            Hair(r.x, r.y, hovered ? 2.5f * _s : 1f, r.height, bCol, bA);
            Hair(r.xMax - 1f, r.y, 1f, r.height, bCol, bA);

            float tw = _statS.CalcSize(C(label)).x;
            float tx = Mathf.Round(r.x + (r.width - tw) * 0.5f);
            float ty = Mathf.Round(r.y + (r.height - _statS.lineHeight) * 0.5f);
            Text(new Rect(tx, ty, tw + 6f, _statS.lineHeight + 2f), label, _statS, hovered || prominent ? accent : Main, hovered ? 1.0f : 0.88f);
        }

        /// <summary>Frameless slider: small label top-left, faint value top-right, a thin track with an amber fill and a small upright handle.</summary>
        private void SliderRow(Rect r, float x0, float inner, string label, string value, float v01, float h)
        {
            float s = _s, bh = r.height * 0.5f * h;
            Tex(_edgeFade, new Rect(x0 - 14f * s, r.y, inner + 14f * s, r.height), Line, 0.045f * h);
            if (bh > 0.5f) Fill(x0 - 12f * s, r.y + (r.height - bh) * 0.5f, 2.5f * s, bh, Amber, 0.95f);
            Tracked(x0, r.y + 9f * s, label, _lblS, 0.14f, Color.Lerp(Second, Main, h), Mathf.Lerp(0.62f, 0.95f, h));
            TextRight(x0 + inner, r.y + 9f * s, value, _valS, Second, Mathf.Lerp(0.52f, 0.85f, h));
            float th = Mathf.Max(3f, Mathf.Round(3.5f * s)), ty = Mathf.Round(r.y + 37f * s), hw = Mathf.Round(6f * s), hh = Mathf.Round(12f * s);
            Fill(x0, ty, inner, th, Line, 0.18f);
            Fill(x0, ty, inner * v01, th, Amber, Mathf.Lerp(0.70f, 0.95f, h));
            Fill(Mathf.Round(x0 + inner * v01 - hw * 0.5f), ty + th * 0.5f - hh * 0.5f, hw, hh, Main, Mathf.Lerp(0.78f, 1f, h));
        }

        /// <summary>Finished objective lines lose their bracketed remark so they stay on one line under the strike-through.</summary>
        private string DoneText(int stage)
        {
            string src = _hud.FinishedStageText(stage);
            if (!ReferenceEquals(src, _doneSrc[stage])) { _doneSrc[stage] = src; int cut = src.IndexOf("  (", System.StringComparison.Ordinal); _doneTrim[stage] = cut > 0 ? src.Substring(0, cut) : src; }
            return _doneTrim[stage];
        }

        /// <summary>
        /// The worn right-hand card with three tabs (SHIFT LOG / NOTES / DOSSIER). Laid out cleanly so it hugs its content
        /// up to the safe viewport height. Returns its bottom edge.
        /// </summary>
        private float DrawShiftLog(float x, float y)
        {
            float s = _s;
            float maxCardH = Mathf.Max(260f * s, _H - _my * 2f);
            float rawH = _cardTab == 0 ? LogContent(x, y, false) : (_cardTab == 1 ? NotesContent(x, y, false, maxCardH) : DossierContent(x, y, false));
            float h = Mathf.Min(rawH, maxCardH);
            for (int k = 3; k >= 1; k--) Fill(x - k * 3f * s, y - k * 2f * s + 5f * s, _cw + k * 6f * s, h + k * 4f * s, Shade, 0.085f);
            Fill(x, y, _cw, h, CardCol);
            Tiled(_paper, new Rect(x, y, _cw, h), 256f * 1.25f * s, new Color(1f, 1f, 1f, 1f), PaperAlpha);
            Tex(_edgeShade, new Rect(x, y, _cw, h), new Color(1f, 1f, 1f, 1f), 0.60f);
            Hair(x, y, _cw, 1f, Line, 0.14f); Hair(x, y + h - 1f, _cw, 1f, Line, 0.14f); Hair(x, y, 1f, h, Line, 0.14f); Hair(x + _cw - 1f, y, 1f, h, Line, 0.14f);
            float t = Mathf.Round(7f * s);
            Hair(x, y, t, 1f, Amber, 0.50f); Hair(x, y, 1f, t, Amber, 0.50f); Hair(x + _cw - t, y, t, 1f, Amber, 0.50f); Hair(x + _cw - 1f, y, 1f, t, Amber, 0.50f);
            Hair(x, y + h - 1f, t, 1f, Line, 0.28f); Hair(x, y + h - t, 1f, t, Line, 0.28f); Hair(x + _cw - t, y + h - 1f, t, 1f, Line, 0.28f); Hair(x + _cw - 1f, y + h - t, 1f, t, Line, 0.28f);

            if (_cardTab == 0) LogContent(x, y, true);
            else if (_cardTab == 1) NotesContent(x, y, true, h);
            else DossierContent(x, y, true);
            return y + h;
        }

        private float DrawCardTabs(float ix, float cy, float iw, bool draw)
        {
            float s = _s;
            int notesCount = NarrativeLogStore.Instance != null ? NarrativeLogStore.Instance.TotalNotesCount : 0;
            string[] labels = { GameText.PauseLogTitle, "NOTES (" + notesCount + ")", "DOSSIER" };
            float tabH = _statS.lineHeight + 8f * s;
            float tx = ix;
            float gap = 12f * s;

            for (int i = 0; i < 3; i++)
            {
                bool active = _cardTab == i;
                float tw = _statS.CalcSize(C(labels[i])).x + 12f * s;
                if (draw)
                {
                    _tabRects[i] = new Rect(tx - 4f * s, cy - 3f * s, tw + 4f * s, tabH + 4f * s);
                    Text(new Rect(tx, cy, tw + 4f, _statS.lineHeight + 2f), labels[i], _statS, active ? Amber : Second, active ? 0.96f : 0.48f);
                    if (active) Hair(tx, cy + _statS.lineHeight + 4f * s, tw - 6f * s, 2f, Amber, 0.85f);
                }
                tx += tw + gap;
            }
            cy += tabH + 4f * s;
            if (draw) Hair(ix, cy, iw, 1f, Line, 0.15f);
            return cy + 12f * s;
        }

        private float LogContent(float x, float y, bool draw)
        {
            float s = _s, ix = x + 22f * s, iw = _cw - 44f * s, cy = y + 18f * s, tx = ix + 14f * s, tw = iw - 14f * s, sq = Mathf.Round(5f * s);
            cy = DrawCardTabs(ix, cy, iw, draw);
            var seedMgr = RunSeedManager.Instance;
            string stamp = seedMgr != null ? ("SEED " + seedMgr.MasterSeed) : GameText.PauseLogStamp;
            if (draw) { Tracked(ix, cy, GameText.PauseLogTitle, _logTitleS, 0.16f, Main, 0.88f); TextRight(ix + iw, cy + 2f * s, stamp, _stampS, Amber, 0.58f); }
            cy += _logTitleS.lineHeight + 9f * s;
            if (draw) Hair(ix, cy, iw, 1f, Line, 0.13f);
            cy += 11f * s;

            int stage = _hud != null ? _hud.StageIndex : -1;
            for (int i = 0; i < stage; i++)                // finished stages: dim, struck through
            {
                string done = DoneText(i); float lh = _doneS.lineHeight;
                if (draw)
                {
                    float w = Mathf.Min(tw, _doneS.CalcSize(C(done)).x);
                    Fill(ix, Mathf.Round(cy + lh * 0.5f - sq * 0.5f), sq, sq, Done, 0.34f);
                    Text(new Rect(tx, cy, tw, lh + 2f), done, _doneS, Done, 0.34f);
                    Hair(tx - 2f * s, cy + lh * 0.54f, w + 4f * s, 1f, Done, 0.42f);
                }
                cy += lh + 7f * s;
            }

            string obj = _hud != null ? _hud.ObjectiveText : "";
            if (!string.IsNullOrEmpty(obj))
            {
                float oh = _taskS.CalcHeight(C(obj), tw);
                if (draw) { Fill(ix, Mathf.Round(cy + _taskS.lineHeight * 0.5f - sq * 0.5f), sq, sq, Amber, 0.95f); Text(new Rect(tx, cy, tw, oh), obj, _taskS, Main, 0.96f); }
                cy += oh + 7f * s;
                int total = _hud.ObjectiveTotal, got = _hud.ObjectiveDone;
                if (total > 0 && total <= 12)              // progress pips: amber when done, a faint trace when not
                {
                    float d = Mathf.Round(6f * s);
                    if (draw) for (int i = 0; i < total; i++) Fill(tx + i * (d + Mathf.Round(5f * s)), Mathf.Round(cy), d, d, i < got ? Amber : Line, i < got ? 0.90f : 0.20f);
                    cy += d + 10f * s;
                }
                string reactor = _hud.ReactorTimeText;
                if (!string.IsNullOrEmpty(reactor))
                {
                    float lh = _doneS.lineHeight;
                    if (draw) { Fill(ix + sq * 0.5f - 1f, Mathf.Round(cy + lh * 0.5f - 5f * s), Mathf.Max(2f, Mathf.Round(2f * s)), Mathf.Round(10f * s), Amber, 0.70f); Text(new Rect(tx, cy, tw, lh + 2f), reactor, _doneS, Amber, 0.90f); }
                    cy += lh + 7f * s;
                }
                string hint = _hud.ActiveHintText;
                if (!string.IsNullOrEmpty(hint))           // the current step, indented under the objective
                {
                    float hx = tx + 14f * s, hw = tw - 14f * s, top = cy;
                    string step = _hud.ActiveHintStep;
                    if (!string.IsNullOrEmpty(step))
                    {
                        if (!ReferenceEquals(step, _stepSrc)) { _stepSrc = step; _stepText = GameText.PauseStep + " " + step; }
                        if (draw) Tracked(hx, cy, _stepText, _statS, 0.14f, Amber, 0.72f);
                        cy += _statS.lineHeight + 3f * s;
                    }
                    float hh = _hintS.CalcHeight(C(hint), hw);
                    if (draw) { Text(new Rect(hx, cy, hw, hh), hint, _hintS, Second, 0.62f); Hair(tx + 3f * s, top + 2f * s, 1f, cy + hh - top - 4f * s, Line, 0.16f); }
                    cy += hh + 5f * s;
                }
            }

            var san = SanitySystem.Instance;
            if (san != null && san.isActiveAndEnabled)     // clinical status: the tier, never a percentage
            {
                cy += 8f * s; if (draw) Hair(ix, cy, iw, 1f, Line, 0.13f); cy += 11f * s;
                int tier = san.Tier; var tc = TierColor(tier);
                if (draw) { Tracked(ix, cy, GameText.PauseStatus, _statS, 0.16f, Second, 0.52f); Tracked(ix + iw, cy, GameText.SanityTier(tier), _statS, 0.16f, tc, 0.95f, true); }
                cy += _statS.lineHeight + 6f * s;
                float nw = Mathf.Round(16f * s), nh = Mathf.Max(2f, Mathf.Round(2f * s)), gap = Mathf.Round(4f * s);
                if (draw) for (int i = 0; i < 4; i++) { bool lit = i < 4 - tier; Fill(ix + iw - (4 - i) * nw - (3 - i) * gap, Mathf.Round(cy), nw, nh, lit ? tc : Line, lit ? 0.90f : 0.16f); }
                cy += nh;
            }
            return cy + 18f * s - y;
        }

        /// <summary>Pause NOTES tab: Dispatch protocol rules + clickable/expandable collected Mine Notes.</summary>
        private float NotesContent(float x, float y, bool draw, float cardHeight)
        {
            float s = _s, ix = x + 22f * s, iw = _cw - 44f * s, cy = y + 18f * s;
            cy = DrawCardTabs(ix, cy, iw, draw);
            float bodyTop = cy;
            float maxBottom = y + cardHeight - 16f * s;
            if (draw) _mineNoteRects.Clear();

            var store = NarrativeLogStore.Instance;
            float scrollY = draw ? _notesScroll : 0f;
            float cursor = bodyTop - scrollY;

            // --- Section 1: Dispatch Protocols
            if (draw && cursor >= bodyTop - 2f && cursor + _statS.lineHeight <= maxBottom)
                Tracked(ix, cursor, "DISPATCH PROTOCOLS", _statS, 0.14f, Amber, 0.86f);
            cursor += _statS.lineHeight + 8f * s;

            if (store == null || store.UnlockedProtocols.Count == 0)
            {
                string none = "No Dispatch rules logged yet.";
                float nh = _hintS.CalcHeight(C(none), iw);
                if (draw && cursor >= bodyTop - 2f && cursor + nh <= maxBottom)
                    Text(new Rect(ix, cursor, iw, nh + 2f), none, _hintS, Second, 0.48f);
                cursor += nh + 12f * s;
            }
            else
            {
                for (int i = 0; i < store.UnlockedProtocols.Count; i++)
                {
                    string line = "• " + store.UnlockedProtocols[i].Summary;
                    float lh = _hintS.CalcHeight(C(line), iw);
                    if (draw && cursor >= bodyTop - 2f && cursor + lh <= maxBottom)
                        Text(new Rect(ix, cursor, iw, lh + 2f), line, _hintS, Main, 0.84f);
                    cursor += lh + 7f * s;
                }
                cursor += 6f * s;
            }

            if (draw && cursor >= bodyTop && cursor <= maxBottom) Hair(ix, cursor, iw, 1f, Line, 0.14f);
            cursor += 12f * s;

            // --- Section 2: Collected Mine Notes
            if (draw && cursor >= bodyTop - 2f && cursor + _statS.lineHeight <= maxBottom)
                Tracked(ix, cursor, "MINE NOTES", _statS, 0.14f, Amber, 0.86f);
            cursor += _statS.lineHeight + 8f * s;

            if (store == null || store.CollectedMineNotes.Count == 0)
            {
                string empty = "No mine notes collected yet.";
                float eh = _hintS.CalcHeight(C(empty), iw);
                if (draw && cursor >= bodyTop - 2f && cursor + eh <= maxBottom)
                    Text(new Rect(ix, cursor, iw, eh + 2f), empty, _hintS, Second, 0.48f);
                cursor += eh + 10f * s;
            }
            else
            {
                for (int i = 0; i < store.CollectedMineNotes.Count; i++)
                {
                    var n = store.CollectedMineNotes[i];
                    bool expanded = _expandedMineNote == i;
                    string prefix = expanded ? "[-] " : "[+] ";
                    string title = prefix + (!string.IsNullOrEmpty(n.title) ? n.title : n.id);
                    float th = _valS.CalcHeight(C(title), iw);
                    if (draw)
                    {
                        var r = new Rect(ix, cursor, iw, th + 4f * s);
                        if (cursor >= bodyTop - 2f && cursor + th <= maxBottom)
                        {
                            Text(r, title, _valS, expanded ? Amber : Main, 0.90f);
                            _mineNoteRects.Add(r);
                        }
                        else
                        {
                            _mineNoteRects.Add(Rect.zero);
                        }
                    }
                    cursor += th + 5f * s;

                    if (expanded)
                    {
                        string meta = (n.author ?? "") + "  //  " + (!string.IsNullOrEmpty(n.location) ? n.location : n.mineLocation);
                        float mh = _statS.CalcHeight(C(meta), iw - 10f * s);
                        if (draw && cursor >= bodyTop - 2f && cursor + mh <= maxBottom)
                            Text(new Rect(ix + 10f * s, cursor, iw - 10f * s, mh + 2f), meta, _statS, Second, 0.62f);
                        cursor += mh + 4f * s;

                        string body = n.body ?? "";
                        float bh = _hintS.CalcHeight(C(body), iw - 10f * s);
                        if (draw && cursor >= bodyTop - 2f && cursor + bh <= maxBottom)
                        {
                            Hair(ix + 3f * s, cursor, 1f, bh, Amber, 0.45f);
                            Text(new Rect(ix + 10f * s, cursor, iw - 10f * s, bh + 4f), body, _hintS, Main, 0.86f);
                        }
                        cursor += bh + 10f * s;
                    }
                }
            }

            float totalH = (cursor + scrollY) + 18f * s - y;
            if (draw)
            {
                float overflow = Mathf.Max(0f, totalH - cardHeight);
                _notesScroll = Mathf.Clamp(_notesScroll, 0f, overflow);
            }
            return totalH;
        }

        /// <summary>Pause DOSSIER tab: displays the current Cell A miner's personnel card.</summary>
        private float DossierContent(float x, float y, bool draw)
        {
            float s = _s, ix = x + 22f * s, iw = _cw - 44f * s, cy = y + 18f * s;
            cy = DrawCardTabs(ix, cy, iw, draw);

            var profile = NarrativeLogStore.Instance != null ? NarrativeLogStore.Instance.CurrentDossierProfile : null;
            if (profile == null && NarrativeRunDirector.Instance != null)
                profile = NarrativeRunDirector.Instance.CurrentMinerProfile;

            if (profile == null || profile.dossier == null)
            {
                string empty = "NO SUBJECT IN CELL A";
                if (draw) Tracked(ix, cy, empty, _logTitleS, 0.12f, Second, 0.60f);
                cy += _logTitleS.lineHeight + 10f * s;
                return cy + 18f * s - y;
            }

            var d = profile.dossier;
            string nameStr = (profile.fullName ?? "").ToUpperInvariant();
            if (draw) Tracked(ix, cy, nameStr, _logTitleS, 0.12f, Main, 0.94f);
            cy += _logTitleS.lineHeight + 10f * s;

            cy = DossierPauseRow(ix, cy, iw, "ID", d.id, Main, draw);
            cy = DossierPauseRow(ix, cy, iw, "ROLE", d.role, Main, draw);
            cy = DossierPauseRow(ix, cy, iw, "SECTOR", d.sector, Second, draw);
            cy = DossierPauseRow(ix, cy, iw, "MED FLAG", d.medFlag, Amber, draw);
            cy = DossierPauseRow(ix, cy, iw, "NOTE", d.note, Second, draw);

            return cy + 16f * s - y;
        }

        private float DossierPauseRow(float ix, float cy, float iw, string key, string val, Color col, bool draw)
        {
            float s = _s;
            if (draw) Tracked(ix, cy, key, _statS, 0.14f, Second, 0.55f);
            cy += _statS.lineHeight + 2f * s;
            string v = string.IsNullOrEmpty(val) ? "-" : val;
            float vh = _hintS.CalcHeight(C(v), iw);
            if (draw) Text(new Rect(ix, cy, iw, vh + 2f), v, _hintS, col, 0.90f);
            return cy + vh + 9f * s;
        }

        /// <summary>Same colour language as the HUD sanity bar: sage (stable), amber (strained), toward rust (low), rust (critical).</summary>
        private static Color TierColor(int tier)
        {
            switch (tier) { case 0: return Sage; case 1: return Amber; case 2: return Color.Lerp(Rust, Amber, 0.45f); default: return Rust; }
        }

        /// <summary>Splits the HUD key legend ("WASD move   Space jump ...") into key / action pairs, once per text.</summary>
        private void ParseLegend(string legend)
        {
            _legendSrc = legend; _keys.Clear(); _actions.Clear(); _keyColW = 0f;
            if (string.IsNullOrEmpty(legend)) return;
            var parts = legend.Split(LegendSeparator, System.StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim(); if (p.Length == 0) continue;
                int sp = p.IndexOf(' ');
                string key = (sp < 0 ? p : p.Substring(0, sp)).ToUpperInvariant(), action = sp < 0 ? "" : p.Substring(sp + 1).Trim();
                if (_keys.Contains(key)) continue;
                _keys.Add(key); _actions.Add(action);
                _keyColW = Mathf.Max(_keyColW, _keyS.CalcSize(C(key)).x);
            }
        }

        /// <summary>Key list, bottom right, in the same column as the shift slip but further back: a faint plate, one hairline, no frame.</summary>
        private void DrawControls(float x, float minTop)
        {
            string legend = _hud != null ? _hud.ControlLegend : GameText.ControlsHint;
            if (!ReferenceEquals(legend, _legendSrc)) ParseLegend(legend);
            if (_keys.Count == 0) return;
            float s = _s, ix = x + 22f * s, rowH = _keyS.lineHeight + 5f * s, headH = _statS.lineHeight + 10f * s;
            float h = 15f * s + headH + _keys.Count * rowH + 10f * s, y = Mathf.Round(_H - _my - h);
            if (y < minTop + 12f * s) return;              // no room under the slip: the slip matters more
            Fill(x, y, _cw, h, ControlsCol);
            Hair(x, y, _cw, 1f, Line, 0.12f);
            float cy = y + 15f * s;
            Tracked(ix, cy, GameText.PauseControls, _statS, 0.16f, Second, 0.46f); cy += headH;
            float ax = ix + _keyColW + 20f * s, aw = x + _cw - 22f * s - ax;
            for (int i = 0; i < _keys.Count; i++)
            {
                Text(new Rect(ix, cy, _keyColW + 4f, rowH), _keys[i], _keyS, Main, 0.86f);
                Text(new Rect(ax, cy, aw, rowH), _actions[i], _actS, Second, 0.56f);
                cy += rowH;
            }
        }

        // ------------------------------------------------------------ audio
        private void MakeAudio()
        {
            _hoverClip = Resources.Load<AudioClip>("PauseMenu/ui_hover"); _clickClip = Resources.Load<AudioClip>("PauseMenu/ui_click");
            _drone = MakeSource(true); _drone.clip = Resources.Load<AudioClip>("PauseMenu/pause_drone"); _drone.volume = 0f;
            _sfx = MakeSource(false);
        }

        /// <summary>Flat 2D source that ignores the listener's effects (so the pause low-pass does not muffle it) but still obeys the master volume.</summary>
        private AudioSource MakeSource(bool loop)
        {
            var a = gameObject.AddComponent<AudioSource>();
            a.playOnAwake = false; a.loop = loop; a.spatialBlend = 0f; a.ignoreListenerPause = true; a.bypassListenerEffects = true; a.bypassReverbZones = true; a.priority = 0;
            return a;
        }

        private void Sfx(AudioClip clip, float volume = 1f) { if (clip != null && _sfx != null && _amb > 0.001f) _sfx.PlayOneShot(clip, _amb * volume); }

        /// <summary>Remember the volume of every other source and put a low-pass on the listener; <see cref="TickAudio"/> does the fading.</summary>
        private void BeginDuck()
        {
            var all = FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                var a = all[i]; if (a == null || a == _drone || a == _sfx || _ducked.ContainsKey(a)) continue;
                _ducked[a] = a.volume;
            }
            if (_lpActive) return;
            if (_lp == null)
            {
                var listener = FindFirstObjectByType<AudioListener>(); if (listener == null) return;
                _lp = listener.GetComponent<AudioLowPassFilter>();
                if (_lp == null) { _lp = listener.gameObject.AddComponent<AudioLowPassFilter>(); _lpOurs = true; }
            }
            if (_lpOurs) { _lpWasEnabled = false; _lpCutoff = OpenCutoff; }
            else { _lpWasEnabled = _lp.enabled; _lpCutoff = _lp.enabled ? _lp.cutoffFrequency : OpenCutoff; }
            _lp.cutoffFrequency = _lpCutoff; _lp.enabled = true; _lpActive = true; _duckApplied = -1f;
        }

        /// <summary>Put every volume and the listener filter back exactly as found.</summary>
        private void EndDuck()
        {
            foreach (var kv in _ducked) if (kv.Key != null) kv.Key.volume = kv.Value;
            _ducked.Clear(); _duckApplied = -1f;
            if (_lpActive && _lp != null) { _lp.cutoffFrequency = _lpCutoff; _lp.enabled = _lpWasEnabled; }
            _lpActive = false;
        }

        private void TickAudio(float dt)
        {
            _duckT = Mathf.MoveTowards(_duckT, _opening ? 1f : 0f, dt / (_opening ? DuckInSeconds : DuckOutSeconds));
            if ((_ducked.Count > 0 || _lpActive) && !Mathf.Approximately(_duckT, _duckApplied))
            {
                _duckApplied = _duckT; float k = Smooth(_duckT), gain = Mathf.Lerp(1f, DuckLevel, k);
                foreach (var kv in _ducked) if (kv.Key != null) kv.Key.volume = kv.Value * gain;
                if (_lpActive && _lp != null) { float low = Mathf.Min(PausedCutoff, _lpCutoff); _lp.cutoffFrequency = _lpCutoff * Mathf.Pow(low / _lpCutoff, k); }
                if (!_opening && _duckT <= 0f) EndDuck();
            }

            if (_drone == null || _drone.clip == null) return;
            float goal = _opening ? DroneLevel * _amb : 0f;
            if (_opening && goal > 0f && !_drone.isPlaying)
            {
                if (_droneStarted) _drone.UnPause(); else { _drone.volume = 0f; _drone.Play(); _droneStarted = true; }
            }
            _drone.volume = Mathf.MoveTowards(_drone.volume, goal, DroneLevel / (_opening ? DroneInSeconds : DroneOutSeconds) * dt);
            if (!_opening && _drone.isPlaying && _drone.volume <= 0.001f) _drone.Pause();   // paused, not stopped: it carries on where it left off
        }

        // ------------------------------------------------------------ procedural surfaces (built once, fixed seeds)
        private void MakeTextures()
        {
            _grunge = Resources.Load<Texture2D>("PauseMenu/panel_grunge"); if (_grunge == null) { _grunge = MakeGrunge(); _ownGrunge = true; }
            _paper = Resources.Load<Texture2D>("PauseMenu/dossier_paper"); if (_paper == null) { _paper = MakePaper(); _ownPaper = true; }
            _edgeShade = MakeEdgeShade(); _vignette = MakeVignette(); _grain = MakeGrain(); _scan = MakeScanlines(); _edgeFade = MakeEdgeFade();
        }

        private static Texture2D Bake(int w, int h, TextureWrapMode wrap, FilterMode filter, Color32[] px)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = wrap, filterMode = filter, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels32(px); t.Apply(false, true); return t;
        }

        /// <summary>Perlin noise that repeats every <paramref name="period"/> units in both directions.</summary>
        private static float TileNoise(float x, float y, float period, float ox, float oy) { return TileNoise(x, y, period, period, ox, oy); }

        /// <summary>Perlin noise that repeats every <paramref name="px"/> units in x and <paramref name="py"/> in y (four samples blended across the seam).</summary>
        private static float TileNoise(float x, float y, float px, float py, float ox, float oy)
        {
            float u = x / px, v = y / py; ox += 200f; oy += 200f;
            float a = Mathf.PerlinNoise(ox + x, oy + y), b = Mathf.PerlinNoise(ox + x - px, oy + y);
            float c = Mathf.PerlinNoise(ox + x - px, oy + y - py), d = Mathf.PerlinNoise(ox + x, oy + y - py);
            return Mathf.Lerp(Mathf.Lerp(a, b, u), Mathf.Lerp(d, c, u), v);
        }

        private static float Fbm(float u, float v, float freq, int octaves, float ox, float oy)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++) { sum += amp * TileNoise(u * freq, v * freq, freq, ox + i * 17.3f, oy + i * 29.1f); norm += amp; amp *= 0.5f; freq *= 2f; }
            return sum / norm;
        }

        /// <summary>Signed detail around 0.5 as an overlay pixel: below darkens, above lightens, by how far it is from the middle.</summary>
        private static Color32 Overlay(float n, Color32 dark, Color32 light, float gain)
        {
            float d = (n - 0.5f) * 2f * gain; var c = d < 0f ? dark : light; c.a = (byte)(Mathf.Clamp01(Mathf.Abs(d)) * 255f); return c;
        }

        private static int Wrap(int i, int n) { return ((i % n) + n) % n; }

        /// <summary>Coal-dust clouding, soft dark stains and a few hairline brush scratches for the steel panel.</summary>
        private static Texture2D MakeGrunge()
        {
            const int n = 256; var f = new float[n * n]; var rng = new System.Random(4107);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float u = x / (float)n, v = y / (float)n;
                    float cloud = Fbm(u, v, 3f, 4, 11.3f, 4.7f), fine = TileNoise(u * 41f, v * 41f, 41f, 63.1f, 9.2f);
                    float stain = Mathf.SmoothStep(0.58f, 0.82f, TileNoise(u * 2f, v * 2f, 2f, 31.7f, 77.3f));
                    f[y * n + x] = 0.5f + (cloud - 0.5f) * 0.9f + (fine - 0.5f) * 0.28f - stain * 0.22f;
                }
            for (int k = 0; k < 16; k++)
            {
                float x0 = (float)rng.NextDouble() * n, y0 = (float)rng.NextDouble() * n, len = 30f + (float)rng.NextDouble() * 120f, strength = 0.10f + (float)rng.NextDouble() * 0.16f;
                float ang = (k % 5 == 0 ? (28f + (float)rng.NextDouble() * 12f) * (k % 2 == 0 ? 1f : -1f) : -5f + (float)rng.NextDouble() * 10f) * Mathf.Deg2Rad;
                float dx = Mathf.Cos(ang), dy = Mathf.Sin(ang);
                for (int t = 0; t < len; t++) f[Wrap(Mathf.RoundToInt(y0 + dy * t), n) * n + Wrap(Mathf.RoundToInt(x0 + dx * t), n)] += strength * Mathf.Sin(Mathf.PI * t / len);
            }
            var px = new Color32[n * n]; var dark = new Color32(4, 5, 5, 0); var light = new Color32(150, 146, 134, 0);
            for (int i = 0; i < px.Length; i++) px[i] = Overlay(f[i], dark, light, 2.1f);
            return Bake(n, n, TextureWrapMode.Repeat, FilterMode.Bilinear, px);
        }

        /// <summary>Warm fibrous paper, sooty thumb smudges and sparse dust specks for the shift slip.</summary>
        private static Texture2D MakePaper()
        {
            const int n = 256; var f = new float[n * n]; var rng = new System.Random(2251);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float u = x / (float)n, v = y / (float)n;
                    float fibre = TileNoise(u * 9f, v * 72f, 9f, 72f, 5.1f, 40.3f) * 0.5f + TileNoise(u * 9f, v * 9f, 9f, 5.1f, 40.3f) * 0.5f;
                    f[y * n + x] = 0.5f + (fibre - 0.5f) * 0.5f + (Fbm(u, v, 2f, 3, 21.9f, 3.3f) - 0.5f) * 0.6f;
                }
            for (int k = 0; k < 5; k++)                    // smudges: soft ovals with a hint of ridges
            {
                float cx = (float)rng.NextDouble() * n, cy = (float)rng.NextDouble() * n, rx = 16f + (float)rng.NextDouble() * 14f, ry = rx * (1.2f + (float)rng.NextDouble() * 0.5f), depth = 0.16f + (float)rng.NextDouble() * 0.14f;
                int reach = Mathf.CeilToInt(ry * 2f);
                for (int oy = -reach; oy <= reach; oy++) for (int ox = -reach; ox <= reach; ox++)
                    {
                        float d2 = (ox * ox) / (rx * rx) + (oy * oy) / (ry * ry); if (d2 > 4f) continue;
                        float ridge = 0.72f + 0.28f * Mathf.Sin(Mathf.Sqrt(d2) * 26f);
                        f[Wrap(Mathf.RoundToInt(cy) + oy, n) * n + Wrap(Mathf.RoundToInt(cx) + ox, n)] -= depth * Mathf.Exp(-d2 * 1.4f) * ridge;
                    }
            }
            for (int k = 0; k < 70; k++)                   // pale fibres
            {
                float x0 = (float)rng.NextDouble() * n, y0 = (float)rng.NextDouble() * n, len = 5f + (float)rng.NextDouble() * 13f, ang = (float)rng.NextDouble() * Mathf.PI, dx = Mathf.Cos(ang), dy = Mathf.Sin(ang) * 0.5f;
                for (int t = 0; t < len; t++) f[Wrap(Mathf.RoundToInt(y0 + dy * t), n) * n + Wrap(Mathf.RoundToInt(x0 + dx * t), n)] += 0.16f * Mathf.Sin(Mathf.PI * t / len);
            }
            for (int k = 0; k < 90; k++)                   // dust specks
            {
                int x = rng.Next(n), y = rng.Next(n); float d = 0.25f + (float)rng.NextDouble() * 0.3f;
                f[y * n + x] -= d; if (k % 6 == 0) f[y * n + Wrap(x + 1, n)] -= d * 0.6f;
            }
            var px = new Color32[n * n]; var dark = new Color32(18, 16, 13, 0); var light = new Color32(188, 174, 148, 0);
            for (int i = 0; i < px.Length; i++) px[i] = Overlay(f[i], dark, light, 1.7f);
            return Bake(n, n, TextureWrapMode.Repeat, FilterMode.Bilinear, px);
        }

        /// <summary>Clear in the middle, softly darker toward the edges and corners, slightly uneven: handled card stock.</summary>
        private static Texture2D MakeEdgeShade()
        {
            const int n = 128; var px = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float u = x / (float)(n - 1), v = y / (float)(n - 1);
                    float ex = 1f - Mathf.SmoothStep(0f, 0.34f, Mathf.Min(u, 1f - u)), ey = 1f - Mathf.SmoothStep(0f, 0.34f, Mathf.Min(v, 1f - v));
                    float a = 1f - (1f - ex * ex) * (1f - ey * ey);
                    a *= 0.62f + 0.38f * Mathf.PerlinNoise(u * 5f + 3.1f, v * 5f + 8.4f);
                    px[y * n + x] = new Color32(9, 8, 7, (byte)(Mathf.Clamp01(a * 0.75f) * 255f));
                }
            return Bake(n, n, TextureWrapMode.Clamp, FilterMode.Bilinear, px);
        }

        /// <summary>Elliptical, slightly irregular vignette: the middle stays open so the cell and the desk remain readable.</summary>
        private static Texture2D MakeVignette()
        {
            const int n = 256; var px = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float u = x / (float)(n - 1), v = y / (float)(n - 1), nx = u * 2f - 1f, ny = v * 2f - 1f;
                    float d = Mathf.Sqrt(nx * nx * 0.88f + ny * ny * 1.08f) + (Mathf.PerlinNoise(u * 3f + 7.7f, v * 3f + 2.9f) - 0.5f) * 0.10f;
                    float a = Mathf.Pow(Mathf.SmoothStep(0.38f, 1.30f, d), 1.25f);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));   // mask only: tinted at draw time
                }
            return Bake(n, n, TextureWrapMode.Clamp, FilterMode.Bilinear, px);
        }

        /// <summary>Fine monochrome grain as an overlay (dark and pale flecks around nothing).</summary>
        private static Texture2D MakeGrain()
        {
            const int n = 128; var px = new Color32[n * n]; var rng = new System.Random(8831);
            var dark = new Color32(0, 0, 0, 0); var light = new Color32(205, 200, 186, 0);
            for (int i = 0; i < px.Length; i++) px[i] = Overlay((float)(rng.NextDouble() + rng.NextDouble() + rng.NextDouble()) / 3f, dark, light, 1.9f);
            return Bake(n, n, TextureWrapMode.Repeat, FilterMode.Bilinear, px);
        }

        private static Texture2D MakeScanlines()
        {
            const int n = 4; var px = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) px[y * n + x] = new Color32(255, 255, 255, (byte)(y == 0 ? 255 : 0));   // mask only
            return Bake(n, n, TextureWrapMode.Repeat, FilterMode.Point, px);
        }

        /// <summary>Horizontal fall-off, opaque on the left: the panel's cast shadow and the hover glow.</summary>
        private static Texture2D MakeEdgeFade()
        {
            const int n = 64; var px = new Color32[n];
            for (int x = 0; x < n; x++) { float k = 1f - x / (float)(n - 1); px[x] = new Color32(255, 255, 255, (byte)(k * k * 255f)); }   // mask only
            return Bake(n, 1, TextureWrapMode.Clamp, FilterMode.Bilinear, px);
        }
    }
}
