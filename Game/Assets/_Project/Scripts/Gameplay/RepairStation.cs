using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// A breaker or valve that must be repaired by HOLDING E (it is loud and takes time). Finishing it vents a steam
    /// burst; while the player is blinded, the corridor behind them is swapped.
    /// </summary>
    public class RepairStation : Interactable
    {
        [SerializeField] private string stationName = "Breaker";
        [SerializeField] private float repairSeconds = 7f;
        [SerializeField] private MineNode node;
        [SerializeField] private SteamBurst steam;
        [SerializeField] private Transform spinner;
        [SerializeField] private Vector3 spinAxis = Vector3.forward;
        [SerializeField] private float spinDegrees = 720f;
        [SerializeField] private Renderer[] ledsToGreen;
        [SerializeField] private Material greenMat;

        private string _promptRepair, _promptDone;
        private float _progress; private bool _done, _swapped; private PlayerController _player; private float _clankT; private Quaternion _spinRest;
        private Material[] _origLedMats;

        public bool IsDone => _done;
        public string StationName => stationName;
        public override bool CanInteract => !_done;
        public override float HoldSeconds => _done ? 0f : repairSeconds;
        public override string Prompt => _done ? (_promptDone ?? (_promptDone = GameText.PromptRepaired(stationName))) : (_promptRepair ?? (_promptRepair = GameText.PromptRepair(stationName)));

        private void Awake()
        {
            if (spinner != null) _spinRest = spinner.localRotation;
            if (ledsToGreen != null && ledsToGreen.Length > 0)
            {
                _origLedMats = new Material[ledsToGreen.Length];
                for (int i = 0; i < ledsToGreen.Length; i++)
                    if (ledsToGreen[i] != null) _origLedMats[i] = ledsToGreen[i].sharedMaterial;
            }
            if (steam != null) steam.Peak += DoSwap;
        }

        /// <summary>Resets a repair station cleanly if its zone stayed loaded between Descent 1 and Descent 2.</summary>
        public void ResetForNextDescent()
        {
            _done = false;
            _swapped = false;
            _progress = 0f;
            _player = null;
            if (spinner != null) spinner.localRotation = _spinRest;
            if (ledsToGreen != null && _origLedMats != null)
            {
                for (int i = 0; i < ledsToGreen.Length && i < _origLedMats.Length; i++)
                    if (ledsToGreen[i] != null && _origLedMats[i] != null) ledsToGreen[i].sharedMaterial = _origLedMats[i];
            }
        }

        private void Start()
        {
            var map = MineMap.Instance;
            if (map == null) return;
            if (node == null) node = map.Nearest(transform.position);
            if (map.IsRepaired(node)) FinishRepair();
        }

        private void OnDestroy() { if (steam != null) steam.Peak -= DoSwap; }

        public override void OnHoldProgress(float t01)
        {
            _progress = t01;
            if (spinner != null) spinner.localRotation = _spinRest * Quaternion.AngleAxis(t01 * spinDegrees, spinAxis);
            _clankT -= Time.deltaTime;
            if (_clankT <= 0f) { _clankT = Random.Range(0.7f, 1.2f); ProceduralAudio.PlayAt(ProceduralAudio.Clank(), transform.position, 0.8f, 30f, Random.Range(0.8f, 1.2f)); NoiseEvents.Emit(transform.position, 14f); }
        }

        public override void OnHoldCancel() { }

        public override void OnInteract(PlayerController player)
        {
            if (_done) return;
            var map = MineMap.Instance;
            if (node == null && map != null) node = map.Nearest(transform.position);
            if (map != null) map.RememberRepair(node);
            FinishRepair();
            _player = player;
            ProceduralAudio.PlayAt(ProceduralAudio.Clank(), transform.position, 1f, 30f, 0.7f);
            if (steam != null) steam.Play(ViewPosition());
            if (ShiftManager.Instance != null) ShiftManager.Instance.OnRepairDone(this);
        }

        private void FinishRepair()
        {
            _done = true;
            if (spinner != null) spinner.localRotation = _spinRest * Quaternion.AngleAxis(spinDegrees, spinAxis);
            foreach (var r in ledsToGreen) if (r != null && greenMat != null) r.sharedMaterial = greenMat;
        }

        private Vector3 ViewPosition()
        {
            var camera = Camera.main;
            return camera != null ? camera.transform.position : _player.Head;
        }

        private void DoSwap()
        {
            if (_swapped || _player == null || !steam.IsOpaqueAt(ViewPosition())) return;
            _swapped = true;
            var map = MineMap.Instance; if (map == null) return;
            if (node == null) node = map.Nearest(transform.position);   // stations live in a streamed zone scene and cannot hold a reference to the core-scene node
            if (node == null) return;
            var blocked = map.BlockRear(node, _player.transform.position, _player.transform.forward);
            if (blocked != null && !blocked.Hidden)
                ProceduralAudio.PlayAt(ProceduralAudio.Rumble(), blocked.Midpoint + Vector3.up, 1f, 40f);
            if (ShiftManager.Instance != null) ShiftManager.Instance.OnCorridorSwapped(blocked);
        }
    }
}
