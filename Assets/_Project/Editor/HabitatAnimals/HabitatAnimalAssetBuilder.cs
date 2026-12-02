using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

// Builds the forest animals from the rigged FBXs in Assets/_Project/Art/Animals/<Animal>:
// Generic rig import (one avatar per animal, no root motion), per-animal materials, an Animator Controller and a
// prefab in Assets/_Project/Prefabs/Animals. Re-runnable: Tools > Susupjung > Build Habitat Animals.
//
// Prefab layout: <Animal> (root, identity) > Model (the FBX, Animator + controller). The Model child is turned so
// the animal faces +Z, scaled so its longest side is 1 unit and moved so its feet sit on the root's origin.
// HabitatAnimalView scales the whole prefab by its Model Size and turns the root toward where it walks.
//
// Deer: every Blender export bakes the file's own current pose into the other takes (deer.sit.fbx's eating and
// turn-head are sitting, legs through the ground), so each deer clip is taken from the file named after it.
public static class HabitatAnimalAssetBuilder
{
    private const string ArtRoot = "Assets/_Project/Art/Animals";
    private const string PrefabRoot = "Assets/_Project/Prefabs/Animals";

    private sealed class ClipSpec
    {
        public string File, Take, Name;
        public bool Loop;
    }

    private sealed class AnimalSpec
    {
        public string Name, Model;
        public float FacingYaw; // Yaw that turns the model's head toward +Z.
        public string PoseClip; // Clip sampled to measure the standing pose.
        public ClipSpec[] Clips;
    }

    private static readonly AnimalSpec[] Animals =
    {
        new AnimalSpec
        {
            Name = "Squirrel", Model = "squirrel_v3.walkjump.fbx", FacingYaw = 0f, PoseClip = "Idle",
            Clips = new[]
            {
                new ClipSpec { File = "squirrel_v3.walkjump.fbx", Take = "metarig|idle", Name = "Idle", Loop = true },
                new ClipSpec { File = "squirrel_v3.walkjump.fbx", Take = "metarig|walk", Name = "Walk", Loop = true },
            }
        },
        new AnimalSpec
        {
            Name = "Rabbit", Model = "rabbit.walk.fbx", FacingYaw = 180f, PoseClip = "Idle",
            Clips = new[]
            {
                new ClipSpec { File = "rabbit.walk.fbx", Take = "metarig|idle", Name = "Idle", Loop = true },
                new ClipSpec { File = "rabbit.walk.fbx", Take = "metarig|jump", Name = "Jump", Loop = true },
            }
        },
        new AnimalSpec
        {
            Name = "Deer", Model = "deer.idle.fbx", FacingYaw = 180f, PoseClip = "Idle",
            Clips = new[]
            {
                new ClipSpec { File = "deer.idle.fbx", Take = "metarig|metarigAction", Name = "Idle", Loop = true },
                new ClipSpec { File = "deer.walk.fbx", Take = "metarig|walk", Name = "Walk", Loop = true },
                new ClipSpec { File = "deer.eating.fbx", Take = "metarig|eating", Name = "Eating", Loop = true },
                new ClipSpec { File = "deer.trun head.fbx", Take = "metarig|trun head", Name = "HeadTurn", Loop = false },
                new ClipSpec { File = "deer.sit.fbx", Take = "metarig|sit", Name = "Sit", Loop = true },
            }
        },
        new AnimalSpec
        {
            Name = "Otter", Model = "Otter.walk.fbx", FacingYaw = 180f, PoseClip = "Idle",
            Clips = new[]
            {
                new ClipSpec { File = "Otter.walk.fbx", Take = "metarig|idle", Name = "Idle", Loop = true },
                new ClipSpec { File = "Otter.walk.fbx", Take = "metarig|walk", Name = "Walk", Loop = true },
                new ClipSpec { File = "Otter.walk.fbx", Take = "metarig|swim", Name = "Swim", Loop = true },
            }
        },
        new AnimalSpec
        {
            Name = "Bee", Model = "bee.wing.fbx", FacingYaw = 180f, PoseClip = "Wing",
            Clips = new[]
            {
                new ClipSpec { File = "bee.wing.fbx", Take = "metarig|wing", Name = "Wing", Loop = true },
            }
        },
    };

