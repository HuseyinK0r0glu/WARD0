using System.Collections;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>A miner presented in the quarantine cell. Infected ones twitch, mutter and (if wrongly cleared) ambush the glass.</summary>
    public class MinerSubject : MonoBehaviour
    {
        [SerializeField] private Transform head, armL, armR, body;
        [SerializeField] private Renderer[] eyes;
        [Tooltip("Imported Mixamo rig. Leaves bone rotations and scales to the Animator and hides the body on incineration instead of scaling it away.")]
        [SerializeField] private bool useExternalAnimator;
        [Tooltip("Added after aiming +Z at the glass. The imported FBX faces -Z, so this is 180.")]
        [SerializeField] private float externalFaceYawOffset;

        private bool _infected; private Transform _glass; private float _t, _mutterT, _twitch;
        private Vector3 _home; private bool _leaving;
        private Material _skin; private Transform _foreL, _foreR;
        private static readonly Color VeinIdle = new Color(0.18f, 0.03f, 0.045f);
        private static int _spawned;   // deterministic look rotation: miner n wears look n
        private static readonly int IdleState = Animator.StringToHash("Idle");

        // ambush breach (metres / seconds / degrees)
        private const string GlassName = "ObservationGlass";               // the name MapBuilder gives the pane; used only if no reference was passed in
        private const float DashSeconds = 0.20f, PounceSeconds = 0.38f, StrikeSeconds = 0.22f;
        private const float PerchBack = 0.5f, SillClearance = 0.05f, WallClear = 0.95f, DiveTilt = 35f, LandTilt = 8f;
        private const float StopDistance = 0.85f, BreachMaxWidth = 2.4f, FlickerRadius = 6.5f;
        private static readonly Vector3 SlotHalf = new Vector3(0.24f, 0.45f, 0.30f);   // body-sized gap in the pane's frame: across, up, through
        private static readonly Collider[] SlotHits = new Collider[8];

        /// <summary>
        /// Raised on the frame a wrongly cleared miner bursts through the observation glass, with the centre of the break.
        /// Static: subscribers must unsubscribe when they are destroyed.
        /// </summary>
        public static event System.Action<Vector3> OnAmbushGlassShattered;

        /// <summary>Where and how the miner goes through: the pane (may be null), the middle of the gap, the way out and the pane's sideways axis.</summary>
        private struct Breach { public Transform Glass; public Vector3 Point, Out, Along; public Vector2 Size; public float SillY; }

        private Animator _anim; private MinerSubtleLook _gaze;
        private MinerDiagnosticProfile _diagnosticProfile;
        private MinerUVReveal _uvReveal;

        public bool Infected => _infected;
        public bool IsReady { get; private set; }
        public MinerDiagnosticProfile DiagnosticProfile => GetDiagnosticProfile();

        public MinerDiagnosticProfile GetDiagnosticProfile()
        {
            if (_diagnosticProfile == null) _diagnosticProfile = GetComponent<MinerDiagnosticProfile>();
            return _diagnosticProfile;
        }

        public void Setup(bool infected, Transform glass)
        {
            _infected = infected; _glass = glass; _home = transform.position; _mutterT = Random.Range(2f, 5f);
            int index = _spawned++;
            var look = GetComponent<MinerVariant>(); if (look != null) look.Apply(infected, index);
            EnsureDiagnosticInfrastructure(infected, index);
            if (useExternalAnimator)
            {
                FaceGlass(glass);
                _anim = GetComponentInChildren<Animator>();
                if (_anim != null)
                {
                    _anim.SetFloat("Speed", 0f);
                    StartCoroutine(VaryIdle(index));
                    _gaze = MinerSubtleLook.Attach(gameObject, _anim, externalFaceYawOffset, index);
                }
            }
            if (infected)
            {   // wrong in small ways: arms a little too long, hunched, veins pulsing under the skin (the pulse only if the variant allows cues in triage)
                _skin = look != null && look.ShowInfectionCuesDuringTriage ? look.SkinMaterial : null;
                if (!useExternalAnimator)
                {
                    _foreL = armL != null ? armL.Find("mixamorig:LeftForeArm") : null; _foreR = armR != null ? armR.Find("mixamorig:RightForeArm") : null;
                    var longArm = new Vector3(0.92f, 1.28f, 0.92f); if (_foreL != null) _foreL.localScale = longArm; if (_foreR != null) _foreR.localScale = longArm;
                }
            }
            StartCoroutine(Ready());
        }

        /// <summary>
        /// Aims the root so the face looks at the cell glass. The imported child stays at local identity;
        /// its Animator does not drive that transform (root motion is off). Humanoid clips face +Z, so the offset stays 0.
        /// </summary>
        private void FaceGlass(Transform glass)
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                var child = transform.GetChild(i);
                if (child.GetComponent<Animator>() != null) child.localRotation = Quaternion.identity;
            }
            if (glass == null) return;
            var to = glass.position - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.0001f) return;
            transform.rotation = Quaternion.LookRotation(to.normalized, Vector3.up) * Quaternion.Euler(0f, externalFaceYawOffset, 0f);
        }

        private IEnumerator Ready() { yield return new WaitForSeconds(1.2f); IsReady = true; }

        /// <summary>
        /// Ensures every spawned miner has a deterministic <see cref="MinerDiagnosticProfile"/>, a zero-duplication
        /// <see cref="MinerUVReveal"/> overlay (100% invisible when UV is off), and a non-blocking trigger capsule
        /// so handheld Thermal spherecasts reliably lock onto imported prefabs without altering physics or look-dev.
        /// </summary>
        private void EnsureDiagnosticInfrastructure(bool infected, int spawnIndex)
        {
            _diagnosticProfile = GetComponent<MinerDiagnosticProfile>();
            if (_diagnosticProfile == null) _diagnosticProfile = gameObject.AddComponent<MinerDiagnosticProfile>();
            if (!_diagnosticProfile.IsInitialized) _diagnosticProfile.InitializeDeterministicFallback(infected, spawnIndex);

            _uvReveal = MinerUVReveal.Attach(gameObject, _diagnosticProfile);

            if (GetComponentInChildren<Collider>(true) == null)
            {
                var capsule = gameObject.AddComponent<CapsuleCollider>();
                capsule.isTrigger = true;
                capsule.center = new Vector3(0f, 0.90f, 0f);
                capsule.height = 1.75f;
                capsule.radius = 0.32f;
            }
        }

        /// <summary>
        /// No two miners breathe in step: the idle clip starts at a per-miner phase and runs at a slightly different speed
        /// (0.93-1.07). Deterministic from the spawn index. Waits until the Animator is bound, which can be a frame after the spawn.
        /// </summary>
        private IEnumerator VaryIdle(int index)
        {
            var rng = new System.Random(index * 7919 + 31);
            float phase = (float)rng.NextDouble(), speed = Mathf.Lerp(0.93f, 1.07f, (float)rng.NextDouble());
            for (int i = 0; i < 3 && _anim != null && !_anim.isInitialized; i++) yield return null;
            if (_anim == null || _leaving || !_anim.isInitialized || _anim.runtimeAnimatorController == null) yield break;
            if (_anim.HasState(0, IdleState)) _anim.Play(IdleState, 0, phase);
            _anim.speed = speed;
        }

        /// <summary>Scripted exits (walking out, burning, ambush) run at authored speed and without the idle gaze.</summary>
        private void EndIdle(bool keepGaze)
        {
            if (_anim != null) _anim.speed = 1f;
            if (_gaze != null) { if (keepGaze) _gaze.LockOnTarget(); else _gaze.Release(); }
        }

        private void Update()
        {
            if (_leaving) return;
            _t += Time.deltaTime;
            if (!useExternalAnimator)
            {
                float sway = Mathf.Sin(_t * 1.1f) * (_infected ? 4f : 1.5f);
                if (body != null) body.localRotation = Quaternion.Euler(Mathf.Sin(_t * 0.7f) * 2f + (_infected ? 10f : 0f), 0, sway);
                if (armL != null) armL.localRotation = Quaternion.Euler(8f + Mathf.Sin(_t * 1.3f) * 4f, 0, 6f);
                if (armR != null) armR.localRotation = Quaternion.Euler(8f + Mathf.Sin(_t * 1.1f + 1f) * 4f, 0, -6f);
                if (head != null)
                {
                    float yaw = Mathf.Sin(_t * 0.5f) * 12f; float tilt = 0f;
                    if (_infected)
                    {
                        _twitch -= Time.deltaTime;
                        if (_twitch < 0f) { _twitch = Random.Range(0.4f, 2.2f); head.localRotation = Quaternion.Euler(Random.Range(-14f, 14f), Random.Range(-35f, 35f), Random.Range(-18f, 18f)); }
                        head.localRotation = Quaternion.Slerp(head.localRotation, Quaternion.Euler(0, yaw, tilt), Time.deltaTime * 2.5f);
                    }
                    else head.localRotation = Quaternion.Euler(Mathf.Sin(_t * 0.6f) * 3f, yaw, 0);
                }
            }
            if (_infected)
            {
                if (_skin != null) _skin.SetColor("_EmissionColor", VeinIdle * (0.35f + 0.3f * Mathf.Sin(_t * 5.6f) * Mathf.Sin(_t * 1.9f + 0.6f)));   // slow heartbeat throb
                _mutterT -= Time.deltaTime;
                if (_mutterT < 0f) { _mutterT = Random.Range(5f, 10f); ProceduralAudio.PlayAt(ProceduralAudio.Whisper(), transform.position + Vector3.up * 1.5f, 0.35f, 12f, Random.Range(0.7f, 0.95f)); }
            }
        }

        public IEnumerator Release()
        {
            _leaving = true; EndIdle(false);
            Vector3 start = transform.position;
            Vector3 end = start + transform.right * 6f;
            Vector3 flat = end - start;
            flat.y = 0f;
            var anim = useExternalAnimator ? GetComponentInChildren<Animator>() : null;
            if (useExternalAnimator && flat.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
            if (anim != null) anim.SetFloat("Speed", 1f);
            float t = 0f;
            while (t < 3.5f)
            {
                t += Time.deltaTime;
                transform.position = Vector3.Lerp(start, end, t / 3.5f);
                if (!useExternalAnimator && flat.sqrMagnitude > 0.0001f)
                    transform.forward = Vector3.Slerp(transform.forward, flat.normalized, Time.deltaTime * 3f);
                yield return null;
            }
            if (anim != null) anim.SetFloat("Speed", 0f);
            Destroy(gameObject);
        }

        public IEnumerator Burn()
        {
            _leaving = true; EndIdle(false);
            if (useExternalAnimator)
            {
                var anim = GetComponentInChildren<Animator>();
                if (anim != null) anim.SetTrigger("Burn");
                yield return new WaitForSeconds(2f);
                Destroy(gameObject);
                yield break;
            }
            float t = 0f; var rends = GetComponentsInChildren<Renderer>();
            foreach (var r in rends) foreach (var m in r.materials)
            {
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", m.GetColor("_BaseColor") * 0.25f);
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", Color.black);   // veins and eyes go dark
            }
            while (t < 2.6f)
            {
                t += Time.deltaTime;
                if (body != null) body.localRotation = Quaternion.Euler(Mathf.Sin(t * 18f) * 6f, 0, Mathf.Sin(t * 14f) * 8f);
                transform.localScale = Vector3.one * Mathf.Lerp(1f, 0.05f, Mathf.Clamp01((t - 1.2f) / 1.4f));
                yield return null;
            }
            Destroy(gameObject);
        }

        /// <summary>
        /// Wrongly cleared: the infection takes over in front of the glass. It seizes up and its veins flare, the arms unfold and stretch,
        /// the head twists past what a neck should do. Then, in well under a second and without taking the camera: it dashes to the
        /// observation glass, the pane bursts (shards, dust, screen shake, red flash) and it comes through the gap onto the player.
        /// The shift fails when this routine returns; every stage is timed, so it always returns.
        /// </summary>
        public IEnumerator Ambush()
        {
            _leaving = true; EndIdle(true);
            var player = FindFirstObjectByType<PlayerController>(); var hud = FindFirstObjectByType<HudOverlay>();
            // vein and eye flare only if the variant allows infection cues on ambush; otherwise skin stays null and every glow line below is skipped
            var look = GetComponent<MinerVariant>(); bool cues = look != null && look.BeginAmbushCues(); var skin = cues ? look.SkinMaterial : null;
            bool pose = !useExternalAnimator;
            Transform foreL = pose && armL != null ? armL.Find("mixamorig:LeftForeArm") : null, foreR = pose && armR != null ? armR.Find("mixamorig:RightForeArm") : null;
            Vector3 headPos = transform.position + Vector3.up * 1.5f;
            var eyeCol = new Color(0.42f, 0.02f, 0.015f); var veinHot = new Color(0.55f, 0.05f, 0.08f);
            if (cues) foreach (var e in eyes) if (e != null) { e.material.SetColor("_EmissionColor", eyeCol); }
            ProceduralAudio.PlayAt(ProceduralAudio.Growl(), headPos, 1f, 25f, 0.6f);

            // 1. seize up: violent twitching, veins flaring
            float t = 0f;
            while (t < 0.9f)
            {
                t += Time.deltaTime; float k = t / 0.9f;
                if (skin != null) skin.SetColor("_EmissionColor", veinHot * (k * (0.6f + 0.4f * Mathf.Sign(Mathf.Sin(t * 60f)))));
                if (pose && body != null) body.localRotation = Quaternion.Euler(Random.Range(-6f, 6f) * k, Random.Range(-8f, 8f) * k, Random.Range(-7f, 7f) * k);
                if (pose && head != null && Time.frameCount % 3 == 0) head.localRotation = Quaternion.Euler(Random.Range(-25f, 25f), Random.Range(-55f, 55f), Random.Range(-30f, 30f));
                if (player != null) player.Shake(0.01f + 0.015f * k, 0.15f);
                yield return null;
            }
            // 2. unfold: arms rise and stretch, spine hunches, head cranks back and sideways
            ProceduralAudio.PlayAt(ProceduralAudio.Growl(), headPos, 1f, 25f, 0.5f);
            t = 0f; const float unfold = 0.6f;
            while (t < unfold)
            {
                t += Time.deltaTime; float k = Mathf.SmoothStep(0f, 1f, t / unfold);
                if (pose && body != null) body.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 28f, k) + Random.Range(-2f, 2f), 0f, Mathf.Sin(t * 30f) * 3f);
                if (pose && armL != null) armL.localRotation = Quaternion.Euler(Mathf.Lerp(8f, -75f, k), 0f, Mathf.Lerp(6f, 25f, k));
                if (pose && armR != null) armR.localRotation = Quaternion.Euler(Mathf.Lerp(8f, -75f, k), 0f, Mathf.Lerp(-6f, -25f, k));
                var stretch = new Vector3(Mathf.Lerp(1f, 0.8f, k), Mathf.Lerp(1f, 1.9f, k), Mathf.Lerp(1f, 0.8f, k));
                if (foreL != null) foreL.localScale = stretch; if (foreR != null) foreR.localScale = stretch;
                if (pose && head != null) head.localRotation = Quaternion.Euler(Mathf.Lerp(0f, -32f, k), Mathf.Lerp(0f, 58f, k), Mathf.Lerp(0f, 34f, k)) * Quaternion.Euler(Random.Range(-1.5f, 1.5f), 0f, 0f);
                if (skin != null) skin.SetColor("_EmissionColor", veinHot * (0.8f + 0.2f * Mathf.Sin(t * 50f)));
                yield return null;
            }
            // 3. through the glass and onto the player
            yield return BreachAndPounce(player, hud, skin, veinHot, pose);
        }

        /// <summary>
        /// Dash (<see cref="DashSeconds"/>): turn and throw itself from where it stands to just behind the pane, rising to
        /// the sill, while the nearest cell lights stutter. Shatter (one frame): the pane's renderer and collider are switched
        /// off for this run only, the shards and dust fire toward the booth, <see cref="OnAmbushGlassShattered"/> is raised,
        /// the screen shakes and flashes. Pounce (<see cref="PounceSeconds"/>): out through the gap, over the sill and down
        /// in front of the player, stopping short of the camera. Strike (<see cref="StrikeSeconds"/>): the hit; the caller then
        /// fails the shift. The miner is moved by its transform on a clock, never by physics, so furniture cannot hold it up.
        /// </summary>
        private IEnumerator BreachAndPounce(PlayerController player, HudOverlay hud, Material skin, Color veinHot, bool pose)
        {
            Vector3 start = transform.position, heading = BodyForward();
            float floorY = player != null ? player.transform.position.y : start.y;
            var b = FindBreach(start, player != null ? player.transform.position : start + heading * 4f, heading);
            float vaultY = Mathf.Max(start.y, b.SillY + SillClearance);
            Vector3 perch = b.Point - b.Out * PerchBack; perch.y = vaultY;
            var cam = Camera.main; float stopDist = StopDistance + (cam != null ? cam.nearClipPlane : 0.1f);

            // --- dash to the pane
            if (_anim != null) _anim.SetFloat("Speed", 1f);
            if (pose)
            {
                if (armL != null) armL.localRotation = Quaternion.Euler(-95f, 0f, 14f); if (armR != null) armR.localRotation = Quaternion.Euler(-95f, 0f, -14f);
                if (body != null) body.localRotation = Quaternion.Euler(30f, 0f, 0f); if (head != null) head.localRotation = Quaternion.Euler(10f, 0f, 0f);
            }
            Light flickA, flickB; float baseA, baseB;
            NearestLights(start + Vector3.up * 2f, out flickA, out baseA, out flickB, out baseB);
            float t = 0f;
            while (t < DashSeconds)
            {
                float dt = Time.deltaTime; t += dt; float k = Mathf.Clamp01(t / DashSeconds), rise = Mathf.SmoothStep(0f, 1f, (k - 0.4f) / 0.6f);
                var p = Vector3.Lerp(start, perch, k * k); p.y = Mathf.Lerp(start.y, vaultY, rise);
                transform.position = p;
                Face(b.Out, DiveTilt * rise, 900f * dt);
                if (dt > 0f)
                {   // hard stutter: mostly almost out, now and then half
                    if (flickA != null) flickA.intensity = baseA * (Random.value < 0.6f ? 0.06f : 0.5f);
                    if (flickB != null) flickB.intensity = baseB * (Random.value < 0.6f ? 0.06f : 0.5f);
                }
                if (skin != null) skin.SetColor("_EmissionColor", veinHot * (1f + 0.5f * k));
                yield return null;
            }
            if (flickA != null) flickA.intensity = baseA; if (flickB != null) flickB.intensity = baseB;

            // --- the pane bursts (this frame)
            Material glassMat = null;
            if (b.Glass != null)
            {   // runtime only: nothing is destroyed and the scene asset is untouched; a reload brings the pane back
                var rend = b.Glass.GetComponent<Renderer>(); if (rend != null) { glassMat = rend.sharedMaterial; rend.enabled = false; }
                foreach (var c in b.Glass.GetComponents<Collider>()) c.enabled = false;
            }
            GlassShatterBurst.Spawn(b.Point, b.Out, new Vector2(Mathf.Min(b.Size.x, BreachMaxWidth), b.Size.y), glassMat, floorY);
            OnAmbushGlassShattered?.Invoke(b.Point);   // TODO(audio): glass shatter SFX - subscribe here; the clank below is the old impact placeholder
            ProceduralAudio.PlayAt(ProceduralAudio.Clank(), b.Point, 1f, 25f, 1.2f);
            ProceduralAudio.PlayAt(ProceduralAudio.Growl(), b.Point, 1f, 25f, 0.8f);
            if (player != null) player.Shake(0.09f, 0.7f);
            if (hud != null) hud.Flash(new Color(0.7f, 0.02f, 0.02f), 0.45f);
            if (_anim != null) _anim.SetTrigger("Lunge");

            // --- pounce through the gap
            Vector3 from = transform.position, stop = StopPoint(player, from, b, stopDist, floorY);
            // something low between the window and the player (the desk): stay in the air for longer instead of wading through it
            Vector3 probeA = b.Point + b.Out * 0.8f, probeB = stop; probeA.y = probeB.y = floorY + 0.45f;
            bool blocked = Physics.Linecast(probeA, probeB, out var hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && !hit.transform.IsChildOf(transform);
            t = 0f;
            while (t < PounceSeconds)
            {
                float dt = Time.deltaTime; t += dt; float k = Mathf.Clamp01(t / PounceSeconds), e = 1f - (1f - k) * (1f - k);   // explosive start, short brake
                stop = StopPoint(player, from, b, stopDist, floorY);                                                           // the player may still be moving
                var p = Vector3.Lerp(from, stop, e);
                float total = Flat(stop - from).magnitude, clear = blocked ? Mathf.Max(WallClear, total * 0.6f) : WallClear;
                float drop = total > clear + 0.05f ? Mathf.SmoothStep(0f, 1f, (total * e - clear) / (total - clear)) : e;     // level until past the wall, then down
                p.y = Mathf.Lerp(vaultY, stop.y, drop);
                transform.position = p;
                var to = Flat(stop - p);
                Face(to.sqrMagnitude > 0.01f ? to : b.Out, Mathf.Lerp(DiveTilt, LandTilt, drop), 1200f * dt);
                if (skin != null) skin.SetColor("_EmissionColor", veinHot * 1.5f);
                yield return null;
            }
            transform.position = stop;

            // --- strike
            if (player != null) player.Shake(0.12f, 0.4f);
            t = 0f;
            while (t < StrikeSeconds)
            {
                t += Time.deltaTime; float swing = Mathf.Abs(Mathf.Sin(t / StrikeSeconds * Mathf.PI));
                if (pose && armL != null) armL.localRotation = Quaternion.Euler(-95f + swing * 40f, 0f, 14f); if (pose && armR != null) armR.localRotation = Quaternion.Euler(-95f + swing * 40f, 0f, -14f);
                if (pose && body != null) body.localRotation = Quaternion.Euler(30f + swing * 10f, 0f, 0f);
                if (skin != null) skin.SetColor("_EmissionColor", veinHot * (1f + 0.5f * swing));
                yield return null;
            }
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        /// <summary>The way the body faces on the floor plane (the root may carry the model's yaw offset).</summary>
        private Vector3 BodyForward()
        {
            var f = Flat(transform.rotation * Quaternion.Euler(0f, -externalFaceYawOffset, 0f) * Vector3.forward);
            return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
        }

        /// <summary>Turns the root toward <paramref name="dir"/> (floor plane) with a forward lean of <paramref name="tilt"/> degrees, by at most <paramref name="maxDegrees"/>.</summary>
        private void Face(Vector3 dir, float tilt, float maxDegrees)
        {
            dir = Flat(dir); if (dir.sqrMagnitude < 0.0001f) return;
            var want = Quaternion.LookRotation(dir.normalized, Vector3.up) * Quaternion.Euler(tilt, 0f, 0f) * Quaternion.Euler(0f, externalFaceYawOffset, 0f);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, want, maxDegrees);
        }

        /// <summary>
        /// Where the pounce ends: on the floor in front of the player, <paramref name="stopDist"/> short of them on the side the
        /// miner comes from, so it never enters the camera's near plane. Never back inside the window wall.
        /// </summary>
        private static Vector3 StopPoint(PlayerController player, Vector3 from, Breach b, float stopDist, float floorY)
        {
            Vector3 stop;
            if (player == null) stop = b.Point + b.Out * 2f;
            else
            {
                var pp = player.transform.position; var back = Flat(from - pp);
                stop = pp + (back.sqrMagnitude > 0.01f ? back.normalized : -b.Out) * stopDist;
            }
            float past = Vector3.Dot(Flat(stop - b.Point), b.Out);
            if (past < 0.75f) stop += b.Out * (0.75f - past);
            stop.y = floorY;
            return stop;
        }

        /// <summary>
        /// Finds the observation glass without touching the scene: the reference the shift passed in, else the object MapBuilder
        /// names <see cref="GlassName"/>, else whatever called "glass" lies on the line to the player. Then picks the spot to go
        /// through: where that line crosses the pane, moved sideways to the nearest gap a body fits (the window has uprights).
        /// With no glass at all it returns a guessed break point halfway to the player, so the ambush still plays.
        /// </summary>
        private Breach FindBreach(Vector3 start, Vector3 aim, Vector3 heading)
        {
            Vector3 chest = start + Vector3.up * 1.2f, aimChest = aim + Vector3.up * 1.2f;
            var glass = _glass;
            if (glass == null) { var named = GameObject.Find(GlassName); if (named != null) glass = named.transform; }
            if (glass == null && Physics.Linecast(chest, aimChest, out var hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && hit.collider.name.IndexOf("glass", System.StringComparison.OrdinalIgnoreCase) >= 0) glass = hit.collider.transform;

            var toAim = Flat(aim - start); if (toAim.sqrMagnitude < 0.01f) toAim = heading; toAim.Normalize();
            var normal = glass != null ? Flat(glass.forward) : Vector3.zero;
            if (glass == null || normal.sqrMagnitude < 0.01f)
            {
                var mid = Vector3.Lerp(start, aim, 0.5f); mid.y = start.y + 1.5f;
                return new Breach { Glass = glass, Point = mid, Out = toAim, Along = Vector3.Cross(Vector3.up, toAim), Size = new Vector2(1.6f, 1.4f), SillY = start.y - SillClearance };
            }
            normal.Normalize();
            var rend = glass.GetComponent<Renderer>();
            Vector3 centre = rend != null ? rend.bounds.center : glass.position;
            Vector3 outDir = Vector3.Dot(start - centre, normal) > 0f ? -normal : normal;   // away from the miner's side
            Vector3 along = Vector3.Cross(Vector3.up, outDir);
            Vector2 size;
            if (rend != null) { var bs = rend.bounds.size; size = new Vector2(Mathf.Abs(along.x) * bs.x + Mathf.Abs(along.z) * bs.z, bs.y); }
            else { var ls = glass.lossyScale; size = new Vector2(Mathf.Abs(ls.x), Mathf.Abs(ls.y)); }

            float denom = Vector3.Dot(aimChest - chest, outDir);
            Vector3 cross = denom > 0.01f ? chest + (aimChest - chest) * Mathf.Clamp01(Vector3.Dot(centre - chest, outDir) / denom) : chest;
            float limit = Mathf.Max(0f, size.x * 0.5f - SlotHalf.x - 0.1f);
            float u = Mathf.Clamp(Vector3.Dot(cross - centre, along), -limit, limit);
            var rot = Quaternion.LookRotation(outDir, Vector3.up);
            for (int i = 0; i <= 16; i++)
            {   // 0, -0.12, +0.12, -0.24 ... : the nearest free gap to the straight line
                float c = u + ((i + 1) / 2) * 0.12f * ((i & 1) == 0 ? 1f : -1f);
                if (Mathf.Abs(c) > limit) continue;
                if (SlotFree(centre + along * c, rot, glass)) { u = c; break; }
            }
            return new Breach { Glass = glass, Point = centre + along * u, Out = outDir, Along = along, Size = size, SillY = centre.y - size.y * 0.5f };
        }

        /// <summary>True when nothing solid except the pane itself (and this miner) occupies a body-sized box through the pane at <paramref name="centre"/>.</summary>
        private bool SlotFree(Vector3 centre, Quaternion rot, Transform glass)
        {
            int n = Physics.OverlapBoxNonAlloc(centre, SlotHalf, SlotHits, rot, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var tr = SlotHits[i].transform;
                if (!tr.IsChildOf(glass) && !tr.IsChildOf(transform)) return false;
            }
            return true;
        }

        /// <summary>The two closest lit, non-directional lights within <see cref="FlickerRadius"/> (the cell's panels) and their current intensities.</summary>
        private void NearestLights(Vector3 around, out Light a, out float baseA, out Light b, out float baseB)
        {
            a = b = null; baseA = baseB = 0f; float dA = FlickerRadius * FlickerRadius, dB = dA;
            var all = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                var l = all[i]; if (!l.enabled || l.type == LightType.Directional || l.transform.IsChildOf(transform)) continue;
                float d = (l.transform.position - around).sqrMagnitude;
                if (d < dA) { b = a; dB = dA; a = l; dA = d; } else if (d < dB) { b = l; dB = d; }
            }
            if (a != null) baseA = a.intensity; if (b != null) baseB = b.intensity;
        }
    }
}
