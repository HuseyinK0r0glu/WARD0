using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Ward0.EditorTools
{
    /// <summary>
    /// Fixed look-dev palette for the imported miner roster: colours, smoothness and normal slots.
    /// Skin and hair meshes also get their own extracted base map when the slot is empty; a bound map is never replaced.
    /// Eyes get a shared iris texture per character and Nisan's glasses become a see-through palette material.
    /// Alpha clipping, render state and uniform base maps are otherwise left exactly as the importer set them.
    /// Patrol prefabs share these material assets, so they follow without a rebuild.
    /// </summary>
    public static class MinerLookDev
    {
        const string ArtRoot = "Assets/_Project/Art/Characters/Imported";
        const string PrefabDir = "Assets/_Project/Prefabs/Characters/Imported";
        const string FabricNormalPath = ArtRoot + "/SharedTextures/workwear_nor_gl.png";
        // Written by DevScripts/generate_eye_textures.py. The iris sits on uv (0.50, 0.49), where the forward-facing
        // vertices of Eye_L / Eye_R land in every roster FBX; uv radius 0.2 is the limbus ring of the mesh.
        const string EyeDir = ArtRoot + "/SharedTextures/Eyes/";
        const string GlassesPalettePath = ArtRoot + "/SharedTextures/Glasses/glasses_palette.png";

        const float HairSmoothness = 0.08f;
        const float BrowScale = 0.85f;
        const float SkinSmoothness = 0.18f;
        const float MaxSkinBump = 0.7f;
        const float ClothSmoothness = 0.13f;
        const float BootSmoothness = 0.22f;
        const float EyeSmoothness = 0.42f;
        const float GlassesSmoothness = 0.45f;   // one material for frame (0.35 wanted) and lens (0.55 wanted)
        const float FabricTiling = 10f;
        const float FabricStrength = 0.28f;

        // Roster order. The index also picks the uniform tone, so the spread never changes between builds.
        static readonly string[] Slugs =
        {
            "Rauf_Demir", "Ece_Yilmaz", "Mert_Aslan", "Hakan_Sonmez", "Leyla_Karaca",
            "Nisan_Korkmaz", "Samuel_Okoye", "Mei_Chen", "Ibrahim_Kaya", "Amina_Diallo",
        };

        // Roster order: the hair tone wanted on screen (sRGB), not a raw multiplier. HairTint divides it by the tone of
        // the bound map, so a pale blonde map and a near-black one both land on the tone named here.
        static readonly Color[] Hair =
        {
            new Color(0.36f, 0.35f, 0.33f),     // Rauf: grizzled grey
            new Color(0.24f, 0.15f, 0.10f),     // Ece: dark chestnut
            new Color(0.34f, 0.25f, 0.16f),     // Mert: light brown
            new Color(0.13f, 0.115f, 0.105f),   // Hakan: brown-black
            new Color(0.20f, 0.14f, 0.10f),     // Leyla: dark brown
            new Color(0.38f, 0.29f, 0.19f),     // Nisan: dark blonde
            new Color(0.085f, 0.075f, 0.07f),   // Samuel: natural black
            new Color(0.10f, 0.10f, 0.115f),    // Mei: cool black
            new Color(0.42f, 0.41f, 0.39f),     // Ibrahim: grey, lighter than Rauf
            new Color(0.09f, 0.08f, 0.075f),    // Amina: natural black
        };

        // Mean colour (sRGB) of each hair / beard diffuse over its opaque texels, measured once from the files.
        // Brow and lash maps are not listed: they are near black and keep a plain tint.
        static readonly Dictionary<string, Color> HairMapTone = new Dictionary<string, Color>
        {
            { "elvs_grumphair.png", new Color(0.591f, 0.429f, 0.359f) }, { "BeardViking.png", new Color(0.391f, 0.341f, 0.282f) },
            { "ponytail01_diffuse.png", new Color(0.372f, 0.255f, 0.180f) }, { "short_messy_diff.png", new Color(0.678f, 0.617f, 0.545f) },
            { "darkmaggiehair.png", new Color(0.132f, 0.118f, 0.115f) }, { "elvs_beard1_longscruffy3_diffuse.png", new Color(0.560f, 0.396f, 0.329f) },
            { "bunstex12.png", new Color(0.832f, 0.716f, 0.583f) }, { "bob02_diffuse.png", new Color(0.653f, 0.626f, 0.575f) },
            { "afro_diffuse.png", new Color(0.081f, 0.038f, 0.037f) }, { "brown.png", new Color(0.196f, 0.038f, 0.000f) },
            { "braid01_diffuse.png", new Color(0.127f, 0.103f, 0.086f) }, { "short01_diffuse.png", new Color(0.119f, 0.119f, 0.119f) },
            { "MoustacheViking.png", new Color(0.336f, 0.301f, 0.255f) }, { "mh_cornrowstex1.png", new Color(0.273f, 0.207f, 0.196f) },
        };
        const float MaxHairGain = 12f;   // linear; the darkest map (short01) needs about 11 to read as grey

        // Each character's own MPFB skin diffuse, as linked inside its FBX.
        static readonly string[] SkinMaps =
        {
            "middleage_lightskinned_male_diffuse.png", "young_lightskinned_female_diffuse2.png", "young_lightskinned_male_diffuse.png",
            "middleage_lightskinned_male_diffuse.png", "middleage_lightskinned_female_diffuse.png", "young_lightskinned_female_diffuse.png",
            "middleage_darkskinned_male_diffuse.png", "middleage_lightskinned_female_diffuse2.png", "old_lightskinned_male_diffuse.png",
            "middleage_darkskinned_female_diffuse.png",
        };

        // MPFB hair asset (mesh name after the dot) -> the diffuse it ships with. The alpha channel drives the cutout.
        static readonly Dictionary<string, string> HairMaps = new Dictionary<string, string>
        {
            { "elvs_grump_hair", "elvs_grumphair.png" }, { "elvs_short_side_do", "darkmaggiehair.png" }, { "cortu_short_messy_hair", "short_messy_diff.png" },
            { "short01", "short01_diffuse.png" }, { "afro01", "afro_diffuse.png" }, { "ponytail01", "ponytail01_diffuse.png" },
            { "elvs_braid_bun", "bunstex12.png" }, { "bob02", "bob02_diffuse.png" }, { "braid01", "braid01_diffuse.png" }, { "elvs_braided_rows", "mh_cornrowstex1.png" },
            { "rehmanpolanski_beard_viking", "BeardViking.png" }, { "elvs_scruffy_beard1", "elvs_beard1_longscruffy3_diffuse.png" },
            { "culturalibre_faun_beard", "brown.png" }, { "rehmanpolanski_moustache_viking", "MoustacheViking.png" },
        };

        // Roster order: iris texture in SharedTextures/Eyes.
        static readonly string[] EyeMaps =
        {
            "eye_brown.png", "eye_green.png", "eye_brown_light.png", "eye_grey.png", "eye_brown_dark.png",
            "eye_blue_light.png", "eye_brown_dark.png", "eye_brown_dark.png", "eye_grey.png", "eye_brown_dark.png",
        };

        // Five tones spread in value (dark to light) and temperature (cool to warm) so they separate behind the dark glass.
        static readonly Color[] Uniforms =
        {
            new Color(0.22f, 0.27f, 0.35f),    // dark slate navy (cool, dark)
            new Color(0.21f, 0.21f, 0.225f),   // anthracite (neutral, darkest)
            new Color(0.35f, 0.37f, 0.27f),    // faded olive khaki (warm green, mid)
            new Color(0.45f, 0.44f, 0.41f),    // dusty stone grey (neutral, lightest)
            new Color(0.35f, 0.28f, 0.22f),    // dark earth brown (warm, mid-dark)
        };

        static readonly Color Skin = new Color(0.76f, 0.72f, 0.70f);
        static readonly Color SkinOverDarkMap = new Color(0.84f, 0.81f, 0.79f);   // Samuel, Amina: their skin maps are already dark
        static readonly Color Boots = new Color(0.16f, 0.15f, 0.14f);
        // Tint over the eye texture. Kept under the skin's brightest value so the eyes do not read as lamps in the dark cell.
        static readonly Color EyeTint = new Color(0.76f, 0.76f, 0.74f);

        [MenuItem("Ward0/Characters/Apply Look-Dev Palette")]
        public static void ApplyToRoster()
        {
            AssetDatabase.Refresh();   // picks up eye / glasses textures written outside the editor
            int touched = 0;
            for (int i = 0; i < Slugs.Length; i++)
            {
                string prefabPath = PrefabDir + "/" + (i + 1).ToString("00") + "_" + Slugs[i] + ".prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                {
                    Debug.LogWarning("[Ward0] Look-dev skipped, prefab missing: " + prefabPath);
                    continue;
                }
                string matDir = ArtRoot + "/" + Slugs[i] + "/Materials/";
                foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (var mat in renderer.sharedMaterials)
                    {
                        if (mat == null || !AssetDatabase.GetAssetPath(mat).StartsWith(matDir)) continue;
                        Apply(mat, Slugs[i], renderer.gameObject.name);
                        EditorUtility.SetDirty(mat);
                        touched++;
                    }
                }
            }
            AssetDatabase.SaveAssets();
            int eyeMaps = 0;
            for (int i = 0; i < EyeMaps.Length; i++)
                if (EyeMap(i) != null) eyeMaps++;
            Debug.Log("[Ward0] Look-dev palette applied to " + touched + " materials. Eye maps " + eyeMaps + "/" + EyeMaps.Length
                + ". Glasses palette: " + (GlassesPalette() != null ? "bound" : "missing")
                + ". Fabric detail normal: " + (FabricNormal() != null ? "bound" : "skipped, " + FabricNormalPath + " not found"));
        }

        /// <summary>Applies the palette entry for one mesh of one roster character. Unknown characters are left alone.</summary>
        public static void Apply(Material mat, string slug, string meshName)
        {
            int index = System.Array.IndexOf(Slugs, slug);
            if (mat == null || index < 0) return;
            string low = meshName.ToLowerInvariant();
            bool brow = low.Contains("brow");
            bool lash = low.Contains("lash");
            bool eye = low == "eye_l" || low == "eye_r";
            bool skin = low.EndsWith("_body") && !low.Contains(".");
            bool boots = low.Contains("boot") || low.Contains("shoe");
            bool glasses = low.Contains("glass");
            bool uniform = !boots && !glasses && HasAny(low, "coverall", "jacket", "pant", "trouser", "uniform");
            bool hair = HasAny(low, "beard", "moustache", "mustache", "hair", "braid", "ponytail", "afro", "bob", "bun", "messy", "side_do", "short0");

            if (eye)
            {
                var map = EyeMap(index);
                if (map != null)
                {
                    mat.SetTexture("_BaseMap", map);
                    mat.SetTexture("_MainTex", map);
                }
                SetSurface(mat, EyeTint, EyeSmoothness);
                mat.DisableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
                mat.SetTexture("_EmissionMap", null);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }
            else if (glasses)
            {
                ApplyGlasses(mat);
            }
            else if (brow || lash)
            {
                BindBaseMap(mat, slug, HairMap(meshName));
                Color c = Hair[index] * BrowScale;
                c.a = 1f;
                SetSurface(mat, c, HairSmoothness);
            }
            else if (skin)
            {
                BindBaseMap(mat, slug, SkinMaps[index]);
                bool darkMap = slug == "Samuel_Okoye" || slug == "Amina_Diallo";
                SetSurface(mat, darkMap ? SkinOverDarkMap : Skin, SkinSmoothness);
                var normal = SkinNormal(slug);
                if (normal != null)
                {
                    mat.SetTexture("_BumpMap", normal);
                    mat.EnableKeyword("_NORMALMAP");
                }
                if (mat.GetTexture("_BumpMap") != null)
                    mat.SetFloat("_BumpScale", Mathf.Min(mat.GetFloat("_BumpScale"), MaxSkinBump));
            }
            else if (boots)
            {
                SetSurface(mat, Boots, BootSmoothness);
            }
            else if (uniform)
            {
                SetSurface(mat, Uniforms[index % Uniforms.Length], ClothSmoothness);
                var fabric = FabricNormal();
                if (fabric != null)
                {
                    mat.SetTexture("_DetailAlbedoMap", null);
                    mat.SetTexture("_DetailNormalMap", fabric);
                    mat.SetTextureScale("_DetailAlbedoMap", new Vector2(FabricTiling, FabricTiling));
                    mat.SetFloat("_DetailNormalMapScale", FabricStrength);
                    mat.EnableKeyword("_DETAIL_MULX2");
                }
            }
            else if (hair)
            {
                string map = HairMap(meshName);
                BindBaseMap(mat, slug, map);
                SetSurface(mat, HairTint(index, map), HairSmoothness);
                if (low.Contains("afro")) MatteHair(mat);
            }
        }

        /// <summary>Multiplier that brings the bound hair map to the character's tone. Unlisted maps get the tone as a plain tint.</summary>
        static Color HairTint(int index, string map)
        {
            Color want = Hair[index];
            if (map == null || !HairMapTone.TryGetValue(map, out Color tone)) return want;
            return new Color(HairGain(want.r, tone.r), HairGain(want.g, tone.g), HairGain(want.b, tone.b), 1f);
        }

        // Worked out in linear light, stored as the sRGB value the material expects. Above 1 for maps darker than the tone.
        static float HairGain(float want, float tone)
        {
            if (tone < 0.02f) return 1f;   // the map has nothing in this channel (brown.png has no blue): no gain can add it
            float gain = Mathf.GammaToLinearSpace(want) / Mathf.Max(Mathf.GammaToLinearSpace(tone), 0.0005f);
            return Mathf.LinearToGammaSpace(Mathf.Min(gain, MaxHairGain));
        }

        /// <summary>
        /// The afro is near-black, double-sided cutout cards with no normal map. Under the cell's rim light its diffuse is
        /// almost nothing, so specular and probe reflections on cards facing every way showed as grey patches.
        /// Both are switched off; the cutout and its threshold are untouched.
        /// </summary>
        static void MatteHair(Material mat)
        {
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.SetFloat("_EnvironmentReflections", 0f);
            mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        }

        /// <summary>
        /// Frame and lenses share one mesh and one material, split only by a 2x2 palette texture. The palette carries
        /// the colours and the lens alpha, so the material is alpha blended: frame texels stay solid, lens texels are 14% tint.
        /// </summary>
        static void ApplyGlasses(Material mat)
        {
            var palette = GlassesPalette();
            if (palette == null)
            {
                Debug.LogWarning("[Ward0] Look-dev: glasses palette not found, " + mat.name + " left as is: " + GlassesPalettePath);
                return;
            }
            mat.SetTexture("_BaseMap", palette);
            mat.SetTexture("_MainTex", palette);
            SetSurface(mat, Color.white, GlassesSmoothness);
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_BlendModePreserveSpecular", 0f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_AlphaClip", 0f);
            mat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            mat.SetShaderPassEnabled("ShadowCaster", false);
            // Reflection probes on a near-clear lens read as a milky sheet over the eyes.
            mat.SetFloat("_EnvironmentReflections", 0f);
            mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        }

        static Texture2D EyeMap(int index)
        {
            string path = EyeDir + EyeMaps[index];
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning("[Ward0] Look-dev: eye texture not found: " + path);
                return null;
            }
            if (importer.wrapMode != TextureWrapMode.Clamp || !importer.sRGBTexture)
            {
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.sRGBTexture = true;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // Palette blocks are 16 px and the mesh samples about one texel from their borders, so no mips and no filtering.
        // Compression is left to ImportedTextureCompression: the blocks are flat and aligned to the 4 px compression grid.
        static Texture2D GlassesPalette()
        {
            var importer = AssetImporter.GetAtPath(GlassesPalettePath) as TextureImporter;
            if (importer == null) return null;
            if (importer.mipmapEnabled || importer.filterMode != FilterMode.Point || importer.wrapMode != TextureWrapMode.Clamp)
            {
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Point;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(GlassesPalettePath);
        }

        static void SetSurface(Material mat, Color color, float smoothness)
        {
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", 0f);
        }

        // Brows and lashes are named after their own png (eyebrow004 -> eyebrow004.png); the rest comes from the table.
        static string HairMap(string meshName)
        {
            string asset = meshName.Substring(meshName.LastIndexOf('.') + 1);
            if (HairMaps.TryGetValue(asset, out string file)) return file;
            return asset.StartsWith("eyebrow") || asset.StartsWith("eyelashes") ? asset + ".png" : null;
        }

        static void BindBaseMap(Material mat, string slug, string file)
        {
            if (file == null || mat.GetTexture("_BaseMap") != null) return;
            string path = ArtRoot + "/" + slug + "/Textures/" + file;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (tex == null)
            {
                Debug.LogWarning("[Ward0] Look-dev: base map not found, " + mat.name + " stays untextured: " + path);
                return;
            }
            mat.SetTexture("_BaseMap", tex);
            mat.SetTexture("_MainTex", tex);
        }

        static Texture2D FabricNormal()
        {
            var importer = AssetImporter.GetAtPath(FabricNormalPath) as TextureImporter;
            if (importer == null) return null;
            if (importer.textureType != TextureImporterType.NormalMap || importer.wrapMode != TextureWrapMode.Repeat || importer.maxTextureSize != 1024)
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.maxTextureSize = 1024;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(FabricNormalPath);
        }

        // Every normal map found in the character's texture folder is checked for the right import type; the skin one is returned.
        static Texture2D SkinNormal(string slug)
        {
            string dir = ArtRoot + "/" + slug + "/Textures";
            if (!AssetDatabase.IsValidFolder(dir)) return null;
            Texture2D skin = null;
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { dir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string low = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                if (!low.Contains("norm")) continue;
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer != null && importer.textureType != TextureImporterType.NormalMap)
                {
                    importer.textureType = TextureImporterType.NormalMap;
                    importer.SaveAndReimport();
                }
                if (low.Contains("skin")) skin = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            return skin;
        }

        static bool HasAny(string value, params string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
                if (value.Contains(tokens[i])) return true;
            return false;
        }
    }
}
