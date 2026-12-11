using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Dresses one shared miner body: picks a look (suit / hat / skin colours, hair, accessories, build) from a deterministic index and,
    /// for infected subjects, swaps in the veined skin, worn suit and bloodshot glowing eyes. Materials are instanced per spawn and released on destroy.
    /// </summary>
    public class MinerVariant : MonoBehaviour
    {
        [Flags] public enum Acc { None = 0, Hair = 1, Beard = 2, Goggles = 4, RespiratorNeck = 8, RespiratorFace = 16 }

        [Serializable]
        public struct Look
        {
            public string name; public Color suit, hat, skin, hair; public Acc accessories;
            [Tooltip("Spine bone scale (build).")] public Vector3 build; [Tooltip("Whole-body height multiplier (applied on the Hips bone).")] public float height;
        }

        [Serializable] public struct Accessory { public Acc flag; public GameObject go; }

        [Header("Renderers")]
        [SerializeField] private Renderer[] bodies;
        [SerializeField] private Renderer[] hats;
        [SerializeField] private Renderer hair, beard;
        [SerializeField] private Renderer[] eyes;
        [SerializeField] private Light eyeGlow;
        [Header("Material slots on the body mesh")]
        [SerializeField] private int skinSlot = 0, suitSlot = 1;
        [Header("Infected swaps")]
        [SerializeField] private Material skinInfected, suitInfected, eyeInfected;
        [SerializeField, ColorUsage(false, true)] private Color veinGlow = new Color(0.08f, 0.08f, 0.08f);
        [Header("Infection cues (vein glow and its heartbeat pulse)")]
        [Tooltip("Off: an infected miner in the cell shows no vein glow, so only the desk tests reveal the infection.")]
        [SerializeField] private bool showInfectionCuesDuringTriage = false;
        [Tooltip("On: the veins flare when a wrongly cleared miner turns (ambush).")]
        [SerializeField] private bool showInfectionCuesOnAmbush = true;
        [Header("Looks")]
        [SerializeField] private Look[] looks;
        [SerializeField] private Accessory[] accessories;
        [SerializeField] private Transform hips, spine, neck;

        private readonly List<Material> _own = new List<Material>();
        private Vector3 _hipsBase;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), EmissionColor = Shader.PropertyToID("_EmissionColor");

        /// <summary>This spawn's own skin material (instanced), so scripts can drive vein emission. Null before Apply.</summary>
        public Material SkinMaterial { get; private set; }
        /// <summary>
        /// The red light parented to the head. Always off: infection is found with the desk tests, not by looking,
        /// and the light also bled through the head onto ears, beard and collar.
        /// </summary>
        public Light EyeGlow => eyeGlow;
        /// <summary>True when an infected miner may show vein glow (and <see cref="MinerSubject"/> its pulse) while standing in the cell.</summary>
        public bool ShowInfectionCuesDuringTriage => showInfectionCuesDuringTriage;
        /// <summary>True when the veins may flare during the ambush.</summary>
        public bool ShowInfectionCuesOnAmbush => showInfectionCuesOnAmbush;
        public int LookCount => looks != null ? looks.Length : 0;
        public bool Infected { get; private set; }
        public string LookName { get; private set; }

        private void Awake() { if (hips != null) _hipsBase = hips.localPosition; }

        private void OnDestroy() { foreach (var m in _own) if (m != null) Destroy(m); _own.Clear(); }

        private Material Own(Material src, Color tint)
        {
            var m = new Material(src); m.SetColor(BaseColor, tint); _own.Add(m); return m;
        }

        /// <summary>Copy used by imported miners. Leaves <c>_BaseColor</c> at the value baked by the import.</summary>
        private Material Instance(Material src)
        {
            var m = new Material(src); _own.Add(m); return m;
        }

        /// <summary>Applies look number <paramref name="index"/> (wraps) and the infection state. Deterministic; no randomness.</summary>
        public void Apply(bool infected, int index)
        {
            var bindings = GetComponent<MinerVisualBindings>();
            if (bindings != null && bindings.HasSkin)
            {
                ApplyBound(bindings, infected, index);
                return;
            }
            if (looks == null || looks.Length == 0 || bodies == null || bodies.Length == 0) return;
            var look = looks[((index % looks.Length) + looks.Length) % looks.Length]; Infected = infected; LookName = look.name;
            var first = bodies[0].sharedMaterials;
            Color suitTint = infected ? Color.Lerp(look.suit, new Color(0.22f, 0.18f, 0.15f), 0.3f) * 0.85f : look.suit;
            Color skinTint = infected ? Color.Lerp(Color.white, look.skin, 0.3f) : look.skin;
            var skin = Own(infected && skinInfected != null ? skinInfected : first[skinSlot], skinTint);
            var suit = Own(infected && suitInfected != null ? suitInfected : first[suitSlot], suitTint);
            SkinMaterial = skin;
            if (infected && skinInfected != null) SetVeinGlow(skin, showInfectionCuesDuringTriage);
            foreach (var b in bodies) { var arr = b.sharedMaterials; arr[skinSlot] = skin; arr[suitSlot] = suit; b.sharedMaterials = arr; }
            if (hats != null && hats.Length > 0)
            {
                var hatMat = Own(hats[0].sharedMaterials[0], look.hat);
                foreach (var h in hats) { var arr = h.sharedMaterials; arr[0] = hatMat; h.sharedMaterials = arr; }
            }
            foreach (var r in new[] { hair, beard }) if (r != null) r.sharedMaterial = Own(r.sharedMaterial, look.hair);
            if (infected && eyeInfected != null) foreach (var e in eyes) if (e != null) e.sharedMaterial = eyeInfected;
            if (eyeGlow != null) eyeGlow.enabled = false;
            foreach (var a in accessories) if (a.go != null) a.go.SetActive((look.accessories & a.flag) != 0);
            if (spine != null) { spine.localScale = look.build; if (neck != null) neck.localScale = new Vector3(1f / look.build.x, 1f / look.build.y, 1f / look.build.z); }
            if (hips != null) { float h = look.height <= 0f ? 1f : look.height; hips.localScale = Vector3.one * h; hips.localPosition = _hipsBase * h; }
        }

        /// <summary>Imported mesh: skin and suit are separate renderers. Bone scale stays on the procedural path.</summary>
        private void ApplyBound(MinerVisualBindings bindings, bool infected, int index)
        {
            var look = looks != null && looks.Length > 0 ? looks[((index % looks.Length) + looks.Length) % looks.Length] : default;
            bool named = looks != null && looks.Length > 0;
            Infected = infected; LookName = named ? look.name : "Imported";
            // Keep the albedo tint authored on the imported materials. Look colours are for the procedural body.
            var skinSrc = Slot(bindings.SkinRenderer, bindings.SkinMaterialIndex);
            if (skinSrc == null) return;
            var skin = Instance(infected && skinInfected != null ? skinInfected : skinSrc);
            SkinMaterial = skin;
            if (infected) SetVeinGlow(skin, showInfectionCuesDuringTriage);
            Put(bindings.SkinRenderer, bindings.SkinMaterialIndex, skin);
            var suitSrc = Slot(bindings.SuitRenderer, bindings.SuitMaterialIndex);
            if (suitSrc != null) Put(bindings.SuitRenderer, bindings.SuitMaterialIndex, Instance(infected && suitInfected != null ? suitInfected : suitSrc));
            var boundEyes = new[] { bindings.EyeL, bindings.EyeR };
            if (infected && eyeInfected != null) foreach (var e in boundEyes) if (e != null) e.sharedMaterial = eyeInfected;
            if (eyeGlow != null) eyeGlow.enabled = false;
        }

        /// <summary>
        /// Called when a wrongly cleared miner turns. Switches the vein emission on if the ambush cue is allowed and
        /// returns whether the caller may drive it; false leaves the skin dark.
        /// </summary>
        public bool BeginAmbushCues()
        {
            if (!Infected || !showInfectionCuesOnAmbush || SkinMaterial == null) return false;
            SetVeinGlow(SkinMaterial, true);
            return true;
        }

        private void SetVeinGlow(Material skin, bool on)
        {
            if (on) skin.EnableKeyword("_EMISSION"); else skin.DisableKeyword("_EMISSION");
            skin.SetColor(EmissionColor, on ? veinGlow : Color.black);
        }

        private static Material Slot(Renderer renderer, int index)
        {
            if (renderer == null) return null;
            var mats = renderer.sharedMaterials;
            if (index < 0 || index >= mats.Length) return null;
            return mats[index];
        }

        private static void Put(Renderer renderer, int index, Material material)
        {
            var mats = renderer.sharedMaterials;
            if (index < 0 || index >= mats.Length) return;
            mats[index] = material;
            renderer.sharedMaterials = mats;
        }
    }
}
