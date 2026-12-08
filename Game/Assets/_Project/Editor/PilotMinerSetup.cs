using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;
using Ward0.Gameplay;

namespace Ward0.EditorTools
{
    /// <summary>
    /// One-shot import of the Rauf pilot FBX into a cell-miner prefab and the character catalog.
    /// Does not touch the other roster files or the procedural CharacterKit output.
    /// </summary>
    public static class PilotMinerSetup
    {
        const string Fbx = "Assets/ThirdParty/Characters/Raw_MPFB/01_Rauf_Demir.fbx";
        const string ArtRoot = "Assets/_Project/Art/Characters/Imported/Rauf";
        const string TexDir = ArtRoot + "/Textures";
        const string MatDir = ArtRoot + "/Materials";
        const string PrefabPath = "Assets/_Project/Prefabs/Characters/MinerFigure_Imported.prefab";
        const string AnimDir = "Assets/ThirdParty/Characters/Animations";
        const string ControllerPath = "Assets/_Project/Art/Characters/Imported/MinerAnimator.controller";
        static readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>();

        [MenuItem("Ward0/Characters/Setup Pilot Imported Miner")]
        public static void Setup()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(Fbx) == null)
            {
                Debug.LogError("[Ward0] Missing pilot FBX at " + Fbx);
                return;
            }
            EnsureFolder(ArtRoot);
            EnsureFolder(TexDir);
            EnsureFolder(MatDir);
            EnsureFolder("Assets/_Project/Prefabs");
            EnsureFolder("Assets/_Project/Prefabs/Characters");
            EnsureFolder("Assets/_Project/Resources");

            var importer = (ModelImporter)AssetImporter.GetAtPath(Fbx);
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            importer.materialLocation = ModelImporterMaterialLocation.External;
            importer.materialName = ModelImporterMaterialName.BasedOnMaterialName;
            importer.materialSearch = ModelImporterMaterialSearch.Everywhere;
            importer.importAnimation = true;
            importer.SaveAndReimport();
            importer.ExtractTextures(TexDir);
            ImportTexturesSynchronously();
            if (AssetDatabase.LoadAssetAtPath<Object>(PrefabPath) != null)
                AssetDatabase.DeleteAsset(PrefabPath);

