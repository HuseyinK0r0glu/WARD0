using UnityEngine;
using Ward0.Props;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Physical Personnel Dossier interactable attached at runtime directly onto the existing
    /// clipboard/paper prop on the left side of <see cref="QuarantineDesk"/> (local (-0.90, 0.835, -0.20),
    /// matching <c>DeskBuilder.BuildLeftSide()</c> after Z-mirroring). Falls back to a small desk anchor
    /// if no clipboard prop is found. Pressing <c>E</c> opens the active miner's weathered dossier card.
    /// </summary>
    public class PersonnelDossierInteractable : Interactable
    {
        // Exact clipboard position from DeskBuilder.BuildLeftSide() mirrored through Z: (-0.90, 0.8125, -0.20), yaw -7 deg.
        private static readonly Vector3 DeskClipboardLocalPos = new Vector3(-0.90f, 0.835f, -0.20f);
        private static readonly Vector3 DeskClipboardLocalEuler = new Vector3(0f, -7f, 0f);
        private static readonly Vector3 DeskClipboardColliderSize = new Vector3(0.34f, 0.06f, 0.44f);

        public override string Prompt => GameText.PromptReadDossier;
        public override bool CanInteract => enabled && !NarrativeDocumentOverlay.IsOpen && !EndingSequenceController.IsEndingActive;

        public override void OnInteract(PlayerController player)
        {
            if (NarrativeDocumentOverlay.IsOpen || EndingSequenceController.IsEndingActive) return;

            CharacterProfileDto profile = null;
            if (NarrativeLogStore.Instance != null)
                profile = NarrativeLogStore.Instance.CurrentDossierProfile;
            if (profile == null && NarrativeRunDirector.Instance != null)
                profile = NarrativeRunDirector.Instance.CurrentMinerProfile;

            var overlay = NarrativeDocumentOverlay.EnsureInstance(null);
            overlay.OpenDossier(profile, player);
        }

        /// <summary>
        /// Ensures a <see cref="PersonnelDossierInteractable"/> sits directly over the physical clipboard
        /// on the left side of the scanner desk without modifying scene YAML.
        /// </summary>
        public static PersonnelDossierInteractable EnsureOnDesk(DeskController deskCtrl)
        {
            var existing = FindFirstObjectByType<PersonnelDossierInteractable>();
            if (existing != null) return existing;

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
                anchor.transform.position = new Vector3(-0.90f, 30.835f, 1.50f);
                anchor.transform.rotation = Quaternion.Euler(DeskClipboardLocalEuler);
            }

            var col = anchor.AddComponent<BoxCollider>();
            col.center = Vector3.zero;
            col.size = DeskClipboardColliderSize;

            var interactable = anchor.AddComponent<PersonnelDossierInteractable>();
            interactable.prompt = GameText.PromptReadDossier;
            return interactable;
        }
    }
}
