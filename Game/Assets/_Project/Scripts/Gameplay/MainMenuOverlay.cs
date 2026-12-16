using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Solid opaque matte-black (#050505) Main Menu rendered in immediate mode on game launch before gameplay starts.
    /// Holds player movement, HUD, Pause Menu, radio, and miner spawning until the player chooses NEW GAME or CONTINUE.
    /// Includes working inline SETTINGS (shared PlayerPrefs keys + Graphics Quality + Difficulty) and a 4-slide
    /// interactive TUTORIAL briefing/controls slideshow. Zero fake buttons; zero booth visibility behind the menu.
    /// </summary>
    [DefaultExecutionOrder(-580)]
    [DisallowMultipleComponent]
    public class MainMenuOverlay : MonoBehaviour
    {
        private enum MenuView { Root = 0, Settings = 1, Tutorial = 2 }
        private enum RootRow { NewGame = 0, Continue = 1, Settings = 2, Tutorial = 3, Quit = 4 }
        private enum SetRow { Master = 0, Ambience = 1, Sensitivity = 2, Hints = 3, Quality = 4, Difficulty = 5, Back = 6 }

        private sealed class Run { public string[] Ch; public float[] X; public float Width; }

        public static MainMenuOverlay Instance { get; private set; }
        /// <summary>True while the Main Menu is covering the screen and holding shift start.</summary>
        public static bool IsOpen { get; private set; }
        /// <summary>Set true before reloading the scene (RESTART SHIFT / NEW RUN) to bypass the Main Menu into Wake-Up.</summary>
        public static bool SkipMenuOnNextLoad { get; set; }

        public event Action OnNewGameRequested;
        public event Action<RunSaveData> OnContinueRequested;

        private const float SensMin = 0.25f, SensMax = 2.5f, SensStep = 0.125f, VolumeStep = 0.05f, DefaultAmbience = 0.70f;
        private const float DroneLevel = 0.42f, HoverRate = 12f, GrainFps = 14f;
        private const int TutorialSlideCount = 4;

        private static readonly Color MatteBlack = new Color(0.020f, 0.020f, 0.020f, 1f);     // #050505
        private static readonly Color CardBg = new Color(0.075f, 0.080f, 0.076f, 0.96f);       // #131413
        private static readonly Color CardSubBg = new Color(0.055f, 0.059f, 0.056f, 0.96f);    // #0E0F0E
        private static readonly Color Cream = new Color(0.867f, 0.839f, 0.773f);               // #DDD6C5
        private static readonly Color Muted = new Color(0.64f, 0.62f, 0.56f);
        private static readonly Color Dimmed = new Color(0.42f, 0.40f, 0.37f);
        private static readonly Color Amber = new Color(0.847f, 0.608f, 0.235f);               // #D89B3C
        private static readonly Color Sage = new Color(0.55f, 0.68f, 0.56f);
        private static readonly Color Rust = new Color(0.78f, 0.24f, 0.20f);
        private static readonly Color Line = new Color(0.82f, 0.80f, 0.74f);
        private static readonly Color Shade = new Color(0f, 0f, 0f);
        private static readonly GUIContent Gc = new GUIContent();

        private static readonly RootRow[] RootRows = { RootRow.NewGame, RootRow.Continue, RootRow.Settings, RootRow.Tutorial, RootRow.Quit };
        private static readonly SetRow[] SetRows = { SetRow.Master, SetRow.Ambience, SetRow.Sensitivity, SetRow.Hints, SetRow.Quality, SetRow.Difficulty, SetRow.Back };

        private MenuView _view = MenuView.Root;
        private int _sel = 0;
        private bool _selByMouse;
        private int _dragSlider = -1;
        private int _tutorialSlide = 0;
        private int _hoverTutorialBtn = -1; // 0 = prev, 1 = next, 2 = back
        private Vector2 _lastMouse;
        private float[] _rootHover;
        private float[] _setHover;

        // Cached save state
        private bool _hasSave;
        private RunSaveData _savedPreview;
        private string _continueTag = "NO ACTIVE SHIFT";

        // Settings state (shared PlayerPrefs keys with PauseMenuOverlay + RunSaveStore)
        private float _master = 1f, _amb = DefaultAmbience, _sens = 1f;
        private bool _hintsOn;
        private int _qualityIdx = 1;
        private GameDifficulty _difficulty = GameDifficulty.Standard;
        private string _masterStr = "100%", _ambStr = "70%", _sensStr = "1.00x";

        // Layout
        private float _W, _H, _s = 1f;
        private float _colW, _colX, _rowsY, _rowH, _rowGap;
        private Rect _tutPrevRect, _tutNextRect, _tutBackRect;
        private int _styledHeight = -1;

        // Visuals & audio
        private Font _font;
        private Texture2D _scan, _vignette, _grain, _edgeFade;
        private readonly System.Random _grainRng = new System.Random(7401);
        private Rect _grainUV = new Rect(0f, 0f, 1f, 1f);
        private float _grainT;

        private GUIStyle _overS, _titleS, _subS, _btnS, _tagS, _lblS, _valS, _noteS, _footS;
        private GUIStyle _slideNumS, _slideHeadS, _slideBodyS, _keyS, _actS, _navBtnS;
        private readonly Dictionary<GUIStyle, Dictionary<string, Run>> _runs = new Dictionary<GUIStyle, Dictionary<string, Run>>();

        private AudioSource _drone, _sfx;
        private AudioClip _hoverClip, _clickClip;
        private float _droneFade;
        private PlayerController _player;

        public static MainMenuOverlay EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<MainMenuOverlay>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            if (host == null) host = new GameObject("Main Menu Overlay");
            var menu = host.GetComponent<MainMenuOverlay>();
            if (menu == null) menu = host.AddComponent<MainMenuOverlay>();
            Instance = menu;
            return menu;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            _rootHover = new float[RootRows.Length];
            _setHover = new float[SetRows.Length];

            _font = Resources.Load<Font>(HudOverlay.HudFontResource);
#if UNITY_EDITOR
            if (_font == null) _font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(HudOverlay.HudFontPath);
#endif
            _player = FindFirstObjectByType<PlayerController>();

            LoadSettings();
            RefreshSaveState();
            BuildTextures();
            BuildAudio();
            Metrics();

            if (SkipMenuOnNextLoad)
            {
                SkipMenuOnNextLoad = false;
                IsOpen = false;
            }
            else
            {
                OpenMenu();
            }
        }

        private void OnDestroy()
        {
            if (_scan != null) Destroy(_scan);
            if (_vignette != null) Destroy(_vignette);
            if (_grain != null) Destroy(_grain);
            if (_edgeFade != null) Destroy(_edgeFade);
            if (Instance == this)
            {
                IsOpen = false;
                Instance = null;
            }
        }

        public void OpenMenu()
        {
            IsOpen = true;
            _view = MenuView.Root;
            _sel = 0;
            _selByMouse = false;
            _dragSlider = -1;
            _tutorialSlide = 0;
            RefreshSaveState();
            LoadSettings();

            for (int i = 0; i < _rootHover.Length; i++) _rootHover[i] = 0f;
            for (int i = 0; i < _setHover.Length; i++) _setHover[i] = 0f;

            if (_player == null) _player = FindFirstObjectByType<PlayerController>();
            if (_player != null) _player.Frozen = true;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Time.timeScale = 1f;

            if (_drone != null && _drone.clip != null && !_drone.isPlaying)
            {
                _drone.volume = 0f;
                _drone.Play();
            }
        }

        private void CloseMenu()
        {
            IsOpen = false;
            _dragSlider = -1;
            PlayerPrefs.Save();
            if (_drone != null && _drone.isPlaying)
            {
                _drone.Stop();
                _drone.volume = 0f;
            }
            _droneFade = 0f;
        }

        private void RefreshSaveState()
        {
            _hasSave = RunSaveStore.TryLoad(out _savedPreview) && _savedPreview != null;
            if (_hasSave)
            {
                string diffTag = _savedPreview.difficulty == (int)GameDifficulty.Hardcore ? "HARDCORE" : "STANDARD";
                _continueTag = "SHIFT " + _savedPreview.currentShiftNumber + "  //  " + diffTag + "  //  SEED " + _savedPreview.masterSeed;
            }
            else
            {
                _continueTag = "NO ACTIVE SHIFT";
            }
        }

        private void LoadSettings()
        {
            _master = Mathf.Clamp01(PlayerPrefs.GetFloat(PauseMenuOverlay.MasterVolumeKey, 1f));
            _amb = Mathf.Clamp01(PlayerPrefs.GetFloat(PauseMenuOverlay.AmbienceVolumeKey, DefaultAmbience));
            _sens = Mathf.Clamp(PlayerPrefs.GetFloat(PauseMenuOverlay.MouseSensitivityKey, 1f), SensMin, SensMax);
            _hintsOn = PlayerPrefs.HasKey(PauseMenuOverlay.StepHintsKey)
                ? PlayerPrefs.GetInt(PauseMenuOverlay.StepHintsKey) != 0
                : HintDirector.HintsEnabled;
            _qualityIdx = RunSaveStore.GetGraphicsQualityIndex();
            _difficulty = RunSaveStore.GetDifficulty();

            if (PlayerPrefs.HasKey(PauseMenuOverlay.MasterVolumeKey)) AudioListener.volume = _master;
            else _master = Mathf.Clamp01(AudioListener.volume);

            if (_player != null) _player.LookSensitivityScale = _sens;
            RunSaveStore.ApplyStoredSettings();
            RefreshValueText();
        }

        private void RefreshValueText()
        {
            _masterStr = Mathf.RoundToInt(_master * 100f).ToString(CultureInfo.InvariantCulture) + "%";
            _ambStr = Mathf.RoundToInt(_amb * 100f).ToString(CultureInfo.InvariantCulture) + "%";
            _sensStr = _sens.ToString("0.00", CultureInfo.InvariantCulture) + "x";
        }

        // ------------------------------------------------------------ Update & Input

        private void Update()
        {
            if (!IsOpen) return;

            // Keep cursor free and player frozen for the entire duration of the Main Menu.
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;
            if (_player != null && !_player.Frozen) _player.Frozen = true;

            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            Metrics();
            HandleInput(Keyboard.current, Mouse.current);
            Animate(dt);
            TickAudio(dt);
        }

        private static Vector2 MousePos(Mouse m)
        {
            var p = m.position.ReadValue();
            return new Vector2(p.x, Screen.height - p.y);
        }

        private void HandleInput(Keyboard kb, Mouse mouse)
        {
            if (_view == MenuView.Tutorial)
            {
                HandleTutorialInput(kb, mouse);
                return;
            }

            int n = _view == MenuView.Root ? RootRows.Length : SetRows.Length;
            int prev = _sel;
            int hit = -1;

            if (mouse != null)
            {
                var mp = MousePos(mouse);
                bool moved = (mp - _lastMouse).sqrMagnitude > 0.25f;
                _lastMouse = mp;

                if (_dragSlider >= 0)
                {
                    if (mouse.leftButton.isPressed)
                    {
                        float t = Mathf.InverseLerp(_colX, _colX + _colW, mp.x);
                        SetSlider(_dragSlider, t, true);
                    }
                    else
                    {
                        _dragSlider = -1;
                        PlayerPrefs.Save();
                    }
                    return;
                }

                for (int i = 0; i < n; i++)
                {
                    if (CurrentRowRect(i).Contains(mp))
                    {
                        hit = i;
                        break;
                    }
                }

                if (moved)
                {
                    if (hit >= 0 && IsRowSelectable(hit)) { _sel = hit; _selByMouse = true; }
                    else if (_selByMouse) _sel = -1;
                }

                if (mouse.leftButton.wasPressedThisFrame && hit >= 0 && IsRowSelectable(hit))
                {
                    _sel = hit;
                    _selByMouse = true;
                    if (_view == MenuView.Settings && IsSlider(SetRows[hit]))
                    {
                        _dragSlider = hit;
                        Sfx(_clickClip, 0.7f);
                        SetSlider(hit, Mathf.InverseLerp(_colX, _colX + _colW, mp.x), true);
                    }
                    else
                    {
                        Activate(hit);
                    }
                    return;
                }
            }

            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame && _view == MenuView.Settings)
                {
                    ReturnToRoot(RootRow.Settings);
                    return;
                }

                if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame)
                {
                    StepSelection(1, n);
                    _selByMouse = false;
                }
                if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame)
                {
                    StepSelection(-1, n);
                    _selByMouse = false;
                }

                int dir = (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame ? 1 : 0)
                        - (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame ? 1 : 0);
                if (dir != 0 && _view == MenuView.Settings && _sel >= 0)
                {
                    NudgeSetting(_sel, dir);
                }

                if (_sel >= 0 && IsRowSelectable(_sel)
                    && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame))
                {
                    Activate(_sel);
                    return;
                }
            }

            if (_sel != prev && _sel >= 0) Sfx(_hoverClip);
        }

        private void HandleTutorialInput(Keyboard kb, Mouse mouse)
        {
            int prevHover = _hoverTutorialBtn;
            _hoverTutorialBtn = -1;

            if (mouse != null)
            {
                var mp = MousePos(mouse);
                if (_tutPrevRect.Contains(mp) && _tutorialSlide > 0) _hoverTutorialBtn = 0;
                else if (_tutNextRect.Contains(mp) && _tutorialSlide < TutorialSlideCount - 1) _hoverTutorialBtn = 1;
                else if (_tutBackRect.Contains(mp)) _hoverTutorialBtn = 2;

                if (mouse.leftButton.wasPressedThisFrame && _hoverTutorialBtn >= 0)
                {
                    if (_hoverTutorialBtn == 0) { _tutorialSlide = Mathf.Max(0, _tutorialSlide - 1); Sfx(_clickClip); }
                    else if (_hoverTutorialBtn == 1) { _tutorialSlide = Mathf.Min(TutorialSlideCount - 1, _tutorialSlide + 1); Sfx(_clickClip); }
                    else ReturnToRoot(RootRow.Tutorial);
                    return;
                }
            }

            if (_hoverTutorialBtn != prevHover && _hoverTutorialBtn >= 0) Sfx(_hoverClip);

            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame)
                {
                    ReturnToRoot(RootRow.Tutorial);
                    return;
                }
                if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame)
                {
                    if (_tutorialSlide > 0) { _tutorialSlide--; Sfx(_clickClip); }
                }
                if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                {
                    if (_tutorialSlide < TutorialSlideCount - 1) { _tutorialSlide++; Sfx(_clickClip); }
                    else if (kb.enterKey.wasPressedThisFrame) ReturnToRoot(RootRow.Tutorial);
                }
                if (kb.enterKey.wasPressedThisFrame)
                {
                    if (_tutorialSlide < TutorialSlideCount - 1) { _tutorialSlide++; Sfx(_clickClip); }
                    else ReturnToRoot(RootRow.Tutorial);
                }
            }
        }

        private bool IsRowSelectable(int index)
        {
            if (_view == MenuView.Root && index == (int)RootRow.Continue) return _hasSave;
            return true;
        }

        private void StepSelection(int delta, int count)
        {
            if (count <= 0) return;
            int cur = _sel < 0 ? (delta > 0 ? -1 : 0) : _sel;
            for (int step = 0; step < count; step++)
            {
                cur = (cur + delta + count) % count;
                if (IsRowSelectable(cur))
                {
                    _sel = cur;
                    return;
                }
            }
        }

        private void ReturnToRoot(RootRow highlight)
        {
            _view = MenuView.Root;
            _dragSlider = -1;
            _sel = (int)highlight;
            _selByMouse = false;
            PlayerPrefs.Save();
            Sfx(_clickClip);
        }

        private static bool IsSlider(SetRow r) => r == SetRow.Master || r == SetRow.Ambience || r == SetRow.Sensitivity;

        private void Activate(int i)
        {
            if (_view == MenuView.Settings)
            {
                var row = SetRows[i];
                switch (row)
                {
                    case SetRow.Hints: ToggleHints(); break;
                    case SetRow.Quality: CycleQuality(1); break;
                    case SetRow.Difficulty: ToggleDifficulty(); break;
                    case SetRow.Back: ReturnToRoot(RootRow.Settings); break;
                }
                return;
            }

            switch (RootRows[i])
            {
                case RootRow.NewGame:
                    Sfx(_clickClip);
                    RunSaveStore.Clear();
                    CloseMenu();
                    OnNewGameRequested?.Invoke();
                    break;
                case RootRow.Continue:
                    if (!_hasSave || _savedPreview == null) return;
                    Sfx(_clickClip);
                    var data = _savedPreview;
                    CloseMenu();
                    OnContinueRequested?.Invoke(data);
                    break;
                case RootRow.Settings:
                    Sfx(_clickClip);
                    LoadSettings();
                    _view = MenuView.Settings;
                    _sel = 0;
                    _selByMouse = false;
                    break;
                case RootRow.Tutorial:
                    Sfx(_clickClip);
                    _view = MenuView.Tutorial;
                    _tutorialSlide = 0;
                    _hoverTutorialBtn = -1;
                    break;
                case RootRow.Quit:
                    Sfx(_clickClip);
                    CloseMenu();
#if UNITY_EDITOR
                    UnityEditor.EditorApplication.isPlaying = false;
#else
                    Application.Quit();
#endif
                    break;
            }
        }

        private void NudgeSetting(int i, int dir)
        {
            switch (SetRows[i])
            {
                case SetRow.Master: SetSlider(i, _master + dir * VolumeStep, false); Sfx(_hoverClip); break;
                case SetRow.Ambience: SetSlider(i, _amb + dir * VolumeStep, false); Sfx(_hoverClip); break;
                case SetRow.Sensitivity: SetSlider(i, Mathf.InverseLerp(SensMin, SensMax, _sens + dir * SensStep), false); Sfx(_hoverClip); break;
                case SetRow.Hints: ToggleHints(); break;
                case SetRow.Quality: CycleQuality(dir); break;
                case SetRow.Difficulty: ToggleDifficulty(); break;
            }
        }

        private void SetSlider(int i, float v01, bool fromMouse)
        {
            v01 = Mathf.Clamp01(v01);
            switch (SetRows[i])
            {
                case SetRow.Master:
                    _master = Mathf.Round(v01 * 100f) / 100f;
                    AudioListener.volume = _master;
                    PlayerPrefs.SetFloat(PauseMenuOverlay.MasterVolumeKey, _master);
                    break;
                case SetRow.Ambience:
                    _amb = Mathf.Round(v01 * 100f) / 100f;
                    PlayerPrefs.SetFloat(PauseMenuOverlay.AmbienceVolumeKey, _amb);
                    break;
                case SetRow.Sensitivity:
                    float step = fromMouse ? 0.05f : SensStep;
                    _sens = Mathf.Clamp(Mathf.Round(Mathf.Lerp(SensMin, SensMax, v01) / step) * step, SensMin, SensMax);
                    if (_player != null) _player.LookSensitivityScale = _sens;
                    PlayerPrefs.SetFloat(PauseMenuOverlay.MouseSensitivityKey, _sens);
                    break;
            }
            RefreshValueText();
        }

        private void ToggleHints()
        {
            _hintsOn = !_hintsOn;
            HintDirector.SetHintsEnabled(_hintsOn);
            var hud = FindFirstObjectByType<HudOverlay>();
            if (hud != null) hud.SetHintsVisible(_hintsOn);
            PlayerPrefs.SetInt(PauseMenuOverlay.StepHintsKey, _hintsOn ? 1 : 0);
            PlayerPrefs.Save();
            Sfx(_clickClip);
        }

        private void CycleQuality(int dir)
        {
            _qualityIdx = (_qualityIdx + dir + 3) % 3;
            RunSaveStore.SetGraphicsQualityIndex(_qualityIdx);
            Sfx(_clickClip);
        }

        private void ToggleDifficulty()
        {
            _difficulty = _difficulty == GameDifficulty.Standard ? GameDifficulty.Hardcore : GameDifficulty.Standard;
            RunSaveStore.SetDifficulty(_difficulty);
            Sfx(_clickClip);
        }

        private void Animate(float dt)
        {
            float k = Mathf.Min(1f, HoverRate * dt);
            for (int i = 0; i < _rootHover.Length; i++)
            {
                float goal = _view == MenuView.Root && i == _sel && IsRowSelectable(i) ? 1f : 0f;
                _rootHover[i] += (goal - _rootHover[i]) * k;
            }
            for (int i = 0; i < _setHover.Length; i++)
            {
                float goal = _view == MenuView.Settings && (i == _sel || i == _dragSlider) ? 1f : 0f;
                _setHover[i] += (goal - _setHover[i]) * k;
            }

            _grainT += dt;
            if (_grainT >= 1f / GrainFps)
            {
                _grainT = 0f;
                _grainUV.x = (float)_grainRng.NextDouble();
                _grainUV.y = (float)_grainRng.NextDouble();
            }
        }

        private void TickAudio(float dt)
        {
            if (_drone == null || _drone.clip == null) return;
            _droneFade = Mathf.MoveTowards(_droneFade, 1f, dt / 0.8f);
            _drone.volume = _droneFade * DroneLevel * _amb;
        }

        // ------------------------------------------------------------ Layout & Metrics

        private void Metrics()
        {
            _W = Screen.width;
            _H = Screen.height;
            _s = Mathf.Clamp(_H / 1080f, 0.72f, 1.40f);
            _colW = Mathf.Round(Mathf.Clamp(_W * 0.34f, 360f * _s, 520f * _s));
            _colX = Mathf.Round((_W - _colW) * 0.5f);
            _rowH = 52f * _s;
            _rowGap = 8f * _s;
            _rowsY = Mathf.Round(_H * 0.365f);
        }

        private Rect CurrentRowRect(int i) => _view == MenuView.Root ? RootRect(i) : SetRect(i);

        private Rect RootRect(int i)
        {
            float y = _rowsY + i * (_rowH + _rowGap);
            if (RootRows[i] == RootRow.Quit) y += 14f * _s;
            return new Rect(_colX, y, _colW, _rowH);
        }

        private float SetHeight(SetRow r) => IsSlider(r) ? 58f * _s : (r == SetRow.Difficulty ? 60f * _s : 48f * _s);

        private Rect SetRect(int i)
        {
            float y = _rowsY - 24f * _s;
            for (int k = 0; k < i; k++) y += SetHeight(SetRows[k]) + 6f * _s;
            if (SetRows[i] == SetRow.Back) y += 14f * _s;
            return new Rect(_colX, y, _colW, SetHeight(SetRows[i]));
        }

        // ------------------------------------------------------------ Styles & Drawing Helpers

        private GUIStyle MkStyle(float pt, FontStyle fs, TextAnchor align, bool wrap)
        {
            var st = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(9, Mathf.RoundToInt(pt * _s)),
                fontStyle = fs,
                alignment = align,
                wordWrap = wrap,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                clipping = TextClipping.Overflow
            };
            if (_font != null) st.font = _font;
            return st;
        }

        private void EnsureStyles()
        {
            if (_titleS != null && _styledHeight == Screen.height) return;
            _styledHeight = Screen.height;
            _runs.Clear();
            _overS = MkStyle(11f, FontStyle.Bold, TextAnchor.UpperCenter, false);
            _titleS = MkStyle(54f, FontStyle.Bold, TextAnchor.UpperCenter, false);
            _subS = MkStyle(11.5f, FontStyle.Bold, TextAnchor.UpperCenter, false);
            _btnS = MkStyle(19f, FontStyle.Normal, TextAnchor.MiddleLeft, false);
            _tagS = MkStyle(10f, FontStyle.Bold, TextAnchor.MiddleRight, false);
            _lblS = MkStyle(11.5f, FontStyle.Bold, TextAnchor.UpperLeft, false);
            _valS = MkStyle(11.5f, FontStyle.Normal, TextAnchor.UpperRight, false);
            _noteS = MkStyle(10.5f, FontStyle.Normal, TextAnchor.UpperLeft, true);
            _footS = MkStyle(10.5f, FontStyle.Normal, TextAnchor.UpperCenter, false);

            _slideNumS = MkStyle(11f, FontStyle.Bold, TextAnchor.UpperLeft, false);
            _slideHeadS = MkStyle(21f, FontStyle.Bold, TextAnchor.UpperLeft, false);
            _slideBodyS = MkStyle(14.5f, FontStyle.Normal, TextAnchor.UpperLeft, true);
            _keyS = MkStyle(12.5f, FontStyle.Bold, TextAnchor.MiddleLeft, false);
            _actS = MkStyle(12.5f, FontStyle.Normal, TextAnchor.MiddleLeft, false);
            _navBtnS = MkStyle(12.5f, FontStyle.Bold, TextAnchor.MiddleCenter, false);
        }

        private static GUIContent C(string s) { Gc.text = s; return Gc; }

        private static void Fill(float x, float y, float w, float h, Color c, float a = 1f)
        {
            float alpha = c.a * a;
            if (alpha < 0.002f) return;
            GUI.color = new Color(c.r, c.g, c.b, alpha);
            GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
        }

        private static void Hair(float x, float y, float w, float h, Color c, float a)
        {
            Fill(Mathf.Round(x), Mathf.Round(y), Mathf.Max(1f, Mathf.Round(w)), Mathf.Max(1f, Mathf.Round(h)), c, a);
        }

        private static void DrawText(Rect r, string s, GUIStyle st, Color c, float a = 1f)
        {
            if (string.IsNullOrEmpty(s)) return;
            var col = new Color(c.r, c.g, c.b, c.a * a);
            if (col.a < 0.004f) return;
            var content = C(s);
            var old = st.normal.textColor;
            GUI.color = Color.white;
            st.normal.textColor = new Color(0f, 0f, 0f, col.a * 0.72f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), content, st);
            st.normal.textColor = col;
            GUI.Label(r, content, st);
            st.normal.textColor = old;
        }

        private Run GetRun(string s, GUIStyle st, float em)
        {
            if (!_runs.TryGetValue(st, out var map)) { map = new Dictionary<string, Run>(); _runs[st] = map; }
            if (map.TryGetValue(s, out var run)) return run;
            float track = st.fontSize * em, x = 0f;
            float space = Mathf.Max(st.fontSize * 0.28f, st.CalcSize(C("n n")).x - st.CalcSize(C("nn")).x);
            run = new Run { Ch = new string[s.Length], X = new float[s.Length] };
            for (int i = 0; i < s.Length; i++)
            {
                run.X[i] = x;
                if (s[i] == ' ') { x += space + track; continue; }
                run.Ch[i] = s[i].ToString();
                x += st.CalcSize(C(run.Ch[i])).x + track;
            }
            run.Width = Mathf.Max(0f, x - track);
            map[s] = run;
            return run;
        }

        private float Tracked(float x, float y, string s, GUIStyle st, float em, Color c, float a, bool center = false, bool right = false)
        {
            var run = GetRun(s, st, em);
            var col = new Color(c.r, c.g, c.b, c.a * a);
            if (col.a < 0.004f) return run.Width;
            if (center) x -= run.Width * 0.5f;
            else if (right) x -= run.Width;
            x = Mathf.Round(x);
            y = Mathf.Round(y);
            float w = st.fontSize * 2f;
            float h = st.lineHeight + 4f;
            var old = st.normal.textColor;
            var oldAlign = st.alignment;
            st.alignment = TextAnchor.UpperLeft;
            GUI.color = Color.white;
            st.normal.textColor = new Color(0f, 0f, 0f, col.a * 0.72f);
            for (int i = 0; i < run.Ch.Length; i++)
                if (run.Ch[i] != null) GUI.Label(new Rect(x + run.X[i] + 1f, y + 1f, w, h), C(run.Ch[i]), st);
            st.normal.textColor = col;
            for (int i = 0; i < run.Ch.Length; i++)
                if (run.Ch[i] != null) GUI.Label(new Rect(x + run.X[i], y, w, h), C(run.Ch[i]), st);
            st.normal.textColor = old;
            st.alignment = oldAlign;
            return run.Width;
        }

        // ------------------------------------------------------------ OnGUI Render

        private void OnGUI()
        {
            if (!IsOpen || Event.current.type != EventType.Repaint) return;
            GUI.depth = -200;
            GUI.matrix = Matrix4x4.identity;
            Metrics();
            EnsureStyles();

            // 1. Solid opaque dramatic matte black backdrop (#050505) — zero booth transparency behind the menu.
            Fill(0f, 0f, _W, _H, MatteBlack, 1f);

            // Ultra-subtle CRT scanlines + radial edge vignette + faint monochrome film grain
            if (_scan != null)
            {
                float tile = 4f * Mathf.Max(1f, Mathf.Round(_s));
                GUI.color = new Color(0f, 0f, 0f, 0.24f);
                GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, _W, _H), _scan, new Rect(0f, 0f, _W / tile, _H / tile));
            }
            if (_vignette != null)
            {
                GUI.color = new Color(0.01f, 0.01f, 0.01f, 0.72f);
                GUI.DrawTexture(new Rect(0f, 0f, _W, _H), _vignette);
            }

            // 2. Top / Upper-center Title Header
            float cx = _W * 0.5f;
            float headerY = Mathf.Round(_H * (_view == MenuView.Tutorial ? 0.075f : 0.135f));

            Tracked(cx, headerY, "NULL SECTOR STUDIOS  //  CHECKPOINT 07", _overS, 0.20f, Muted, 0.68f, center: true);
            Tracked(cx, headerY + 24f * _s, "WARD 0", _titleS, 0.24f, Cream, 0.96f, center: true);

            float ruleW = Mathf.Min(_colW, 420f * _s);
            float ruleY = headerY + 96f * _s;
            Hair(cx - ruleW * 0.5f, ruleY, ruleW, 1f, Line, 0.16f);
            Hair(cx - 38f * _s, ruleY, 76f * _s, 1.5f, Amber, 0.82f);

            string subState = _view == MenuView.Root
                ? "QUARANTINE TRIAGE PROTOCOL"
                : (_view == MenuView.Settings ? "SYSTEM CONFIGURATION" : "OPERATOR BRIEFING  //  SLIDE " + (_tutorialSlide + 1) + " OF " + TutorialSlideCount);
            Tracked(cx, ruleY + 12f * _s, subState, _subS, 0.18f, Amber, 0.78f, center: true);

            // 3. Active View
            if (_view == MenuView.Root) DrawRootMenu();
            else if (_view == MenuView.Settings) DrawSettingsMenu();
            else DrawTutorialSlides(ruleY + 46f * _s);

            // 4. Footer hint
            float fy = _H - 38f * _s;
            string foot = _view == MenuView.Root
                ? "W / S  SELECT     ENTER  CONFIRM"
                : (_view == MenuView.Settings ? "A / D  ADJUST     ESC  BACK" : "LEFT / RIGHT  SLIDES     ESC  BACK");
            Tracked(cx, fy, foot, _footS, 0.14f, Muted, 0.44f, center: true);

            if (_grain != null)
            {
                float cell = 128f * Mathf.Max(1f, Mathf.Round(1.5f * _s));
                GUI.color = new Color(1f, 1f, 1f, 0.032f);
                GUI.DrawTextureWithTexCoords(new Rect(0f, 0f, _W, _H), _grain, new Rect(_grainUV.x, _grainUV.y, _W / cell, _H / cell));
            }

            GUI.color = Color.white;
        }

        private void DrawRootMenu()
        {
            float s = _s;
            for (int i = 0; i < RootRows.Length; i++)
            {
                var row = RootRows[i];
                var r = RootRect(i);
                float h = _rootHover[i];
                bool disabled = row == RootRow.Continue && !_hasSave;

                if (row == RootRow.Quit)
                    Hair(r.x, r.y - 8f * s, 32f * s, 1f, Line, 0.18f);

                string label;
                string tag = null;
                Color accent = Amber;
                Color hot = Cream;

                switch (row)
                {
                    case RootRow.NewGame: label = "NEW GAME"; break;
                    case RootRow.Continue: label = "CONTINUE"; tag = _continueTag; break;
                    case RootRow.Settings: label = "SETTINGS"; break;
                    case RootRow.Tutorial: label = "TUTORIAL"; break;
                    default: label = "QUIT"; accent = Rust; hot = Rust; break;
                }

                if (!disabled && h > 0.005f)
                {
                    if (_edgeFade != null)
                    {
                        GUI.color = new Color(Line.r, Line.g, Line.b, 0.055f * h);
                        GUI.DrawTexture(new Rect(r.x - 10f * s, r.y, r.width + 10f * s, r.height), _edgeFade);
                    }
                    float bh = r.height * 0.56f * h;
                    Fill(r.x - 10f * s, r.y + (r.height - bh) * 0.5f, 2.5f * s, bh, accent, 0.95f);
                }

                Color labelCol = disabled ? Dimmed : Color.Lerp(Cream, hot, h);
                float labelAlpha = disabled ? 0.42f : Mathf.Lerp(0.80f, 1f, h);
                Tracked(r.x + 10f * s * h, r.y + (r.height - _btnS.lineHeight) * 0.5f, label, _btnS, 0.14f, labelCol, labelAlpha);

                if (!string.IsNullOrEmpty(tag))
                {
                    Color tagCol = disabled ? Dimmed : Color.Lerp(Muted, Amber, h);
                    float tagAlpha = disabled ? 0.50f : Mathf.Lerp(0.62f, 0.92f, h);
                    DrawText(new Rect(r.x, r.y, r.width - 4f * s, r.height), tag, _tagS, tagCol, tagAlpha);
                }
            }
        }

        private void DrawSettingsMenu()
        {
            float s = _s;
            for (int i = 0; i < SetRows.Length; i++)
            {
                var row = SetRows[i];
                var r = SetRect(i);
                float h = _setHover[i];

                if (row == SetRow.Back)
                {
                    Hair(r.x, r.y - 8f * s, 32f * s, 1f, Line, 0.18f);
                    DrawActionRow(r, "BACK", h, Amber, Cream);
                    continue;
                }

                if (h > 0.005f)
                {
                    if (_edgeFade != null)
                    {
                        GUI.color = new Color(Line.r, Line.g, Line.b, 0.05f * h);
                        GUI.DrawTexture(new Rect(r.x - 10f * s, r.y, r.width + 10f * s, r.height), _edgeFade);
                    }
                    float bh = r.height * 0.52f * h;
                    Fill(r.x - 10f * s, r.y + (r.height - bh) * 0.5f, 2.5f * s, bh, Amber, 0.95f);
                }

                switch (row)
                {
                    case SetRow.Master:
                        DrawSliderRow(r, "MASTER VOLUME", _masterStr, _master, h);
                        break;
                    case SetRow.Ambience:
                        DrawSliderRow(r, "MENU & PAUSE AMBIENCE", _ambStr, _amb, h);
                        break;
                    case SetRow.Sensitivity:
                        DrawSliderRow(r, "MOUSE SENSITIVITY", _sensStr, Mathf.InverseLerp(SensMin, SensMax, _sens), h);
                        break;
                    case SetRow.Hints:
                        DrawToggleRow(r, "STEP HINTS", _hintsOn ? "ON" : "OFF", _hintsOn ? Amber : Muted, h);
                        break;
                    case SetRow.Quality:
                        DrawToggleRow(r, "GRAPHICS QUALITY", "< " + RunSaveStore.GraphicsQualityLabel(_qualityIdx) + " >", Amber, h);
                        break;
                    case SetRow.Difficulty:
                        {
                            bool hc = _difficulty == GameDifficulty.Hardcore;
                            Color valCol = hc ? Rust : Amber;
                            float ty = r.y + 8f * s;
                            Tracked(r.x, ty, "DIFFICULTY", _lblS, 0.14f, Color.Lerp(Muted, Cream, h), Mathf.Lerp(0.68f, 0.96f, h));
                            Tracked(r.x + r.width, ty, "< " + RunSaveStore.DifficultyLabel(_difficulty) + " >", _lblS, 0.14f, valCol, 0.95f, right: true);
                            string desc = hc
                                ? "QUOTAS 2 / 2 / 1   //   GAS 3.0/s   //   WRONGFUL BURN -28"
                                : "QUOTAS 3 / 3 / 2   //   GAS 2.2/s   //   WRONGFUL BURN -22";
                            DrawText(new Rect(r.x, ty + 22f * s, r.width, 20f * s), desc, _noteS, Muted, Mathf.Lerp(0.56f, 0.85f, h));
                            break;
                        }
                }
            }
        }

        private void DrawActionRow(Rect r, string label, float h, Color accent, Color hot)
        {
            float s = _s;
            if (h > 0.005f)
            {
                if (_edgeFade != null)
                {
                    GUI.color = new Color(Line.r, Line.g, Line.b, 0.055f * h);
                    GUI.DrawTexture(new Rect(r.x - 10f * s, r.y, r.width + 10f * s, r.height), _edgeFade);
                }
                float bh = r.height * 0.56f * h;
                Fill(r.x - 10f * s, r.y + (r.height - bh) * 0.5f, 2.5f * s, bh, accent, 0.95f);
            }
            Tracked(r.x + 10f * s * h, r.y + (r.height - _btnS.lineHeight) * 0.5f, label, _btnS, 0.14f, Color.Lerp(Cream, hot, h), Mathf.Lerp(0.80f, 1f, h));
        }

        private void DrawSliderRow(Rect r, string label, string val, float v01, float h)
        {
            float s = _s;
            Tracked(r.x, r.y + 8f * s, label, _lblS, 0.14f, Color.Lerp(Muted, Cream, h), Mathf.Lerp(0.68f, 0.96f, h));
            DrawText(new Rect(r.x, r.y + 8f * s, r.width, _valS.lineHeight + 2f), val, _valS, Muted, Mathf.Lerp(0.62f, 0.92f, h));

            float th = Mathf.Max(3f, Mathf.Round(3.5f * s));
            float ty = Mathf.Round(r.y + 36f * s);
            float hw = Mathf.Round(6f * s);
            float hh = Mathf.Round(12f * s);
            Fill(r.x, ty, r.width, th, Line, 0.18f);
            Fill(r.x, ty, r.width * v01, th, Amber, Mathf.Lerp(0.72f, 0.96f, h));
            Fill(Mathf.Round(r.x + r.width * v01 - hw * 0.5f), ty + th * 0.5f - hh * 0.5f, hw, hh, Cream, Mathf.Lerp(0.80f, 1f, h));
        }

        private void DrawToggleRow(Rect r, string label, string val, Color valCol, float h)
        {
            float ty = r.y + (r.height - _lblS.lineHeight) * 0.5f;
            Tracked(r.x, ty, label, _lblS, 0.14f, Color.Lerp(Muted, Cream, h), Mathf.Lerp(0.68f, 0.96f, h));
            Tracked(r.x + r.width, ty, val, _lblS, 0.14f, valCol, 0.95f, right: true);
        }

        // ------------------------------------------------------------ 4-Slide Interactive Tutorial

        private void DrawTutorialSlides(float topY)
        {
            float s = _s;
            float cardW = Mathf.Round(Mathf.Min(_W - 96f * s, 760f * s));
            float cardH = Mathf.Round(Mathf.Min(_H - topY - 120f * s, 450f * s));
            float cx = Mathf.Round((_W - cardW) * 0.5f);
            var card = new Rect(cx, topY, cardW, cardH);

            // Matte dark analog briefing card
            Fill(card.x, card.y, card.width, card.height, CardBg, 1f);
            Hair(card.x, card.y, card.width, 1f, Line, 0.18f);
            Hair(card.x, card.yMax - 1f, card.width, 1f, Line, 0.16f);
            Hair(card.x, card.y, 1f, card.height, Line, 0.16f);
            Hair(card.xMax - 1f, card.y, 1f, card.height, Line, 0.16f);
            // Amber corner ticks
            float tk = Mathf.Round(10f * s);
            Hair(card.x, card.y, tk, 2f, Amber, 0.85f);
            Hair(card.x, card.y, 2f, tk, Amber, 0.85f);
            Hair(card.xMax - tk, card.y, tk, 2f, Amber, 0.85f);
            Hair(card.xMax - 2f, card.y, 2f, tk, Amber, 0.85f);

            float padX = 34f * s;
            float padY = 26f * s;
            float ix = card.x + padX;
            float iw = card.width - padX * 2f;
            float cy = card.y + padY;

            // Slide indicator pips top-right
            float pipW = 22f * s;
            float pipGap = 6f * s;
            float pipX = card.xMax - padX - (TutorialSlideCount * pipW + (TutorialSlideCount - 1) * pipGap);
            for (int p = 0; p < TutorialSlideCount; p++)
            {
                bool active = p == _tutorialSlide;
                Fill(pipX + p * (pipW + pipGap), cy + 4f * s, pipW, active ? 3f * s : 2f * s, active ? Amber : Line, active ? 0.95f : 0.22f);
            }

            string slideTag;
            string slideTitle;
            switch (_tutorialSlide)
            {
                case 0: slideTag = "BRIEFING 01 / 04"; slideTitle = "YOUR SHIFT (3-3-4 LOOP)"; break;
                case 1: slideTag = "BRIEFING 02 / 04"; slideTitle = "INSTRUMENTS & QUOTA"; break;
                case 2: slideTag = "BRIEFING 03 / 04"; slideTitle = "SANITY & DEDUCTION"; break;
                default: slideTag = "BRIEFING 04 / 04"; slideTitle = "CONTROLS REFERENCE"; break;
            }

            DrawText(new Rect(ix, cy, iw * 0.65f, 18f * s), slideTag, _slideNumS, Amber, 0.88f);
            cy += 22f * s;
            DrawText(new Rect(ix, cy, iw, 30f * s), slideTitle, _slideHeadS, Cream, 0.96f);
            cy += 38f * s;
            Hair(ix, cy, iw, 1f, Line, 0.16f);
            Hair(ix, cy, 48f * s, 1.5f, Amber, 0.80f);
            cy += 18f * s;

            if (_tutorialSlide == 0)
            {
                cy = DrawBriefingBullet(ix, cy, iw, "CELL A TRIAGE",
                    "Inspect arriving miners behind the reinforced observation glass or step directly into Cell A. Every run schedules 10 unique workers across 3 shifts (3, 3, then 4 miners).");
                cy = DrawBriefingBullet(ix, cy, iw, "ISSUE VERDICT",
                    "Use the green CLEAR switch to certify healthy workers, or pull the red INCINERATE lever to terminate confirmed infection. Clearing an infected miner ends your shift immediately.");
                DrawBriefingBullet(ix, cy, iw, "FACILITY BREAKDOWNS",
                    "Between Shifts 1->2 and 2->3, ride the elevator into the mine, repair 3 failing systems before reactor failure, evade patrols, and return upstairs.");
            }
            else if (_tutorialSlide == 1)
            {
                cy = DrawBriefingBullet(ix, cy, iw, "DESK & HANDHELD INSTRUMENTS",
                    "Desk switches power X-RAY and ECG readouts. Pick up handheld tools from the side table with [E], operate with [LMB], and return them with [Q]: Thermal Scanner, UV Light, and Blood Extractor.");
                cy = DrawBriefingBullet(ix, cy, iw, "DIRECT ACCESS TOOLS",
                    "Shine the UV Light directly onto skin and uniform surfaces to reveal hidden bioluminescent anomalies. Blood draws require stepping inside Cell A at close range.");
                DrawBriefingBullet(ix, cy, iw, "DIAGNOSTIC QUOTA",
                    "Scan charges per miner are strictly rationed (Standard: 3 / 3 / 2, Hardcore: 2 / 2 / 1). Re-checking an already unlocked instrument on the same miner is always free.");
            }
            else if (_tutorialSlide == 2)
            {
                cy = DrawBriefingBullet(ix, cy, iw, "OCCUPATIONAL FALSE POSITIVES",
                    "Silicosis dust, coolant splashes, frostbite, and CO exposure mimic single-channel anomalies. Never incinerate on one positive sign alone—cross-check combinations.");
                cy = DrawBriefingBullet(ix, cy, iw, "DOSSIER, DISPATCH & MINE NOTES",
                    "Inspect the miner's Personnel Dossier on the scanner desk [E]. Dispatch broadcasts auto-log confirmed syndrome rules to [ESC > NOTES]. Use your torch [F] to recover mine notes underground.");
                DrawBriefingBullet(ix, cy, iw, "PERMANENT SANITY DRAIN",
                    "Toxic gas drains temporary Sanity underground, which recovers upstairs. Incinerating a healthy worker inflicts permanent Sanity loss (-22 Standard / -28 Hardcore) across the entire run.");
            }
            else
            {
                DrawControlsReferenceTable(ix, cy, iw, card.yMax - cy - 22f * s);
            }

            // Navigation Bar below the card
            float navY = card.yMax + 18f * s;
            float btnH = 40f * s;
            float btnW = 148f * s;
            _tutPrevRect = new Rect(card.x, navY, btnW, btnH);
            _tutBackRect = new Rect(card.x + (card.width - btnW) * 0.5f, navY, btnW, btnH);
            _tutNextRect = new Rect(card.xMax - btnW, navY, btnW, btnH);

            DrawNavButton(_tutPrevRect, "<  PREV", _hoverTutorialBtn == 0, _tutorialSlide == 0, Amber);
            DrawNavButton(_tutBackRect, "BACK", _hoverTutorialBtn == 2, false, Cream);
            DrawNavButton(_tutNextRect, "NEXT  >", _hoverTutorialBtn == 1, _tutorialSlide >= TutorialSlideCount - 1, Amber);
        }

        private float DrawBriefingBullet(float x, float y, float w, string heading, string body)
        {
            float s = _s;
            Fill(x, y + 4f * s, 3f * s, 13f * s, Amber, 0.88f);
            DrawText(new Rect(x + 12f * s, y, w - 12f * s, 20f * s), heading, _lblS, Amber, 0.94f);
            y += 21f * s;
            Gc.text = body;
            float bh = _slideBodyS.CalcHeight(Gc, w - 12f * s);
            DrawText(new Rect(x + 12f * s, y, w - 12f * s, bh + 4f), body, _slideBodyS, Cream, 0.88f);
            return y + bh + 18f * s;
        }

        private void DrawControlsReferenceTable(float x, float y, float w, float availH)
        {
            float s = _s;
            string[,] leftCol =
            {
                { "WASD",  "Move through booth & mine" },
                { "SHIFT", "Sprint (consumes stamina, loud)" },
                { "CTRL",  "Crouch / quiet movement & hide" },
                { "E",     "Interact / pick up tool / read dossier" },
                { "LMB",   "Operate held Thermal / UV / Blood tool" }
            };
            string[,] rightCol =
            {
                { "Q",     "Return held tool to side table" },
                { "F",     "Toggle handheld torch (battery)" },
                { "H",     "Toggle on-screen step hints" },
                { "ESC",   "Pause menu / Shift Log & Notes" },
                { "TAB",   "Switch Pause tabs (Log / Notes / Dossier)" }
            };

            float colGap = 24f * s;
            float colW = (w - colGap) * 0.5f;
            float rowH = Mathf.Min(48f * s, (availH - 12f * s) / 5f);
            float keyW = 74f * s;

            for (int r = 0; r < 5; r++)
            {
                float ry = y + r * rowH;
                DrawKeybindCell(x, ry, colW, rowH - 6f * s, keyW, leftCol[r, 0], leftCol[r, 1]);
                DrawKeybindCell(x + colW + colGap, ry, colW, rowH - 6f * s, keyW, rightCol[r, 0], rightCol[r, 1]);
            }
        }

        private void DrawKeybindCell(float x, float y, float w, float h, float keyW, string key, string action)
        {
            float s = _s;
            Fill(x, y, w, h, CardSubBg, 0.92f);
            Hair(x, y + h - 1f, w, 1f, Line, 0.12f);
            Fill(x, y, 2f, h, Amber, 0.65f);
            DrawText(new Rect(x + 10f * s, y, keyW, h), key, _keyS, Amber, 0.96f);
            DrawText(new Rect(x + keyW + 8f * s, y, w - keyW - 14f * s, h), action, _actS, Cream, 0.86f);
        }

        private void DrawNavButton(Rect r, string label, bool hovered, bool disabled, Color accent)
        {
            Fill(r.x, r.y, r.width, r.height, CardBg, disabled ? 0.45f : (hovered ? 0.98f : 0.78f));
            Color border = disabled ? Dimmed : (hovered ? accent : Line);
            float ba = disabled ? 0.14f : (hovered ? 0.88f : 0.22f);
            Hair(r.x, r.y, r.width, 1f, border, ba);
            Hair(r.x, r.yMax - 1f, r.width, 1f, border, ba);
            Hair(r.x, r.y, hovered && !disabled ? 3f : 1f, r.height, border, ba);
            Hair(r.xMax - 1f, r.y, 1f, r.height, border, ba);

            Color txt = disabled ? Dimmed : (hovered ? accent : Cream);
            DrawText(r, label, _navBtnS, txt, disabled ? 0.36f : (hovered ? 1f : 0.84f));
        }

        // ------------------------------------------------------------ Audio & Procedural Textures

        private void BuildAudio()
        {
            _hoverClip = Resources.Load<AudioClip>("PauseMenu/ui_hover");
            _clickClip = Resources.Load<AudioClip>("PauseMenu/ui_click");

            _drone = gameObject.AddComponent<AudioSource>();
            _drone.clip = Resources.Load<AudioClip>("PauseMenu/pause_drone");
            _drone.loop = true;
            _drone.playOnAwake = false;
            _drone.spatialBlend = 0f;
            _drone.ignoreListenerPause = true;
            _drone.volume = 0f;

            _sfx = gameObject.AddComponent<AudioSource>();
            _sfx.playOnAwake = false;
            _sfx.spatialBlend = 0f;
            _sfx.ignoreListenerPause = true;
        }

        private void Sfx(AudioClip clip, float gain = 1f)
        {
            if (_sfx == null) return;
            if (clip != null) _sfx.PlayOneShot(clip, gain);
            else ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.08f * gain);
        }

        private void BuildTextures()
        {
            // 4x4 subtle horizontal CRT scanlines
            {
                const int n = 4;
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(y == 0 ? 255 : 0));
                _scan = Bake(n, n, TextureWrapMode.Repeat, FilterMode.Point, px);
            }
            // 256x256 soft radial vignette
            {
                const int n = 256;
                var px = new Color32[n * n];
                for (int y = 0; y < n; y++)
                {
                    float ny = (y / (float)(n - 1)) * 2f - 1f;
                    for (int x = 0; x < n; x++)
                    {
                        float nx = (x / (float)(n - 1)) * 2f - 1f;
                        float d = Mathf.Sqrt(nx * nx * 0.85f + ny * ny * 1.05f);
                        float a = Mathf.Pow(Mathf.SmoothStep(0.32f, 1.32f, d), 1.3f);
                        px[y * n + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
                    }
                }
                _vignette = Bake(n, n, TextureWrapMode.Clamp, FilterMode.Bilinear, px);
            }
            // 128x128 faint monochrome grain
            {
                const int n = 128;
                var px = new Color32[n * n];
                var rng = new System.Random(7409);
                for (int i = 0; i < px.Length; i++)
                {
                    float v = (float)(rng.NextDouble() + rng.NextDouble()) * 0.5f;
                    byte a = (byte)(Mathf.Clamp01(Mathf.Abs(v - 0.5f) * 2.2f) * 255f);
                    px[i] = v >= 0.5f ? new Color32(195, 190, 178, a) : new Color32(0, 0, 0, a);
                }
                _grain = Bake(n, n, TextureWrapMode.Repeat, FilterMode.Bilinear, px);
            }
            // 64x1 horizontal hover fade
            {
                const int n = 64;
                var px = new Color32[n];
                for (int x = 0; x < n; x++)
                {
                    float k = 1f - x / (float)(n - 1);
                    px[x] = new Color32(255, 255, 255, (byte)(k * k * 255f));
                }
                _edgeFade = Bake(n, 1, TextureWrapMode.Clamp, FilterMode.Bilinear, px);
            }
        }

        private static Texture2D Bake(int w, int h, TextureWrapMode wrap, FilterMode filter, Color32[] px)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = wrap,
                filterMode = filter,
                hideFlags = HideFlags.HideAndDontSave
            };
            t.SetPixels32(px);
            t.Apply(false, true);
            return t;
        }
    }
}