    [MenuItem("Tools/Susupjung/Build Habitat Animals")]
    public static void BuildAll()
    {
        foreach (AnimalSpec animal in Animals) Build(animal);
        AssetDatabase.SaveAssets();
        Debug.Log("Habitat animals built.");
    }

    // Batch mode entry point.
    public static void BuildAllBatch()
    {
        int code = 0;
        try { BuildAll(); }
        catch (Exception exception) { Debug.LogException(exception); code = 1; }
        EditorApplication.Exit(code);
    }

    private static void Build(AnimalSpec animal)
    {
        string folder = $"{ArtRoot}/{animal.Name}";
        string modelPath = $"{folder}/{animal.Model}";

        // 1. The model: Generic rig, its own avatar, its own clips.
        var modelImporter = (ModelImporter)AssetImporter.GetAtPath(modelPath)
                            ?? throw new FileNotFoundException(modelPath);
        ConfigureRig(modelImporter, null);
        modelImporter.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        modelImporter.clipAnimations = ClipsFor(modelImporter, animal, animal.Model);
        modelImporter.SaveAndReimport();
        Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Avatar>().FirstOrDefault();

        // 2. Clip-only files share the model's avatar and import no materials.
        foreach (string file in animal.Clips.Select(c => c.File).Distinct().Where(f => f != animal.Model))
        {
            string path = $"{folder}/{file}";
            var importer = (ModelImporter)AssetImporter.GetAtPath(path) ?? throw new FileNotFoundException(path);
            ConfigureRig(importer, avatar);
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.clipAnimations = ClipsFor(importer, animal, file);
            importer.SaveAndReimport();
        }

        // 3. Per-animal materials (body.png / Material "body" exist in several animals).
        RemapMaterials(animal, folder, modelImporter);

        // 4. Animator Controller.
        var clips = new Dictionary<string, AnimationClip>();
        foreach (ClipSpec spec in animal.Clips)
        {
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath($"{folder}/{spec.File}").OfType<AnimationClip>()
                .FirstOrDefault(c => c.name == spec.Name);
            clips[spec.Name] = clip != null ? clip : throw new InvalidOperationException($"{animal.Name}: clip {spec.Name} missing in {spec.File}");
        }
        AnimatorController controller = BuildController(animal, $"{folder}/{animal.Name}Animator.controller", clips);

        // 5. Prefab.
        BuildPrefab(animal, modelPath, controller, clips[animal.PoseClip]);
    }

    private static void ConfigureRig(ModelImporter importer, Avatar source)
    {
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.avatarSetup = source == null ? ModelImporterAvatarSetup.CreateFromThisModel : ModelImporterAvatarSetup.CopyFromOther;
        importer.sourceAvatar = source;
        importer.motionNodeName = ""; // No root motion node.
        importer.importAnimation = true;
        importer.importCameras = false;
        importer.importLights = false;
        importer.animationCompression = ModelImporterAnimationCompression.Optimal;
    }

    private static ModelImporterClipAnimation[] ClipsFor(ModelImporter importer, AnimalSpec animal, string file)
    {
        var result = new List<ModelImporterClipAnimation>();
        foreach (ClipSpec spec in animal.Clips.Where(c => c.File == file))
        {
            TakeInfo take = importer.importedTakeInfos.FirstOrDefault(t => t.name == spec.Take);
            if (string.IsNullOrEmpty(take.name))
                throw new InvalidOperationException($"{animal.Name}: take '{spec.Take}' not found in {file}");
            result.Add(new ModelImporterClipAnimation
            {
                name = spec.Name,
                takeName = take.name,
                firstFrame = take.startTime * take.sampleRate,
                lastFrame = take.stopTime * take.sampleRate,
                loopTime = spec.Loop,
                loopPose = false,
                // Movement comes from code only: root transform stays baked into the pose.
                lockRootRotation = true,
                lockRootHeightY = true,
                lockRootPositionXZ = true,
                keepOriginalOrientation = true,
                keepOriginalPositionY = true,
                keepOriginalPositionXZ = true,
            });
        }
        return result.ToArray();
    }

