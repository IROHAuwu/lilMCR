// Shared pause of the Sheer Hair NDMF preview for lilMCR editor tools whose own preview conflicts with it
// (Photo Craft, Color Changer, Body Studio). Reference counted: the preview is switched off when the first tool asks
// and switched back on only when the last one lets go, and only if lilMCR itself switched it off.
// The flag is stored per project in EditorPrefs (matching NDMF PreviewPrefs' persistent ProjectFolder storage), so
// even a crash or Unity restart while a tool is open restores the preview on the next launch instead of locking it off.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace liltoon_MCR
{
    [InitializeOnLoad]
    public static class MacaronHairPreviewPause
    {
        const string HairId = "macaron.lilmcr-hair";
        const string LegacySessionKey = "lilMCR.HairPreviewPausedByTools";
        const string PausedKeyPrefix = "lilMCR.HairPreviewPausedByTools.";

        static readonly HashSet<object> owners = new HashSet<object>();
        static readonly object[] readArgs = { HairId };
        static readonly object[] writeTrueArgs = { HairId, true };
        static readonly object[] writeFalseArgs = { HairId, false };
        static string s_pausedKey;
        static object prefs;
        static MethodInfo readPreview, writePreview;

        static string PausedKey
        {
            get
            {
                if(s_pausedKey == null)
                {
                    string path = (Application.dataPath ?? "").Replace('\\', '/').ToLowerInvariant();
                    using(SHA256 sha = SHA256.Create())
                    {
                        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(path));
                        var sb = new StringBuilder(16);
                        for(int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
                        s_pausedKey = PausedKeyPrefix + sb.ToString();
                    }
                }
                return s_pausedKey;
            }
        }

        static bool GetPausedFlag()
        {
            if(SessionState.GetBool(LegacySessionKey, false))
            {
                EditorPrefs.SetBool(PausedKey, true);
                SessionState.SetBool(LegacySessionKey, false);
            }
            return EditorPrefs.GetBool(PausedKey, false);
        }

        static void SetPausedFlag(bool paused)
        {
            SessionState.SetBool(LegacySessionKey, false);
            if(paused) EditorPrefs.SetBool(PausedKey, true);
            else EditorPrefs.DeleteKey(PausedKey);
        }

        public static bool HasActiveOwners => owners.Count > 0;

        public static string ActiveOwnerSummary()
        {
            var names = new List<string>(owners.Count);
            foreach(object owner in owners)
            {
                if(owner == null) continue;
                string label;
                if(owner is string s && !string.IsNullOrEmpty(s))
                {
                    label = s;
                }
                else
                {
                    string typeName = owner.GetType().Name;
                    switch(typeName)
                    {
                        case "BodyStudioWindow": label = "Body Studio"; break;
                        case "CCWindow": label = "Color Changer"; break;
                        case "PhotoCraft": label = "Photo Craft"; break;
                        default: label = "lilMCR Tool"; break;
                    }
                }
                if(!names.Contains(label)) names.Add(label);
            }
            return string.Join(" / ", names);
        }

        /// <summary>Returns false only when NDMF PreviewPrefs is active and has Sheer Hair preview disabled.</summary>
        public static bool IsHairPreviewEnabled()
        {
            try
            {
                if(!Bind()) return true;
                return (bool)readPreview.Invoke(prefs, readArgs);
            }
            catch(Exception)
            {
                return true;
            }
        }

        /// <summary>Explicitly turns Sheer Hair preview back on in NDMF PreviewPrefs and clears the tool pause flag.</summary>
        public static bool ForceEnablePreview(out Exception error)
        {
            error = null;
            try
            {
                if(Bind() && !(bool)readPreview.Invoke(prefs, readArgs))
                    writePreview.Invoke(prefs, writeTrueArgs);
                SetPausedFlag(false);
                SceneView.RepaintAll();
                return true;
            }
            catch(Exception e) { error = e; return false; }
        }

        static MacaronHairPreviewPause()
        {
            EditorApplication.quitting -= OnQuitting;
            EditorApplication.quitting += OnQuitting;
            // After a script reload or restart, tools register again in OnEnable / OnBecameVisible. If none did, give
            // the preview back (including recovery from a crash while a tool was open).
            EditorApplication.delayCall += () =>
            {
                if(owners.Count == 0 && GetPausedFlag())
                {
                    Exception unused;
                    Restore(out unused);
                }
            };
        }

        static void OnQuitting()
        {
            owners.Clear();
            if(GetPausedFlag())
            {
                Exception unused;
                Restore(out unused);
            }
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
                if(!(bool)readPreview.Invoke(prefs, readArgs)) return true;
                writePreview.Invoke(prefs, writeFalseArgs);
                SetPausedFlag(true);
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
            if(!GetPausedFlag()) return true;
            try
            {
                if(Bind() && !(bool)readPreview.Invoke(prefs, readArgs))
                    writePreview.Invoke(prefs, writeTrueArgs);
                SetPausedFlag(false);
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
