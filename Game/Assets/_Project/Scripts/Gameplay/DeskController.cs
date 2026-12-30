using System.Collections;
using UnityEngine;
using Ward0.Props;

namespace Ward0.Gameplay
{
    public enum DeskRole { XRay, Bioscan, Analysis, Log, Power, Clear }

    /// <summary>
    /// Brains of the triage desk: power, X-ray / bioscan screens that show the current miner's scan (anomalous if infected),
    /// the analysis run that swings the gauge needles, and the Clear / Incinerate verdict controls.
    /// </summary>
    public class DeskController : MonoBehaviour
    {
        [SerializeField] private QuarantineDesk desk;
        [SerializeField] private Texture xrayHealthy, xrayInfected, bioHealthy, bioInfected;
        [SerializeField] private Transform needleRadiation, needleAir, needleContainment;

        private Renderer _xray, _bio; private Material _xrayMat, _bioMat;
        private bool _power, _xrayOn, _bioOn, _analysing, _analysed;
        private MinerSubject _subject;
        private Quaternion _nr, _na, _nc; private float _needleK; private float _leverLock;
        private DeskToggle[] _toggles;

        private void Start()
        {
            _xray = desk.XRayScreen; _bio = desk.BioscanScreen;
            _xrayMat = _xray.material; _bioMat = _bio.material;
            _nr = needleRadiation.localRotation; _na = needleAir.localRotation; _nc = needleContainment.localRotation;
            _toggles = GetComponentsInChildren<DeskToggle>(true);
            for (int i = 0; i < 8; i++) desk.SetStatusLed(i, false);
            Refresh();
        }

        public void SetSubject(MinerSubject s)
        {
            _subject = s;
            _analysed = false;
            _analysing = false;
            // Reset X-Ray and Bioscan/ECG toggles between miners so switches left ON never auto-spend the next miner's scan quota.
            _xrayOn = false;
            _bioOn = false;
            if (_toggles != null)
            {
                for (int i = 0; i < _toggles.Length; i++)
                    if (_toggles[i] != null && (_toggles[i].Role == DeskRole.XRay || _toggles[i].Role == DeskRole.Bioscan))
                        _toggles[i].ForceOff();
            }
            if (_power) { desk.SetStatusLed(5, false); desk.SetStatusLed(6, false); desk.SetStatusLed(7, false); }
            Refresh();
        }

        public bool OnToggle(DeskRole role, bool on)
        {
            switch (role)
            {
                case DeskRole.Power: _power = on; desk.SetStatusLed(4, on); if (!on) { _xrayOn = _bioOn = false; } break;
                case DeskRole.XRay:
                    if (on && _power && _subject != null && TestQuotaManager.Instance != null)
                    {
                        if (!TestQuotaManager.Instance.TryUseTool(DiagnosticChannel.XRay)) return false;
                    }
                    _xrayOn = on;
                    if (on && _power) desk.SetStatusLed(5, true);
                    break;
                case DeskRole.Bioscan:
                    if (on && _power && _subject != null && TestQuotaManager.Instance != null)
                    {
                        if (!TestQuotaManager.Instance.TryUseTool(DiagnosticChannel.ECG)) return false;
                    }
                    _bioOn = on;
                    if (on && _power) desk.SetStatusLed(5, true);
                    break;
                case DeskRole.Analysis:
                    if (!on) break;
                    if (!_power) Say(GameText.DeskNoPower);
                    else if (_subject == null) Say(GameText.AnalysisNoSubject);
                    else { if (!_analysing) StartCoroutine(Analyse()); Say(GameText.AnalysisRunning); }
                    break;
                case DeskRole.Log: Say(_subject == null ? GameText.LogNoSubject : (_analysed ? GameText.LogAnalysed : GameText.LogPending), 3f); break;
                case DeskRole.Clear: if (ShiftManager.Instance != null) ShiftManager.Instance.SubmitVerdict(false); break;
            }
            Refresh();
            return true;
        }

        private static void Say(string msg, float seconds = 2.5f) { if (ShiftManager.Instance != null) ShiftManager.Instance.Say(msg, seconds); }

