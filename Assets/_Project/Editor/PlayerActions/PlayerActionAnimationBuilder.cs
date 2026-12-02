using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Player action animations (자료/캐릭터/Anime, the same 45-bone metarig as Art/Player/PlayerCharacter.fbx):
//  - imports one clip per action FBX: Water <- metarig|water, Harvest <- metarig|Harvest, Chop <- metarig|tree
//    (Generic, no root motion, like the existing Idle/Walk/Seed imports);
//  - adds Water / Harvest / Chop triggers + states to PlayerLocomotion.controller next to Seed
//    (Any State → action, then back to Idle or Walk by exit time; Idle/Walk/Moving stay as they were);
//  - builds hand props from the meshes the water/axe FBX carry under hand.R, at the same local pose, into
//    Resources/PlayerProps (PlayerMovement shows them only while the matching action plays).
// Re-run from Tools/Player/Rebuild Action Animations after replacing an action FBX.
public static class PlayerActionAnimationBuilder
{
    private const string AnimRoot = "Assets/_Project/Art/PlayerAnimations";
    private const string ControllerPath = "Assets/_Project/Art/PlayerLocomotion.controller";
    private const string PropArtRoot = "Assets/_Project/Art/PlayerProps";
    private const string PropPrefabRoot = "Assets/_Project/Resources/PlayerProps";
    private const string TemplateMaterial = "Assets/_Project/Art/Player/Materials/body.mat";
    private const string HandPath = "metarig/spine/spine.001/spine.002/spine.003/shoulder.R/upper_arm.R/forearm.R/hand.R";

    private static readonly (string file, string take, string clip)[] Actions =
    {
        ("Water", "metarig|water", "Water"),
        ("Harvest", "metarig|Harvest", "Harvest"),
        ("Axe", "metarig|tree", "Chop"),
    };

    private static readonly (string fbx, string mesh, string texture, string prop)[] Props =
    {
        ("Water", "watering_can", "자료/캐릭터/Anime/watering_can/watering_can.png", "WateringCan"),
        ("Axe", "Cylinder", "자료/캐릭터/Anime/ax/ax.png", "Axe"),
    };

    [MenuItem("Tools/Player/Rebuild Action Animations")]
    public static void Build()
    {
        foreach (var action in Actions) ConfigureImporter(action.file, action.take, action.clip);
        BuildController();
        foreach (var prop in Props) BuildProp(prop.fbx, prop.mesh, prop.texture, prop.prop);
        AssetDatabase.SaveAssets();
        Debug.Log("[PlayerActionAnimationBuilder] Water/Harvest/Chop states and hand props rebuilt.");
    }

    private static void ConfigureImporter(string file, string take, string clipName)
    {
        string path = $"{AnimRoot}/{file}.fbx";
        var importer = (ModelImporter)AssetImporter.GetAtPath(path);
        if (importer == null) throw new IOException($"애니메이션 FBX가 없습니다: {path}");
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importAnimation = true;
        importer.resampleCurves = true;
        importer.animationCompression = ModelImporterAnimationCompression.Off;
        importer.importCameras = false;
        importer.importLights = false;
        importer.materialImportMode = ModelImporterMaterialImportMode.None; // Props get their own materials below.
        TakeInfo info = importer.importedTakeInfos.FirstOrDefault(t => t.name == take);
        if (string.IsNullOrEmpty(info.name)) throw new IOException($"{path}에 '{take}' 테이크가 없습니다.");
        var clip = new ModelImporterClipAnimation
        {
            name = clipName,
            takeName = take,
            firstFrame = Mathf.Round(info.startTime * info.sampleRate),
            lastFrame = Mathf.Round(info.stopTime * info.sampleRate),
            loopTime = false,
            lockRootRotation = true,
            lockRootHeightY = true,
            lockRootPositionXZ = true,
            keepOriginalOrientation = true,
            keepOriginalPositionY = true,
            keepOriginalPositionXZ = true,
        };
        importer.clipAnimations = new[] { clip };
        importer.SaveAndReimport();
    }

    private static AnimationClip Clip(string file, string name) =>
        AssetDatabase.LoadAllAssetsAtPath($"{AnimRoot}/{file}.fbx").OfType<AnimationClip>().FirstOrDefault(c => c.name == name)
        ?? throw new IOException($"{file}.fbx에서 '{name}' 클립을 찾을 수 없습니다.");

