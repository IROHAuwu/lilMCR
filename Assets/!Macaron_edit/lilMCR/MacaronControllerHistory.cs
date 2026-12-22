#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace liltoon_MCR
{
    /// <summary>
    /// Undo / Redo for a generated AnimatorController that is rebuilt in place (the file keeps its GUID).
    /// Unity cannot undo such a rebuild: it destroys and recreates the states and clips inside the file.
    ///
    /// Every rebuild saves the file before and after it under Temp/. The name of an undo marker holds the revision
    /// number and is the only thing registered with Undo, in the same step as the menu objects. When Undo or Redo
    /// changes the number, the matching file is put back. Like the undo history, this lasts for one Editor session.
    /// </summary>
    internal static class MacaronControllerHistory
    {
        private const string StateKey = "lilMCR.ControllerHistory";
        private const string SnapshotDir = "Temp/lilMCR/ControllerHistory";
        private const int MaxSnapshots = 20;   // per controller

        [Serializable]
        private sealed class Entry
        {
            public string guid;
            public int revision;   // the revision the file has now
            public int marker;     // instance ID of the object registered with Undo
            public List<int> owners = new List<int>();   // instance IDs of the MA Merge Animators whose updates rebuilt the controller
        }

        // SessionState survives script reloads, like the undo history it follows.
        [Serializable]
        private sealed class State
        {
            public int lastRevision;
            public List<Entry> entries = new List<Entry>();

            public Entry Find(string guid) { return entries.Find(e => e.guid == guid); }
        }

        private static bool scheduled;

        private const string MarkerName = "lilMCR Controller Revision ";

        [InitializeOnLoadMethod]
        private static void Hook() { MacaronUndoHelper.Subscribe(OnUndoRedo); }

        private static State Load()
        {
            string json = SessionState.GetString(StateKey, string.Empty);
            return string.IsNullOrEmpty(json) ? new State() : JsonUtility.FromJson<State>(json);
        }

        private static void Save(State s) { SessionState.SetString(StateKey, JsonUtility.ToJson(s)); }

        private static string SnapshotPath(string guid, int revision)
        {
            return SnapshotDir + "/" + guid + "_" + revision + ".controller";
        }

        // Assets are not imported inside the undo callback. Several undo steps in a row are applied once.
        private static void OnUndoRedo()
        {
            if(scheduled || string.IsNullOrEmpty(SessionState.GetString(StateKey, string.Empty))) return;
            scheduled = true;
            EditorApplication.delayCall += ApplyPending;
        }

        /// <summary>Puts back the controller files whose revision was changed by Undo / Redo.</summary>
        internal static void ApplyPending()
        {
            EditorApplication.delayCall -= ApplyPending;
            scheduled = false;
            State s = Load();
            bool changed = false;
            foreach(Entry e in s.entries)
            {
                int wanted;
                if(!MacaronUndoHelper.TryGetRevision(e.marker, MarkerName, out wanted) || wanted == e.revision) continue;
                // Closing a scene does not undo what was saved in it: only a controller still in use is changed.
                string path = AssetDatabase.GUIDToAssetPath(e.guid);
                Component owner = string.IsNullOrEmpty(path) ? null : FindUser(e, path);
                if(owner == null) continue;

                string snapshot = SnapshotPath(e.guid, wanted);
                if(!File.Exists(snapshot))
                {
                    Debug.LogWarning("[lilMCR] " + path + " could not follow Undo / Redo (too many steps back). Update the Light Adjuster menu once to rebuild it.", owner);
                    continue;
                }
                try
                {
                    File.Copy(snapshot, path, true);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                    e.revision = wanted;
                    changed = true;
                }
                catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException) { Debug.LogException(ex, owner); }
            }
            if(changed) Save(s);
        }

        // A duplicated avatar takes the file over when the original moves on to its own. After its undo the first owner uses it again.
        private static Component FindUser(Entry e, string path)
        {
            foreach(int id in e.owners)
            {
                var owner = EditorUtility.InstanceIDToObject(id) as Component;
                var used = owner != null ? MacaronLightAdjuster.GetMember(owner, "animator") as AnimatorController : null;
                if(used != null && AssetDatabase.GetAssetPath(used) == path) return owner;
            }
            return null;
        }

        /// <summary>Call before a controller is rebuilt in place: keeps the file as it is now.</summary>
        internal static void BeforeRebuild(AnimatorController controller)
        {
            AssetDatabase.SaveAssetIfDirty(controller);
            string path = AssetDatabase.GetAssetPath(controller);
            string guid = AssetDatabase.AssetPathToGUID(path);
            Entry e = Load().Find(guid);
            TrySnapshot(path, guid, e != null ? e.revision : 0);
        }

        /// <summary>Call after the rebuilt controller is saved, inside the undo step of the menu objects.</summary>
        internal static void AfterRebuild(string path, Component owner, string undoName)
        {
            ForgetObjectUndo(path);
            string guid = AssetDatabase.AssetPathToGUID(path);
            State s = Load();
            Entry e = s.Find(guid);
            if(e == null) s.entries.Add(e = new Entry { guid = guid });

            GameObject marker = MacaronUndoHelper.GetOrCreateMarker(ref e.marker, MarkerName + e.revision, owner.gameObject.scene);
            marker.name = MarkerName + e.revision;
            if(!e.owners.Contains(owner.GetInstanceID())) e.owners.Add(owner.GetInstanceID());
            int next = ++s.lastRevision;
            if(TrySnapshot(path, guid, next))
            {
                Undo.RegisterCompleteObjectUndo(marker, undoName);
                marker.name = MarkerName + next;
                Prune(guid, e.revision, next);
                e.revision = next;
            }
            Save(s);
        }

        /// <summary>Call after a smaller in-place edit that is not an undo step of its own: it joins the current revision.</summary>
        internal static void AfterEdit(string path)
        {
            ForgetObjectUndo(path);
            string guid = AssetDatabase.AssetPathToGUID(path);
            Entry e = Load().Find(guid);
            if(e != null) TrySnapshot(path, guid, e.revision);
        }

        // AddLayer / AddState register their own undo steps, which would empty the file on Ctrl+Z.
        internal static void ForgetObjectUndo(string path)
        {
            foreach(UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                if(o != null) Undo.ClearUndo(o);
        }

        private static bool TrySnapshot(string path, string guid, int revision)
        {
            try
            {
                Directory.CreateDirectory(SnapshotDir);
                File.Copy(path, SnapshotPath(guid, revision), true);
                return true;
            }
            catch(Exception ex) when(ex is IOException || ex is UnauthorizedAccessException)
            {
                Debug.LogException(ex);
                return false;
            }
        }

        // A new step clears Unity's redo history, so revisions between the previous and the new one are unreachable.
        private static void Prune(string guid, int previous, int next)
        {
            var kept = new List<int>();
            foreach(string file in Directory.GetFiles(SnapshotDir, guid + "_*.controller"))
            {
                int r;
                if(!int.TryParse(Path.GetFileNameWithoutExtension(file).Substring(guid.Length + 1), out r)) continue;
                if(r > previous && r != next) File.Delete(file);
                else kept.Add(r);
            }
            kept.Sort();
            for(int i = 0; i < kept.Count - MaxSnapshots; i++) File.Delete(SnapshotPath(guid, kept[i]));
        }
    }
}
#endif
