using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Ward0.Props;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Diegetic Miner Personnel File / ID Card resting physically on the clipboard spot on the left side of
    /// <see cref="QuarantineDesk"/> (local (-0.90, 0.8125, -0.20), yaw -7 deg).
    /// Renders a live World-Space <see cref="Canvas"/> right on the desk sheet showing the active miner's
    /// non-spoiler identity header, badge stamp, role/sector, and note preview — or <c>AWAITING NEXT SUBJECT</c>
    /// when Cell A is empty. Supports subtle hover highlight and both <b>Left-Click</b> and <b>E</b> to open
    /// the centered click-to-zoom dossier inspection view (<see cref="NarrativeDocumentOverlay"/>).
    /// </summary>
    public class PersonnelDossierInteractable : Interactable
    {
        // Exact clipboard base pose from DeskBuilder.BuildLeftSide() mirrored through Z: (-0.90, 0.8125, -0.20), yaw -7 deg.
        private static readonly Vector3 DeskClipboardLocalPos = new Vector3(-0.90f, 0.8125f, -0.20f);
        private static readonly Vector3 DeskClipboardLocalEuler = new Vector3(0f, -7f, 0f);
        private static readonly Vector3 DeskClipboardColliderSize = new Vector3(0.33f, 0.055f, 0.42f);

        private static readonly Color PaperRestCol  = new Color(0.76f, 0.72f, 0.62f);
        private static readonly Color PaperHoverCol = new Color(0.88f, 0.83f, 0.72f);
        private static readonly Color HoverEmitCol  = new Color(0.24f, 0.16f, 0.05f);
        private static readonly Color BrassClipCol  = new Color(0.52f, 0.39f, 0.17f);

        private static readonly Color InkDark   = new Color(0.10f, 0.095f, 0.085f, 0.96f);
        private static readonly Color InkMuted  = new Color(0.26f, 0.24f, 0.21f, 0.88f);
        private static readonly Color InkFaint  = new Color(0.34f, 0.31f, 0.27f, 0.72f);
        private static readonly Color StampRust = new Color(0.56f, 0.17f, 0.13f, 0.92f);
        private static readonly Color StampAmber = new Color(0.62f, 0.36f, 0.08f, 0.95f);

        private Material _sheetMat;
        private Material _brassMat;
        private Image _hoverRimImage;
        private Image _badgeBoxBg;
        private Text _badgeText;
        private Text _nameText;
        private Text _roleSectorText;
        private Text _detailText;
        private Text _stampFooterText;

        private bool _focused;
        private float _hoverLerp;
        private string _displayedCharId = "__UNINIT__";

        private NarrativeLogStore _subscribedStore;
        private NarrativeRunDirector _subscribedDirector;

        public override string Prompt => GameText.PromptInspectMinerFile;
        public override string KeyLabel => GameText.KeyClickOrInteract;
        public override bool AllowLeftClickInteract => true;
        public override bool CanInteract => enabled && !NarrativeDocumentOverlay.IsOpen && !EndingSequenceController.IsEndingActive && !PauseMenuOverlay.IsPaused;

        public static PersonnelDossierInteractable EnsureOnDesk(DeskController deskCtrl)
        {
            var existing = FindFirstObjectByType<PersonnelDossierInteractable>();
            if (existing != null)
            {
                existing.EnsureVisualsBuilt();
                existing.RefreshFromCurrentState(true);
                return existing;
            }

            Transform parent = null;
            if (deskCtrl != null) parent = deskCtrl.transform;
            else
            {
                var qd = FindFirstObjectByType<QuarantineDesk>();
                if (qd != null) parent = qd.transform;
            }

            var anchor = new GameObject("PersonnelDossierAnchor");
            if (parent != null)
            {
                anchor.transform.SetParent(parent, false);
                anchor.transform.localPosition = DeskClipboardLocalPos;
                anchor.transform.localRotation = Quaternion.Euler(DeskClipboardLocalEuler);
            }
            else
            {
                // Fallback world position matching QuarantineDesk at (0, 30, 1.7)
                anchor.transform.position = new Vector3(-0.90f, 30.8125f, 1.50f);
                anchor.transform.rotation = Quaternion.Euler(DeskClipboardLocalEuler);
            }

            var col = anchor.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.018f, 0f);
            col.size = DeskClipboardColliderSize;

            var interactable = anchor.AddComponent<PersonnelDossierInteractable>();
            interactable.prompt = GameText.PromptInspectMinerFile;
            interactable.EnsureVisualsBuilt();
            interactable.RefreshFromCurrentState(true);
            return interactable;
        }

        private void Start()
        {
            EnsureVisualsBuilt();
            BindEvents();
            RefreshFromCurrentState(true);
        }

        private void OnEnable()
        {
            BindEvents();
            RefreshFromCurrentState(true);
        }

        private void OnDisable()
        {
            _focused = false;
            UnbindEvents();
        }

        private void OnDestroy()
        {
            UnbindEvents();
            if (_sheetMat != null) Destroy(_sheetMat);
            if (_brassMat != null) Destroy(_brassMat);
        }

        public override void OnFocusChanged(bool focused)
        {
            _focused = focused;
        }

        public override void OnInteract(PlayerController player)
        {
            if (NarrativeDocumentOverlay.IsOpen || EndingSequenceController.IsEndingActive || PauseMenuOverlay.IsPaused) return;

            CharacterProfileDto profile = ResolveActiveProfile();
            var overlay = NarrativeDocumentOverlay.EnsureInstance(null);
            overlay.OpenDossier(profile, player);
        }

        private void Update()
        {
            if (_subscribedStore == null || _subscribedDirector == null)
                BindEvents();

            // Defensive poll in case profile cleared or changed before event subscription completed
            var active = ResolveActiveProfile();
            string curId = active != null ? (active.id ?? "") : "";
            if (!string.Equals(curId, _displayedCharId, StringComparison.Ordinal))
                ApplyProfileToDeskSheet(active);

            // Smooth subtle hover highlight on physical sheet & world-space border
            float target = (_focused && CanInteract) ? 1f : 0f;
            if (!Mathf.Approximately(_hoverLerp, target))
            {
                _hoverLerp = Mathf.MoveTowards(_hoverLerp, target, Time.deltaTime * 8.5f);
                ApplyHoverVisuals(_hoverLerp);
            }
        }

        private void BindEvents()
        {
            var store = NarrativeLogStore.Instance;
            if (store != null && _subscribedStore != store)
            {
                if (_subscribedStore != null) _subscribedStore.OnLogUpdated -= HandleDossierUpdated;
                _subscribedStore = store;
                _subscribedStore.OnLogUpdated += HandleDossierUpdated;
            }

            var dir = NarrativeRunDirector.Instance;
            if (dir != null && _subscribedDirector != dir)
            {
                if (_subscribedDirector != null) _subscribedDirector.OnMinerCasePrepared -= HandleMinerPrepared;
                _subscribedDirector = dir;
                _subscribedDirector.OnMinerCasePrepared += HandleMinerPrepared;
            }
        }

        private void UnbindEvents()
        {
            if (_subscribedStore != null)
            {
                _subscribedStore.OnLogUpdated -= HandleDossierUpdated;
                _subscribedStore = null;
            }
            if (_subscribedDirector != null)
            {
                _subscribedDirector.OnMinerCasePrepared -= HandleMinerPrepared;
                _subscribedDirector = null;
            }
        }

        private void HandleMinerPrepared(CharacterProfileDto profile, MinerSymptomAssignment symptom, MinerDialogueBundle bundle)
        {
            ApplyProfileToDeskSheet(profile);
        }

        private void HandleDossierUpdated()
        {
            RefreshFromCurrentState(false);
        }

        public void RefreshFromCurrentState(bool force)
        {
            var active = ResolveActiveProfile();
            string curId = active != null ? (active.id ?? "") : "";
            if (force || !string.Equals(curId, _displayedCharId, StringComparison.Ordinal))
                ApplyProfileToDeskSheet(active);
        }

        private static CharacterProfileDto ResolveActiveProfile()
        {
            if (EndingSequenceController.IsEndingActive) return null;
            var sm = ShiftManager.Instance;
            if (sm != null && sm.Phase != ShiftPhase.Triage) return null;

            CharacterProfileDto profile = null;
            if (NarrativeLogStore.Instance != null)
                profile = NarrativeLogStore.Instance.CurrentDossierProfile;
            if (profile == null && NarrativeRunDirector.Instance != null)
                profile = NarrativeRunDirector.Instance.CurrentMinerProfile;
            return profile;
        }

        /// <summary>Deterministic W0-01..W0-10 badge code fallback when a JSON profile omits dossier.id.</summary>
        public static string ResolveBadgeCode(CharacterProfileDto profile)
        {
            if (profile == null) return "W0---";
            if (profile.dossier != null && !string.IsNullOrEmpty(profile.dossier.id))
                return profile.dossier.id.ToUpperInvariant();

            var names = NarrativeDatabase.CharacterResourceNames;
            if (!string.IsNullOrEmpty(profile.id) && names != null)
            {
                for (int i = 0; i < names.Length; i++)
                {
                    if (names[i].EndsWith(profile.id, StringComparison.OrdinalIgnoreCase))
                        return "W0-" + (i + 1).ToString("00");
                }
            }
            return "W0-00";
        }

        // ------------------------------------------------------------ Diegetic Sheet & World-Space Canvas
        private void EnsureVisualsBuilt()
        {
            if (_nameText != null) return;

            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _sheetMat = new Material(lit) { name = "DeskDossierCardstock" };
            _sheetMat.SetColor("_BaseColor", PaperRestCol);
            if (_sheetMat.HasProperty("_Metallic")) _sheetMat.SetFloat("_Metallic", 0.0f);
            if (_sheetMat.HasProperty("_Smoothness")) _sheetMat.SetFloat("_Smoothness", 0.12f);
            _sheetMat.EnableKeyword("_EMISSION");
            _sheetMat.SetColor("_EmissionColor", Color.black);

            _brassMat = new Material(lit) { name = "DeskDossierBrassTag" };
            _brassMat.SetColor("_BaseColor", BrassClipCol);
            if (_brassMat.HasProperty("_Metallic")) _brassMat.SetFloat("_Metallic", 0.86f);
            if (_brassMat.HasProperty("_Smoothness")) _brassMat.SetFloat("_Smoothness", 0.42f);

            // Physical manila dossier sheet resting at local y = 0.0115m (covers baked checklist at 0.009m cleanly, sits under chrome clip)
            var sheet = GameObject.CreatePrimitive(PrimitiveType.Cube);
            sheet.name = "DossierSheetMesh";
            var sheetCol = sheet.GetComponent<Collider>();
            if (sheetCol != null)
            {
                if (Application.isPlaying) Destroy(sheetCol);
                else DestroyImmediate(sheetCol);
            }
            sheet.transform.SetParent(transform, false);
            sheet.transform.localPosition = new Vector3(0f, 0.0115f, -0.006f);
            sheet.transform.localRotation = Quaternion.identity;
            sheet.transform.localScale = new Vector3(0.268f, 0.0026f, 0.336f);
            var sr = sheet.GetComponent<MeshRenderer>();
            if (sr != null)
            {
                sr.sharedMaterial = _sheetMat;
                sr.shadowCastingMode = ShadowCastingMode.Off;
            }

            // Small brass ID index tab clipped onto the right margin of the dossier card
            var tab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            tab.name = "DossierBrassIndexTab";
            var tabCol = tab.GetComponent<Collider>();
            if (tabCol != null)
            {
                if (Application.isPlaying) Destroy(tabCol);
                else DestroyImmediate(tabCol);
            }
            tab.transform.SetParent(transform, false);
            tab.transform.localPosition = new Vector3(0.126f, 0.0132f, 0.095f);
            tab.transform.localRotation = Quaternion.identity;
            tab.transform.localScale = new Vector3(0.026f, 0.0018f, 0.056f);
            var tr = tab.GetComponent<MeshRenderer>();
            if (tr != null)
            {
                tr.sharedMaterial = _brassMat;
                tr.shadowCastingMode = ShadowCastingMode.Off;
            }

            // Crisp World-Space Canvas lying flat on top of the dossier sheet (Euler(90, 0, 0): +X right, +Y -> +Z toward clip, +Z -> -Y into desk)
            var canvasGo = new GameObject("DossierWorldCanvas");
            canvasGo.transform.SetParent(transform, false);
            canvasGo.transform.localPosition = new Vector3(0f, 0.0133f, -0.006f);
            canvasGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            canvasGo.transform.localScale = new Vector3(0.00048f, 0.00048f, 0.00048f);

            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 3;
            var crt = canvas.GetComponent<RectTransform>();
            crt.sizeDelta = new Vector2(520f, 650f);

            Font font = Resources.Load<Font>(HudOverlay.HudFontResource);
#if UNITY_EDITOR
            if (font == null) font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(HudOverlay.HudFontPath);
#endif
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            // Subtle hover highlight frame around the page edges
            _hoverRimImage = MakeImage(canvasGo.transform, "HoverRim", new Color(0.85f, 0.58f, 0.18f, 0f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            MakeImage(canvasGo.transform, "InnerPaperMask", new Color(0.76f, 0.72f, 0.62f, 0.08f), Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f));

            // Top agency header bar + stamped badge box
            MakeText(canvasGo.transform, "AgencyHeader", font, 19, FontStyle.Bold, TextAnchor.MiddleLeft, InkMuted,
                "WARD 0 // PERSONNEL FILE", new Vector2(0f, 1f), new Vector2(0.70f, 1f), new Vector2(26f, -68f), new Vector2(-4f, -26f));

            _badgeBoxBg = MakeImage(canvasGo.transform, "BadgeStampBox", StampRust,
                new Vector2(0.70f, 1f), new Vector2(1f, 1f), new Vector2(4f, -68f), new Vector2(-26f, -26f));
            _badgeText = MakeText(_badgeBoxBg.transform, "BadgeCode", font, 21, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.89f, 0.80f),
                "STANDBY", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            // Top rule line
            MakeImage(canvasGo.transform, "HeaderRule", new Color(0.14f, 0.13f, 0.11f, 0.55f),
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(26f, -78f), new Vector2(-26f, -75f));

            // Prominent Subject Full Name
            _nameText = MakeText(canvasGo.transform, "SubjectName", font, 40, FontStyle.Bold, TextAnchor.UpperLeft, InkDark,
                "AWAITING NEXT\nSUBJECT", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(26f, -188f), new Vector2(-26f, -92f));

            // Role & Sector line
            _roleSectorText = MakeText(canvasGo.transform, "RoleSector", font, 22, FontStyle.Bold, TextAnchor.UpperLeft, StampAmber,
                "CELL A STANDBY", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(26f, -268f), new Vector2(-26f, -196f));

            // Divider
            MakeImage(canvasGo.transform, "MidRule", new Color(0.14f, 0.13f, 0.11f, 0.30f),
                new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(26f, -280f), new Vector2(-26f, -278f));

            // Non-spoiler file record & personnel note body on desk sheet
            _detailText = MakeText(canvasGo.transform, "FileDetails", font, 20, FontStyle.Normal, TextAnchor.UpperLeft, InkMuted,
                "Personnel card populates automatically when a subject enters Containment Cell A.",
                new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(26f, 92f), new Vector2(-26f, -296f));

            // Bottom rule + interactive inspect stamp
            MakeImage(canvasGo.transform, "FooterRule", new Color(0.14f, 0.13f, 0.11f, 0.38f),
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(26f, 76f), new Vector2(-26f, 78f));

            _stampFooterText = MakeText(canvasGo.transform, "FooterStamp", font, 19, FontStyle.Bold, TextAnchor.MiddleCenter, InkFaint,
                "[ CLICK / E  •  INSPECT FILE ]", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(26f, 24f), new Vector2(-26f, 68f));
        }

        private void ApplyProfileToDeskSheet(CharacterProfileDto profile)
        {
            EnsureVisualsBuilt();
            _displayedCharId = profile != null ? (profile.id ?? "") : "";

            if (profile == null)
            {
                if (_badgeBoxBg != null) _badgeBoxBg.color = new Color(0.24f, 0.23f, 0.20f, 0.85f);
                if (_badgeText != null) _badgeText.text = "STANDBY";
                if (_nameText != null)
                {
                    _nameText.text = "AWAITING NEXT\nSUBJECT";
                    _nameText.color = InkMuted;
                }
                if (_roleSectorText != null)
                {
                    _roleSectorText.text = "CELL A  •  NO ACTIVE SUBJECT";
                    _roleSectorText.color = InkFaint;
                }
                if (_detailText != null)
                {
                    _detailText.text = "Dossier standby.\n\nNext subject's identity card will populate on arrival at the booth.";
                }
                if (_stampFooterText != null)
                {
                    _stampFooterText.text = "[ STANDBY  •  CLICK / E ]";
                    _stampFooterText.color = InkFaint;
                }
                return;
            }

            var d = profile.dossier;
            string badge = ResolveBadgeCode(profile);
            string fullName = (!string.IsNullOrEmpty(profile.fullName) ? profile.fullName : profile.id).ToUpperInvariant();
            string role = (d != null && !string.IsNullOrEmpty(d.role) ? d.role : (profile.role ?? "MINER")).ToUpperInvariant();
            string sector = (d != null && !string.IsNullOrEmpty(d.sector) ? d.sector : (profile.mineLocation ?? "SECTOR 7")).ToUpperInvariant();
            string record = d != null && !string.IsNullOrEmpty(d.medFlag) ? d.medFlag : "";
            string note = d != null && !string.IsNullOrEmpty(d.note) ? d.note : "NO ADDITIONAL REMARKS.";

            if (_badgeBoxBg != null) _badgeBoxBg.color = StampRust;
            if (_badgeText != null) _badgeText.text = badge;
            if (_nameText != null)
            {
                _nameText.text = fullName;
                _nameText.color = InkDark;
            }
            if (_roleSectorText != null)
            {
                _roleSectorText.text = role + "\n" + sector;
                _roleSectorText.color = StampAmber;
            }
            if (_detailText != null)
            {
                _detailText.text = !string.IsNullOrEmpty(record)
                    ? ("RECORD: " + record + "\n\nNOTE: " + note)
                    : ("NOTE: " + note);
            }
            if (_stampFooterText != null)
            {
                _stampFooterText.text = "[ CLICK / E  •  ZOOM FILE ]";
                _stampFooterText.color = StampRust;
            }
        }

        private void ApplyHoverVisuals(float h)
        {
            if (_sheetMat != null)
            {
                _sheetMat.SetColor("_BaseColor", Color.Lerp(PaperRestCol, PaperHoverCol, h));
                _sheetMat.SetColor("_EmissionColor", HoverEmitCol * h);
            }
            if (_hoverRimImage != null)
            {
                _hoverRimImage.color = new Color(0.86f, 0.58f, 0.20f, 0.62f * h);
            }
        }

        private static Image MakeImage(Transform parent, string name, Color col, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = col;
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            return img;
        }

        private static Text MakeText(Transform parent, string name, Font font, int size, FontStyle style, TextAnchor align, Color col, string text,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = col;
            t.text = text;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            var rt = t.rectTransform;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            return t;
        }
    }
}
