using UnityEngine;
using UnityEngine.InputSystem;

namespace Ward0.Gameplay
{
    /// <summary>Anything the player can point at and press (or hold) E — or optionally Left-Click — on.</summary>
    public abstract class Interactable : MonoBehaviour
    {
        [SerializeField] protected string prompt = "Interact";
        public virtual string Prompt => prompt;
        /// <summary>Key badge shown beside the prompt on the HUD (defaults to "E").</summary>
        public virtual string KeyLabel => GameText.KeyInteract;
        /// <summary>When true, Left-Click while focused also triggers <see cref="OnInteract"/> (for diegetic desk documents).</summary>
        public virtual bool AllowLeftClickInteract => false;
        public virtual bool CanInteract => enabled;
        /// <summary>0 = press, >0 = hold for that many seconds.</summary>
        public virtual float HoldSeconds => 0f;
        public abstract void OnInteract(PlayerController player);
        public virtual void OnHoldProgress(float t01) { }
        public virtual void OnHoldCancel() { }
        public virtual void OnFocusChanged(bool focused) { }
    }
}
