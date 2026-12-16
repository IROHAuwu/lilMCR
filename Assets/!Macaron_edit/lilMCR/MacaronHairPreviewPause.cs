// Shared pause of the Sheer Hair NDMF preview for lilMCR editor tools whose own preview conflicts with it
// (Photo Craft, Color Changer). Reference counted: the preview is switched off when the first tool asks and switched
// back on only when the last one lets go, and only if lilMCR itself switched it off. The flag survives script reloads
// (SessionState), so a reload while a tool is open never leaves the Sheer Hair preview off for good.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;

namespace liltoon_MCR
{
    [InitializeOnLoad]
    public static class MacaronHairPreviewPause
    {
        const string HairId = "macaron.lilmcr-hair";
        const string PausedKey = "lilMCR.HairPreviewPausedByTools";

        static readonly HashSet<object> owners = new HashSet<object>();
        static object prefs;
        static MethodInfo readPreview, writePreview;

        static MacaronHairPreviewPause()
        {
            // After a script reload the tools register again in their OnEnable / OnBecameVisible. If none did, give the
            // preview back.
            EditorApplication.delayCall += () =>
            {
                if(owners.Count == 0 && SessionState.GetBool(PausedKey, false))
                {
                    Exception unused;
                    Restore(out unused);
                }
            };
        }

        /// <summary>Pauses the Sheer Hair preview for this owner. Returns false (with the error) when NDMF could not be changed.</summary>
        public static bool Acquire(object owner, out Exception error)
        {
            error = null;
            if(owner == null || EditorApplication.isPlayingOrWillChangePlaymode) return true;
            owners.Add(owner);
            try
            {
                if(!Bind()) return true;                        // Sheer Hair or NDMF not installed: nothing to pause
                if(!(bool)readPreview.Invoke(prefs, new object[] { HairId })) return true;
                writePreview.Invoke(prefs, new object[] { HairId, false });
                SessionState.SetBool(PausedKey, true);
                SceneView.RepaintAll();
                return true;
            }
            catch(Exception e) { error = e; return false; }
        }

        /// <summary>Ends this owner's pause. The preview comes back when no tool holds it any more.</summary>
        public static bool Release(object owner, out Exception error)
        {
            error = null;
            if(owner == null || !owners.Remove(owner)) return true;
            if(owners.Count > 0) return true;
            return Restore(out error);
        }

        static bool Restore(out Exception error)
        {
            error = null;
            if(!SessionState.GetBool(PausedKey, false)) return true;
            try
            {
                if(Bind() && !(bool)readPreview.Invoke(prefs, new object[] { HairId }))
                    writePreview.Invoke(prefs, new object[] { HairId, true });
                SessionState.SetBool(PausedKey, false);
                SceneView.RepaintAll();
                return true;
            }
            catch(Exception e) { error = e; return false; }
        }

        // NDMF is optional. Uses the same per-plugin preview switch as its Preferences UI.
        static bool Bind()
        {
            if(prefs != null) return true;
            if(Type.GetType("Macaron.Hair.HairPlugin, lilMCR.SheerHair.NDMF") == null) return false;
            Type type = Type.GetType("nadena.dev.ndmf.preview.UI.PreviewPrefs, nadena.dev.ndmf");
            if(type == null) throw new MissingMemberException("NDMF PreviewPrefs");
            readPreview = type.GetMethod("IsPreviewPluginEnabled");
            writePreview = type.GetMethod("SetPreviewPluginEnabled");
            PropertyInfo instanceProp = type.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.FlattenHierarchy);
            if(readPreview == null || writePreview == null || instanceProp == null) throw new MissingMemberException("NDMF PreviewPrefs");
            prefs = instanceProp.GetValue(null);
            if(prefs == null) throw new MissingMemberException("NDMF PreviewPrefs.instance");
            return true;
        }
    }
}