        /// <summary>True while the desk main power switch is on.</summary>
        public bool PowerOn => _power;
        /// <summary>True while the X-ray screen is switched on.</summary>
        public bool XRayOn => _xrayOn;
        /// <summary>True while the bioscan screen is switched on.</summary>
        public bool BioscanOn => _bioOn;
        /// <summary>True when at least one of the two scan screens is on.</summary>
        public bool ScanActive => _xrayOn || _bioOn;
        /// <summary>True while the analysis run is in progress.</summary>
        public bool Analysing => _analysing;
        /// <summary>True once the analysis readout for the current miner is finished.</summary>
        public bool Analysed => _analysed;
        /// <summary>True while a miner is in the cell.</summary>
        public bool HasSubject => _subject != null;

        public void PullLever(System.Action onPulled)
        {
            if (_leverLock > Time.time) return; _leverLock = Time.time + 1.5f;
            StartCoroutine(LeverRoutine(onPulled));
        }

        private IEnumerator LeverRoutine(System.Action onPulled)
        {
            float t = 0f;
            while (t < 0.4f) { t += Time.deltaTime; desk.SetLeverPull(t / 0.4f); yield return null; }
            onPulled?.Invoke();
            yield return new WaitForSeconds(0.6f);
            while (t > 0f) { t -= Time.deltaTime * 1.5f; desk.SetLeverPull(Mathf.Max(0f, t / 0.4f)); yield return null; }
            desk.SetLeverPull(0f);
        }

        private IEnumerator Analyse()
        {
            _analysing = true; desk.SetStatusLed(6, true);
            ProceduralAudio.PlayAt(ProceduralAudio.Beep(), transform.position, 0.5f);
            yield return new WaitForSeconds(3.2f);
            if (_subject != null) { _analysed = true; desk.SetStatusLed(7, true); ProceduralAudio.PlayAt(ProceduralAudio.Beep(), transform.position, 0.6f, 20f, 1.4f); Say(GameText.AnalysisDone, 3f); }
            _analysing = false; desk.SetStatusLed(6, false);
        }

        private void Refresh()
        {
            bool show = _power && _subject != null;
            var profile = _subject != null ? _subject.GetDiagnosticProfile() : null;
            bool xrayAnomalous = profile != null ? profile.XRayAnomaly : (_subject != null && _subject.Infected);
            bool ecgAnomalous = profile != null ? profile.EcgAnomaly : (_subject != null && _subject.Infected);
            Apply(_xrayMat, show && _xrayOn, xrayAnomalous ? xrayInfected : xrayHealthy);
            Apply(_bioMat, show && _bioOn, ecgAnomalous ? bioInfected : bioHealthy);
        }

        private static void Apply(Material m, bool on, Texture tex)
        {
            if (tex != null) { m.SetTexture("_BaseMap", tex); m.SetTexture("_EmissionMap", tex); }
            m.SetColor("_EmissionColor", on ? Color.white * 1.5f : Color.black);
            m.SetColor("_BaseColor", on ? Color.white * 0.2f : Color.black);
        }

        private void Update()
        {
            // Gauge needles reflect unlocked desk diagnostics (X-Ray / ECG) rather than leaking hidden ground truth.
            bool deskAnomaly = false;
            if (_analysed && _subject != null)
            {
                var profile = _subject.GetDiagnosticProfile();
                if (profile != null)
                {
                    var q = TestQuotaManager.Instance;
                    bool xrayChecked = _xrayOn || (q != null && q.HasUsedTool(DiagnosticChannel.XRay));
                    bool ecgChecked = _bioOn || (q != null && q.HasUsedTool(DiagnosticChannel.ECG));
                    deskAnomaly = (xrayChecked && profile.XRayAnomaly) || (ecgChecked && profile.EcgAnomaly);
                }
                else
                {
                    deskAnomaly = _subject.Infected;
                }
            }
            float target = deskAnomaly ? 1f : 0f;
            _needleK = Mathf.MoveTowards(_needleK, target, Time.deltaTime * 0.6f);
            float jitter = (_needleK > 0.5f) ? Mathf.Sin(Time.time * 31f) * 2.5f : 0f;
            needleRadiation.localRotation = _nr * Quaternion.Euler(0, 0, -_needleK * 78f + jitter);
            needleAir.localRotation = _na * Quaternion.Euler(0, 0, -_needleK * 52f - jitter);
            needleContainment.localRotation = _nc * Quaternion.Euler(0, 0, -_needleK * 55f + jitter);
        }
    }
}
