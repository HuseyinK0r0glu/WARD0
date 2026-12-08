using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Ward0.Gameplay;

namespace Ward0.EditorTools
{
    /// <summary>
    /// Builds a patrol animator and three imported patrol prefabs from the lowest-poly roster bodies.
    /// Does not rewrite the procedural InfectedPatrol.
    /// </summary>
    public static class PatrolImportSetup
    {
        const string AnimDir = "Assets/ThirdParty/Characters/Animations";
        const string ControllerPath = "Assets/_Project/Art/Characters/Imported/PatrolAnimator.controller";
        const string PrefabDir = "Assets/_Project/Prefabs/Characters/Imported";

        static readonly string[] Sources =
        {
            "03_Mert_Aslan",
            "08_Mei_Chen",
            "02_Ece_Yilmaz",
        };

        [MenuItem("Ward0/Characters/Build Imported Patrols")]
        public static void Build()
        {
            var controller = BuildController();
            if (controller == null) return;
            EnsureFolder(PrefabDir);
            var built = new PatrolEnemy[Sources.Length];
            for (int i = 0; i < Sources.Length; i++)
                built[i] = BuildPrefab(Sources[i], controller);

            var catalog = AssetDatabase.LoadAssetAtPath<CharacterCatalog>(CharacterCatalog.AssetPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<CharacterCatalog>();
                AssetDatabase.CreateAsset(catalog, CharacterCatalog.AssetPath);
            }
            var cso = new SerializedObject(catalog);
            cso.Update();
            var pool = cso.FindProperty("patrolPool");
            if (pool == null)
            {
                Debug.LogError("[Ward0] CharacterCatalog.patrolPool is missing. Reimport CharacterCatalog.cs and run this menu again.");
                return;
            }
            pool.arraySize = built.Length;
            for (int i = 0; i < built.Length; i++)
                pool.GetArrayElementAtIndex(i).objectReferenceValue = built[i];
            if (built[0] != null) cso.FindProperty("patrolPrefab").objectReferenceValue = built[0];
            cso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            int n = 0;
            for (int i = 0; i < built.Length; i++) if (built[i] != null) n++;
            ImportedTextureCompression.Apply();
            Debug.Log("[Ward0] Imported patrols " + n + "/3. patrolPrefab=" + (built[0] != null ? built[0].name : "null")
                + ". EnemyDirector walks the pool in order. No NavMeshAgent; movement stays on the transform.");
        }

        static RuntimeAnimatorController BuildController()
        {
            var idle = LoadClip(AnimDir + "/miner_idle.fbx");
            var walk = LoadClip(AnimDir + "/miner_walk.fbx");
            var attack = LoadClip(AnimDir + "/miner_attack.fbx");
            if (idle == null || walk == null || attack == null)
            {
                Debug.LogError("[Ward0] Patrol clips are missing. Run Ward0 > Characters > Setup Pilot Animations first.");
                return null;
            }
            if (AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath) != null)
                AssetDatabase.DeleteAsset(ControllerPath);
            EnsureFolder("Assets/_Project/Art/Characters/Imported");
            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("IsChasing", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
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
            var attackState = sm.AddState("Attack");
            attackState.motion = attack;
            var anyAttack = sm.AddAnyStateTransition(attackState);
            anyAttack.hasExitTime = false;
            anyAttack.duration = 0.1f;
            anyAttack.canTransitionToSelf = false;
            anyAttack.AddCondition(AnimatorConditionMode.If, 0f, "Attack");
            var attackDone = attackState.AddTransition(idleState);
            attackDone.hasExitTime = true;
            attackDone.exitTime = 0.9f;
            attackDone.duration = 0.1f;
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        static AnimationClip LoadClip(string path)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is AnimationClip clip && !clip.name.StartsWith("__preview")) return clip;
            return null;
        }

        static PatrolEnemy BuildPrefab(string idSlug, RuntimeAnimatorController controller)
        {
            string sourcePath = PrefabDir + "/" + idSlug + ".prefab";
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if (source == null)
            {
                Debug.LogError("[Ward0] Missing roster prefab " + sourcePath + ". Run Build All Imported Miners first.");
                return null;
            }
            string prefabPath = PrefabDir + "/Patrol_" + idSlug + ".prefab";
            if (AssetDatabase.LoadAssetAtPath<Object>(prefabPath) != null)
                AssetDatabase.DeleteAsset(prefabPath);

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            if (PrefabUtility.IsPartOfPrefabInstance(instance))
                PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.name = "Patrol_" + idSlug;
            var subject = instance.GetComponent<MinerSubject>();
            if (subject != null) Object.DestroyImmediate(subject);
            foreach (var collider in instance.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);
            var patrol = instance.GetComponent<PatrolEnemy>();
            if (patrol == null) patrol = instance.AddComponent<PatrolEnemy>();
            var visual = instance.transform.childCount > 0 ? instance.transform.GetChild(0) : instance.transform;
            visual.localPosition = Vector3.zero;
            visual.localRotation = Quaternion.identity;
            var animator = instance.GetComponentInChildren<Animator>();
            if (animator == null) animator = visual.gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            MinerHelmetAttach.RemoveHelmetsAndShowHair(instance);
            foreach (var skinned in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                skinned.updateWhenOffscreen = true;

            PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            Object.DestroyImmediate(instance);
            var saved = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            return saved != null ? saved.GetComponent<PatrolEnemy>() : null;
        }

        static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            string parent = System.IO.Path.GetDirectoryName(assetPath).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(assetPath));
        }
    }
}