            var avatar = FindAvatar();
            if (avatar == null || !avatar.isValid)
                Debug.LogWarning("[Ward0] Humanoid avatar for Rauf is missing or invalid. Check the Rig tab on the FBX.");

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(model);
            if (PrefabUtility.IsPartOfPrefabInstance(visual))
                PrefabUtility.UnpackPrefabInstance(visual, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            visual.name = "RaufModel";
            foreach (var collider in visual.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);
            // Gameplay rotates the prefab root toward the glass. The FBX faces the other way, so only the model child turns.
            var instance = new GameObject("MinerFigure_Imported");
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
                Debug.LogError("[Ward0] Pilot model is missing Skin, Eye_L, Eye_R or mixamorig:Head. Prefab was still written; check the bindings.");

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
            var existing = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            if (existing != null) animator.runtimeAnimatorController = existing;

            var subject = instance.GetComponent<MinerSubject>();
            if (subject == null) subject = instance.AddComponent<MinerSubject>();
            var variant = instance.GetComponent<MinerVariant>();
            if (variant == null) variant = instance.AddComponent<MinerVariant>();
            var bindings = instance.GetComponent<MinerVisualBindings>();
            if (bindings == null) bindings = instance.AddComponent<MinerVisualBindings>();

            SetRef(subject, "head", head);
            SetRef(subject, "armL", armL);
            SetRef(subject, "armR", armR);
            SetRef(subject, "body", spine);
            SetBool(subject, "useExternalAnimator", true);
            // Humanoid clips face +Z, which is the direction FaceGlass aims at the cell glass.
            SetFloat(subject, "externalFaceYawOffset", 0f);
            var eyes = new Object[] { eyeL != null ? eyeL.GetComponent<Renderer>() : null, eyeR != null ? eyeR.GetComponent<Renderer>() : null };
            SetArr(subject, "eyes", eyes);

            SetRef(variant, "eyeGlow", glow);
            SetArr(variant, "eyes", eyes);
            var vso = new SerializedObject(variant);
            var looks = vso.FindProperty("looks");
            looks.arraySize = 1;
            var look = looks.GetArrayElementAtIndex(0);
            look.FindPropertyRelative("name").stringValue = "Rauf";
            look.FindPropertyRelative("suit").colorValue = Color.white;
            look.FindPropertyRelative("hat").colorValue = Color.white;
            look.FindPropertyRelative("skin").colorValue = Color.white;
            look.FindPropertyRelative("hair").colorValue = Color.white;
            look.FindPropertyRelative("build").vector3Value = Vector3.one;
            look.FindPropertyRelative("height").floatValue = 1f;
            // Idle vein pulse stays under the URP bloom threshold of 1.
            vso.FindProperty("veinGlow").colorValue = new Color(0.12f, 0.02f, 0.03f);
            vso.ApplyModifiedPropertiesWithoutUndo();

            int skinSlot = MaterialSlot(skin, IsSkin);
            int suitSlot = MaterialSlot(suit, IsSuit);
            var bso = new SerializedObject(bindings);
            bso.FindProperty("skinRenderer").objectReferenceValue = skin;
            bso.FindProperty("skinMaterialIndex").intValue = Mathf.Max(0, skinSlot);
            bso.FindProperty("suitRenderer").objectReferenceValue = suit;
            bso.FindProperty("suitMaterialIndex").intValue = Mathf.Max(0, suitSlot);
            bso.FindProperty("eyeL").objectReferenceValue = eyes[0];
            bso.FindProperty("eyeR").objectReferenceValue = eyes[1];
            bso.ApplyModifiedPropertiesWithoutUndo();
            int mapped = AssignOwnedMaterials(instance);
            PrepareAnimatedMeshes(instance, head);
            int renderers = instance.GetComponentsInChildren<Renderer>(true).Length;

            PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath);
            Object.DestroyImmediate(instance);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            var saved = prefab.GetComponent<MinerSubject>();
            var catalog = AssetDatabase.LoadAssetAtPath<CharacterCatalog>(CharacterCatalog.AssetPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<CharacterCatalog>();
                AssetDatabase.CreateAsset(catalog, CharacterCatalog.AssetPath);
            }
            var cso = new SerializedObject(catalog);
            cso.FindProperty("cellMinerPrefab").objectReferenceValue = saved;
            cso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);
            EditorUtility.SetDirty(prefab);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            Debug.Log(RendererSummary(prefab, renderers, mapped));
        }

        [MenuItem("Ward0/Characters/Setup Pilot Animations")]
        public static void SetupAnimations()
        {
            var idle = ImportClip(AnimDir + "/miner_idle.fbx", true);
            var walk = ImportClip(AnimDir + "/miner_walk.fbx", true);
            var attack = ImportClip(AnimDir + "/miner_attack.fbx", false);
            var burn = ImportClip(AnimDir + "/miner_burn_death.fbx", false);
            if (idle == null || walk == null || attack == null || burn == null)
            {
                Debug.LogError("[Ward0] One of the four Mixamo clips failed to import.");
                return;
            }
            if (AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath) != null)
                AssetDatabase.DeleteAsset(ControllerPath);
            EnsureFolder("Assets/_Project/Art/Characters/Imported");
            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("Lunge", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Burn", AnimatorControllerParameterType.Trigger);
            var sm = controller.layers[0].stateMachine;
            var idleState = sm.AddState("Idle");
            idleState.motion = idle;
            sm.defaultState = idleState;
            var walkState = sm.AddState("Walk");
            walkState.motion = walk;
            var toWalk = idleState.AddTransition(walkState);
            toWalk.hasExitTime = false;
            toWalk.duration = 0.15f;
            toWalk.AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");
            var toIdle = walkState.AddTransition(idleState);
            toIdle.hasExitTime = false;
            toIdle.duration = 0.15f;
            toIdle.AddCondition(AnimatorConditionMode.Less, 0.1001f, "Speed");
            var lungeState = sm.AddState("Lunge");
            lungeState.motion = attack;
            var anyLunge = sm.AddAnyStateTransition(lungeState);
            anyLunge.hasExitTime = false;
            anyLunge.duration = 0.1f;
            anyLunge.canTransitionToSelf = false;
            anyLunge.AddCondition(AnimatorConditionMode.If, 0f, "Lunge");
            var lungeDone = lungeState.AddTransition(idleState);
            lungeDone.hasExitTime = true;
            lungeDone.exitTime = 0.95f;
            lungeDone.duration = 0.1f;
            var burnState = sm.AddState("Burn_Die");
            burnState.motion = burn;
            var anyBurn = sm.AddAnyStateTransition(burnState);
            anyBurn.hasExitTime = false;
            anyBurn.duration = 0.15f;
            anyBurn.canTransitionToSelf = false;
            anyBurn.AddCondition(AnimatorConditionMode.If, 0f, "Burn");
            EditorUtility.SetDirty(controller);
            AssignController(controller);
            AssetDatabase.SaveAssets();
            Debug.Log("[Ward0] Pilot animator ready: Idle/Walk/Lunge/Burn_Die on " + ControllerPath);
        }

        static AnimationClip ImportClip(string path, bool loop)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[Ward0] Missing animation FBX: " + path);
                return null;
            }
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.sourceAvatar = null;
            importer.importAnimation = true;
            var clips = importer.defaultClipAnimations;
            if (clips == null || clips.Length == 0) clips = importer.clipAnimations;
            if (clips == null || clips.Length == 0)
            {
                Debug.LogError("[Ward0] No animation take in " + path);
                return null;
            }
            for (int i = 0; i < clips.Length; i++)
            {
                clips[i].loopTime = loop;
                clips[i].loopPose = loop;
                clips[i].lockRootRotation = true;
                clips[i].lockRootHeightY = true;
                clips[i].keepOriginalPositionY = true;
                clips[i].keepOriginalOrientation = true;
                clips[i].lockRootPositionXZ = true;
            }
            importer.clipAnimations = clips;
            importer.SaveAndReimport();
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is AnimationClip clip && !clip.name.StartsWith("__preview")) return clip;
            }
            return null;
        }

        static void AssignController(RuntimeAnimatorController controller)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
            {
                Debug.LogError("[Ward0] " + PrefabPath + " is missing. Run Setup Pilot Imported Miner first.");
                return;
            }
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            var animator = root.GetComponentInChildren<Animator>(true);
            if (animator == null)
            {
                Debug.LogError("[Ward0] MinerFigure_Imported has no Animator. Run Setup Pilot Imported Miner first.");
                PrefabUtility.UnloadPrefabContents(root);
                return;
            }
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            PrefabUtility.UnloadPrefabContents(root);
        }

        static void ImportTexturesSynchronously()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var folders = new List<string> { TexDir, Path.ChangeExtension(Fbx, ".fbm") };
            foreach (var folder in folders)
            {
                string abs = Abs(folder);
                if (string.IsNullOrEmpty(abs) || !Directory.Exists(abs)) continue;
                foreach (var file in Directory.GetFiles(abs, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".tga" && ext != ".tif" && ext != ".tiff") continue;
                    string assetPath = ToAssetPath(file);
                    if (assetPath == null) continue;
                    AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                }
            }
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            IndexTextures();
        }

        static void IndexTextures()
        {
            Textures.Clear();
            var folders = new List<string>();
            if (AssetDatabase.IsValidFolder(TexDir)) folders.Add(TexDir);
            string fbm = Path.ChangeExtension(Fbx, ".fbm");
            if (AssetDatabase.IsValidFolder(fbm)) folders.Add(fbm);
            if (folders.Count == 0) return;
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", folders.ToArray()))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (tex == null) continue;
                Textures[Path.GetFileNameWithoutExtension(path).ToLowerInvariant()] = tex;
            }
        }

        static string Abs(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath) || !assetPath.StartsWith("Assets")) return null;
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? "", assetPath));
        }

        static string ToAssetPath(string absolute)
        {
            absolute = absolute.Replace('\\', '/');
            string data = Application.dataPath.Replace('\\', '/');
            if (!absolute.StartsWith(data)) return null;
            return "Assets" + absolute.Substring(data.Length);
        }

        static readonly Color PilotUniform = new Color(0.10f, 0.14f, 0.22f);
        static readonly Color PilotBoot = new Color(0.12f, 0.09f, 0.07f);
        static readonly Color PilotSkin = new Color(0.85f, 0.82f, 0.80f);

        static int AssignOwnedMaterials(GameObject root)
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
                    if (tex != null) mapped++;
                }
                renderer.sharedMaterials = owned;
                EditorUtility.SetDirty(renderer);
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
            string path = MatDir + "/" + Sanitize(objectName) + ".mat";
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
            bool eye = !brow && !lash && (low.Contains("eye_l") || low.Contains("eye_r"));
            bool skin = low.EndsWith("_body") && !low.Contains(".");
            bool teeth = low.Contains("teeth") || low.Contains("tooth");
            bool boots = low.Contains("boot") || low.Contains("shoe");
            bool uniform = !boots && HasAny(low, "coverall", "jacket", "pant", "trouser", "uniform");
            if (eye) FinishOpaque(mat, Color.white, 0.4f);
            else if (skin) FinishOpaque(mat, PilotSkin, 0.22f);
            else if (teeth) FinishOpaque(mat, Color.white, 0.3f);
            else if (boots) { FinishOpaque(mat, PilotBoot, 0.15f); Matte(mat); }
            else if (uniform) { FinishOpaque(mat, PilotUniform, 0.15f); Matte(mat); }
            else
            {
                mat.SetColor("_BaseColor", Color.white);
                mat.SetFloat("_Smoothness", 0.18f);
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

        static void PrepareAnimatedMeshes(GameObject root, Transform head)
        {
            foreach (var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                skinned.updateWhenOffscreen = true;
            foreach (var eyeName in new[] { "Eye_L", "Eye_R" })
            {
                var eye = FindTransform(root.transform, eyeName);
                if (eye == null || head == null) continue;
                if (eye.GetComponent<SkinnedMeshRenderer>() != null) continue;
                if (eye.parent != head) eye.SetParent(head, true);
            }
        }

        static string RendererSummary(GameObject root, int builtRenderers, int builtMaps)
        {
            int withMap = 0;
            int renderers = 0;
            int skinned = 0;
            int offscreen = 0;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                renderers++;
                var mats = renderer.sharedMaterials;
                if (mats.Length > 0 && mats[0] != null && mats[0].GetTexture("_BaseMap") != null) withMap++;
            }
            foreach (var skinnedRenderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                skinned++;
                if (skinnedRenderer.updateWhenOffscreen) offscreen++;
            }
            float yaw = 0f;
            var subject = root.GetComponent<MinerSubject>();
            if (subject != null)
            {
                var so = new SerializedObject(subject);
                yaw = so.FindProperty("externalFaceYawOffset").floatValue;
            }
            string eyes = "";
            foreach (var eyeName in new[] { "Eye_L", "Eye_R" })
            {
                var eye = FindTransform(root.transform, eyeName);
                if (eye == null) { eyes += " " + eyeName + "=missing"; continue; }
                var renderer = eye.GetComponent<Renderer>();
                var mat = renderer != null && renderer.sharedMaterials.Length > 0 ? renderer.sharedMaterials[0] : null;
                var tex = mat != null ? mat.GetTexture("_BaseMap") : null;
                float surface = mat != null && mat.HasProperty("_Surface") ? mat.GetFloat("_Surface") : -1f;
                string kind = eye.GetComponent<SkinnedMeshRenderer>() != null ? "SkinnedMeshRenderer" : "MeshRenderer";
                string parent = eye.parent != null ? eye.parent.name : "none";
                eyes += " | " + eyeName + " " + kind + " parent=" + parent
                    + " surface=" + surface.ToString("0") + " map=" + (tex != null ? tex.name : "NULL");
            }
            var glow = root.GetComponentInChildren<Light>(true);
            return "[Ward0] Pilot baseMap " + withMap + "/" + renderers
                + " (built " + builtMaps + "/" + builtRenderers + ")"
                + ", updateWhenOffscreen " + offscreen + "/" + skinned
                + ", externalFaceYawOffset=" + yaw.ToString("0")
                + ", EyeGlow intensity=" + (glow != null ? glow.intensity.ToString("0.##") : "?")
                + " range=" + (glow != null ? glow.range.ToString("0.##") : "?")
                + eyes;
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

        static Avatar FindAvatar()
        {
            foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(Fbx))
                if (obj is Avatar avatar) return avatar;
            return null;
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

        static bool IsSkin(string name)
        {
            string low = name.ToLowerInvariant();
            return low == "skin" || (low.Contains("skin") && !low.Contains("suit"));
        }

        static bool IsSuit(string name)
        {
            string low = name.ToLowerInvariant();
            return low.Contains("coverall") || low.Contains("worksuit") || low.Contains("suit");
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
