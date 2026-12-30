using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Physical weathered clipboard / paper pickup placed in the mine chambers during Descents 1 &amp; 2.
    /// Pressing <c>E</c> opens <see cref="NarrativeDocumentOverlay"/> with the full note text and
    /// permanently logs it into <see cref="NarrativeLogStore"/> for <c>ESC &gt; NOTES</c>.
    /// </summary>
    public class MineNoteInteractable : Interactable
    {
        private MineNoteDto _note;

        public MineNoteDto Note => _note;
        public override string Prompt => GameText.PromptReadNote;
        public override bool CanInteract => enabled && _note != null && !NarrativeDocumentOverlay.IsOpen && !EndingSequenceController.IsEndingActive;

        public void Initialize(MineNoteDto note)
        {
            _note = note;
            prompt = GameText.PromptReadNote;
        }

        public override void OnInteract(PlayerController player)
        {
            if (_note == null || NarrativeDocumentOverlay.IsOpen || EndingSequenceController.IsEndingActive) return;

            var store = NarrativeLogStore.EnsureInstance(null);
            store.CollectMineNote(_note);

            var overlay = NarrativeDocumentOverlay.EnsureInstance(null);
            overlay.OpenMineNote(_note, player);
        }
    }
}
