using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Handheld UV Inspection Light. Toggled with <c>LMB</c>, emits a muted deep violet-indigo URP
    /// <see cref="LightType.Spot"/> beam + subtle volumetric cone feel, and broadcasts global shader
    /// uniforms (<c>_UVLightPos</c>, <c>_UVLightDir</c>, <c>_UVLightParams</c>) every frame to drive
    /// <c>Ward0/UVReveal</c> hidden anomalies on all 10 miners.
    /// </summary>
    public class UVScannerTool : HandheldToolBase
    {
        private static readonly int UVLightPosId = Shader.PropertyToID("_UVLightPos");
        private static readonly int UVLightDirId = Shader.PropertyToID("_UVLightDir");
        private static readonly int UVLightParamsId = Shader.PropertyToID("_UVLightParams");

        [Header("UV Beam Settings")]
        [SerializeField] private Transform emitterAnchor;
        [SerializeField] private Renderer lensRenderer;
        [SerializeField] private bool holdToOperate = false;
        [SerializeField] private Color uvLightColor = new Color(0.36f, 0.14f, 0.78f);
        [SerializeField] private float uvIntensity = 9.5f;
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

        private static readonly Color LensOffEmission = new Color(0.05f, 0.02f, 0.12f);
        private static readonly Color LensOnEmission = new Color(0.46f, 0.16f, 1.35f);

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
                _activeIntensity = 0f;
                ApplyBeamVisuals();
                ResetGlobalUVUniforms();
            }
        }

        private void HandleNewMinerCase(string characterId, int quotaLimit)
        {
            // Automatically shut off UV when a new miner enters so previous UV state cannot leak the next miner for free.
            if (_beamOn) SetBeamState(false, false);
        }

        private void OnDestroy()
        {
            if (_lensMat != null) Destroy(_lensMat);
            if (_coneMat != null) Destroy(_coneMat);
            ResetGlobalUVUniforms();
        }

        public void BindRuntimeParts(Transform nozzle, Renderer lens)
        {
            emitterAnchor = nozzle;
            lensRenderer = lens;
            EnsureBeamHardware();
            ApplyBeamVisuals();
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

        /// <summary>Creates a subtle translucent cone shell for an analog-industrial UV beam feel in dusty air.</summary>
        private void BuildSubtleVolumetricCone()
        {
            _coneObj = new GameObject("UVBeamCone");
            _coneObj.transform.SetParent(emitterAnchor, false);
            _coneObj.transform.localPosition = Vector3.zero;
            _coneObj.transform.localRotation = Quaternion.identity;
            _coneObj.layer = IgnoreRaycastLayer;

            var mf = _coneObj.AddComponent<MeshFilter>();
            mf.sharedMesh = BuildConeMesh(0.028f, Mathf.Tan(outerSpotAngle * 0.5f * Mathf.Deg2Rad) * 1.65f, 1.65f, 20);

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
                _coneMat.SetColor("_BaseColor", new Color(0.32f, 0.14f, 0.72f, 0.032f));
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
            _activeIntensity = 0f;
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

            float target = _beamOn ? 1f : 0f;
            _activeIntensity = Mathf.MoveTowards(_activeIntensity, target, dt * 10f);

            ApplyBeamVisuals();
            BroadcastGlobalUVUniforms();
        }

        private void SetBeamState(bool on, bool fireEvent)
        {
            if (on && TestQuotaManager.Instance != null && TestQuotaManager.Instance.HasActiveMiner)
            {
                if (!TestQuotaManager.Instance.TryUseTool(DiagnosticChannel.UV))
                {
                    _beamOn = false;
                    _activeIntensity = 0f;
                    ApplyBeamVisuals();
                    ResetGlobalUVUniforms();
                    return;
                }
            }
            _beamOn = on;
            if (!on) _activeIntensity = 0f;
            ApplyBeamVisuals();
            BroadcastGlobalUVUniforms();
            if (fireEvent)
            {
                ProceduralAudio.Play2D(ProceduralAudio.Beep(), 0.15f);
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
                    _coneMat.SetColor("_BaseColor", new Color(0.32f, 0.14f, 0.72f, 0.032f * _activeIntensity));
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
