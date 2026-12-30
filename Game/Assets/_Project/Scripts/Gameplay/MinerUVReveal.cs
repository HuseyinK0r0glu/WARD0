using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Attaches zero-duplication URP UV-reactive overlay renderers (<c>Ward0/UVReveal</c>) to a miner's
    /// skin and uniform meshes at runtime. Shares the exact existing <see cref="SkinnedMeshRenderer.sharedMesh"/>,
    /// <c>bones</c>, and <c>rootBone</c> so Mixamo animations, look-dev skin/eye/hair tints, and Nisan's
    /// transparent glasses stay 100% intact. Completely invisible when the UV light is off or out of cone.
    /// </summary>
    [DisallowMultipleComponent]
    public class MinerUVReveal : MonoBehaviour
    {
        public const string MaterialResourcePath = "Materials/Ward0_UVReveal";
        public const string ShaderName = "Ward0/UVReveal";

        private static readonly int AnomalyTypeId = Shader.PropertyToID("_AnomalyType");
        private static readonly int AnomalyIntensityId = Shader.PropertyToID("_AnomalyIntensity");
        private static readonly int SurfaceRoleId = Shader.PropertyToID("_SurfaceRole");
        private static readonly int PatternSeedId = Shader.PropertyToID("_PatternSeed");
        private static readonly int MinerRootPosId = Shader.PropertyToID("_MinerRootPos");

        private struct OverlayEntry
        {
            public Renderer Renderer;
            public Material Material;
            public float SurfaceRole; // 0 = Skin, 1 = Uniform
        }

        private readonly List<OverlayEntry> _overlays = new List<OverlayEntry>(4);
        private MinerDiagnosticProfile _profile;
        private float _minerHeight = 1.75f;
        private bool _built;

        private UVAnomalyType _lastType = (UVAnomalyType)(-1);
        private float _lastIntensity = -1f;
        private float _lastSeed = -1f;

        /// <summary>Attaches and initializes <see cref="MinerUVReveal"/> on a spawned miner.</summary>
        public static MinerUVReveal Attach(GameObject minerRoot, MinerDiagnosticProfile profile)
        {
            if (minerRoot == null) return null;
            var reveal = minerRoot.GetComponent<MinerUVReveal>();
            if (reveal == null) reveal = minerRoot.AddComponent<MinerUVReveal>();
            reveal.Bind(profile);
            return reveal;
        }

        public void Bind(MinerDiagnosticProfile profile)
        {
            if (_profile != null) _profile.OnProfileChanged -= OnProfileChanged;
            _profile = profile;
            if (_profile != null) _profile.OnProfileChanged += OnProfileChanged;

            if (!_built) BuildOverlays();
            SyncFromProfile();
        }

        private void OnDestroy()
        {
            if (_profile != null) _profile.OnProfileChanged -= OnProfileChanged;
            for (int i = 0; i < _overlays.Count; i++)
            {
                if (_overlays[i].Material != null) Destroy(_overlays[i].Material);
                if (_overlays[i].Renderer != null) Destroy(_overlays[i].Renderer.gameObject);
            }
            _overlays.Clear();
        }

        private void OnProfileChanged(MinerDiagnosticProfile p)
        {
            SyncFromProfile();
        }

        private void LateUpdate()
        {
            if (_overlays.Count == 0) return;

            if (_profile != null)
            {
                if (_profile.UVAnomalyType != _lastType
                    || !Mathf.Approximately(_profile.UVAnomalyIntensity, _lastIntensity)
                    || !Mathf.Approximately(_profile.PatternSeed, _lastSeed))
                {
                    SyncFromProfile();
                }
            }

            // Keep anatomical height reference synced to the miner's live world root position.
            Vector3 rootPos = transform.position;
            Vector4 rootVec = new Vector4(rootPos.x, rootPos.y, rootPos.z, _minerHeight);
            for (int i = 0; i < _overlays.Count; i++)
            {
                var entry = _overlays[i];
                if (entry.Renderer != null && entry.Renderer.enabled && entry.Material != null)
                    entry.Material.SetVector(MinerRootPosId, rootVec);
            }
        }

        private void BuildOverlays()
        {
            _built = true;
            Material baseMat = LoadBaseMaterial(out bool ownBaseMat);
            if (baseMat == null)
            {
                Debug.LogWarning("[Ward0] MinerUVReveal: Shader '" + ShaderName + "' not found. UV reveal disabled on " + name);
                return;
            }

            MeasureMinerHeight();

            var bindings = GetComponent<MinerVisualBindings>();
            var visited = new HashSet<Renderer>();

            if (bindings != null && bindings.HasSkin)
            {
                if (bindings.SkinRenderer != null && visited.Add(bindings.SkinRenderer))
                    CreateOverlayFor(bindings.SkinRenderer, baseMat, 0f, "UVOverlay_Skin");
                if (bindings.SuitRenderer != null && visited.Add(bindings.SuitRenderer))
                    CreateOverlayFor(bindings.SuitRenderer, baseMat, 1f, "UVOverlay_Uniform");
            }

            // Also inspect any remaining uniform/coverall/skin meshes (e.g., multi-piece coveralls or procedural MinerFigure)
            // while explicitly skipping eyes, hair, beards, brows, lashes, boots, teeth, and Nisan's transparent glasses.
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || visited.Contains(r)) continue;
                if (r.gameObject.name.StartsWith("UVOverlay_")) continue;

                string low = r.gameObject.name.ToLowerInvariant();
                if (IsExcludedMesh(low)) continue;

                bool isSkin = low.EndsWith("_body") && !low.Contains(".");
                bool isUniform = HasAny(low, "coverall", "jacket", "pant", "trouser", "uniform", "worksuit", "shirt", "sweater");

                // Fallback for procedural MinerFigure body mesh (which carries skin + suit on one mesh).
                if (!isSkin && !isUniform && (bindings == null || !bindings.HasSkin) && low.Contains("body"))
                    isSkin = true;

                if (isSkin && visited.Add(r))
                    CreateOverlayFor(r, baseMat, 0f, "UVOverlay_Skin_" + r.gameObject.name);
                else if (isUniform && visited.Add(r))
                    CreateOverlayFor(r, baseMat, 1f, "UVOverlay_Uniform_" + r.gameObject.name);
            }

            if (ownBaseMat) Destroy(baseMat);
        }

        private void CreateOverlayFor(Renderer source, Material baseMat, float surfaceRole, string overlayName)
        {
            if (source == null) return;

            var go = new GameObject(overlayName);
            go.transform.SetParent(source.transform.parent, false);
            go.transform.localPosition = source.transform.localPosition;
            go.transform.localRotation = source.transform.localRotation;
            go.transform.localScale = source.transform.localScale;
            go.layer = source.gameObject.layer;

            var instMat = new Material(baseMat);
            instMat.SetFloat(SurfaceRoleId, surfaceRole);

            Renderer overlayRenderer = null;
            if (source is SkinnedMeshRenderer srcSkinned && srcSkinned.sharedMesh != null)
            {
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = srcSkinned.sharedMesh;
                smr.bones = srcSkinned.bones;
                smr.rootBone = srcSkinned.rootBone;
                smr.localBounds = srcSkinned.localBounds;
                smr.updateWhenOffscreen = true;
                smr.quality = srcSkinned.quality;

                int subCount = Mathf.Max(1, srcSkinned.sharedMesh.subMeshCount);
                var mats = new Material[subCount];
                for (int i = 0; i < subCount; i++) mats[i] = instMat;
                smr.sharedMaterials = mats;
                overlayRenderer = smr;
            }
            else
            {
                var srcFilter = source.GetComponent<MeshFilter>();
                if (srcFilter == null || srcFilter.sharedMesh == null)
                {
                    Destroy(instMat);
                    Destroy(go);
                    return;
                }
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = srcFilter.sharedMesh;
                var mr = go.AddComponent<MeshRenderer>();
                int subCount = Mathf.Max(1, srcFilter.sharedMesh.subMeshCount);
                var mats = new Material[subCount];
                for (int i = 0; i < subCount; i++) mats[i] = instMat;
                mr.sharedMaterials = mats;
                overlayRenderer = mr;
            }

            overlayRenderer.shadowCastingMode = ShadowCastingMode.Off;
            overlayRenderer.receiveShadows = false;
            overlayRenderer.lightProbeUsage = LightProbeUsage.Off;
            overlayRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            overlayRenderer.enabled = false;

            _overlays.Add(new OverlayEntry
            {
                Renderer = overlayRenderer,
                Material = instMat,
                SurfaceRole = surfaceRole
            });
        }

        private void SyncFromProfile()
        {
            UVAnomalyType type = _profile != null ? _profile.UVAnomalyType : UVAnomalyType.None;
            float intensity = _profile != null ? _profile.UVAnomalyIntensity : 0f;
            float seed = _profile != null ? _profile.PatternSeed : 1f;

            _lastType = type;
            _lastIntensity = intensity;
            _lastSeed = seed;

            Vector3 rootPos = transform.position;
            Vector4 rootVec = new Vector4(rootPos.x, rootPos.y, rootPos.z, _minerHeight);

            for (int i = 0; i < _overlays.Count; i++)
            {
                var entry = _overlays[i];
                if (entry.Renderer == null || entry.Material == null) continue;

                // Uniform overlay is only needed for ChemicalSplash; skip draw call completely for None or skin-only patterns.
                bool activeForRole = type != UVAnomalyType.None && intensity > 0.001f &&
                    (entry.SurfaceRole < 0.5f || type == UVAnomalyType.ChemicalSplash);

                entry.Renderer.enabled = activeForRole;
                entry.Material.SetFloat(AnomalyTypeId, (float)type);
                entry.Material.SetFloat(AnomalyIntensityId, activeForRole ? intensity : 0f);
                entry.Material.SetFloat(PatternSeedId, seed);
                entry.Material.SetVector(MinerRootPosId, rootVec);
            }
        }

        private void MeasureMinerHeight()
        {
            float maxY = 0f;
            float rootY = transform.position.y;
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                float top = r.bounds.max.y - rootY;
                if (top > maxY && top < 2.4f) maxY = top;
            }
            _minerHeight = maxY > 1.2f ? maxY : 1.75f;
        }

        private static Material LoadBaseMaterial(out bool owned)
        {
            owned = false;
            var res = Resources.Load<Material>(MaterialResourcePath);
            if (res != null && res.shader != null && res.shader.name == ShaderName) return res;

            var shader = Shader.Find(ShaderName);
            if (shader == null) return null;
            owned = true;
            return new Material(shader);
        }

        private static bool IsExcludedMesh(string low)
        {
            return HasAny(low, "glass", "eye", "brow", "lash", "hair", "beard", "moustache", "mustache",
                "braid", "ponytail", "afro", "bob", "bun", "messy", "side_do", "short0", "boot", "shoe", "teeth", "tooth", "helmet");
        }

        private static bool HasAny(string value, params string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
                if (value.Contains(tokens[i])) return true;
            return false;
        }
    }
}