    private static void RemapMaterials(AnimalSpec animal, string folder, ModelImporter importer)
    {
        string materialFolder = $"{folder}/Materials";
        if (!AssetDatabase.IsValidFolder(materialFolder)) AssetDatabase.CreateFolder(folder, "Materials");
        string modelPath = importer.assetPath;
        // Start from the FBX's own (embedded) materials so colours without a texture (the bee's eyes) survive.
        foreach (var pair in importer.GetExternalObjectMap().Where(p => p.Key.type == typeof(Material)).ToList())
            importer.RemoveRemap(pair.Key);
        importer.SaveAndReimport();
        foreach (Material embedded in AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Material>())
        {
            string slot = embedded.name;
            string path = $"{materialFolder}/{animal.Name}_{Sanitize(slot)}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(embedded) { name = $"{animal.Name}_{Sanitize(slot)}" };
                AssetDatabase.CreateAsset(material, path);
            }
            else material.CopyPropertiesFromMaterial(embedded);
            // Bind the texture from this animal's own folder only.
            Texture source = embedded.mainTexture;
            string textureName = source != null ? source.name : null;
            Texture2D texture = textureName == null ? null : AssetDatabase.LoadAssetAtPath<Texture2D>($"{folder}/{textureName}.png");
            if (source != null && texture == null)
                Debug.LogWarning($"{animal.Name}: texture {textureName}.png not found in {folder}; slot {slot} keeps no texture.");
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            material.mainTexture = texture;
            EditorUtility.SetDirty(material);
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), slot), material);
        }
        AssetDatabase.SaveAssets();
        importer.SaveAndReimport();
    }

    private static string Sanitize(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '.' || c == ' ' ? '_' : c));

    // Moving (bool): Idle <-> Walk/Jump. Swimming (bool, otter): Swim while moving on a Water Hex.
    // Deer idle actions (Eating / HeadTurn / Sit) are entered by HabitatAnimalView with CrossFade and return to Idle
    // on their own exit time.
    private static AnimatorController BuildController(AnimalSpec animal, string path, IReadOnlyDictionary<string, AnimationClip> clips)
    {
        AssetDatabase.DeleteAsset(path);
        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(path);
        AnimatorStateMachine machine = controller.layers[0].stateMachine;

        AnimatorState Add(string name, Vector3 at)
        {
            AnimatorState state = machine.AddState(name, at);
            state.motion = clips[name];
            state.writeDefaultValues = true;
            return state;
        }

        if (animal.Name == "Bee")
        {
            // One flying loop, moving or not.
            machine.defaultState = Add("Wing", new Vector3(300f, 100f));
            EditorUtility.SetDirty(controller);
            return controller;
        }

        controller.AddParameter("Moving", AnimatorControllerParameterType.Bool);
        AnimatorState idle = Add("Idle", new Vector3(300f, 0f));
        machine.defaultState = idle;
        string moveName = clips.ContainsKey("Jump") ? "Jump" : "Walk";
        AnimatorState move = Add(moveName, new Vector3(300f, 120f));
        Link(idle, move, 0.15f, ("Moving", true));
        Link(move, idle, 0.2f, ("Moving", false));

        if (clips.ContainsKey("Swim"))
        {
            controller.AddParameter("Swimming", AnimatorControllerParameterType.Bool);
            AnimatorState swim = Add("Swim", new Vector3(560f, 120f));
            Link(idle, swim, 0.2f, ("Moving", true), ("Swimming", true));
            Link(move, swim, 0.3f, ("Swimming", true));
            Link(swim, move, 0.3f, ("Swimming", false));
            Link(swim, idle, 0.25f, ("Moving", false));
            // Idle -> Walk only off the water.
            foreach (AnimatorStateTransition t in idle.transitions.Where(t => t.destinationState == move))
                t.AddCondition(AnimatorConditionMode.IfNot, 0f, "Swimming");
        }

        if (animal.Name == "Deer")
        {
            // Exit time on a looping state counts loops: Eating ~2 loops, Sit held ~3 loops, HeadTurn once.
            AddAction(Add("Eating", new Vector3(40f, -120f)), idle, move, 1.9f, 0.35f);
            AddAction(Add("HeadTurn", new Vector3(300f, -160f)), idle, move, 0.95f, 0.3f);
            AddAction(Add("Sit", new Vector3(560f, -120f)), idle, move, 2.9f, 0.6f);
        }

        EditorUtility.SetDirty(controller);
        return controller;
    }

    private static void AddAction(AnimatorState action, AnimatorState idle, AnimatorState move, float exitTime, float blend)
    {
        AnimatorStateTransition back = action.AddTransition(idle);
        back.hasExitTime = true;
        back.exitTime = exitTime;
        back.duration = blend;
        back.hasFixedDuration = true;
        // Safety: never slide along in a sitting pose if the walk starts anyway.
        Link(action, move, 0.3f, ("Moving", true));
    }

    private static void Link(AnimatorState from, AnimatorState to, float duration, params (string parameter, bool value)[] conditions)
    {
        AnimatorStateTransition transition = from.AddTransition(to);
        transition.hasExitTime = false;
        transition.duration = duration;
        transition.hasFixedDuration = true;
        foreach (var (parameter, value) in conditions)
            transition.AddCondition(value ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, parameter);
    }

    private static void BuildPrefab(AnimalSpec animal, string modelPath, AnimatorController controller, AnimationClip poseClip)
    {
        if (!AssetDatabase.IsValidFolder(PrefabRoot))
        {
            if (!AssetDatabase.IsValidFolder("Assets/_Project/Prefabs")) AssetDatabase.CreateFolder("Assets/_Project", "Prefabs");
            AssetDatabase.CreateFolder("Assets/_Project/Prefabs", "Animals");
        }
        var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        var root = new GameObject(animal.Name);
        try
        {
            var model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset, root.transform);
            model.name = "Model";
            Animator animator = model.GetComponent<Animator>() ?? model.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            // Measure the real skinned surface in the standing pose on a throwaway copy (the renderers' imported
            // bounds also cover every take and are far too large).
            Quaternion facing = Quaternion.Euler(0f, animal.FacingYaw, 0f);
            Bounds bounds;
            var probe = Object.Instantiate(modelAsset, Vector3.zero, facing);
            try
            {
                poseClip.SampleAnimation(probe, 0f);
                bounds = MeasureSkin(probe);
            }
            finally { Object.DestroyImmediate(probe); }
            float longest = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            float scale = 1f / longest;
            model.transform.localRotation = facing;
            model.transform.localScale = Vector3.one * scale;
            model.transform.localPosition = -new Vector3(bounds.center.x, bounds.min.y, bounds.center.z) * scale;

            string prefabPath = $"{PrefabRoot}/{animal.Name}.prefab";
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Debug.Log($"{animal.Name}: prefab {prefabPath}, standing size {bounds.size} -> scale {scale:F3}, facing yaw {animal.FacingYaw}");
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // Bounds of the posed skin in the root's space (the root is at the origin with no rotation).
    private static Bounds MeasureSkin(GameObject model)
    {
        bool any = false;
        Bounds total = default;
        var baked = new Mesh();
        foreach (SkinnedMeshRenderer skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            skin.BakeMesh(baked, true);
            foreach (Vector3 vertex in baked.vertices)
            {
                Vector3 point = skin.transform.TransformPoint(vertex);
                if (!any) { total = new Bounds(point, Vector3.zero); any = true; }
                else total.Encapsulate(point);
            }
        }
        Object.DestroyImmediate(baked);
        if (!any) throw new InvalidOperationException($"{model.name}: no skinned mesh to measure.");
        return total;
    }
}
