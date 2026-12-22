// Copy into Assets/Editor of a disposable Unity project with LilMCR, VRCSDK, NDMF and MA.
// Run Unity -batchmode -nographics -projectPath <copy> -executeMethod ParamCompressorChecks.Run -logFile <path>
using System;
using System.Linq;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

public static class ParamCompressorChecks
{
    const string Folder = "Assets/lilMCRParamCheck";
    static GameObject root;
    static MacaronParamCompressor compressor;

    static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    static int Estimated() => MacaronParamEstimate.Cached(root, compressor, false).Before;
    static int Built() => root.GetComponent<VRCAvatarDescriptor>().expressionParameters.CalcTotalCost();

    static void Setup(bool ownAssets)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        MacaronCore.EnsureFolder(Folder);
        root = new GameObject("ParamCheck");
        root.AddComponent<Animator>();
        var descriptor = root.AddComponent<VRCAvatarDescriptor>();
        descriptor.customExpressions = true;
        descriptor.customizeAnimationLayers = true;
        VRCAvatarDescriptor.CustomAnimLayer Layer(VRCAvatarDescriptor.AnimLayerType type) => new VRCAvatarDescriptor.CustomAnimLayer { type = type, isDefault = true };
        descriptor.baseAnimationLayers = new[] { VRCAvatarDescriptor.AnimLayerType.Base, VRCAvatarDescriptor.AnimLayerType.Additive, VRCAvatarDescriptor.AnimLayerType.Gesture,
            VRCAvatarDescriptor.AnimLayerType.Action, VRCAvatarDescriptor.AnimLayerType.FX }.Select(Layer).ToArray();
        descriptor.specialAnimationLayers = new[] { VRCAvatarDescriptor.AnimLayerType.Sitting, VRCAvatarDescriptor.AnimLayerType.TPose, VRCAvatarDescriptor.AnimLayerType.IKPose }.Select(Layer).ToArray();
        if (ownAssets)
        {
            var own = ScriptableObject.CreateInstance<VRCExpressionParameters>();
            own.parameters = new VRCExpressionParameters.Parameter[0];
            AssetDatabase.CreateAsset(own, Folder + "/Parameters.asset");
            descriptor.expressionParameters = own;
            var menu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            AssetDatabase.CreateAsset(menu, Folder + "/Menu.asset");
            descriptor.expressionsMenu = menu;
        }
        compressor = MacaronParamCompressorSetup.Add(root).GetComponent<MacaronParamCompressor>();
    }

    static void AddBools(string name, int count)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.AddComponent<ModularAvatarParameters>().parameters = Enumerable.Range(0, count)
            .Select(i => new ParameterConfig { nameOrPrefix = name + i, syncType = ParameterSyncType.Bool }).ToList();
    }

    static void InspectorSeesNewParameters()
    {
        Setup(true); AddBools("A", 10);
        var first = Editor.CreateEditor(compressor);
        Require(Estimated() == 10, "first estimate " + Estimated());
        Object.DestroyImmediate(first);
        AddBools("B", 20);
        var again = Editor.CreateEditor(compressor);
        Require(Estimated() == 30, "selecting the compressor again shows an old estimate " + Estimated());
        Object.DestroyImmediate(again);
    }

    static void NoticeSeesNewParameters()
    {
        Setup(true); AddBools("A", 10);
        Require(Estimated() == 10, "first estimate " + Estimated());
        AddBools("B", 290);
        MacaronParamNotice.ResetEstimate();
        Require(Estimated() == 300, "the upload notice shows an old estimate " + Estimated());
    }

    static void NoParametersAsset()
    {
        Setup(false); AddBools("A", 10);
        int estimated = Estimated();
        AvatarProcessor.ProcessAvatar(root);
        Require(estimated > 10 && Built() == estimated, $"estimate {estimated}, build {Built()}");
    }

    static void EstimateMatchesBuild()
    {
        Setup(true); AddBools("A", 300);
        var merge = new GameObject("Merge").AddComponent<ModularAvatarMergeAnimator>();
        merge.transform.SetParent(root.transform, false);
        merge.animator = AnimatorController.CreateAnimatorControllerAtPath(Folder + "/FX.controller");
        merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
        var estimate = MacaronParamEstimate.Cached(root, compressor, true);
        Require(estimate.Before == 300 && estimate.Compresses && estimate.After <= 256, $"estimate {estimate.Before} -> {estimate.After}");
        AvatarProcessor.ProcessAvatar(root);
        Require(Built() == estimate.After, $"estimate {estimate.After}, build {Built()}");
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0, passed = 0;
        foreach (var test in new Action[] { InspectorSeesNewParameters, NoticeSeesNewParameters, NoParametersAsset, EstimateMatchesBuild })
        {
            try { test(); Debug.Log("PARAM PASS " + test.Method.Name); passed++; }
            catch (Exception e) { Debug.LogError("PARAM FAIL " + test.Method.Name + " " + e.GetBaseException()); failed++; }
        }
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        AssetDatabase.DeleteAsset(Folder);
        Debug.Log($"PARAM RESULT passed={passed} failed={failed}");
        EditorApplication.Exit(failed == 0 ? 0 : 1);
    }
}
