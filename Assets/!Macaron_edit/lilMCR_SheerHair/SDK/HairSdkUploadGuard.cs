
#if UNITY_EDITOR && LILMCR_NDMF && LILMCR_VRCSDK_AVATARS
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor.BuildPipeline;

namespace Macaron.Hair
{
    [InitializeOnLoad]
    internal static class HairSdkSource
    {
        private static IVRCSdkAvatarBuilderApi hooked;
        private static GameObject source;

        static HairSdkSource()
        {
            VRCSdkControlPanel.OnSdkPanelEnable += PanelOpened;
            EditorApplication.delayCall += Bind;
        }

        private static void PanelOpened(object sender, EventArgs args)
        {
            EditorApplication.delayCall += Bind;
        }

        private static void Bind()
        {
            if (!VRCSdkControlPanel.window ||
                !VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var builder) ||
                ReferenceEquals(hooked, builder)) return;
            if (hooked != null)
            {
                hooked.OnSdkBuildStart -= Remember;
                hooked.OnSdkBuildFinish -= Clear;
                hooked.OnSdkBuildError -= Clear;
            }
            hooked = builder;
            hooked.OnSdkBuildStart += Remember;
            hooked.OnSdkBuildFinish += Clear;
            hooked.OnSdkBuildError += Clear;
        }

        // The SDK gives us its exact authoring avatar before creating the build copy.
        private static void Remember(object sender, object context)
        {
            source = context as GameObject;
        }
        private static void Clear(object sender, string message) { source = null; }

        internal static MacaronSheerHair Resolve(GameObject buildRoot, MacaronSheerHair fromBuild)
        {
            if (!source || !buildRoot || !fromBuild || EditorUtility.IsPersistent(source)) return null;
            if (buildRoot == source) return fromBuild;
            if (buildRoot.name != source.name && buildRoot.name != source.name + "(Clone)" &&
                buildRoot.name != source.name + " (Clone)") return null;

            var steps = new Stack<Transform>();
            var cursor = fromBuild.transform;
            while (cursor && cursor != buildRoot.transform)
            {
                steps.Push(cursor);
                cursor = cursor.parent;
            }
            if (cursor != buildRoot.transform) return null;
            cursor = source.transform;
            while (steps.Count > 0)
            {
                var child = steps.Pop();
                int index = child.GetSiblingIndex();
                if (index >= cursor.childCount) return null;
                cursor = cursor.GetChild(index);
                if (cursor.name != child.name) return null;
            }
            var original = cursor.GetComponent<MacaronSheerHair>();
            return original && HairBuildValidation.Problem(original) != null ? original : null;
        }
    }

    // Before NDMF (-11000): returning false stops the SDK rather than raising an internal error.
    public sealed class HairSdkUploadGuard : IVRCSDKPreprocessAvatarCallback
    {
        public int callbackOrder => -20000;

        public bool OnPreprocessAvatar(GameObject avatarGameObject)
        {
            try
            {
                return Check(avatarGameObject, QueueReport);
            }
            catch (Exception ex)
            {
                // Keep the original avatar intact if validation itself fails.
                Debug.LogException(ex, avatarGameObject);
                return false;
            }
        }

        internal static bool Check(GameObject buildRoot, Action<MacaronSheerHair, string> report)
        {
            var invalid = HairBuildValidation.FirstInvalid(buildRoot, out var reason);
            if (!invalid) return true;
            var original = HairSdkSource.Resolve(buildRoot, invalid);
            var path = HairBuildValidation.PathWithin(buildRoot, invalid);
            if (string.IsNullOrEmpty(path)) path = buildRoot.name;
            report(original, reason + "\n\n" + path);
            return false;
        }

        private static void QueueReport(MacaronSheerHair original, string details)
        {
            string title = HairBuildValidation.Title;
            // Delay until the SDK has reset its build state. Never show a modal in headless runs.
            Debug.LogWarning("[lilMCR Sheer Hair] " + details, original);
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += () =>
            {
                if (EditorUtility.DisplayDialog(title, details, HairBuildValidation.Okay))
                    HairBuildValidation.Focus(original);
            };
        }
    }
}
#endif

