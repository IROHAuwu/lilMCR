using System;
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.EyeAOCap
{
    /// <summary>
    /// lilMCR Eye AO Guard: an invisible lid over each eye opening of the face mesh that only exists in the camera depth
    /// texture. World ambient occlusion (post processing) reads the smooth lid instead of the sunken eye whites, so the
    /// eye whites are not darkened. The lid is a copy of the face's own rim vertices (bones and every shape key), so it
    /// follows blinking and every expression exactly. Built by NDMF at build time; the scene avatar is never modified.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("lilMCR/lilMCR Eye AO Guard")]
    public sealed class MacaronEyeAOCap : MonoBehaviour
#if LILMCR_VRCSDK_AVATARS
        , VRC.SDKBase.IEditorOnly
#endif
    {
        public const string ObjectName = "lilMCR_EyeAOCap";

        public enum RimMode
        {
            Auto = 0,           // open boundary loops of the face mesh nearest the eye bones
            BlinkRegion = 1,    // vertices moved by the blink shape key, outer outline per eye
            Manual = 2,         // holes of the face's UV islands picked by the user in the UV window
        }

        public enum OutputMode
        {
            SeparateRenderer = 0,   // own renderer (shadows off), shape keys synced with Modular Avatar
            Submesh = 1,            // extra sub mesh of the face (follows any face animation, casts shadows with it)
        }

        public SkinnedMeshRenderer sourceRenderer;
        public RimMode rimMode = RimMode.Auto;
        public string blinkShapeName = "";
        public List<int> manualHoles = new List<int>();        // per picked hole: sub mesh << 24 | one vertex of its outline
        public int manualVertexCount;                           // vertex count of the mesh when picked (change check)
        [Min(0f)] public float weldEpsilon = 1e-6f;
        [Range(0f, 0.005f)] public float inset = 0f;
        [Range(0f, 0.01f)] public float domeHeight = 0.004f;
        public OutputMode outputMode = OutputMode.SeparateRenderer;
        public bool menuToggle = true;
        public bool defaultOn = true;
    }
}
