using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    public enum SubtitleChannel
    {
        Radio = 0,
        Miner = 1
    }

    /// <summary>
    /// Queued subtitle and drop-in audio player for all Dispatch radio broadcasts and miner speech.
    /// Automatically resolves <c>Resources/NarrativeAudio/...</c> paths via <see cref="Resources.Load{AudioClip}"/>:
    /// when a .wav clip is dropped in later, it plays automatically and drives subtitle duration (<c>clip.length + 0.4s</c>);
    /// when absent, displays readable timed subtitles (~15 chars/sec, clamped 3.0-9.0s) with a subtle intercom click.
    /// </summary>
    [DisallowMultipleComponent]
    public class NarrativeSubtitlePlayer : MonoBehaviour
    {
        private const float MinScale = 0.8f;
        private const float CharsPerSecond = 15f;
        private const float MinSubtitleSeconds = 3.0f;
        private const float MaxSubtitleSeconds = 9.0f;
        private const float MaxSubtitleWidth = 760f;

        public static NarrativeSubtitlePlayer Instance { get; private set; }

        private sealed class SubtitleEntry
        {
            public string Speaker;
            public string Text;
            public string AudioPath;
            public string FallbackAudioId;
            public SubtitleChannel Channel;
            public float PostDelay;
            public bool Urgent;
            public Action OnComplete;
        }

        private static readonly Color BackingCol = new Color(0.075f, 0.080f, 0.076f, 0.80f); // #131413
        private static readonly Color HairlineCol = new Color(0.78f, 0.75f, 0.68f, 0.16f);
        private static readonly Color AmberSpeaker = new Color(0.847f, 0.608f, 0.235f);     // #D89B3C
        private static readonly Color DispatchTag = new Color(0.60f, 0.73f, 0.56f);         // muted CRT-tinted amber-green
        private static readonly Color CreamBody = new Color(0.867f, 0.839f, 0.773f);        // #DDD6C5
        private static readonly Color ToastAmber = new Color(0.847f, 0.608f, 0.235f);
        private static readonly GUIContent Gc = new GUIContent();

        private readonly Queue<SubtitleEntry> _queue = new Queue<SubtitleEntry>();
        private SubtitleEntry _active;
        private float _activeElapsed;
        private float _activeDuration;
        private float _postDelayTimer;
        private bool _wasPaused;

        private AudioSource _radioSource;
        private AudioSource _voiceSource;
        private Font _hudFont;
        private GUIStyle _speakerStyle, _bodyStyle, _toastStyle;

        // Miner speech tracking
        private Coroutine _arrivalRoutine;
        private bool _testReactionPlayedForMiner;
        private string _activeMinerId = "";

        public bool IsPlaying => _active != null;

        public static NarrativeSubtitlePlayer EnsureInstance(GameObject host)
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<NarrativeSubtitlePlayer>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            if (host == null) host = new GameObject("Narrative Subtitle Player");
            var player = host.GetComponent<NarrativeSubtitlePlayer>();
            if (player == null) player = host.AddComponent<NarrativeSubtitlePlayer>();
            Instance = player;
            return player;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;

            _radioSource = CreateSource("RadioAudioSource", 0.85f);
            _voiceSource = CreateSource("IntercomVoiceSource", 0.90f);

            _hudFont = Resources.Load<Font>(HudOverlay.HudFontResource);
#if UNITY_EDITOR
            if (_hudFont == null) _hudFont = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(HudOverlay.HudFontPath);
#endif
        }

        private void Start()
        {
            SubscribeNarrativeEvents();
        }

        private void OnDestroy()
        {
            UnsubscribeNarrativeEvents();
            if (Instance == this) Instance = null;
        }

        private AudioSource CreateSource(string childName, float volume)
        {
            var g = new GameObject(childName);
            g.transform.SetParent(transform, false);
            var a = g.AddComponent<AudioSource>();
            a.playOnAwake = false;
            a.loop = false;
            a.spatialBlend = 0f;
            a.volume = volume;
            return a;
        }

        private void SubscribeNarrativeEvents()
        {
            var dir = NarrativeRunDirector.Instance;
            if (dir != null)
            {
                dir.OnMinerCasePrepared -= HandleMinerCasePrepared;
                dir.OnMinerCasePrepared += HandleMinerCasePrepared;
            }
            var quota = TestQuotaManager.Instance;
            if (quota != null)
            {
                quota.OnToolChargeConsumed -= HandleFirstToolScan;
                quota.OnToolChargeConsumed += HandleFirstToolScan;
            }
        }

        private void UnsubscribeNarrativeEvents()
        {
            var dir = NarrativeRunDirector.Instance;
            if (dir != null) dir.OnMinerCasePrepared -= HandleMinerCasePrepared;
            var quota = TestQuotaManager.Instance;
            if (quota != null) quota.OnToolChargeConsumed -= HandleFirstToolScan;
        }

        // ------------------------------------------------------------ Public Playback API

        /// <summary>
        /// Enqueues a radio or miner subtitle line (with automatic drop-in <see cref="AudioClip"/> lookup).
        /// Urgent entries interrupt and clear queued lower-priority chatter immediately.
        /// </summary>
        public void Enqueue(
            string speaker,
            string text,
            string audioPath,
            SubtitleChannel channel,
            bool urgent = false,
            float postDelay = 0.25f,
            string fallbackAudioId = null,
            Action onComplete = null)
        {
            if (string.IsNullOrEmpty(text)) return;

            var entry = new SubtitleEntry
            {
                Speaker = string.IsNullOrEmpty(speaker) ? (channel == SubtitleChannel.Radio ? "DISPATCH" : "MINER") : speaker.ToUpperInvariant(),
                Text = text,
                AudioPath = audioPath,
                FallbackAudioId = fallbackAudioId,
                Channel = channel,
                PostDelay = Mathf.Max(0f, postDelay),
                Urgent = urgent,
                OnComplete = onComplete
            };

            if (urgent)
            {
                InterruptAll();
                StartEntry(entry);
                return;
            }

            _queue.Enqueue(entry);
            if (_active == null && _postDelayTimer <= 0f)
                AdvanceQueue();
        }

        /// <summary>Stops active speech/audio and clears any pending queued lines.</summary>
        public void InterruptAll()
        {
            if (_arrivalRoutine != null) { StopCoroutine(_arrivalRoutine); _arrivalRoutine = null; }
            _queue.Clear();
            if (_radioSource != null) _radioSource.Stop();
            if (_voiceSource != null) _voiceSource.Stop();
            _active = null;
            _activeElapsed = 0f;
            _activeDuration = 0f;
            _postDelayTimer = 0f;
        }

        /// <summary>
        /// Converts a JSON <c>audioPath</c> (e.g. <c>Resources/NarrativeAudio/Dialogue/rauf_demir/Intro_Healthy.wav</c>)
        /// into a Unity <c>Resources.Load</c> key (<c>NarrativeAudio/Dialogue/rauf_demir/Intro_Healthy</c>) and loads the clip if present.
        /// </summary>
        public static string NormalizeResourceKey(string audioPath)
        {
            if (string.IsNullOrEmpty(audioPath)) return "";
            string key = audioPath.Replace('\\', '/').Trim();
            const string resPrefix = "Resources/";
            int idx = key.IndexOf(resPrefix, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) key = key.Substring(idx + resPrefix.Length);
            if (key.StartsWith("/", StringComparison.Ordinal)) key = key.Substring(1);
            int dot = key.LastIndexOf('.');
            int slash = key.LastIndexOf('/');
            if (dot > slash && dot > 0) key = key.Substring(0, dot);
            return key;
        }

        public static AudioClip TryLoadClip(string audioPath, SubtitleChannel channel, string fallbackAudioId = null)
        {
            string key = NormalizeResourceKey(audioPath);
            if (!string.IsNullOrEmpty(key))
            {
                var clip = Resources.Load<AudioClip>(key);
                if (clip != null) return clip;
            }
            if (!string.IsNullOrEmpty(fallbackAudioId))
            {
                string folder = channel == SubtitleChannel.Radio ? "NarrativeAudio/Radio/" : "NarrativeAudio/Dialogue/";
                var clip = Resources.Load<AudioClip>(folder + fallbackAudioId);
                if (clip != null) return clip;
            }
            return null;
        }

        // ------------------------------------------------------------ Miner Speech Triggers

        private void HandleMinerCasePrepared(CharacterProfileDto profile, MinerSymptomAssignment symptom, MinerDialogueBundle bundle)
        {
            if (_arrivalRoutine != null) { StopCoroutine(_arrivalRoutine); _arrivalRoutine = null; }
            _testReactionPlayedForMiner = false;
            _activeMinerId = profile != null ? profile.id : "";

            if (NarrativeLogStore.Instance != null)
                NarrativeLogStore.Instance.SetCurrentDossier(profile);

            if (bundle == null) return;
            _arrivalRoutine = StartCoroutine(QueueMinerArrivalDialogue(bundle));
        }

        private IEnumerator QueueMinerArrivalDialogue(MinerDialogueBundle bundle)
        {
            // Wait ~1.0s after miner enters Cell A before speaking.
            float wait = 1.0f;
            while (wait > 0f)
            {
                if (!PauseMenuOverlay.IsPaused) wait -= Time.deltaTime;
                yield return null;
            }

            if (bundle == null || bundle.CharacterId != _activeMinerId) yield break;

            string speaker = !string.IsNullOrEmpty(bundle.FullName) ? bundle.FullName : bundle.CharacterId;
            if (bundle.IntroSlot != null && !string.IsNullOrEmpty(bundle.IntroSlot.text))
            {
                Enqueue(speaker, bundle.IntroSlot.text, bundle.IntroSlot.audioPath, SubtitleChannel.Miner, false, 0.70f, bundle.IntroSlot.audioId);
            }
            if (bundle.PairSlot != null && !string.IsNullOrEmpty(bundle.PairSlot.text))
            {
                Enqueue(speaker, bundle.PairSlot.text, bundle.PairSlot.audioPath, SubtitleChannel.Miner, false, 0.25f, bundle.PairSlot.audioId);
            }
            _arrivalRoutine = null;
        }

        private void HandleFirstToolScan(DiagnosticChannel channel, int usedCount, int maxQuota)
        {
            if (_testReactionPlayedForMiner) return;
            var dir = NarrativeRunDirector.Instance;
            var bundle = dir != null ? dir.CurrentMinerDialogueBundle : null;
            if (bundle == null || bundle.TestReactionSlot == null || string.IsNullOrEmpty(bundle.TestReactionSlot.text)) return;

            _testReactionPlayedForMiner = true;
            string speaker = !string.IsNullOrEmpty(bundle.FullName) ? bundle.FullName : bundle.CharacterId;
            Enqueue(speaker, bundle.TestReactionSlot.text, bundle.TestReactionSlot.audioPath, SubtitleChannel.Miner, false, 0.20f, bundle.TestReactionSlot.audioId);
        }

        /// <summary>Called at t=0.15s during the 2.5s pre-ignition warning countdown (plea/protest before flames).</summary>
        public void PlayCurrentMinerBurnProtest()
        {
            var dir = NarrativeRunDirector.Instance;
            var bundle = dir != null ? dir.CurrentMinerDialogueBundle : null;
            if (bundle == null || bundle.BurnProtestSlot == null || string.IsNullOrEmpty(bundle.BurnProtestSlot.text)) return;

            string speaker = !string.IsNullOrEmpty(bundle.FullName) ? bundle.FullName : bundle.CharacterId;
            Enqueue(speaker, bundle.BurnProtestSlot.text, bundle.BurnProtestSlot.audioPath, SubtitleChannel.Miner, true, 0.05f, bundle.BurnProtestSlot.audioId);
        }

        /// <summary>Called at t=2.50s when incinerator flames ignite on the current miner.</summary>
        public void PlayCurrentMinerBurnScream()
        {
            var dir = NarrativeRunDirector.Instance;
            var bundle = dir != null ? dir.CurrentMinerDialogueBundle : null;
            if (bundle == null || bundle.BurnScreamSlot == null || string.IsNullOrEmpty(bundle.BurnScreamSlot.text)) return;

            string speaker = !string.IsNullOrEmpty(bundle.FullName) ? bundle.FullName : bundle.CharacterId;
            Enqueue(speaker, bundle.BurnScreamSlot.text, bundle.BurnScreamSlot.audioPath, SubtitleChannel.Miner, true, 0.10f, bundle.BurnScreamSlot.audioId);
        }

        /// <summary>Clears active miner speech tracking when a miner leaves Cell A.</summary>
        public void ClearActiveMiner()
        {
            if (_arrivalRoutine != null) { StopCoroutine(_arrivalRoutine); _arrivalRoutine = null; }
            _activeMinerId = "";
            if (NarrativeLogStore.Instance != null) NarrativeLogStore.Instance.SetCurrentDossier(null);
        }

        // ------------------------------------------------------------ Update Loop & Audio Pause Sync

        private void Update()
        {
            bool paused = PauseMenuOverlay.IsPaused || Time.timeScale <= 0.0001f;
            if (paused != _wasPaused)
            {
                _wasPaused = paused;
                if (paused)
                {
                    if (_radioSource != null && _radioSource.isPlaying) _radioSource.Pause();
                    if (_voiceSource != null && _voiceSource.isPlaying) _voiceSource.Pause();
                }
                else
                {
                    if (_radioSource != null) _radioSource.UnPause();
                    if (_voiceSource != null) _voiceSource.UnPause();
                }
            }
            if (paused) return;

            float dt = Time.deltaTime;
            if (_active != null)
            {
                _activeElapsed += dt;
                if (_activeElapsed >= _activeDuration)
                {
                    var finished = _active;
                    _active = null;
                    _postDelayTimer = finished.PostDelay;
                    finished.OnComplete?.Invoke();
                }
                return;
            }

            if (_postDelayTimer > 0f)
            {
                _postDelayTimer -= dt;
                if (_postDelayTimer > 0f) return;
            }

            if (_queue.Count > 0) AdvanceQueue();
        }

        private void AdvanceQueue()
        {
            if (_queue.Count == 0) return;
            StartEntry(_queue.Dequeue());
        }

        private void StartEntry(SubtitleEntry entry)
        {
            _active = entry;
            _activeElapsed = 0f;

            AudioClip clip = TryLoadClip(entry.AudioPath, entry.Channel, entry.FallbackAudioId);
            if (clip != null)
            {
                var src = entry.Channel == SubtitleChannel.Radio ? _radioSource : _voiceSource;
                if (src != null)
                {
                    src.Stop();
                    src.clip = clip;
                    src.Play();
                }
                _activeDuration = clip.length + 0.40f;
            }
            else
            {
                _activeDuration = Mathf.Clamp(entry.Text.Length / CharsPerSecond, MinSubtitleSeconds, MaxSubtitleSeconds);
                // Subtle synthesized squelch / intercom click when voice .wav is not yet dropped in.
                if (entry.Channel == SubtitleChannel.Radio)
                    ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.055f);
                else if (!entry.Urgent)
                    ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.035f);
            }
        }

        // ------------------------------------------------------------ Frameless OnGUI Subtitle & Toast Renderer

        private void EnsureStyles()
        {
            if (_speakerStyle != null) return;
            _speakerStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperCenter,
                wordWrap = false,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                clipping = TextClipping.Overflow
            };
            _bodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.UpperCenter,
                wordWrap = true,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                clipping = TextClipping.Overflow
            };
            _toastStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperLeft,
                wordWrap = false,
                richText = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                clipping = TextClipping.Overflow
            };
            if (_hudFont != null)
            {
                _speakerStyle.font = _hudFont;
                _bodyStyle.font = _hudFont;
                _toastStyle.font = _hudFont;
            }
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (MainMenuOverlay.IsOpen || WakeUpIntroSequence.IsPlaying) return;
            float dim = 1f - PauseMenuOverlay.OpenAmount;
            if (dim <= 0.01f) return;

            // Keep subtitles visible even during EndingSequence Part 1 (depth above world HUD, below pause menu).
            GUI.depth = -20;
            EnsureStyles();

            float sc = Mathf.Max(MinScale, Screen.height / 1080f);
            var saved = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));
            float W = Screen.width / sc;
            float H = Screen.height / sc;
            float px = 1f / sc;

            if (_active != null && !NarrativeDocumentOverlay.IsOpen)
                DrawSubtitle(W, H, px, dim);

            if (!EndingSequenceController.IsEndingActive && !NarrativeDocumentOverlay.IsOpen)
                DrawProtocolToast(W, H, px, dim);

            GUI.matrix = saved;
            GUI.color = Color.white;
        }

        private void DrawSubtitle(float W, float H, float px, float dim)
        {
            float fadeIn = Mathf.Clamp01(_activeElapsed / 0.16f);
            float fadeOut = Mathf.Clamp01((_activeDuration - _activeElapsed) / 0.28f);
            float alpha = Mathf.Min(fadeIn, fadeOut) * dim;
            if (alpha <= 0.01f) return;

            string tag = "[" + _active.Speaker + "]";
            string body = _active.Text;

            float maxW = Mathf.Min(MaxSubtitleWidth, W - 360f);
            Gc.text = body;
            float singleLineW = _bodyStyle.CalcSize(Gc).x + 6f;
            float textW = Mathf.Min(maxW, Mathf.Max(220f, singleLineW));
            float textH = _bodyStyle.CalcHeight(Gc, textW);

            float padX = 16f;
            float padY = 9f;
            float tagH = _speakerStyle.lineHeight + 3f;
            float boxW = textW + padX * 2f;
            float boxH = padY * 2f + tagH + textH;

            // Sits bottom-center above STAMINA/TORCH/SANITY and above held-tool hint (H - 74), never overlapping crosshair prompt.
            float x = Mathf.Round((W - boxW) * 0.5f);
            float y = Mathf.Round(H - 102f - boxH);

            GUI.color = new Color(BackingCol.r, BackingCol.g, BackingCol.b, BackingCol.a * alpha);
            GUI.DrawTexture(new Rect(x, y, boxW, boxH), Texture2D.whiteTexture);

            Color tagCol = _active.Channel == SubtitleChannel.Radio ? DispatchTag : AmberSpeaker;
            GUI.color = new Color(tagCol.r, tagCol.g, tagCol.b, 0.55f * alpha);
            GUI.DrawTexture(new Rect(x, y, boxW, px), Texture2D.whiteTexture);
            GUI.color = new Color(HairlineCol.r, HairlineCol.g, HairlineCol.b, HairlineCol.a * alpha);
            GUI.DrawTexture(new Rect(x, y + boxH - px, boxW, px), Texture2D.whiteTexture);

            DrawShadowedLabel(new Rect(x + padX, y + padY, textW, tagH), tag, _speakerStyle, new Color(tagCol.r, tagCol.g, tagCol.b, 0.94f * alpha), px);
            DrawShadowedLabel(new Rect(x + padX, y + padY + tagH, textW, textH + 2f), body, _bodyStyle, new Color(CreamBody.r, CreamBody.g, CreamBody.b, 0.96f * alpha), px);
        }

        private void DrawProtocolToast(float W, float H, float px, float dim)
        {
            var store = NarrativeLogStore.Instance;
            if (store == null) return;
            float a = store.ActiveToastAlpha * dim;
            if (a <= 0.01f) return;
            string msg = store.ActiveToastText;
            if (string.IsNullOrEmpty(msg)) return;

            Gc.text = msg;
            float tw = _toastStyle.CalcSize(Gc).x + 20f;
            float th = _toastStyle.lineHeight + 10f;
            float x = 24f;
            float y = 24f;

            GUI.color = new Color(BackingCol.r, BackingCol.g, BackingCol.b, 0.72f * a);
            GUI.DrawTexture(new Rect(x, y, tw, th), Texture2D.whiteTexture);
            GUI.color = new Color(ToastAmber.r, ToastAmber.g, ToastAmber.b, 0.85f * a);
            GUI.DrawTexture(new Rect(x, y, 2f, th), Texture2D.whiteTexture);

            DrawShadowedLabel(new Rect(x + 10f, y + 5f, tw - 12f, _toastStyle.lineHeight + 2f), msg, _toastStyle, new Color(ToastAmber.r, ToastAmber.g, ToastAmber.b, 0.95f * a), px);
        }

        private static void DrawShadowedLabel(Rect r, string s, GUIStyle st, Color c, float px)
        {
            Gc.text = s;
            var old = st.normal.textColor;
            GUI.color = Color.white;
            float d = Mathf.Max(1f, px);
            st.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.72f);
            GUI.Label(new Rect(r.x + d, r.y + d, r.width, r.height), Gc, st);
            st.normal.textColor = c;
            GUI.Label(r, Gc, st);
            st.normal.textColor = old;
        }
    }
}
