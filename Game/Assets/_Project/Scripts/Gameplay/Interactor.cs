using UnityEngine;
using UnityEngine.InputSystem;

namespace Ward0.Gameplay
{
    /// <summary>Casts from the camera each frame, tracks the focused interactable and handles press / click / hold input.</summary>
    [DefaultExecutionOrder(-50)]
    public class Interactor : MonoBehaviour
    {
        [SerializeField] private float range = 2.8f;
        [SerializeField] private PlayerController player;

        private Interactable _focus, _holding;
        private float _holdT;

        public Interactable Focus => _focus;
        public float HoldProgress => _holding != null && _holding.HoldSeconds > 0f ? Mathf.Clamp01(_holdT / _holding.HoldSeconds) : 0f;

        private void Awake() { if (player == null) player = GetComponentInParent<PlayerController>(); }

        private void Update()
        {
            if (PauseMenuOverlay.IsPaused) return;
            if (MainMenuOverlay.IsOpen || WakeUpIntroSequence.IsPlaying || NarrativeDocumentOverlay.IsOpen || NarrativeDocumentOverlay.ClosedFrame == Time.frameCount || EndingSequenceController.IsEndingActive)
            {
                CancelHold();
                SetFocus(null);
                return;
            }
            if (player != null && player.Frozen) { CancelHold(); SetFocus(null); return; }

            Interactable nextFocus = null;
            if (Physics.Raycast(transform.position, transform.forward, out var hit, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                var it = hit.collider.GetComponentInParent<Interactable>();
                if (it != null && it.CanInteract) nextFocus = it;
            }
            SetFocus(nextFocus);

            var kb = Keyboard.current;
            var mouse = Mouse.current;
            if (_holding != null)
            {
                if (_focus != _holding || kb == null || !kb.eKey.isPressed) { CancelHold(); }
                else
                {
                    _holdT += Time.deltaTime; _holding.OnHoldProgress(Mathf.Clamp01(_holdT / _holding.HoldSeconds));
                    if (_holdT >= _holding.HoldSeconds) { var h = _holding; _holding = null; _holdT = 0f; h.OnInteract(player); }
                }
                return;
            }

            if (_focus == null) return;
            bool ePressed = kb != null && kb.eKey.wasPressedThisFrame;
            bool clickPressed = _focus.AllowLeftClickInteract
                && _focus.HoldSeconds <= 0f
                && mouse != null
                && Cursor.lockState == CursorLockMode.Locked
                && mouse.leftButton.wasPressedThisFrame;

            if (ePressed || clickPressed)
            {
                if (_focus.HoldSeconds > 0f) { _holding = _focus; _holdT = 0f; }
                else _focus.OnInteract(player);
            }
        }

        private void OnDisable()
        {
            CancelHold();
            SetFocus(null);
        }

        private void SetFocus(Interactable next)
        {
            if (_focus == next) return;
            if (_focus != null) _focus.OnFocusChanged(false);
            _focus = next;
            if (_focus != null) _focus.OnFocusChanged(true);
        }

        private void CancelHold() { if (_holding != null) _holding.OnHoldCancel(); _holding = null; _holdT = 0f; }
    }
}
