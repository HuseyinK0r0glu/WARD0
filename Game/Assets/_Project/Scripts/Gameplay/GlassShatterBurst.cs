using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// One-shot breaking pane: a couple of dozen thin glass shards thrown out of the pane plane, plus a short puff of
    /// dirty dust along the break. The shards are plain transforms moved by hand (gravity, one or two damped bounces on
    /// the floor height, then rest) - no rigidbodies and no colliders, so nothing can push the player and the cost is
    /// flat. Everything runs on scaled time, so it holds still under the pause menu. The object removes itself after a
    /// few seconds and destroys the meshes and materials it created.
    /// </summary>
    public class GlassShatterBurst : MonoBehaviour
    {
        private const int ShardCount = 24, MeshVariants = 4;
        private const float Lifetime = 4f, ShrinkSeconds = 0.4f;
        private const float Gravity = 9.81f, Bounce = 0.28f, Skid = 0.55f, RestSpeed = 0.35f;
        private const float ShardAlpha = 0.38f, ShardSmoothness = 0.85f;
        private const int PuffCount = 16;
        private const float PuffLifeMin = 0.45f, PuffLifeMax = 0.85f;

        private static readonly Color ShardTint = new Color(0.62f, 0.72f, 0.74f, ShardAlpha);
        private static readonly Color DustDark = new Color(0.30f, 0.29f, 0.27f, 0.34f), DustPale = new Color(0.52f, 0.50f, 0.46f, 0.22f);
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), ColorId = Shader.PropertyToID("_Color");

        private struct Shard { public Transform T; public Vector3 Vel, Axis; public float Spin, Size, Half; public int BouncesLeft; public bool Resting; }

        private Shard[] _shards; private float _floorY, _age;
        private Mesh[] _meshes; private Material _shardMat, _dustMat; private Texture2D _dustTex;

        /// <summary>
        /// Break a pane. <paramref name="center"/> is the middle of the broken area, <paramref name="burstDirection"/> the way
        /// the glass is pushed out (the pane is taken to be upright and square to it), <paramref name="approxPaneSize"/> its
        /// width and height in metres, <paramref name="sourceGlassMat"/> the pane's own material (copied for the shards; may be
        /// null) and <paramref name="floorY"/> the height the shards come to rest on.
        /// </summary>
        public static GlassShatterBurst Spawn(Vector3 center, Vector3 burstDirection, Vector2 approxPaneSize, Material sourceGlassMat, float floorY)
        {
            burstDirection.y = 0f;
            if (burstDirection.sqrMagnitude < 0.0001f) burstDirection = Vector3.forward;
            var go = new GameObject("GlassShatterBurst");
            go.transform.SetPositionAndRotation(center, Quaternion.LookRotation(burstDirection.normalized, Vector3.up));
            var burst = go.AddComponent<GlassShatterBurst>();
            burst.Build(new Vector2(Mathf.Max(0.3f, approxPaneSize.x), Mathf.Max(0.3f, approxPaneSize.y)), sourceGlassMat, floorY);
            return burst;
        }

        private void Build(Vector2 pane, Material source, float floorY)
        {
            _floorY = floorY;
            var rng = new System.Random(5417);
            _shardMat = MakeShardMaterial(source);
            if (_shardMat != null)
            {
                _meshes = new Mesh[MeshVariants];
                for (int i = 0; i < MeshVariants; i++) _meshes[i] = MakeShardMesh(rng, i);
                _shards = new Shard[ShardCount];
                Vector3 right = transform.right, up = Vector3.up, fwd = transform.forward;
                for (int i = 0; i < ShardCount; i++)
                {
                    // two samples averaged: a little denser toward the middle of the break
                    float u = (R(rng) + R(rng)) * 0.5f - 0.5f, v = (R(rng) + R(rng)) * 0.5f - 0.5f;
                    var local = right * (u * pane.x) + up * (v * pane.y);
                    var go = new GameObject("Shard"); var t = go.transform; t.SetParent(transform, false);
                    float size = Mathf.Lerp(0.07f, 0.24f, R(rng) * R(rng));
                    t.position = transform.position + local;
                    t.rotation = transform.rotation * Quaternion.Euler(Range(rng, -25f, 25f), Range(rng, -25f, 25f), Range(rng, 0f, 360f));
                    t.localScale = Vector3.one * size;
                    go.AddComponent<MeshFilter>().sharedMesh = _meshes[i % MeshVariants];
                    var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = _shardMat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
                    // mostly straight out, opened into a shallow cone, pushed a little away from the middle of the break
                    var spread = right * (u * 2.4f + Range(rng, -0.9f, 0.9f)) + up * (v * 1.6f + Range(rng, -0.4f, 1.3f));
                    _shards[i] = new Shard
                    {
                        T = t, Size = size, Half = size * 0.3f,
                        Vel = fwd * Range(rng, 2.6f, 6.8f) + spread,
                        Axis = new Vector3(Range(rng, -1f, 1f), Range(rng, -1f, 1f), Range(rng, -1f, 1f)).normalized,
                        Spin = Range(rng, 240f, 900f) * (R(rng) < 0.5f ? -1f : 1f),
                        BouncesLeft = R(rng) < 0.5f ? 1 : 2,
                    };
                }
            }
            MakeDust(pane, rng);
        }

        private static float R(System.Random rng) { return (float)rng.NextDouble(); }
        private static float Range(System.Random rng, float a, float b) { return a + (b - a) * (float)rng.NextDouble(); }

        /// <summary>Flat sliver in the XY plane, about one unit long: variants 0-2 are pointed triangles, 3 is a skewed quad.</summary>
        private static Mesh MakeShardMesh(System.Random rng, int variant)
        {
            Vector3[] v; int[] tris;
            if (variant < 3)
            {
                v = new[] { new Vector3(-0.22f - 0.1f * R(rng), -0.45f, 0f), new Vector3(0.2f + 0.12f * R(rng), -0.3f - 0.15f * R(rng), 0f), new Vector3(-0.1f + 0.25f * R(rng), 0.55f, 0f) };
                tris = new[] { 0, 2, 1 };
            }
            else
            {
                v = new[] { new Vector3(-0.3f, -0.4f, 0f), new Vector3(0.25f, -0.32f, 0f), new Vector3(0.12f, 0.42f, 0f), new Vector3(-0.2f, 0.25f, 0f) };
                tris = new[] { 0, 3, 2, 0, 2, 1 };
            }
            var uv = new Vector2[v.Length]; var n = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++) { uv[i] = new Vector2(v[i].x + 0.5f, v[i].y + 0.5f); n[i] = Vector3.back; }
            var m = new Mesh { name = "GlassShard", hideFlags = HideFlags.HideAndDontSave };
            m.vertices = v; m.normals = n; m.uv = uv; m.triangles = tris; m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// A copy of the pane's material, more visible and with highlights on so the pieces catch the light; without a
        /// source, a transparent URP Lit material in a broken-glass tone. Double-sided either way. Null if no shader is found.
        /// </summary>
        private static Material MakeShardMaterial(Material source)
        {
            Material m;
            if (source != null) m = new Material(source);
            else
            {
                var lit = Shader.Find("Universal Render Pipeline/Lit"); if (lit == null) lit = Shader.Find("Sprites/Default");
                if (lit == null) return null;
                m = new Material(lit);
                m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            m.name = "GlassShard (runtime)"; m.hideFlags = HideFlags.HideAndDontSave;
            if (m.HasProperty(BaseColor)) m.SetColor(BaseColor, ShardTint);
            if (m.HasProperty(ColorId)) m.SetColor(ColorId, ShardTint);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", ShardSmoothness);
            if (m.HasProperty("_SpecularHighlights")) { m.SetFloat("_SpecularHighlights", 1f); m.DisableKeyword("_SPECULARHIGHLIGHTS_OFF"); }
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            return m;
        }

        /// <summary>
        /// Short, soft puff along the break: dark dirty grey to pale dust, growing and fading in under a second.
        /// The particle material is copied from a particle system already in the scene (so its shader is certain to be in
        /// the build); without one, a built-in sprite shader with a generated soft dot.
        /// </summary>
        private void MakeDust(Vector2 pane, System.Random rng)
        {
            Material src = null;
            var existing = FindObjectsByType<ParticleSystemRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < existing.Length && src == null; i++)
            {
                var m = existing[i].sharedMaterial;
                if (m != null && m.shader != null && m.shader.name.Contains("Particles")) src = m;
            }
            if (src != null) _dustMat = new Material(src);
            else
            {
                var sh = Shader.Find("Sprites/Default"); if (sh == null) return;
                _dustMat = new Material(sh); _dustTex = MakeSoftDot(); _dustMat.mainTexture = _dustTex;
            }
            _dustMat.name = "GlassDust (runtime)"; _dustMat.hideFlags = HideFlags.HideAndDontSave;
            // the tint comes from the particle colour, so the material itself stays neutral
            if (_dustMat.HasProperty(BaseColor)) _dustMat.SetColor(BaseColor, Color.white);
            if (_dustMat.HasProperty(ColorId)) _dustMat.SetColor(ColorId, Color.white);

            var go = new GameObject("Dust"); go.transform.SetParent(transform, false);
            go.SetActive(false);                       // configure before the system wakes up
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false; main.loop = false; main.duration = 0.2f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(PuffLifeMin, PuffLifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.45f, 1.0f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(DustDark, DustPale);
            main.gravityModifier = -0.02f; main.maxParticles = PuffCount;
            var emission = ps.emission; emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)PuffCount) });
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(pane.x * 0.9f, pane.y * 0.7f, 0.1f); shape.randomDirectionAmount = 0.35f;   // emits along +Z: out of the pane
            var limit = ps.limitVelocityOverLifetime; limit.enabled = true; limit.dampen = 0.12f; limit.limit = 0.6f;
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f, 0f, 2.6f), new Keyframe(1f, 2.3f, 0.6f, 0f)));
            var col = ps.colorOverLifetime; col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.55f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = _dustMat; pr.renderMode = ParticleSystemRenderMode.Billboard;
            pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; pr.receiveShadows = false;
            ps.useAutoRandomSeed = false; ps.randomSeed = (uint)rng.Next(1, int.MaxValue);
            go.SetActive(true);
            ps.Play();
        }

        private static Texture2D MakeSoftDot()
        {
            const int n = 64; var px = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float u = x / (float)(n - 1) * 2f - 1f, v = y / (float)(n - 1) * 2f - 1f, a = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v));
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels32(px); t.Apply(false, true); return t;
        }

        private void Update()
        {
            float dt = Time.deltaTime; if (dt <= 0f) return;      // paused: everything hangs in the air
            _age += dt;
            if (_age >= Lifetime) { Destroy(gameObject); return; }
            if (_shards == null) return;
            float shrink = Mathf.Clamp01((Lifetime - _age) / ShrinkSeconds);
            for (int i = 0; i < _shards.Length; i++)
            {
                var s = _shards[i];
                if (!s.Resting)
                {
                    s.Vel.y -= Gravity * dt;
                    var p = s.T.position + s.Vel * dt;
                    s.T.Rotate(s.Axis, s.Spin * dt, Space.World);
                    float rest = _floorY + s.Half * 0.2f;
                    if (p.y <= rest && s.Vel.y < 0f)
                    {
                        p.y = rest;
                        if (s.BouncesLeft > 0 && -s.Vel.y > RestSpeed)
                        {
                            s.BouncesLeft--; s.Vel = new Vector3(s.Vel.x * Skid, -s.Vel.y * Bounce, s.Vel.z * Skid); s.Spin *= 0.5f;
                        }
                        else
                        {   // lie flat where it stopped, keeping its heading
                            s.Resting = true; s.Vel = Vector3.zero;
                            s.T.rotation = Quaternion.Euler(90f, s.T.eulerAngles.y, 0f);
                        }
                    }
                    s.T.position = p;
                }
                if (shrink < 1f) s.T.localScale = Vector3.one * (s.Size * shrink);
                _shards[i] = s;
            }
        }

        private void OnDestroy()
        {
            if (_meshes != null) for (int i = 0; i < _meshes.Length; i++) if (_meshes[i] != null) Destroy(_meshes[i]);
            if (_shardMat != null) Destroy(_shardMat);
            if (_dustMat != null) Destroy(_dustMat);
            if (_dustTex != null) Destroy(_dustTex);
        }
    }
}
