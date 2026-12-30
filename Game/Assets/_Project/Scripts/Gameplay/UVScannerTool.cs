using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Handheld Vintage Mine Inspection / Wood's UV Lamp. Toggled with <c>LMB</c>, animates its physical
    /// top mechanical toggle switch, plays a ~0.25s vintage fluorescent/UV starter double-flicker before
    /// stabilizing, emits a muted grounded violet-indigo URP <see cref="LightType.Spot"/> beam (no neon
    /// bloom), and broadcasts global shader uniforms (<c>_UVLightPos</c>, <c>_UVLightDir</c>,
    /// <c>_UVLightParams</c>) every frame to drive <c>Ward0/UVReveal</c> hidden anomalies on all 10 miners.
    /// </summary>
    public class UVScannerTool : HandheldToolBase
    {
        private static readonly int UVLightPosId = Shader.PropertyToID("_UVLightPos");
        private static readonly int UVLightDirId = Shader.PropertyToID("_UVLightDir");
        private static readonly int UVLightParamsId = Shader.PropertyToID("_UVLightParams");

        private const float StarterDuration = 0.255f;

        [Header("UV Beam Settings")]
        [SerializeField] private Transform emitterAnchor;
        [SerializeField] private Renderer lensRenderer;
        [SerializeField] private Transform toggleSwitchPivot;
        [SerializeField] private bool holdToOperate = false;
        [SerializeField] private Color uvLightColor = new Color(0.32f, 0.13f, 0.66f);
        [SerializeField] private float uvIntensity = 8.2f;
        [SerializeField] private float uvRange = 5.6f;
        [SerializeField, Range(12f, 65f)] private float outerSpotAngle = 36f;
        [SerializeField, Range(5f, 45f)] private float innerSpotAngle = 16f;
        [SerializeField] private float convergenceDistance = 2.0f;

        /// <summary>Audio/telemetry hook raised whenever the UV inspection beam toggles on or off.</summary>
        public static event Action<bool> OnUVToggled;

        private Light _spotLight;
        private Material _lensMat;
        private GameObject _coneObj;
        private Material _coneMat;
        private bool _beamOn;
        private float _activeIntensity;
        private bool _starterActive;
        private float _starterTimer;
        private float _switchAngle = -28f;
        private bool _isSlideSwitch;
        private Vector3 _switchRestPos;
        private float _switchSlide01;

        private static readonly Color LensOffEmission = new Color(0.03f, 0.015f, 0.07f);
        private static readonly Color LensOnEmission = new Color(0.34f, 0.13f, 0.88f); // muted grounded violet, zero neon bloom

        public override string HeldControlHint => GameText.ToolHintUV;
        public bool IsBeamOn => _beamOn;

        /// <summary>Zeros all global UV uniforms so hidden anomalies are 100% invisible when UV is off.</summary>
        public static void ResetGlobalUVUniforms()
        {
            Shader.SetGlobalVector(UVLightPosId, Vector4.zero);
            Shader.SetGlobalVector(UVLightDirId, new Vector4(0f, 0f, 1f, 0f));
            Shader.SetGlobalVector(UVLightParamsId, new Vector4(1f, 1f, 1f, 0f));
        }

        protected override void Awake()
        {
            base.Awake();
            EnsureBeamHardware();
            SetBeamState(false, false);
            ApplySwitchPose(true);
        }

        private void OnEnable()
        {
            if (TestQuotaManager.Instance != null) TestQuotaManager.Instance.OnMinerCaseStarted += HandleNewMinerCase;
        }

        private void OnDisable()
        {
            if (TestQuotaManager.Instance != null) TestQuotaManager.Instance.OnMinerCaseStarted -= HandleNewMinerCase;
            if (_beamOn || _activeIntensity > 0f)
            {
                _beamOn = false;
                _starterActive = false;
                _activeIntensity = 0f;
                ApplyBeamVisuals();
                ResetGlobalUVUniforms();
            }
        }

        private void HandleNewMinerCase(string characterId, int quotaLimit)
        {
            if (_beamOn) SetBeamState(false, false);
        }

        private void OnDestroy()
        {
            if (_lensMat != null) Destroy(_lensMat);
            if (_coneMat != null) Destroy(_coneMat);
            ResetGlobalUVUniforms();
        }

        public void BindRuntimeParts(Transform nozzle, Renderer lens, Transform switchPivot = null, Material directLensMat = null, bool isSlideSwitch = false)
        {
            emitterAnchor = nozzle;
            lensRenderer = lens;
            if (directLensMat != null) _lensMat = directLensMat;
            if (switchPivot != null)
            {
                toggleSwitchPivot = switchPivot;
                _isSlideSwitch = isSlideSwitch;
                _switchRestPos = switchPivot.localPosition;
            }
            EnsureBeamHardware();
            ApplyBeamVisuals();
            ApplySwitchPose(true);
        }

        private void EnsureBeamHardware()
        {
            if (emitterAnchor == null)
            {
                var found = transform.Find("UVNozzle");
                if (found != null) emitterAnchor = found;
                else
                {
                    var g = new GameObject("UVNozzle");
                    g.transform.SetParent(transform, false);
                    g.transform.localPosition = new Vector3(0f, 0f, 0.12f);
                    emitterAnchor = g.transform;
                }
            }

            if (_spotLight == null)
            {
                _spotLight = emitterAnchor.GetComponent<Light>();
                if (_spotLight == null) _spotLight = emitterAnchor.gameObject.AddComponent<Light>();
                _spotLight.type = LightType.Spot;
                _spotLight.color = uvLightColor;
                _spotLight.intensity = uvIntensity;
                _spotLight.range = uvRange;
                _spotLight.spotAngle = outerSpotAngle;
                _spotLight.innerSpotAngle = innerSpotAngle;
                _spotLight.shadows = LightShadows.Soft;
                _spotLight.enabled = false;
            }

            if (lensRenderer != null && _lensMat == null && lensRenderer.sharedMaterial != null)
            {
                _lensMat = new Material(lensRenderer.sharedMaterial);
                lensRenderer.sharedMaterial = _lensMat;
            }

            if (_coneObj == null)
            {
                BuildSubtleVolumetricCone();
            }
        }

        private void BuildSubtleVolumetricCone()
        {
            _coneObj = new GameObject("UVBeamCone");
            _coneObj.transform.SetParent(emitterAnchor, false);
            _coneObj.transform.localPosition = Vector3.zero;
            _coneObj.transform.localRotation = Quaternion.identity;
            _coneObj.layer = IgnoreRaycastLayer;

            var mf = _coneObj.AddComponent<MeshFilter>();
            mf.sharedMesh = BuildConeMesh(0.026f, Mathf.Tan(outerSpotAngle * 0.5f * Mathf.Deg2Rad) * 1.55f, 1.55f, 20);

            var mr = _coneObj.AddComponent<MeshRenderer>();
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null)
            {
                _coneMat = new Material(shader);
                _coneMat.SetFloat("_Surface", 1f);
                _coneMat.SetFloat("_Blend", 0f);
                _coneMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                _coneMat.SetFloat("_DstBlend", (float)BlendMode.One);
                _coneMat.SetFloat("_ZWrite", 0f);
                _coneMat.SetFloat("_Cull", (float)CullMode.Off);
                _coneMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _coneMat.SetOverrideTag("RenderType", "Transparent");
                _coneMat.renderQueue = (int)RenderQueue.Transparent + 10;
                _coneMat.SetColor("_BaseColor", new Color(0.28f, 0.12f, 0.62f, 0.024f));
                mr.sharedMaterial = _coneMat;
            }
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _coneObj.SetActive(false);
        }

        private static Mesh BuildConeMesh(float rNear, float rFar, float length, int segs)
        {
            var m = new Mesh { name = "UVConeMesh" };
            var verts = new Vector3[segs * 2];
            var tris = new int[segs * 6];
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                verts[i] = new Vector3(ca * rNear, sa * rNear, 0.01f);
                verts[segs + i] = new Vector3(ca * rFar, sa * rFar, length);

                int next = (i + 1) % segs;
                int t = i * 6;
                tris[t] = i;
                tris[t + 1] = segs + i;
                tris[t + 2] = segs + next;
                tris[t + 3] = i;
                tris[t + 4] = segs + next;
                tris[t + 5] = next;
            }
            m.vertices = verts;
            m.triangles = tris;
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        protected override void OnPickedUp()
        {
            if (TestQuotaManager.Instance != null)
            {
                TestQuotaManager.Instance.OnMinerCaseStarted -= HandleNewMinerCase;
                TestQuotaManager.Instance.OnMinerCaseStarted += HandleNewMinerCase;
            }
            SetBeamState(false, false);
        }

        protected override void OnReturned()
        {
            SetBeamState(false, _beamOn);
            _starterActive = false;
            _activeIntensity = 0f;
            ApplySwitchPose(true);
            ResetGlobalUVUniforms();
        }

        public override void TickHeld(float dt, bool operatePressed, bool operateHeld, bool operateReleased)
        {
            if (holdToOperate)
            {
                bool want = operateHeld && !IsTransitioning;
                if (want != _beamOn) SetBeamState(want, true);
            }
            else
            {
                if (operatePressed && !IsTransitioning) SetBeamState(!_beamOn, true);
            }

            // Aim emitter gently toward the player's crosshair focus point so UV beam aligns with look direction.
            Transform cam = Controller != null ? Controller.CameraTransform : (Camera.main != null ? Camera.main.transform : null);
            if (cam != null && emitterAnchor != null)
            {
                Vector3 aimPoint = cam.position + cam.forward * convergenceDistance;
                Vector3 toAim = aimPoint - emitterAnchor.position;
                if (toAim.sqrMagnitude > 0.01f)
                    emitterAnchor.rotation = Quaternion.LookRotation(toAim.normalized, cam.up);
            }

            // Evaluate vintage ~0.25s fluorescent/UV starter double-flicker curve when turned ON.
            if (_beamOn)
            {
                if (_starterActive)
                {
                    _starterTimer += dt;
                    _activeIntensity = EvaluateStarterCurve(_starterTimer);
                    if (_starterTimer >= StarterDuration)
                    {
                        _starterActive = false;
                        _activeIntensity = 1f;
                    }
                }
                else
                {
                    // Tiny authentic 60 Hz ballast hum modulation once stabilized.
                    float hum = 1f + Mathf.Sin(Time.time * 47f) * 0.012f;
                    _activeIntensity = Mathf.Clamp01(hum);
                }
            }
            else
            {
                _starterActive = false;
                _activeIntensity = Mathf.MoveTowards(_activeIntensity, 0f, dt * 14f);
            }

            ApplySwitchPose(false, dt);
            ApplyBeamVisuals();
            BroadcastGlobalUVUniforms();
        }

        /// <summary>
        /// Deterministic ~0.25s vintage Wood's lamp starter envelope:
        /// Strike #1 -> brief dark drop -> Strike #2 -> dip -> warm-up stabilize.
        /// </summary>
        private static float EvaluateStarterCurve(float t)
        {
            if (t < 0.045f) return Mathf.Lerp(0.15f, 0.72f, t / 0.045f);
            if (t < 0.095f) return 0.06f;
            if (t < 0.145f) return Mathf.Lerp(0.25f, 0.90f, (t - 0.095f) / 0.050f);
            if (t < 0.185f) return 0.18f;
            float u = Mathf.Clamp01((t - 0.185f) / (StarterDuration - 0.185f));
            return Mathf.SmoothStep(0.32f, 1f, u);
        }

        private void ApplySwitchPose(bool instant, float dt = 0f)
        {
            if (toggleSwitchPivot == null) return;
            if (_isSlideSwitch)
            {
                float target01 = _beamOn ? 1f : 0f;
                _switchSlide01 = instant ? target01 : Mathf.MoveTowards(_switchSlide01, target01, dt * 12f);
                toggleSwitchPivot.localPosition = _switchRestPos + new Vector3(0f, 0f, _switchSlide01 * 0.008f);
                return;
            }
            float target = _beamOn ? 28f : -28f;
            _switchAngle = instant ? target : Mathf.MoveTowards(_switchAngle, target, dt * 420f);
            toggleSwitchPivot.localRotation = Quaternion.Euler(_switchAngle, 0f, 0f);
        }

        private void SetBeamState(bool on, bool fireEvent)
        {
            if (on && TestQuotaManager.Instance != null && TestQuotaManager.Instance.HasActiveMiner)
            {
                if (!TestQuotaManager.Instance.TryUseTool(DiagnosticChannel.UV))
                {
                    _beamOn = false;
                    _starterActive = false;
                    _activeIntensity = 0f;
                    ApplyBeamVisuals();
                    ResetGlobalUVUniforms();
                    return;
                }
            }

            _beamOn = on;
            if (on)
            {
                _starterActive = true;
                _starterTimer = 0f;
                _activeIntensity = EvaluateStarterCurve(0f);
            }
            else
            {
                _starterActive = false;
                _activeIntensity = 0f;
            }

            ApplyBeamVisuals();
            BroadcastGlobalUVUniforms();

            if (fireEvent)
            {
                ProceduralAudio.Play2D(ProceduralAudio.UVSwitchSnap(_beamOn), 0.32f);
                if (_beamOn) ProceduralAudio.Play2D(ProceduralAudio.UVStarterCrackle(), 0.24f);
                if (Controller != null)
                    Controller.TriggerRecoil(
                        new Vector3(0f, on ? -0.006f : -0.003f, 0.007f),
                        new Vector3(on ? -2.8f : -1.5f, 0.5f, on ? -1.4f : 1.0f));
                OnUVToggled?.Invoke(_beamOn);
            }
        }

        private void ApplyBeamVisuals()
        {
            if (_spotLight != null)
            {
                _spotLight.enabled = _activeIntensity > 0.001f;
                _spotLight.color = uvLightColor;
                _spotLight.intensity = uvIntensity * _activeIntensity;
                _spotLight.range = uvRange;
                _spotLight.spotAngle = outerSpotAngle;
                _spotLight.innerSpotAngle = innerSpotAngle;
            }

            if (_coneObj != null)
            {
                bool showCone = _activeIntensity > 0.02f;
                if (_coneObj.activeSelf != showCone) _coneObj.SetActive(showCone);
                if (_coneMat != null && showCone)
                    _coneMat.SetColor("_BaseColor", new Color(0.28f, 0.12f, 0.62f, 0.024f * _activeIntensity));
            }

            if (_lensMat != null)
            {
                _lensMat.EnableKeyword("_EMISSION");
                _lensMat.SetColor("_EmissionColor", Color.Lerp(LensOffEmission, LensOnEmission, _activeIntensity));
            }
        }

        private void BroadcastGlobalUVUniforms()
        {
            if (_activeIntensity <= 0.001f || emitterAnchor == null)
            {
                ResetGlobalUVUniforms();
                return;
            }

            Vector3 pos = emitterAnchor.position;
            Vector3 dir = emitterAnchor.forward.normalized;
            float cosOuter = Mathf.Cos(outerSpotAngle * 0.5f * Mathf.Deg2Rad);
            float cosInner = Mathf.Cos(innerSpotAngle * 0.5f * Mathf.Deg2Rad);

            Shader.SetGlobalVector(UVLightPosId, new Vector4(pos.x, pos.y, pos.z, 1f));
            Shader.SetGlobalVector(UVLightDirId, new Vector4(dir.x, dir.y, dir.z, 0f));
            Shader.SetGlobalVector(UVLightParamsId, new Vector4(cosOuter, cosInner, uvRange, _activeIntensity));
        }
    }
}
