#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;

namespace liltoon_MCR
{
    /// <summary>
    /// Unified Undo/Redo event subscription helper for all lilMCR editor modules.
    /// Uses Undo.undoRedoEvent on Unity 2022.2+ so an unrelated throwing Undo.undoRedoPerformed handler
    /// (such as VRChat SDK Expressions Menu) cannot break lilMCR listeners, with automatic fallback to
    /// Undo.undoRedoPerformed on older Unity versions.
    /// </summary>
    public static class MacaronUndoHelper
    {
#if UNITY_2022_2_OR_NEWER
        private static readonly Dictionary<Action, Undo.UndoRedoEventCallback> s_wrappers =
            new Dictionary<Action, Undo.UndoRedoEventCallback>();
#else
        private static readonly Dictionary<Action, Undo.UndoRedoCallback> s_legacyWrappers =
            new Dictionary<Action, Undo.UndoRedoCallback>();
#endif
        private static bool s_reloadHooked;

        private static void EnsureReloadHook()
        {
            if(s_reloadHooked) return;
            s_reloadHooked = true;
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
        }

        private static void ClearAll()
        {
#if UNITY_2022_2_OR_NEWER
            foreach(Undo.UndoRedoEventCallback wrapper in s_wrappers.Values)
                Undo.undoRedoEvent -= wrapper;
            s_wrappers.Clear();
#else
            foreach(Undo.UndoRedoCallback wrapper in s_legacyWrappers.Values)
                Undo.undoRedoPerformed -= wrapper;
            s_legacyWrappers.Clear();
#endif
        }

        /// <summary>Subscribes <paramref name="callback"/> to Undo/Redo notifications (idempotent).</summary>
        public static void Subscribe(Action callback)
        {
            if(callback == null) return;
            EnsureReloadHook();
            Unsubscribe(callback);
#if UNITY_2022_2_OR_NEWER
            Undo.UndoRedoEventCallback wrapper = (in UndoRedoInfo _) =>
            {
                if(callback.Target is UnityEngine.Object uo && uo == null)
                {
                    Unsubscribe(callback);
                    return;
                }
                callback();
            };
            s_wrappers[callback] = wrapper;
            Undo.undoRedoEvent += wrapper;
#else
            Undo.UndoRedoCallback wrapper = () =>
            {
                if(callback.Target is UnityEngine.Object uo && uo == null)
                {
                    Unsubscribe(callback);
                    return;
                }
                callback();
            };
            s_legacyWrappers[callback] = wrapper;
            Undo.undoRedoPerformed += wrapper;
#endif
        }

        /// <summary>Unsubscribes <paramref name="callback"/> from Undo/Redo notifications.</summary>
        public static void Unsubscribe(Action callback)
        {
            if(callback == null) return;
#if UNITY_2022_2_OR_NEWER
            Undo.UndoRedoEventCallback wrapper;
            if(s_wrappers.TryGetValue(callback, out wrapper))
            {
                Undo.undoRedoEvent -= wrapper;
                s_wrappers.Remove(callback);
            }
#else
            Undo.UndoRedoCallback wrapper;
            if(s_legacyWrappers.TryGetValue(callback, out wrapper))
            {
                Undo.undoRedoPerformed -= wrapper;
                s_legacyWrappers.Remove(callback);
            }
#endif
        }

        /// <summary>Subscribes when <paramref name="subscribed"/> is true, or unsubscribes when false.</summary>
        public static void SetSubscribed(Action callback, bool subscribed)
        {
            if(subscribed) Subscribe(callback);
            else Unsubscribe(callback);
        }
    }
}
#endif
