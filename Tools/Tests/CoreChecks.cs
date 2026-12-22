// Copy to Assets/Editor in a disposable Unity project containing all lilMCR modules, the VRChat SDK and Modular Avatar.
// Unity -batchmode -nographics -projectPath <copy> -executeMethod CoreChecks.Run -logFile <log>
using System;
using System.Collections.Generic;
using System.Reflection;
using liltoon_MCR;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

public static class CoreChecks
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Folder = "Assets/lilMCRCoreCheck";

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static Material LilMaterial(string name)
    {
        var m = new Material(Shader.Find("lilToon")) { name = name };
        AssetDatabase.CreateAsset(m, Folder + "/" + name + ".mat");
        return m;
    }

    // Convert replaces the renderer's material: the MA colour toggles have to follow, and Restore has to put them back.
    static void CheckMaterialSwitches()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        MacaronCore.EnsureFolder(Folder);
        var avatar = new GameObject("MaterialSwitchCheck");
        var window = ScriptableObject.CreateInstance<MacaronConverter>();
        try
        {
            avatar.AddComponent<VRCAvatarDescriptor>();
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            body.transform.SetParent(avatar.transform, false);
            Material red = LilMaterial("Red"), blue = LilMaterial("Blue"), green = LilMaterial("Green"), unused = LilMaterial("Unused");
            var renderer = body.GetComponent<Renderer>();
            renderer.sharedMaterial = red;

            var menu = new GameObject("Menu");
            menu.transform.SetParent(avatar.transform, false);
            var swap = menu.AddComponent<ModularAvatarMaterialSwap>();
            swap.Swaps = new List<MatSwap> { new MatSwap { From = red, To = blue }, new MatSwap { From = unused, To = unused } };
            var setter = menu.AddComponent<ModularAvatarMaterialSetter>();
            setter.Objects = new List<MaterialSwitchObject> { new MaterialSwitchObject { Object = new AvatarObjectReference(body), Material = green, MaterialIndex = 0 } };
            Undo.IncrementCurrentGroup();

            MacaronConverter.ConvertAvatarForPcssOnly(avatar);
            Material converted = renderer.sharedMaterial;
            Require(converted != red && MacaronCore.IsMacaronMaterial(converted), "renderer was not converted");
            Require(swap.Swaps[0].From == converted, "Material Swap no longer matches the renderer");
            Require(swap.Swaps[0].To != blue && MacaronCore.IsMacaronMaterial(swap.Swaps[0].To), "Material Swap target was not converted");
            Require(swap.Swaps[1].From == unused && swap.Swaps[1].To == unused, "a swap without a renderer was changed");
            Require(setter.Objects[0].Material != green && MacaronCore.IsMacaronMaterial(setter.Objects[0].Material), "Material Setter was not converted");

            typeof(MacaronConverter).GetField("avatar", Instance).SetValue(window, avatar);
            typeof(MacaronConverter).GetMethod("Restore", Instance).Invoke(window, null);
            Require(renderer.sharedMaterial == red, "renderer was not restored");
            Require(swap.Swaps[0].From == red && swap.Swaps[0].To == blue, "Material Swap was not restored");
            Require(setter.Objects[0].Material == green, "Material Setter was not restored");

            Undo.PerformUndo();
            Require(renderer.sharedMaterial == converted && swap.Swaps[0].From == converted, "undo of Restore");
            Undo.PerformRedo();
            Require(renderer.sharedMaterial == red && swap.Swaps[0].From == red, "redo of Restore");
        }
        finally
        {
            Object.DestroyImmediate(window);
            Object.DestroyImmediate(avatar);
            AssetDatabase.DeleteAsset(MacaronCore.ConvertedMaterialsDir + "/MaterialSwitchCheck");
            AssetDatabase.DeleteAsset(Folder);
        }
    }

    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Disposable batch project only");
        int failed = 0;
        try { CheckMaterialSwitches(); Debug.Log("CORE PASS"); }
        catch (Exception e) { Debug.LogError("CORE FAIL " + e.GetBaseException()); failed = 1; }
        Debug.Log($"CORE RESULT passed={1 - failed} failed={failed}");
        EditorApplication.Exit(failed);
    }
}
