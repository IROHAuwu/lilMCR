using System.Collections.Generic;
using liltoon_MCR;
using UnityEngine;
using UnityEngine.Rendering;

namespace lilMCR.EdgeFade
{
    /// <summary>
    /// Switches a material copy to a mode that shows the fade: lilToon and lilToon custom shaders (lilMCR included) move
    /// to their Transparent (or Cutout + Alpha to Coverage) variant, the way lilToon's own Inspector sets it up. Other
    /// shaders keep their shader; a note asks the user to switch them.
    /// </summary>
    internal static class EdgeFadeMaterials
    {
        const int SharedSlotQueue = 2460;   // transparent, still in the depth texture (lilToon uses it for semi-transparent faces too)

        public static void ApplyRenderMode(Material m, EdgeFadeSettings c, List<string> warnings, bool sharesSlot = false)
        {
            if (c.renderMode == EdgeFadeSettings.RenderMode.Keep) return;
            bool lil = m.HasProperty("_lilToonVersion");
            if (!lil)
            {
                warnings.Add(EFText.F("{0}：不是 lilToon 系列的 Shader，只替換了貼圖，請自行改成半透明模式。", m.name));
                return;
            }
            if (KeepsMode(m.shader.name))
            {
                warnings.Add(EFText.F("{0}：這種 Shader 不會自動切換模式，只替換了貼圖。", m.name));
                return;
            }
            bool transparent = c.renderMode == EdgeFadeSettings.RenderMode.Transparent;
            var shader = ModeShader(m, c.renderMode);
            if (shader == null)
            {
                warnings.Add(EFText.F("{0}：找不到對應的半透明 Shader，只替換了貼圖。", m.name));
                return;
            }
            if (!HasMode(m.shader.name, transparent))
            {
                if (m.isVariant) m.parent = null;    // Unity refuses to set the shader of a Material Variant
                m.shader = shader;
            }
            bool outline = m.shader.name.Contains("Outline");
            if (transparent)
            {
                // lilToon's transparent mode still discards below _Cutoff (0.5 when the material came from Opaque),
                // which would cut the fade off: keep only the faintest pixels out.
                if (m.HasProperty("_Cutoff")) m.SetFloat("_Cutoff", Mathf.Clamp(c.cutoff, 0f, 1f));
                Set(m, "_SrcBlend", (int)BlendMode.One);
                Set(m, "_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                Set(m, "_AlphaToMask", 0);
                // Opaque eyes / caps often ship with Cull Off. When switched to Transparent with ZWrite = 1,
                // back faces behind the faded front layer write depth and cause radial sawtooth self-occlusion.
                // A material that already culls one side shows the other one on purpose and keeps it.
                if (c.cullMode == EdgeFadeSettings.FadeCull.Back && m.HasProperty("_Cull") && Mathf.RoundToInt(m.GetFloat("_Cull")) == (int)CullMode.Off)
                    Set(m, "_Cull", (int)CullMode.Back);
                if (outline)
                {
                    Set(m, "_OutlineSrcBlend", (int)BlendMode.SrcAlpha);
                    Set(m, "_OutlineDstBlend", (int)BlendMode.OneMinusSrcAlpha);
                    Set(m, "_OutlineAlphaToMask", 0);
                }
            }
            else
            {
                Set(m, "_SrcBlend", (int)BlendMode.One);
                Set(m, "_DstBlend", (int)BlendMode.Zero);
                Set(m, "_AlphaToMask", 1);
                if (outline)
                {
                    Set(m, "_OutlineSrcBlend", (int)BlendMode.One);
                    Set(m, "_OutlineDstBlend", (int)BlendMode.Zero);
                    Set(m, "_OutlineAlphaToMask", 1);
                }
            }
            Set(m, "_SrcBlendAlpha", (int)BlendMode.One);
            Set(m, "_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
            Set(m, "_ZWrite", 1);
            Set(m, "_ZTest", 4);
            // 2501+ keeps thin brow / lash sheets out of the depth texture (no AO halo around them). A slot that also
            // holds skin must stay in it (<= 2500), or that skin gets no SSAO / contact shadow and casts none.
            if (transparent && sharesSlot)
            {
                m.renderQueue = SharedSlotQueue;
                warnings.Add(EFText.F("{0}：這個材質還包含皮膚等其他部分，Render Queue 改為 {1}，讓皮膚繼續有 SSAO 和接觸影。", m.name, SharedSlotQueue));
            }
            else m.renderQueue = transparent ? Mathf.Clamp(c.renderQueue, 2501, 3999) : 2450;
            if (MacaronCore.IsMacaronMaterial(m))
            {
                MacaronCore.SyncShaderKeywords(m);
                MacaronCore.SyncCapturePass(m);
            }
        }

        static bool KeepsMode(string name)
        {
            return name.Contains("Multi") || name.Contains("Fur") || name.Contains("Gem") || name.Contains("Refraction") || name.Contains("Overlay") || name.Contains("FakeShadow") || name.Contains("OutlineOnly");
        }

        static bool HasMode(string name, bool transparent) { return transparent && name.Contains("Transparent"); }

        /// <summary>The shader ApplyRenderMode gives a material; null when it leaves the mode of the material alone.</summary>
        static Shader ModeShader(Material m, EdgeFadeSettings.RenderMode mode)
        {
            if (mode == EdgeFadeSettings.RenderMode.Keep || !m.HasProperty("_lilToonVersion") || KeepsMode(m.shader.name)) return null;
            bool transparent = mode == EdgeFadeSettings.RenderMode.Transparent;
            return HasMode(m.shader.name, transparent) ? m.shader : Shader.Find(VariantName(m.shader.name, transparent ? "Transparent" : "Cutout"));
        }

        static readonly string[] ModeProperties =
        {
            "_SrcBlend", "_DstBlend", "_SrcBlendAlpha", "_DstBlendAlpha", "_AlphaToMask", "_ZWrite", "_ZTest",
            "_OutlineSrcBlend", "_OutlineDstBlend", "_OutlineAlphaToMask",
        };

        /// <summary>
        /// Gives a copy of an applied material the original's value back wherever the earlier Apply wrote one. A mode that
        /// Apply never touched (Keep, lilToon Multi, other shaders) was set by the user and stays.
        /// </summary>
        public static void ResetWritten(Material copy, Material original, EdgeFadeSettings.RenderMode before, EdgeFadeSettings.RenderMode next)
        {
            foreach (string p in new[] { "_MainTex", "_AlphaMask" })
            {
                if (!copy.HasProperty(p) || !original.HasProperty(p)) continue;
                copy.SetTexture(p, original.GetTexture(p));
                copy.SetTextureScale(p, original.GetTextureScale(p));
                copy.SetTextureOffset(p, original.GetTextureOffset(p));
            }
            foreach (string p in new[] { "_AlphaMaskMode", "_AlphaMaskScale", "_AlphaMaskValue" }) CopyFloat(copy, original, p);

            var written = ModeShader(original, before);
            if (written == null) return;
            // Another shader than the one Apply chose (outline switched on, converted to PCSS) is a change of the user:
            // the next mode starts from it, and a shader without modes to switch to keeps its own.
            bool keep = next == EdgeFadeSettings.RenderMode.Keep;
            bool changed = copy.shader != written;
            if (changed && !keep && ModeShader(copy, next) == null) return;
            if ((!changed || keep) && copy.shader != original.shader)
            {
                if (copy.isVariant) copy.parent = null;
                copy.shader = original.shader;
            }
            foreach (string p in ModeProperties) CopyFloat(copy, original, p);
            if (before == EdgeFadeSettings.RenderMode.Transparent)
            {
                CopyFloat(copy, original, "_Cutoff");
                CopyFloat(copy, original, "_Cull");
            }
            copy.renderQueue = original.renderQueue == original.shader.renderQueue ? -1 : original.renderQueue;
            if (MacaronCore.IsMacaronMaterial(copy))
            {
                MacaronCore.SyncShaderKeywords(copy);
                MacaronCore.SyncCapturePass(copy);
            }
        }

        static void CopyFloat(Material to, Material from, string prop)
        {
            if (to.HasProperty(prop) && from.HasProperty(prop)) to.SetFloat(prop, from.GetFloat(prop));
        }

        static void Set(Material m, string prop, int value)
        {
            if (m.HasProperty(prop)) m.SetFloat(prop, value);
        }

        /// <summary>
        /// The same lilToon family variant with another render mode: "lilToon" / "Hidden/lilToonOutline" ->
        /// "Hidden/lilToonTransparentOutline", "Macaron/lilToon" / "Hidden/Macaron/OpaqueOutline" ->
        /// "Hidden/Macaron/TransparentOutline" (Lite and Tessellation keep their group).
        /// </summary>
        internal static string VariantName(string name, string mode)
        {
            bool outline = name.Contains("Outline");
            bool lite = name.Contains("Lite");
            bool tess = name.Contains("Tessellation");
            if (name == "lilToon" || name.StartsWith("Hidden/lilToon"))
                return "Hidden/lilToon" + (lite ? "Lite" : tess ? "Tessellation" : "") + mode + (outline ? "Outline" : "");
            string root;
            if (name.StartsWith("Hidden/"))
            {
                string rest = name.Substring(7);
                int cut = rest.LastIndexOf('/');
                root = cut > 0 ? rest.Substring(0, cut) : rest;
                if (root.EndsWith("/Lite")) root = root.Substring(0, root.Length - 5);
                if (root.EndsWith("/Tessellation")) root = root.Substring(0, root.Length - 13);
            }
            else
            {
                int cut = name.LastIndexOf('/');
                root = cut > 0 ? name.Substring(0, cut) : name;
            }
            return "Hidden/" + root + "/" + (lite ? "Lite/" : tess ? "Tessellation/" : "") + mode + (outline ? "Outline" : "");
        }
    }
}
