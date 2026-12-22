#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace lilMCR.PCSS
{
    // In-memory copy of the per-avatar coverage (EditorPrefs), so Undo / Redo can restore it. The name of an undo
    // marker (MacaronUndoHelper) holds it.
    internal sealed class LilMCRPcssCoverageStore
    {
        [Serializable]
        private sealed class Data
        {
            public List<string> Keys = new List<string>();
            public List<float> Values = new List<float>();
        }

        private const string HolderKey = "lilMCR.PCSS.CoverageStore";   // SessionState: instance ID of the holder
        private static LilMCRPcssCoverageStore instance;

        public static LilMCRPcssCoverageStore Instance { get { return instance ?? (instance = new LilMCRPcssCoverageStore()); } }

        /// <summary>The object to register with Undo before Set.</summary>
        public GameObject Holder
        {
            get
            {
                int id = SessionState.GetInt(HolderKey, 0), before = id;
                GameObject holder = liltoon_MCR.MacaronUndoHelper.GetOrCreateMarker(ref id, JsonUtility.ToJson(new Data()), SceneManager.GetActiveScene());
                if(id != before) SessionState.SetInt(HolderKey, id);
                return holder;
            }
        }

        // Read-only: windows call this while drawing, so it must not create the marker or move it to another scene.
        private static Data Read()
        {
            var holder = EditorUtility.InstanceIDToObject(SessionState.GetInt(HolderKey, 0)) as GameObject;
            return holder != null ? JsonUtility.FromJson<Data>(holder.name) : new Data();
        }
        private void Write(Data d) { Holder.name = JsonUtility.ToJson(d); }

        public List<string> Keys { get { return Read().Keys; } }
        public List<float> Values { get { return Read().Values; } }

        public bool TryGet(string key, out float value)
        {
            Data d = Read();
            int i = d.Keys.IndexOf(key);
            value = i >= 0 ? d.Values[i] : 0f;
            return i >= 0;
        }

        public void Set(string key, float value)
        {
            Data d = Read();
            int i = d.Keys.IndexOf(key);
            if(i >= 0) d.Values[i] = value; else { d.Keys.Add(key); d.Values.Add(value); }
            Write(d);
        }

        public void Remove(string key)
        {
            Data d = Read();
            int i = d.Keys.IndexOf(key);
            if(i < 0) return;
            d.Keys.RemoveAt(i);
            d.Values.RemoveAt(i);
            Write(d);
        }
    }
}
#endif
