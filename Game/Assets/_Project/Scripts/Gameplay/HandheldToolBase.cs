using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>Identifies which handheld diagnostic instrument a tool represents.</summary>
    public enum HandheldToolKind
    {
        ThermalScanner = 0,
        UVLight = 1,
        BloodExtractor = 2
    }

    /// <summary>
    /// Base class for diagnostic tools resting on the checkpoint side table.
    /// Integrates with <see cref="Interactor"/> (<c>E</c> to pick up or swap) and
    /// <see cref="HandheldToolController"/> (<c>LMB</c> to operate, <c>Q</c> to return to dock),
    /// with weighted FPS equip rise (slight wrist settle) and dock/holster dip transitions.
    /// </summary>
    public abstract class HandheldToolBase : Interactable
    {
        protected const int IgnoreRaycastLayer = 2;

        [Header("Handheld Tool Identity")]
        [SerializeField] private HandheldToolKind toolKind = HandheldToolKind.ThermalScanner;
        [SerializeField] private string displayName = "Diagnostic Tool";

        [Header("FPS Hand Socket Pose")]
        [SerializeField] protected Vector3 holdLocalPosition = new Vector3(0.20f, -0.18f, 0.38f);
        [SerializeField] protected Vector3 holdLocalEuler = new Vector3(4f, -8f, 0f);
        [SerializeField] protected Vector3 holdLocalScale = Vector3.one;
        [SerializeField] private float equipDuration = 0.28f;
        [SerializeField] private float returnDuration = 0.22f;

        /// <summary>Static audio/telemetry hook raised whenever any handheld tool is picked up.</summary>
        public static event Action<HandheldToolBase> OnAnyToolPickedUp;
        /// <summary>Static audio/telemetry hook raised whenever any handheld tool is returned to its table dock.</summary>
        public static event Action<HandheldToolBase> OnAnyToolReturned;

        /// <summary>Instance hook raised when this tool is picked up from the side table.</summary>
        public event Action<HandheldToolBase> OnToolPickedUp;
        /// <summary>Instance hook raised when this tool is returned to its side table dock.</summary>
        public event Action<HandheldToolBase> OnToolReturned;

        private bool _dockCaptured;
        private Transform _dockParent;
        private Vector3 _dockLocalPos;
        private Quaternion _dockLocalRot;
        private Vector3 _dockLocalScale;

        private readonly List<Collider> _dockColliders = new List<Collider>();
        private readonly Dictionary<GameObject, int> _savedLayers = new Dictionary<GameObject, int>();

        private bool _transitioning;
        private bool _returningToDock;
        private float _transitionT;
        private float _transitionDur;
        private Vector3 _fromLocalPos;
        private Quaternion _fromLocalRot;
        private Vector3 _fromLocalScale;
        private Vector3 _toLocalPos;
        private Quaternion _toLocalRot;
        private Vector3 _toLocalScale;

        protected HandheldToolController Controller { get; private set; }
        public HandheldToolKind Kind => toolKind;
        public string DisplayName => displayName;
        public bool IsHeld { get; private set; }
        public bool IsTransitioning => _transitioning;

        /// <summary>Short bottom-center control legend shown while this tool is held.</summary>
        public abstract string HeldControlHint { get; }

        public override bool CanInteract => enabled && !IsHeld && !_transitioning;

        public override string Prompt
        {
            get
            {
                bool swapping = HandheldToolController.Active != null && HandheldToolController.Active.HeldTool != null;
                switch (toolKind)
                {
                    case HandheldToolKind.ThermalScanner:
                        return swapping ? GameText.PromptSwapThermal : GameText.PromptPickUpThermal;
                    case HandheldToolKind.UVLight:
                        return swapping ? GameText.PromptSwapUV : GameText.PromptPickUpUV;
                    default:
                        return swapping ? GameText.PromptSwapBlood : GameText.PromptPickUpBlood;
                }
            }
        }

        protected virtual void Awake()
        {
            CaptureDockPose();
            RefreshDockColliders();
        }

        /// <summary>Captures the exact initial transform on the side table dock so returning restores it cleanly.</summary>
        public void CaptureDockPose(bool force = false)
        {
            if (_dockCaptured && !force) return;
            _dockParent = transform.parent;
            _dockLocalPos = transform.localPosition;
            _dockLocalRot = transform.localRotation;
            _dockLocalScale = transform.localScale;
            _dockCaptured = true;
        }

        /// <summary>Configures identity and FPS pose programmatically (used by runtime auto-wiring).</summary>
        public void ConfigureBase(HandheldToolKind kind, string label, Vector3 holdPos, Vector3 holdEuler, Vector3 holdScale)
        {
            toolKind = kind;
            displayName = label;
            holdLocalPosition = holdPos;
            holdLocalEuler = holdEuler;
            holdLocalScale = holdScale;
            prompt = label;
        }

        public void RefreshDockColliders()
        {
            _dockColliders.Clear();
            foreach (var col in GetComponentsInChildren<Collider>(true))
                if (col != null) _dockColliders.Add(col);
        }

        public override void OnInteract(PlayerController player)
        {
            if (player == null || IsHeld || _transitioning) return;
            var ctrl = HandheldToolController.GetOrAttach(player);
            if (ctrl != null) ctrl.PickUp(this);
        }

        internal void BeginEquip(HandheldToolController controller, Transform handSocket)
        {
            CaptureDockPose();
            if (_dockColliders.Count == 0) RefreshDockColliders();
            Controller = controller;
            IsHeld = true;
            _returningToDock = false;

            SetDockCollidersEnabled(false);
            SaveAndSetLayer(IgnoreRaycastLayer);

            // Start weighted equip rise from cleanly below the camera with a slight downward wrist tilt
            // (never closer to the near-plane than holdLocalPosition.z).
            transform.SetParent(handSocket, false);
            transform.localPosition = holdLocalPosition + new Vector3(0.028f, -0.21f, 0.035f);
            transform.localRotation = Quaternion.Euler(holdLocalEuler + new Vector3(22f, 5f, -7f));
            transform.localScale = holdLocalScale * 0.94f;
            StartTransition(holdLocalPosition, Quaternion.Euler(holdLocalEuler), holdLocalScale, Mathf.Max(0.10f, equipDuration));

            OnPickedUp();
            OnToolPickedUp?.Invoke(this);
            OnAnyToolPickedUp?.Invoke(this);
        }

        internal void BeginReturn(bool instant = false)
        {
            if (!IsHeld && !_returningToDock) return;
            IsHeld = false;
            OnReturned();

            transform.SetParent(_dockParent, true);
            if (instant || !gameObject.activeInHierarchy)
            {
                SnapToDock();
            }
            else
            {
                _returningToDock = true;
                StartTransition(_dockLocalPos, _dockLocalRot, _dockLocalScale, Mathf.Max(0.08f, returnDuration));
            }

            Controller = null;
            OnToolReturned?.Invoke(this);
            OnAnyToolReturned?.Invoke(this);
        }

        protected virtual void Update()
        {
            if (!_transitioning) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            _transitionT += dt / _transitionDur;
            float u = Mathf.Clamp01(_transitionT);

            if (!_returningToDock)
            {
                // Weighted equip rise: smooth cubic ease-out + subtle damped wrist-settle overshoot.
                float ease = 1f - Mathf.Pow(1f - u, 3f);
                float settle = Mathf.Sin(u * Mathf.PI) * (1f - u) * 0.014f;
                float pitchSettle = Mathf.Sin(u * Mathf.PI * 1.35f) * (1f - u) * -2.6f;

                Vector3 pos = Vector3.Lerp(_fromLocalPos, _toLocalPos, ease);
                pos.y += settle;
                // Strictly prevent clipping closer than target hold Z toward camera near-plane.
                pos.z = Mathf.Max(pos.z, _toLocalPos.z);

                Quaternion rot = Quaternion.Slerp(_fromLocalRot, _toLocalRot, ease) * Quaternion.Euler(pitchSettle, 0f, 0f);
                transform.localPosition = pos;
                transform.localRotation = rot;
                transform.localScale = Vector3.Lerp(_fromLocalScale, _toLocalScale, ease);
            }
            else
            {
                // Weighted holster/dock dip: smooth ease-in-out with a downward arc into the table dock.
                float k = Mathf.SmoothStep(0f, 1f, u);
                float dip = -Mathf.Sin(u * Mathf.PI) * 0.055f;
                Vector3 pos = Vector3.Lerp(_fromLocalPos, _toLocalPos, k);
                pos.y += dip;
                transform.localPosition = pos;
                transform.localRotation = Quaternion.Slerp(_fromLocalRot, _toLocalRot, k);
                transform.localScale = Vector3.Lerp(_fromLocalScale, _toLocalScale, k);
            }

            if (_transitionT >= 1f)
            {
                _transitioning = false;
                if (_returningToDock)
                {
                    SnapToDock();
                }
                else
                {
                    transform.localPosition = _toLocalPos;
                    transform.localRotation = _toLocalRot;
                    transform.localScale = _toLocalScale;
                }
            }
        }

        private void StartTransition(Vector3 targetPos, Quaternion targetRot, Vector3 targetScale, float duration)
        {
            _fromLocalPos = transform.localPosition;
            _fromLocalRot = transform.localRotation;
            _fromLocalScale = transform.localScale;
            _toLocalPos = targetPos;
            _toLocalRot = targetRot;
            _toLocalScale = targetScale;
            _transitionDur = duration;
            _transitionT = 0f;
            _transitioning = true;
        }

        private void SnapToDock()
        {
            _transitioning = false;
            _returningToDock = false;
            transform.SetParent(_dockParent, false);
            transform.localPosition = _dockLocalPos;
            transform.localRotation = _dockLocalRot;
            transform.localScale = _dockLocalScale;
            RestoreLayers();
            SetDockCollidersEnabled(true);
        }

        private void SetDockCollidersEnabled(bool on)
        {
            for (int i = 0; i < _dockColliders.Count; i++)
                if (_dockColliders[i] != null) _dockColliders[i].enabled = on;
        }

        private void SaveAndSetLayer(int layer)
        {
            _savedLayers.Clear();
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                _savedLayers[t.gameObject] = t.gameObject.layer;
                t.gameObject.layer = layer;
            }
        }

        private void RestoreLayers()
        {
            foreach (var kv in _savedLayers)
                if (kv.Key != null) kv.Key.layer = kv.Value;
            _savedLayers.Clear();
        }

        /// <summary>Called immediately after the tool begins moving to the FPS hand socket.</summary>
        protected virtual void OnPickedUp() { }

        /// <summary>Called immediately when the tool starts returning to the side table dock.</summary>
        protected virtual void OnReturned() { }

        /// <summary>Per-frame update called by <see cref="HandheldToolController"/> while held and unpaused.</summary>
        public abstract void TickHeld(float dt, bool operatePressed, bool operateHeld, bool operateReleased);

        /// <summary>Optional minimal, frameless immediate-mode GUI rendered while this tool is held.</summary>
        public virtual void DrawToolGui(float W, float H, float px, float dim, Font hudFont) { }
    }
}
