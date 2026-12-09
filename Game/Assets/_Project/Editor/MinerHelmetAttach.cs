using UnityEditor;
using UnityEngine;

namespace Ward0.EditorTools
{
        /// <summary>
        /// Parents the shared miner helmet to mixamorig:Head.
        /// On this rig the bone's +Y points out the nape and its +Z points up, so the helmet
        /// mesh (crown +Y, lamp +Z) is pitched 90° on X before it is seated on the skull.
        /// </summary>
        public static class MinerHelmetAttach
    {
        const string HelmetFbx = "Assets/_Project/Art/Characters/Imported/Props/MinerHelmet.fbx";
        const string MatDir = "Assets/_Project/Art/Characters/Imported/Props/Materials";

        static Material _helmet, _lamp, _lens;

        /// <summary>Drops any fitted helmet and turns hair renderers back on.</summary>
        public static void RemoveHelmetsAndShowHair(GameObject rig)
        {
            var remove = new System.Collections.Generic.List<GameObject>();
            foreach (var t in rig.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t == rig.transform) continue;
                if (t.name == "MinerHelmet" || t.name == "Headlamp") remove.Add(t.gameObject);
            }
            for (int i = 0; i < remove.Count; i++)
                if (remove[i] != null) Object.DestroyImmediate(remove[i]);
            foreach (var renderer in rig.GetComponentsInChildren<Renderer>(true))
            {
                if (!IsHair(renderer.gameObject.name)) continue;
                renderer.gameObject.SetActive(true);
            }
        }

        public static void Attach(GameObject rig, bool headlamp)
        {
            var head = Find(rig.transform, "mixamorig:Head");
            if (head == null)
            {
                Debug.LogError("[Ward0] No mixamorig:Head on " + rig.name + "; helmet skipped.");
                return;
            }
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(HelmetFbx);
            if (model == null)
            {
                Debug.LogError("[Ward0] Missing " + HelmetFbx + ". Run the helmet Blender script first.");
                return;
            }
            EnsureMaterials();
            var existing = head.Find("MinerHelmet");
            if (existing != null) Object.DestroyImmediate(existing.gameObject);
            var helmet = (GameObject)PrefabUtility.InstantiatePrefab(model);
            if (PrefabUtility.IsPartOfPrefabInstance(helmet))
                PrefabUtility.UnpackPrefabInstance(helmet, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            helmet.name = "MinerHelmet";
            helmet.transform.SetParent(head, false);
            var renderer = helmet.GetComponentInChildren<Renderer>();
            if (renderer != null && _helmet != null && _lamp != null && _lens != null)
                renderer.sharedMaterials = new[] { _helmet, _lamp, _lens };
            Seat(rig.transform, head, helmet.transform);
            HideHair(rig);
            if (headlamp) AddLamp(helmet.transform);
        }

        static void Seat(Transform rig, Transform head, Transform helmet)
        {
            var eyeL = Find(rig, "Eye_L");
            var eyeR = Find(rig, "Eye_R");
            Vector3 eye = head.InverseTransformPoint(Midpoint(eyeL, eyeR, head));
            float span = 0.06f;
            if (eyeL != null && eyeR != null)
                span = Vector3.Distance(head.InverseTransformPoint(eyeL.position), head.InverseTransformPoint(eyeR.position));
            float scale = Mathf.Clamp(span / 0.062f, 0.96f, 1.08f);
            // +90 X swings the lamp from the ceiling onto the face and the crown from the nape onto the skull.
            helmet.localRotation = Quaternion.Euler(90f, 0f, 0f);
            helmet.localScale = Vector3.one * scale;
            // Bone +Y is the nape, bone +Z is up. Sit the shell just behind the eyes and under the crown.
            helmet.localPosition = new Vector3(0f, eye.y + 0.04f * scale, eye.z - 0.02f * scale);
        }

        static void HideHair(GameObject rig)
        {
            foreach (var renderer in rig.GetComponentsInChildren<Renderer>(true))
            {
                if (!IsHair(renderer.gameObject.name)) continue;
                renderer.gameObject.SetActive(false);
            }
        }

        static void AddLamp(Transform helmet)
        {
            var go = new GameObject("Headlamp");
            go.transform.SetParent(helmet, false);
            go.transform.localPosition = new Vector3(0f, 0.02f, 0.14f);
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.86f, 0.62f);
            light.intensity = 0.45f;
            light.range = 2.2f;
            light.shadows = LightShadows.None;
        }

        static void EnsureMaterials()
        {
            EnsureFolder(MatDir);
            _helmet = Solid(MatDir + "/Helmet.mat", new Color(0.42f, 0.28f, 0.05f), 0.25f, 0.05f, Color.black, 0f);
            _lamp = Solid(MatDir + "/Lamp.mat", new Color(0.14f, 0.14f, 0.15f), 0.45f, 0.8f, Color.black, 2f);
            _lens = Solid(MatDir + "/Lens.mat", new Color(0.15f, 0.12f, 0.08f), 0.25f, 0f, new Color(0.65f, 0.45f, 0.22f), 2f);
        }

        static Material Solid(string path, Color color, float smoothness, float metallic, Color emission, float cull)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Cull", cull);
            mat.SetColor("_EmissionColor", emission);
            if (emission.maxColorComponent > 0.01f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Vector3 Midpoint(Transform a, Transform b, Transform fallback)
        {
            if (a != null && b != null) return (a.position + b.position) * 0.5f;
            if (a != null) return a.position;
            if (b != null) return b.position;
            return fallback.position + fallback.forward * 0.06f + fallback.up * 0.08f;
        }

        static bool IsHair(string name)
        {
            string low = name.ToLowerInvariant();
            if (low.Contains("beard") || low.Contains("moustache") || low.Contains("brow") || low.Contains("lash")) return false;
            return low.Contains("hair") || low.Contains("braid") || low.Contains("ponytail") || low.Contains("afro")
                || low.Contains("bob") || low.Contains("bun") || low.Contains("messy") || low.Contains("side_do") || low.Contains("short0");
        }

        static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = System.IO.Path.GetDirectoryName(assetPath).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(assetPath));
        }
    }

    public static class ImportedTextureCompression
    {
        public static void Apply()
        {
            int n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/_Project/Art/Characters/Imported" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;
                bool dirty = importer.maxTextureSize != 1024
                    || importer.textureCompression != TextureImporterCompression.Compressed
                    || !importer.crunchedCompression
                    || importer.compressionQuality != 50;
                if (!dirty) continue;
                importer.maxTextureSize = 1024;
                importer.textureCompression = TextureImporterCompression.Compressed;
                importer.crunchedCompression = true;
                importer.compressionQuality = 50;
                importer.SaveAndReimport();
                n++;
            }
            if (n > 0) Debug.Log("[Ward0] Compressed " + n + " imported character textures to 1024 crunched.");
        }
    }
}
