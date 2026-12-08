using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Ward0.Gameplay;

namespace Ward0.EditorTools
{
    /// <summary>
    /// Builds a prefab and URP materials for every Raw_MPFB roster FBX and fills CharacterCatalog.roster.
    /// Procedural CharacterKit prefabs are left alone.
    /// </summary>
    public static class BatchMinerSetup
    {
        const string RawDir = "Assets/ThirdParty/Characters/Raw_MPFB";
        const string PrefabDir = "Assets/_Project/Prefabs/Characters/Imported";
        const string ArtRoot = "Assets/_Project/Art/Characters/Imported";
        const string ControllerPath = "Assets/_Project/Art/Characters/Imported/MinerAnimator.controller";

        static readonly string[][] Roster =
        {
            new[] { "01", "Rauf_Demir", "Rauf Demir", "Vardiya ustası" },
            new[] { "02", "Ece_Yilmaz", "Ece Yılmaz", "Jeoloji stajyeri" },
            new[] { "03", "Mert_Aslan", "Mert Aslan", "Yeni madenci" },
            new[] { "04", "Hakan_Sonmez", "Hakan Sönmez", "Patlatma teknisyeni" },
            new[] { "05", "Leyla_Karaca", "Leyla Karaca", "Kuyu asansör operatörü" },
            new[] { "06", "Nisan_Korkmaz", "Nisan Korkmaz", "Saha sağlık / güvenlik" },
            new[] { "07", "Samuel_Okoye", "Samuel Okoye", "Elektrikçi" },
            new[] { "08", "Mei_Chen", "Mei Chen", "Pompa ve vana teknisyeni" },
            new[] { "09", "Ibrahim_Kaya", "İbrahim Kaya", "Eski ray ve lamba bakımcısı" },
            new[] { "10", "Amina_Diallo", "Amina Diallo", "Malzeme ve sayım" },
        };

        static readonly Color[] UniformTints =
        {
            new Color(0.10f, 0.14f, 0.22f),
            new Color(0.18f, 0.18f, 0.19f),
            new Color(0.24f, 0.22f, 0.16f),
            new Color(0.22f, 0.22f, 0.23f),
            new Color(0.26f, 0.18f, 0.13f),
            new Color(0.08f, 0.11f, 0.18f),
            new Color(0.14f, 0.15f, 0.16f),
            new Color(0.28f, 0.25f, 0.16f),
            new Color(0.19f, 0.19f, 0.20f),
            new Color(0.22f, 0.15f, 0.11f),
        };
        static readonly Color BootTint = new Color(0.12f, 0.09f, 0.07f);
        static readonly Color SkinTint = new Color(0.85f, 0.82f, 0.80f);

        static string _matDir;
        static Color _uniformTint;

