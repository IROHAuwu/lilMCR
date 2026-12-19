using System;
using System.Collections.Generic;
using UnityEngine;

namespace lilMCR.EdgeFade
{
    /// <summary>Selected triangles (triangle numbers inside the sub mesh) of one renderer's material slot.</summary>
    [Serializable]
    internal sealed class EdgeFadeTarget
    {
        public Renderer renderer;
        public int slot;
        public int triangleCount;                   // sub mesh size when the selection was made (mesh change check)
        public int[] triangles = Array.Empty<int>();
        public int[] edgeTriangles = Array.Empty<int>();    // part of triangles shaped by the mesh edge instead of the color

        // The material the result is made from (the original one once Apply has replaced it).
        public Material originalMaterial;
    }

    /// <summary>
    /// Settings of the Edge Fade window. Nothing of this is stored on the avatar: the window keeps it while open, and
    /// Apply writes it (with the selection and the original material) into the generated material's import data, so
    /// opening the window on an applied slot brings everything back.
    /// </summary>
    [Serializable]
    internal sealed class EdgeFadeSettings
    {
        public enum Source { Texture = 0, MeshEdge = 1 }
        public enum WidthMode { Relative = 0, Millimeters = 1 }
        public enum Curve { Smoothstep = 0, Linear = 1 }
        public enum RenderMode { Transparent = 0, AlphaToCoverage = 1, Keep = 2 }
        public enum MaskMode { Auto = 0, Multiply = 1, Replace = 2 }
        public enum FadeCull { Back = 0, Keep = 1 }

        [NonSerialized] public List<EdgeFadeTarget> targets = new List<EdgeFadeTarget>();

        public Source source = Source.Texture;                  // for UV islands clicked next

        // Fade from the outline (both sources)
        public WidthMode widthMode = WidthMode.Relative;
        public float width = 0.12f;                             // part of each shape's center depth
        public float widthMm = 1f;
        public float edgeOffset = 0f;                           // + = the fade starts further in, - = the edge stays more visible
        public Curve curve = Curve.Smoothstep;
        public float gamma = 0.6f;
        public float alphaMin = 0f;
        public float alphaMax = 1f;
        public bool selectionBorder;                            // mesh edge: also fade where the selection meets unselected triangles

        // Color: background color reached from the outline becomes transparent
        public bool autoKey = true;
        public Color keyColor = Color.white;
        public float tolerance = 0f;                            // Oklab distance still counted as background
        public float transition = 0.04f;                        // Oklab distance over which it turns opaque
        public bool connectedOnly = true;
        public float unmix = 1f;

        // Output
        public MaskMode maskMode = MaskMode.Auto;
        public RenderMode renderMode = RenderMode.Transparent;
        public int renderQueue = 2501;
        public float cutoff = 0.001f;                           // transparent: alpha below this is discarded
        public FadeCull cullMode = FadeCull.Back;               // transparent + ZWrite=1: cull back faces of closed 2-layer eye/brow caps
        public int maskResolution = 1024;

        public EdgeFadeSettings Clone()
        {
            var c = (EdgeFadeSettings)MemberwiseClone();
            c.targets = new List<EdgeFadeTarget>();
            return c;
        }
    }
}
