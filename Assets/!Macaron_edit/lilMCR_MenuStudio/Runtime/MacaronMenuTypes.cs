using System;
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.MenuStudio
{
    /// <summary>What a drive animates on its target.</summary>
    public enum MSDriveKind
    {
        ObjectActive = 0,     // GameObject on/off (x: 0 or 1)
        BlendShape = 1,       // SkinnedMeshRenderer blend shape (x: 0..100)
        MaterialFloat = 2,    // renderer material property (x)
        MaterialColor = 3,    // renderer material color (xyzw = rgba)
        LocalPosition = 4,    // transform (xyz)
        LocalRotation = 5,    // transform euler angles (xyz)
        LocalScale = 6,       // transform (xyz)
    }

    /// <summary>One animated value: a target object, what is changed on it, and the value(s).</summary>
    [Serializable]
    public class MSDrive
    {
        public GameObject target;
        public MSDriveKind kind;
        /// <summary>Blend shape name, or material property name (without "material.").</summary>
        public string property = "";
        /// <summary>Radial: keys over 0..1. Puppet: 5 keys (rest, up, right, down, left). Cycle: one key per state.</summary>
        public List<MSKey> keys = new List<MSKey>();

        public MSDrive Clone()
        {
            var d = new MSDrive { target = target, kind = kind, property = property };
            foreach (MSKey k in keys) d.keys.Add(k);
            return d;
        }
    }

    [Serializable]
    public struct MSKey
    {
        /// <summary>Radial: position 0..1. Other controls: unused.</summary>
        public float time;
        public Vector4 value;

        public MSKey(float time, Vector4 value)
        {
            this.time = time;
            this.value = value;
        }
    }

    /// <summary>One parameter and the value a snapshot button sets it to.</summary>
    [Serializable]
    public struct MSParamValue
    {
        public string parameter;
        public float value;
    }
}