        [MenuItem("Ward0/Characters/Build All Imported Miners")]
        public static void BuildAll()
        {
            EnsureFolder(PrefabDir);
            EnsureFolder("Assets/_Project/Resources");
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            if (controller == null)
                Debug.LogWarning("[Ward0] MinerAnimator.controller is missing. Prefabs will spawn in bind pose until Setup Pilot Animations has been run.");

            var built = new List<MinerSubject>();
            var log = new StringBuilder();
            var audit = new StringBuilder();
            audit.AppendLine("slug\trenderer\tpng");
            int mappedTotal = 0;
            int rendererTotal = 0;
            for (int i = 0; i < Roster.Length; i++)
            {
                var row = Roster[i];
                var subject = BuildOne(row[0], row[1], row[2], controller, UniformTints[i], audit, out int mapped, out int renderers);
                built.Add(subject);
                mappedTotal += mapped;
                rendererTotal += renderers;
                log.Append(row[0]).Append(' ').Append(row[1]).Append(subject != null ? " ok" : " FAILED")
                    .Append(" baseMap ").Append(mapped).Append('/').Append(renderers).Append("; ");
            }

            var catalog = AssetDatabase.LoadAssetAtPath<CharacterCatalog>(CharacterCatalog.AssetPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<CharacterCatalog>();
                AssetDatabase.CreateAsset(catalog, CharacterCatalog.AssetPath);
            }
            var cso = new SerializedObject(catalog);
            cso.Update();
            var roster = cso.FindProperty("roster");
            if (roster == null)
            {
                Debug.LogError("[Ward0] CharacterCatalog.roster is missing on the imported script. Reimport CharacterCatalog.cs, then run this menu again.");
                return;
            }
            roster.arraySize = Roster.Length;
            for (int i = 0; i < Roster.Length; i++)
            {
                var entry = roster.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("id").stringValue = Roster[i][0];
                entry.FindPropertyRelative("displayName").stringValue = Roster[i][2];
                entry.FindPropertyRelative("role").stringValue = Roster[i][3];
                entry.FindPropertyRelative("prefab").objectReferenceValue = built[i];
            }
            if (built[0] != null) cso.FindProperty("cellMinerPrefab").objectReferenceValue = built[0];
            cso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(CharacterCatalog.AssetPath, ImportAssetOptions.ForceUpdate);
            int filled = 0;
            var saved = AssetDatabase.LoadAssetAtPath<CharacterCatalog>(CharacterCatalog.AssetPath);
            if (saved != null && saved.Roster != null)
            {
                for (int i = 0; i < saved.Roster.Length; i++)
                    if (saved.Roster[i] != null && saved.Roster[i].Prefab != null) filled++;
            }
            ImportedTextureCompression.Apply();
            string auditPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "DevScripts", "material_audit.txt"));
            File.WriteAllText(auditPath, audit.ToString());
            if (filled == 0)
                Debug.LogError("[Ward0] CharacterCatalog.roster saved with no prefabs. " + log);
            else
                Debug.Log("[Ward0] Imported roster " + filled + "/10, baseMap " + mappedTotal + "/" + rendererTotal
                    + ". Audit: " + auditPath + "\n" + audit);
        }

        static MinerSubject BuildOne(string id, string slug, string display, RuntimeAnimatorController controller, Color uniform, StringBuilder audit, out int mapped, out int renderers)
        {
            mapped = 0;
            renderers = 0;
            string fbx = RawDir + "/" + id + "_" + slug + ".fbx";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(fbx) == null)
            {
                Debug.LogError("[Ward0] Missing roster FBX: " + fbx);
                return null;
            }
            string art = ArtRoot + "/" + slug;
            string texDir = art + "/Textures";
            _matDir = art + "/Materials";
            _uniformTint = uniform;
            EnsureFolder(art);
            EnsureFolder(texDir);
            EnsureFolder(_matDir);

            var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.sourceAvatar = null;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            importer.materialLocation = ModelImporterMaterialLocation.External;
            importer.materialName = ModelImporterMaterialName.BasedOnMaterialName;
            importer.materialSearch = ModelImporterMaterialSearch.Everywhere;
            importer.importAnimation = false;
            importer.SaveAndReimport();
            importer.ExtractTextures(texDir);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Avatar avatar = null;
            foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(fbx))
                if (obj is Avatar found) avatar = found;
            if (avatar == null || !avatar.isValid)
                Debug.LogWarning("[Ward0] Humanoid avatar missing for " + slug);

            string prefabPath = PrefabDir + "/" + id + "_" + slug + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<Object>(prefabPath) != null)
                AssetDatabase.DeleteAsset(prefabPath);

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
            if (PrefabUtility.IsPartOfPrefabInstance(visual))
                PrefabUtility.UnpackPrefabInstance(visual, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            visual.name = slug + "Model";
            foreach (var collider in visual.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);

            var instance = new GameObject(slug);
            visual.transform.SetParent(instance.transform, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;

            var skin = FindRenderer(instance, IsSkin);
            var suit = FindRenderer(instance, IsSuit);
            var eyeL = FindTransform(instance.transform, "Eye_L");
            var eyeR = FindTransform(instance.transform, "Eye_R");
            var head = FindTransform(instance.transform, "mixamorig:Head");
            var armL = FindTransform(instance.transform, "mixamorig:LeftArm");
            var armR = FindTransform(instance.transform, "mixamorig:RightArm");
            var spine = FindTransform(instance.transform, "mixamorig:Spine");
            if (skin == null || eyeL == null || eyeR == null || head == null)
                Debug.LogError("[Ward0] " + slug + " is missing Skin, Eye_L, Eye_R or mixamorig:Head.");

            var glowGo = new GameObject("EyeGlow");
            glowGo.transform.SetParent(head != null ? head : instance.transform, false);
            glowGo.transform.localPosition = new Vector3(0f, 0.02f, 0.08f);
            var glow = glowGo.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.12f, 0.05f);
            glow.intensity = 0.25f;
            glow.range = 0.8f;
            glow.shadows = LightShadows.None;
            glow.enabled = false;

            var animator = visual.GetComponent<Animator>();
            if (animator == null) animator = visual.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.runtimeAnimatorController = controller;
            foreach (var skinned in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                skinned.updateWhenOffscreen = true;

            var subject = instance.AddComponent<MinerSubject>();
            var variant = instance.AddComponent<MinerVariant>();
            var bindings = instance.AddComponent<MinerVisualBindings>();
            SetRef(subject, "head", head);
            SetRef(subject, "armL", armL);
            SetRef(subject, "armR", armR);
            SetRef(subject, "body", spine);
            SetBool(subject, "useExternalAnimator", true);
            SetFloat(subject, "externalFaceYawOffset", 0f);
            var eyes = new Object[] { eyeL != null ? eyeL.GetComponent<Renderer>() : null, eyeR != null ? eyeR.GetComponent<Renderer>() : null };
            SetArr(subject, "eyes", eyes);
            SetRef(variant, "eyeGlow", glow);
            SetArr(variant, "eyes", eyes);
            var vso = new SerializedObject(variant);
            var looks = vso.FindProperty("looks");
            looks.arraySize = 1;
            var look = looks.GetArrayElementAtIndex(0);
            look.FindPropertyRelative("name").stringValue = display;
            look.FindPropertyRelative("suit").colorValue = Color.white;
            look.FindPropertyRelative("hat").colorValue = Color.white;
            look.FindPropertyRelative("skin").colorValue = Color.white;
            look.FindPropertyRelative("hair").colorValue = Color.white;
            look.FindPropertyRelative("build").vector3Value = Vector3.one;
            look.FindPropertyRelative("height").floatValue = 1f;
            vso.FindProperty("veinGlow").colorValue = new Color(0.12f, 0.02f, 0.03f);
            vso.ApplyModifiedPropertiesWithoutUndo();

            var bso = new SerializedObject(bindings);
            bso.FindProperty("skinRenderer").objectReferenceValue = skin;
            bso.FindProperty("skinMaterialIndex").intValue = Mathf.Max(0, MaterialSlot(skin, IsSkin));
            bso.FindProperty("suitRenderer").objectReferenceValue = suit;
            bso.FindProperty("suitMaterialIndex").intValue = Mathf.Max(0, MaterialSlot(suit, IsSuit));
            bso.FindProperty("eyeL").objectReferenceValue = eyes[0];
            bso.FindProperty("eyeR").objectReferenceValue = eyes[1];
            bso.ApplyModifiedPropertiesWithoutUndo();

            mapped = AssignOwnedMaterials(instance, slug, audit);
            MinerHelmetAttach.RemoveHelmetsAndShowHair(instance);
            renderers = instance.GetComponentsInChildren<Renderer>(true).Length;
            PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            Object.DestroyImmediate(instance);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            return prefab != null ? prefab.GetComponent<MinerSubject>() : null;
        }

        static int AssignOwnedMaterials(GameObject root, string slug, StringBuilder audit)
        {
            int mapped = 0;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var sources = renderer.sharedMaterials;
                var owned = new Material[sources.Length];
                for (int i = 0; i < sources.Length; i++)
                {
                    var tex = TextureOf(sources[i]);
                    string matName = sources.Length == 1 ? renderer.gameObject.name : renderer.gameObject.name + "_" + i;
                    owned[i] = CreateOwnedMaterial(matName, tex, renderer.gameObject.name);
                    string png = "NULL";
                    if (tex != null)
                    {
                        mapped++;
                        png = Path.GetFileName(AssetDatabase.GetAssetPath(tex));
                        if (string.IsNullOrEmpty(png)) png = tex.name;
                    }
                    if (audit != null) audit.AppendLine(slug + "\t" + renderer.gameObject.name + "\t" + png);
                }
                renderer.sharedMaterials = owned;
            }
            return mapped;
        }

        static Texture2D TextureOf(Material source)
        {
            if (source == null) return null;
            Texture tex = null;
            if (source.HasProperty("_BaseMap")) tex = source.GetTexture("_BaseMap");
            if (tex == null && source.HasProperty("_MainTex")) tex = source.GetTexture("_MainTex");
            if (tex == null) tex = source.mainTexture;
            return tex as Texture2D;
        }

        static Material CreateOwnedMaterial(string objectName, Texture2D tex, string meshName)
        {
            string path = _matDir + "/" + Sanitize(objectName) + ".mat";
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            mat.SetTexture("_BaseMap", tex);
            mat.SetTexture("_MainTex", tex);
            mat.SetFloat("_Metallic", 0f);
            mat.DisableKeyword("_METALLICSPECGLOSSMAP");
            mat.SetTexture("_MetallicGlossMap", null);
            mat.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            mat.DisableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);
            mat.SetTexture("_EmissionMap", null);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            mat.SetFloat("_SpecularHighlights", 1f);
            mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.SetFloat("_EnvironmentReflections", 1f);
            mat.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            string low = meshName.ToLowerInvariant();
            bool brow = low.Contains("brow");
            bool lash = low.Contains("lash");
            bool eye = !brow && !lash && (low.Contains("eye_l") || low.Contains("eye_r") || low.EndsWith("eye_l") || low.EndsWith("eye_r") || low.Contains("/eye") || low.StartsWith("eye_"));
            bool skin = low.EndsWith("_body") && !low.Contains(".");
            bool teeth = low.Contains("teeth") || low.Contains("tooth");
            bool boots = low.Contains("boot") || low.Contains("shoe");
            bool glasses = low.Contains("glass");
            bool uniform = !boots && !glasses && HasAny(low, "coverall", "jacket", "pant", "trouser", "uniform");
            if (eye)
            {
                FinishOpaque(mat, Color.white, 0.4f);
            }
            else if (skin)
            {
                FinishOpaque(mat, SkinTint, 0.22f);
            }
            else if (teeth || glasses)
            {
                FinishOpaque(mat, Color.white, 0.3f);
            }
            else if (boots)
            {
                FinishOpaque(mat, BootTint, 0.15f);
                Matte(mat);
            }
            else if (uniform)
            {
                FinishOpaque(mat, _uniformTint, 0.15f);
                Matte(mat);
            }
            else
            {
                bool beard = low.Contains("beard") || low.Contains("moustache") || low.Contains("mustache");
                bool scalp = !brow && !lash && (low.Contains("hair") || low.Contains("braid") || low.Contains("ponytail")
                    || low.Contains("afro") || low.Contains("bob") || low.Contains("bun") || low.Contains("messy")
                    || low.Contains("side_do") || low.Contains("short0"));
                mat.SetColor("_BaseColor", beard || scalp ? new Color(0.65f, 0.65f, 0.65f) : Color.white);
                mat.SetFloat("_Smoothness", beard || scalp ? 0.08f : 0.18f);
                mat.SetFloat("_AlphaClip", 1f);
                mat.SetFloat("_Cutoff", 0.4f);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.SetOverrideTag("RenderType", "TransparentCutout");
                mat.renderQueue = (int)RenderQueue.AlphaTest;
                mat.SetFloat("_Cull", (float)CullMode.Off);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static void FinishOpaque(Material mat, Color color, float smoothness)
        {
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Surface", 0f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.One);
            mat.SetFloat("_DstBlend", (float)BlendMode.Zero);
            mat.SetFloat("_ZWrite", 1f);
            mat.SetFloat("_AlphaClip", 0f);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.SetOverrideTag("RenderType", "Opaque");
            mat.renderQueue = (int)RenderQueue.Geometry;
        }

        static void Matte(Material mat)
        {
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.SetFloat("_EnvironmentReflections", 0f);
            mat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        }

        static bool HasAny(string value, params string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
                if (value.Contains(tokens[i])) return true;
            return false;
        }

        static bool IsSkin(string name)
        {
            string low = name.ToLowerInvariant();
            return low == "skin" || (low.Contains("skin") && !low.Contains("suit"));
        }

        static bool IsSuit(string name)
        {
            string low = name.ToLowerInvariant();
            if (low.Contains("beard") || low.Contains("moustache") || low.Contains("hair") || low.Contains("brow") || low.Contains("lash") || low.Contains("boot") || low.Contains("shoe"))
                return false;
            return low.Contains("coverall") || low.Contains("worksuit") || low.Contains("suit") || low.Contains("jacket") || low.Contains("shirt") || low.Contains("sweater") || low.Contains("uniform");
        }

        static Renderer FindRenderer(GameObject root, System.Func<string, bool> match)
        {
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var mat in renderer.sharedMaterials)
                    if (mat != null && match(mat.name)) return renderer;
                if (match(renderer.name)) return renderer;
            }
            return null;
        }

        static int MaterialSlot(Renderer renderer, System.Func<string, bool> match)
        {
            if (renderer == null) return 0;
            var mats = renderer.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] != null && match(mats[i].name)) return i;
            return 0;
        }

        static Transform FindTransform(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = Path.GetDirectoryName(assetPath).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(assetPath));
        }

        static string Sanitize(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Replace(' ', '_');
        }

        static void SetRef(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            so.FindProperty(field).objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetFloat(Object target, string field, float value)
        {
            var so = new SerializedObject(target);
            so.FindProperty(field).floatValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetBool(Object target, string field, bool value)
        {
            var so = new SerializedObject(target);
            so.FindProperty(field).boolValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetArr(Object target, string field, Object[] values)
        {
            var so = new SerializedObject(target);
            var array = so.FindProperty(field);
            array.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