    private static void BuildController()
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null) throw new IOException($"Animator Controller가 없습니다: {ControllerPath}");
        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        AnimatorState idle = machine.states.Select(s => s.state).First(s => s.name == "Idle");
        AnimatorState walk = machine.states.Select(s => s.state).First(s => s.name == "Walk");

        int row = 0;
        foreach (var action in Actions)
        {
            row++;
            string name = action.clip;
            if (!controller.parameters.Any(p => p.name == name)) controller.AddParameter(name, AnimatorControllerParameterType.Trigger);
            AnimatorState state = machine.states.Select(s => s.state).FirstOrDefault(s => s.name == name)
                ?? machine.AddState(name, new Vector3(400f + 170f * row, 250f, 0f));
            state.motion = Clip(action.file, name);
            state.writeDefaultValues = true;
            state.speed = 1f;

            foreach (AnimatorStateTransition old in machine.anyStateTransitions.Where(t => t.destinationState == state).ToArray())
                machine.RemoveAnyStateTransition(old);
            AnimatorStateTransition enter = machine.AddAnyStateTransition(state);
            enter.AddCondition(AnimatorConditionMode.If, 0f, name);
            enter.hasExitTime = false;
            enter.hasFixedDuration = true;
            enter.duration = 0.08f;
            enter.canTransitionToSelf = true; // Every chop hit restarts the swing.

            foreach (AnimatorStateTransition old in state.transitions.ToArray()) state.RemoveTransition(old);
            AddExit(state, walk, AnimatorConditionMode.If);
            AddExit(state, idle, AnimatorConditionMode.IfNot);
        }
        EditorUtility.SetDirty(controller);
    }

    // Back to locomotion once the action has played (never parked in the action state).
    private static void AddExit(AnimatorState from, AnimatorState to, AnimatorConditionMode moving)
    {
        AnimatorStateTransition exit = from.AddTransition(to);
        exit.AddCondition(moving, 0f, "Moving");
        exit.hasExitTime = true;
        exit.exitTime = 0.92f;
        exit.hasFixedDuration = true;
        exit.duration = 0.12f;
    }

    private static void BuildProp(string fbx, string meshName, string textureSource, string propName)
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>($"{AnimRoot}/{fbx}.fbx");
        Transform hand = model.transform.Find(HandPath);
        Transform source = hand != null ? hand.Find(meshName) : null;
        if (source == null) throw new IOException($"{fbx}.fbx의 hand.R 아래에 '{meshName}'이 없습니다.");
        Mesh mesh = source.GetComponent<MeshFilter>()?.sharedMesh;
        if (mesh == null) throw new IOException($"{fbx}.fbx '{meshName}'에 메시가 없습니다.");

        Directory.CreateDirectory(PropArtRoot);
        Directory.CreateDirectory(PropPrefabRoot);
        string projectRoot = Path.GetDirectoryName(Application.dataPath);
        string texturePath = $"{PropArtRoot}/{propName}.png";
        File.Copy(Path.Combine(projectRoot, textureSource), Path.Combine(projectRoot, texturePath), true);
        AssetDatabase.ImportAsset(texturePath, ImportAssetOptions.ForceSynchronousImport);
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);

        string materialPath = $"{PropArtRoot}/{propName}.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            material = new Material(AssetDatabase.LoadAssetAtPath<Material>(TemplateMaterial)) { name = propName };
            AssetDatabase.CreateAsset(material, materialPath);
        }
        material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        EditorUtility.SetDirty(material);

        var prop = new GameObject(propName);
        try
        {
            // Same pose relative to hand.R as in the source FBX, so the prop sits where the animator modelled it.
            prop.transform.localPosition = source.localPosition;
            prop.transform.localRotation = source.localRotation;
            prop.transform.localScale = source.localScale;
            prop.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = prop.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = Enumerable.Repeat(material, Mathf.Max(1, mesh.subMeshCount)).ToArray();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            PrefabUtility.SaveAsPrefabAsset(prop, $"{PropPrefabRoot}/{propName}.prefab", out bool saved);
            if (!saved) throw new IOException($"소품 프리팹 저장 실패: {propName}");
        }
        finally { Object.DestroyImmediate(prop); }
    }
}
