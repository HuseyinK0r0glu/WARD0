using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Drives the Field Trial 074 ending sequence upon <see cref="NarrativeRunDirector.OnFinalShiftCompleted"/>:
    /// booth lockdown &amp; rust-red dim -&gt; Dispatch Part 1 -&gt; gas/sanity URP ramp &amp; 4s blackout -&gt;
    /// silence &amp; tagline ("There is no escape from WARD 0.") -&gt; minimal end card (NEW RUN / QUIT).
    /// Also provides a ContextMenu and Ctrl+Shift+F9 QA shortcut for instant Play Mode verification.
    /// </summary>
    [DisallowMultipleComponent]
    public class EndingSequenceController : MonoBehaviour
    {
        public static EndingSequenceController Instance { get; private set; }
        public static bool IsEndingActive { get; private set; }

        private static readonly Color MatteBlack = new Color(0.024f, 0.024f, 0.024f);     // #060606
        private static readonly Color Cream = new Color(0.867f, 0.839f, 0.773f);          // #DDD6C5
        private static readonly Color Amber = new Color(0.847f, 0.608f, 0.235f);          // #D89B3C
        private static readonly Color Muted = new Color(0.64f, 0.62f, 0.56f);
        private static readonly Color Rust = new Color(0.78f, 0.24f, 0.20f);
        private static readonly Color LockdownLightColor = new Color(0.62f, 0.14f, 0.10f);
        private static readonly GUIContent Gc = new GUIContent();

        private float _blackoutAlpha;
        private float _taglineAlpha;
        private float _endCardAlpha;
        private bool _endCardInteractive;
        private string _taglineText = "Thank you for your shift, Technician. ...There is no escape from WARD 0.";
        private string _summaryText = "";

        private Font _font;
        private AudioSource _part2AudioSource;
        private GUIStyle _taglineS, _titleS, _subS, _statS, _btnS;
        private int _styledHeight = -1;
        private float _s = 1f;
        private int _hoverBtn = -1;
        private Rect _btnNewRunRect, _btnMainMenuRect, _btnQuitRect;

        public static EndingSequenceController EnsureInstance(GameObject host)
        {
            if (Instance != null)
            {
                Instance.EnsureSubscribed();
                return Instance;
            }
            var existing = FindFirstObjectByType<EndingSequenceController>();
            if (existing != null)
            {
                Instance = existing;
                existing.EnsureSubscribed();
                return existing;
            }
            if (host == null) host = new GameObject("Ending Sequence Controller");
            var ctrl = host.GetComponent<EndingSequenceController>();
            if (ctrl == null) ctrl = host.AddComponent<EndingSequenceController>();
            Instance = ctrl;
            ctrl.EnsureSubscribed();
            return ctrl;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            IsEndingActive = false;
            _font = Resources.Load<Font>(HudOverlay.HudFontResource);
#if UNITY_EDITOR
            if (_font == null) _font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(HudOverlay.HudFontPath);
#endif
        }

        private void OnEnable()
        {
            EnsureSubscribed();
        }

        private void Start()
        {
            EnsureSubscribed();
        }

        private void OnDisable()
        {
            var dir = NarrativeRunDirector.Instance;
            if (dir != null) dir.OnFinalShiftCompleted -= BeginTrial074Ending;
        }

        private void OnDestroy()
        {
            var dir = NarrativeRunDirector.Instance;
            if (dir != null) dir.OnFinalShiftCompleted -= BeginTrial074Ending;
            if (Instance == this)
            {
                IsEndingActive = false;
                Instance = null;
            }
        }

        public void EnsureSubscribed()
        {
            var dir = NarrativeRunDirector.Instance;
            if (dir != null)
            {
                dir.OnFinalShiftCompleted -= BeginTrial074Ending;
                dir.OnFinalShiftCompleted += BeginTrial074Ending;
            }
        }

        private void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;

            // QA shortcut: Ctrl+Shift+F9 triggers Trial 074 ending directly in Play Mode without playing all 10 miners.
            if (!IsEndingActive && !PauseMenuOverlay.IsPaused && !MainMenuOverlay.IsOpen && !WakeUpIntroSequence.IsPlaying && kb != null
                && kb.f9Key.wasPressedThisFrame && kb.leftCtrlKey.isPressed && kb.leftShiftKey.isPressed)
            {
                BeginTrial074Ending();
                return;
            }

            if (!_endCardInteractive) return;

            if (mouse != null)
            {
                var mp = mouse.position.ReadValue();
                var guiPos = new Vector2(mp.x, Screen.height - mp.y);
                _hoverBtn = _btnNewRunRect.Contains(guiPos) ? 0
                    : (_btnMainMenuRect.Contains(guiPos) ? 1
                    : (_btnQuitRect.Contains(guiPos) ? 2 : -1));
                if (mouse.leftButton.wasPressedThisFrame && _hoverBtn >= 0)
                {
                    if (_hoverBtn == 0) TriggerNewRun();
                    else if (_hoverBtn == 1) TriggerMainMenu();
                    else TriggerQuit();
                    return;
                }
            }

            if (kb != null)
            {
                if (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)
                    TriggerNewRun();
            }
        }

        [ContextMenu("Debug/Trigger Trial 074 Ending Now")]
        public void BeginTrial074Ending()
        {
            if (IsEndingActive) return;
            IsEndingActive = true;
            RunSaveStore.Clear();
            StartCoroutine(Trial074Routine());
        }

        private IEnumerator Trial074Routine()
        {
            // Close any open document overlay, reset desk dossier sheet to standby, and pull radio_ending_trial_074 from NarrativeDatabase.
            if (NarrativeDocumentOverlay.Instance != null) NarrativeDocumentOverlay.Instance.Close(silent: true);
            if (NarrativeRunDirector.Instance != null) NarrativeRunDirector.Instance.ClearActiveMinerCase();
            else if (NarrativeLogStore.Instance != null) NarrativeLogStore.Instance.SetCurrentDossier(null);

            var db = NarrativeDatabase.Instance;
            var dto = db != null ? db.GetRadioBroadcast("radio_ending_trial_074") : null;
            string part1 = dto != null && !string.IsNullOrEmpty(dto.endingPart1Text)
                ? dto.endingPart1Text
                : "Checkpoint Seven. All ten subjects accounted for. Diagnostic compliance logged. Field Trial 074: successful. Initiating terminal containment.";
            _taglineText = dto != null && !string.IsNullOrEmpty(dto.endingPart2Text)
                ? dto.endingPart2Text
                : "Thank you for your shift, Technician. ...There is no escape from WARD 0.";
            string part1Audio = dto != null ? dto.audioPath : "Resources/NarrativeAudio/Radio/radio_ending_trial_074.wav";
            float blackoutHold = dto != null && dto.blackoutPauseSeconds > 0f
                ? Mathf.Clamp(dto.blackoutPauseSeconds, 1.8f, 2.2f)
                : 1.9f;

            // 1. 0 - 1.5s: brief settle after final verdict, then lock controls & trigger booth lockdown.
            yield return new WaitForSeconds(1.5f);

            var player = FindFirstObjectByType<PlayerController>();
            if (player != null) player.Frozen = true;
            if (HandheldToolController.Active != null) HandheldToolController.Active.ReturnHeldTool(true);

            // Heavy bulkhead lock slam + booth ventilation gas hiss + dim booth lights to low rust-red.
            ProceduralAudio.Play2D(ProceduralAudio.Clank(), 0.72f);
            ProceduralAudio.Play2D(ProceduralAudio.Hiss(), 0.45f);
            if (player != null) player.Shake(0.035f, 0.45f);
            DimBoothLightsToLockdown();

            yield return new WaitForSeconds(1.0f);

            // 2. 2.5s+: Play Dispatch Part 1 via NarrativeSubtitlePlayer (with drop-in audio hook).
            var part1Clip = NarrativeSubtitlePlayer.TryLoadClip(part1Audio, SubtitleChannel.Ending, "radio_ending_trial_074");
            float part1Dur = part1Clip != null ? part1Clip.length : NarrativeSubtitlePlayer.EstimateFallbackDuration(part1);
            Debug.Log("[DispatchRadio] Triggered radio_ending_trial_074 | clip="
                + (part1Clip != null ? ("loaded (" + part1Clip.name + ")") : ("missing (expected " + NarrativeSubtitlePlayer.NormalizeResourceKey(part1Audio) + ")"))
                + " | duration=" + part1Dur.ToString("F2") + "s");

            bool part1Done = false;
            var sub = NarrativeSubtitlePlayer.EnsureInstance(gameObject);
            sub.Enqueue(
                "DISPATCH",
                part1,
                part1Audio,
                SubtitleChannel.Ending,
                true,
                0.30f,
                "radio_ending_trial_074",
                () => { part1Done = true; });

            while (!part1Done) yield return null;

            // 3. Gas & Blackout Ramp (~4.0s): drive URP gas/sanity distortion sharply toward Tier 3 while fading to #060606.
            ProceduralAudio.Play2D(ProceduralAudio.Hiss(), 0.65f);
            var sanity = SanitySystem.Instance;
            float rampDur = 4.0f;
            float t = 0f;
            while (t < rampDur)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / rampDur);
                if (sanity != null) sanity.SetEndingDistressRamp(Mathf.SmoothStep(0.25f, 1.0f, k));
                _blackoutAlpha = Mathf.SmoothStep(0f, 1f, k);
                yield return null;
            }
            _blackoutAlpha = 1f;

            // 4. Silence & Tagline (Trailer Hook)
            yield return new WaitForSeconds(blackoutHold);

            // Drop-in Part 2 audio clip at Resources/NarrativeAudio/Radio/radio_ending_trial_074_part2.wav
            const string part2AudioPath = "Resources/NarrativeAudio/Radio/radio_ending_trial_074_part2.wav";
            var part2Clip = NarrativeSubtitlePlayer.TryLoadClip(part2AudioPath, SubtitleChannel.Radio, "radio_ending_trial_074_part2");
            float part2Dur = part2Clip != null ? part2Clip.length : 4.2f;
            Debug.Log("[DispatchRadio] Triggered radio_ending_trial_074_part2 | clip="
                + (part2Clip != null ? ("loaded (" + part2Clip.name + ")") : ("missing (expected " + NarrativeSubtitlePlayer.NormalizeResourceKey(part2AudioPath) + ")"))
                + " | duration=" + part2Dur.ToString("F2") + "s");

            ProceduralAudio.Play2D(ProceduralAudio.RadioSquelchStart(), 0.22f);
            if (part2Clip != null)
            {
                if (_part2AudioSource == null)
                {
                    _part2AudioSource = gameObject.AddComponent<AudioSource>();
                    _part2AudioSource.playOnAwake = false;
                    _part2AudioSource.loop = false;
                    _part2AudioSource.spatialBlend = 0f;
                }
                _part2AudioSource.Stop();
                _part2AudioSource.volume = 0.90f;
                _part2AudioSource.clip = part2Clip;
                _part2AudioSource.PlayDelayed(0.16f);
            }

            float fadeInTag = 1.2f;
            t = 0f;
            while (t < fadeInTag) { t += Time.deltaTime; _taglineAlpha = Mathf.Clamp01(t / fadeInTag); yield return null; }
            _taglineAlpha = 1f;

            if (part2Clip != null)
            {
                float remainingVoice = Mathf.Max(2.2f, (0.16f + part2Clip.length) - fadeInTag + 0.12f);
                yield return new WaitForSeconds(remainingVoice);
                ProceduralAudio.Play2D(ProceduralAudio.RadioSquelchEnd(), 0.20f);
                yield return new WaitForSeconds(0.55f);
            }
            else
            {
                yield return new WaitForSeconds(4.2f);
                ProceduralAudio.Play2D(ProceduralAudio.RadioSquelchEnd(), 0.20f);
            }

            float fadeOutTag = 1.1f;
            t = 0f;
            while (t < fadeOutTag) { t += Time.deltaTime; _taglineAlpha = 1f - Mathf.Clamp01(t / fadeOutTag); yield return null; }
            _taglineAlpha = 0f;

            yield return new WaitForSeconds(0.5f);

            // 5. Minimal End Card (WARD 0 + stats + NEW RUN / QUIT)
            BuildSummaryText();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            float fadeCard = 1.2f;
            t = 0f;
            while (t < fadeCard) { t += Time.deltaTime; _endCardAlpha = Mathf.Clamp01(t / fadeCard); yield return null; }
            _endCardAlpha = 1f;
            _endCardInteractive = true;
        }

        private void DimBoothLightsToLockdown()
        {
            var lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                var l = lights[i];
                if (l == null || l.type == LightType.Directional) continue;
                // Only dim upper checkpoint booth/cell lights (Y > 20m).
                if (l.transform.position.y > 20f)
                {
                    l.color = LockdownLightColor;
                    l.intensity *= 0.30f;
                }
            }
        }

        private void BuildSummaryText()
        {
            var dir = NarrativeRunDirector.Instance;
            var sanity = SanitySystem.Instance;
            var seedMgr = RunSeedManager.Instance;

            int processed = dir != null && dir.TotalMinersProcessed > 0 ? dir.TotalMinersProcessed : 10;
            int wrongful = dir != null ? dir.WrongfulBurnCount : 0;
            int baseline = sanity != null ? Mathf.RoundToInt(sanity.Baseline) : 100;
            string seedStr = seedMgr != null ? seedMgr.MasterSeed.ToString() : "-";

            _summaryText = "MINERS PROCESSED: " + processed + " / 10\n"
                + "WRONGFUL BURNS: " + wrongful + "\n"
                + "FINAL BASELINE SANITY: " + baseline + "%\n"
                + "SEED: " + seedStr;
        }

        private void TriggerNewRun()
        {
            IsEndingActive = false;
            Time.timeScale = 1f;
            RunSaveStore.Clear();
            MainMenuOverlay.SkipMenuOnNextLoad = true;
            if (NarrativeLogStore.Instance != null) NarrativeLogStore.Instance.ResetFullRun();
            if (SanitySystem.Instance != null) SanitySystem.Instance.ResetFullRun();
            var sc = SceneManager.GetActiveScene();
            if (sc.buildIndex >= 0) SceneManager.LoadScene(sc.buildIndex);
            else SceneManager.LoadScene(sc.name);
        }

        private void TriggerMainMenu()
        {
            IsEndingActive = false;
            Time.timeScale = 1f;
            RunSaveStore.Clear();
            MainMenuOverlay.SkipMenuOnNextLoad = false;
            if (NarrativeLogStore.Instance != null) NarrativeLogStore.Instance.ResetFullRun();
            if (SanitySystem.Instance != null) SanitySystem.Instance.ResetFullRun();
            var sc = SceneManager.GetActiveScene();
            if (sc.buildIndex >= 0) SceneManager.LoadScene(sc.buildIndex);
            else SceneManager.LoadScene(sc.name);
        }

        private void TriggerQuit()
        {
            IsEndingActive = false;
            Time.timeScale = 1f;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void EnsureStyles()
        {
            if (_taglineS != null && _styledHeight == Screen.height) return;
            _styledHeight = Screen.height;
            _s = Mathf.Clamp(Screen.height / 1080f, 0.72f, 1.40f);
            _taglineS = MkStyle(22f, FontStyle.Normal, TextAnchor.MiddleCenter, true);
            _titleS = MkStyle(44f, FontStyle.Bold, TextAnchor.MiddleCenter, false);
            _subS = MkStyle(12f, FontStyle.Bold, TextAnchor.MiddleCenter, false);
            _statS = MkStyle(15f, FontStyle.Normal, TextAnchor.MiddleCenter, true);
            _btnS = MkStyle(16f, FontStyle.Bold, TextAnchor.MiddleCenter, false);
        }

        private GUIStyle MkStyle(float pt, FontStyle fs, TextAnchor al, bool wrap)
        {
            var st = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(10, Mathf.RoundToInt(pt * _s)),
                fontStyle = fs,
                alignment = al,
                wordWrap = wrap,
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
            if (!IsEndingActive || Event.current.type != EventType.Repaint) return;
            GUI.depth = -150;
            GUI.matrix = Matrix4x4.identity;
            EnsureStyles();

            float W = Screen.width;
            float H = Screen.height;
            float s = _s;

            if (_blackoutAlpha > 0.002f)
            {
                GUI.color = new Color(MatteBlack.r, MatteBlack.g, MatteBlack.b, _blackoutAlpha);
                GUI.DrawTexture(new Rect(0f, 0f, W, H), Texture2D.whiteTexture);
            }

            if (_taglineAlpha > 0.004f)
            {
                float maxW = Mathf.Min(780f * s, W - 120f * s);
                DrawLabel(new Rect((W - maxW) * 0.5f, H * 0.42f, maxW, 120f * s), _taglineText, _taglineS, new Color(Cream.r, Cream.g, Cream.b, _taglineAlpha));
            }

            if (_endCardAlpha > 0.004f)
            {
                float a = _endCardAlpha;
                float cx = W * 0.5f;
                float topY = H * 0.24f;

                DrawLabel(new Rect(cx - 260f * s, topY, 520f * s, 20f * s), "FIELD TRIAL 074  //  COMPLETE", _subS, new Color(Amber.r, Amber.g, Amber.b, 0.85f * a));
                DrawLabel(new Rect(cx - 260f * s, topY + 24f * s, 520f * s, 60f * s), "WARD 0", _titleS, new Color(Cream.r, Cream.g, Cream.b, a));

                // Thin hairline divider
                GUI.color = new Color(Cream.r, Cream.g, Cream.b, 0.16f * a);
                GUI.DrawTexture(new Rect(cx - 180f * s, topY + 96f * s, 360f * s, 1f), Texture2D.whiteTexture);
                GUI.color = new Color(Amber.r, Amber.g, Amber.b, 0.78f * a);
                GUI.DrawTexture(new Rect(cx - 28f * s, topY + 96f * s, 56f * s, 1f), Texture2D.whiteTexture);

                DrawLabel(new Rect(cx - 280f * s, topY + 116f * s, 560f * s, 118f * s), _summaryText, _statS, new Color(Cream.r, Cream.g, Cream.b, 0.88f * a));

                // Minimal frameless buttons matching PauseMenuOverlay style (NEW RUN / MAIN MENU / QUIT)
                float btnW = 168f * s;
                float btnH = 42f * s;
                float gap = 18f * s;
                float totalW = btnW * 3f + gap * 2f;
                float startX = cx - totalW * 0.5f;
                float btnY = topY + 266f * s;
                _btnNewRunRect = new Rect(Mathf.Round(startX), Mathf.Round(btnY), Mathf.Round(btnW), Mathf.Round(btnH));
                _btnMainMenuRect = new Rect(Mathf.Round(startX + btnW + gap), Mathf.Round(btnY), Mathf.Round(btnW), Mathf.Round(btnH));
                _btnQuitRect = new Rect(Mathf.Round(startX + (btnW + gap) * 2f), Mathf.Round(btnY), Mathf.Round(btnW), Mathf.Round(btnH));

                DrawEndButton(_btnNewRunRect, "NEW RUN", _hoverBtn == 0, Amber, a);
                DrawEndButton(_btnMainMenuRect, "MAIN MENU", _hoverBtn == 1, Cream, a);
                DrawEndButton(_btnQuitRect, "QUIT", _hoverBtn == 2, Rust, a);
            }

            GUI.color = Color.white;
        }

        private void DrawEndButton(Rect r, string label, bool hovered, Color accent, float a)
        {
            GUI.color = new Color(0.08f, 0.085f, 0.082f, (hovered ? 0.90f : 0.62f) * a);
            GUI.DrawTexture(r, Texture2D.whiteTexture);

            Color lineCol = hovered ? accent : Cream;
            float lineAlpha = (hovered ? 0.85f : 0.18f) * a;
            GUI.color = new Color(lineCol.r, lineCol.g, lineCol.b, lineAlpha);
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - 1f, r.width, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, hovered ? 3f : 1f, r.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.xMax - 1f, r.y, 1f, r.height), Texture2D.whiteTexture);

            Color txtCol = hovered ? accent : Cream;
            DrawLabel(r, label, _btnS, new Color(txtCol.r, txtCol.g, txtCol.b, (hovered ? 1.0f : 0.84f) * a));
        }

        private static void DrawLabel(Rect r, string text, GUIStyle st, Color c)
        {
            if (string.IsNullOrEmpty(text)) return;
            Gc.text = text;
            var old = st.normal.textColor;
            GUI.color = Color.white;
            st.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.72f);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), Gc, st);
            st.normal.textColor = c;
            GUI.Label(r, Gc, st);
            st.normal.textColor = old;
        }
    }
}
