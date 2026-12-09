using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// One-click fix for retargeting the Kevin Iglesias female clips onto
/// Adventures_woman.
///
/// Two things it repairs:
///  1. Root height — the pack's clips ship with "Based Upon: Original", which
///     forces the root Y from the SOURCE rig. On a differently-proportioned
///     model that drives the character down through the floor. This switches
///     them to "Based Upon: Feet" (heightFromFeet), which keeps feet on the
///     ground for any rig.
///  2. Builds a valid Idle/Walk AnimatorController through Unity's API
///     (hand-written .controller YAML is easy to get subtly wrong).
///
/// Menu: Tools > RealDriver > Fix Woman Animation
/// </summary>
public static class FixWomanAnimation
{
    const string AnimRoot   = "Assets/Kevin Iglesias/Human Animations/Animations/Female";
    const string IdleFbx    = AnimRoot + "/Idles/HumanF@Idle01.fbx";
    const string WalkFbx    = AnimRoot + "/Movement/Walk/HumanF@Walk01_Forward.fbx";
    const string OutputPath = "Assets/Adventures_woman/WomanLocomotion.controller";

    [MenuItem("Tools/RealDriver/Fix Woman Animation")]
    public static void Run()
    {
        int fixedClips = FixClipRootHeight();
        var controller = BuildController();

        if (controller != null)
            Debug.Log($"[FixWomanAnimation] fixed {fixedClips} clip(s); controller at {OutputPath}. " +
                      "Now assign it + the Avatar on the character's Animator (or use " +
                      "Tools > RealDriver > Setup Selected Woman with her selected).");
    }

    /// Switch every female clip to "Based Upon: Feet" so the root height comes
    /// from the target rig instead of the source rig.
    static int FixClipRootHeight()
    {
        int n = 0;
        foreach (var path in Directory.GetFiles(AnimRoot, "*.fbx", SearchOption.AllDirectories))
        {
            string p = path.Replace('\\', '/');
            var imp = AssetImporter.GetAtPath(p) as ModelImporter;
            if (imp == null) continue;

            var clips = imp.clipAnimations;
            if (clips == null || clips.Length == 0) clips = imp.defaultClipAnimations;
            if (clips == null || clips.Length == 0) continue;

            bool changed = false;
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i].keepOriginalPositionY || !clips[i].heightFromFeet)
                {
                    clips[i].lockRootHeightY   = true;   // Bake Into Pose
                    clips[i].keepOriginalPositionY = false;
                    clips[i].heightFromFeet    = true;   // Based Upon: Feet
                    changed = true;
                }
            }
            if (!changed) continue;

            imp.clipAnimations = clips;
            imp.SaveAndReimport();
            n++;
        }
        return n;
    }

    static AnimatorController BuildController()
    {
        var idle = LoadClip(IdleFbx);
        var walk = LoadClip(WalkFbx);
        if (idle == null)
        {
            Debug.LogError("[FixWomanAnimation] could not load the idle clip at " + IdleFbx);
            return null;
        }

        AssetDatabase.DeleteAsset(OutputPath);
        var ac = AnimatorController.CreateAnimatorControllerAtPath(OutputPath);
        ac.AddParameter("Speed", AnimatorControllerParameterType.Float);

        var sm = ac.layers[0].stateMachine;
        var sIdle = sm.AddState("Idle");
        sIdle.motion = idle;
        sm.defaultState = sIdle;

        if (walk != null)
        {
            var sWalk = sm.AddState("Walk");
            sWalk.motion = walk;

            var toWalk = sIdle.AddTransition(sWalk);
            toWalk.hasExitTime = false;
            toWalk.duration = 0.15f;
            toWalk.AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");

            var toIdle = sWalk.AddTransition(sIdle);
            toIdle.hasExitTime = false;
            toIdle.duration = 0.15f;
            toIdle.AddCondition(AnimatorConditionMode.Less, 0.1f, "Speed");
        }

        EditorUtility.SetDirty(ac);
        AssetDatabase.SaveAssets();
        return ac;
    }

    static AnimationClip LoadClip(string fbxPath)
    {
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
        {
            var c = o as AnimationClip;
            if (c != null && !c.name.StartsWith("__preview")) return c;
        }
        return null;
    }

    /// Assign the Avatar + controller onto the selected character.
    [MenuItem("Tools/RealDriver/Setup Selected Woman")]
    public static void SetupSelected()
    {
        var go = Selection.activeGameObject;
        if (go == null) { Debug.LogError("[FixWomanAnimation] select the woman in the Hierarchy first."); return; }

        var anim = go.GetComponentInChildren<Animator>();
        if (anim == null) { Debug.LogError("[FixWomanAnimation] no Animator on the selection."); return; }

        var avatar = AssetDatabase.LoadAssetAtPath<Avatar>("Assets/Adventures_woman/Mesh/Adventures_woman.FBX");
        if (avatar == null)
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath("Assets/Adventures_woman/Mesh/Adventures_woman.FBX"))
                if (o is Avatar a) { avatar = a; break; }

        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(OutputPath);

        if (avatar != null) anim.avatar = avatar;
        if (ac != null) anim.runtimeAnimatorController = ac;
        anim.applyRootMotion = false;          // in-place clips: don't let them move her

        EditorUtility.SetDirty(anim);
        Debug.Log($"[FixWomanAnimation] {go.name}: avatar={(avatar ? avatar.name : "NULL")}, " +
                  $"controller={(ac ? ac.name : "NULL")}, applyRootMotion=false");
    }
}
