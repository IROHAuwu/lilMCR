#if UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if VRC_SDK_VRCSDK3
using VRC.SDK3.Avatars.Components;
#endif

namespace liltoon_MCR
{
    //==============================================================================================
    // Property table shared by the material Inspector and the Batch Settings window.
    // Default values are NOT written here: they come from lilCustomShaderProperties.lilblock,
    // so there is exactly one place that defines them.
    //==============================================================================================

    // Vec4: four values of a Vector property, one slider each (Batch Settings only; e.g. lilToon _MainTexHSVG).
    public enum MacaronPropKind { Toggle, Slider, Popup, Color, Texture, Direction, Range2, Vec4 }

    public enum MacaronIndentPreset { SoftFace = 0, SoftSkin = 1, SquishyCheek = 2, Cloth = 3 }

    public sealed class MacaronProp
    {
        public string Name;
        public string Label;
        public string Tooltip;
        public MacaronPropKind Kind;
        public string[] Options;
        public float[] Values;
        public bool Advanced;
        public string SubHeader;            // small heading drawn above this row
        public string TextureExtra;         // Texture rows: property drawn on the same line in the Inspector
        public bool InlineExtra;            // this row is drawn as TextureExtra of a texture row (Inspector skips it)
        public string ColorExtra;           // Slider rows: color property drawn on the same line
        public bool ColorInlineExtra;       // this row is drawn as ColorExtra of a slider row (both Inspector & BatchEditor skip it)
        public bool ScaleOffset;            // Texture rows: show Tiling / Offset
        public string SpaceProp;            // Direction rows: the "方向基準" property (null = Contact Shadow's)
        public string[] PairLabels;         // Range2 rows: labels of .x / .y
        public float PairMin, PairMax;      // Range2 rows: slider range of both values
        public string[] VecLabels;          // Vec4 rows: labels of .x / .y / .z / .w
        public float[] VecMin, VecMax;      // Vec4 rows: slider range per value (NaN = plain number field for that value)
        public bool VecLastToggle;          // Vec4 rows: the last value is an on / off switch (lilToon [lilFFFB])
        public bool Hdr;                    // Color rows: HDR color picker (lilToon [lilHDR] colors)
        public bool InverseScale;           // Slider stored as tiling multiplier, displayed inversely as UV scale (1 / tiling)
        public bool Tabs;                   // Popup rows: drawn as buttons side by side, one of them pressed
        public string ParentToggle;         // this row belongs to a toggle of the same section: indented below it, shown while it is on
        public string ParentOther;          // second toggle that shows this row as well (settings shared by two toggles)
        public bool Lil;                    // Label / SubHeader / Options are lilToon's own text keys (LilLoc), not Macaron's
        public Func<Func<string, float>, bool> Visible;
        public Func<Func<string, float>, float, bool> OptionHidden;   // Popup rows: options (by value) not offered right now
        public Func<float, float> HiddenAs;                          // a stored hidden value shows as this offered value

        // Label / Tooltip are stored in Traditional Chinese and translated when drawn (MacaronLocalization.cs).
        // The translated GUIContents are kept until the UI language changes, so drawing a row does not allocate.
        private string cachedStamp;
        private GUIContent cachedContent;
        private GUIContent[] cachedOptions;

        private void RefreshCache()
        {
            string now = Lil ? LilLoc.Stamp : ((int)ML.Current).ToString();
            if(cachedContent != null && cachedStamp == now) return;
            cachedStamp = now;
            cachedContent = new GUIContent(Text(Label), ML.T(Tooltip));
            cachedOptions = null;
            choiceLabels = null;
            if(Options != null)
            {
                cachedOptions = new GUIContent[Options.Length];
                for(int i = 0; i < Options.Length; i++) cachedOptions[i] = new GUIContent(Text(Options[i]));
            }
        }

        /// <summary>A label of this row in the current language (lilToon's own text for lilToon rows).</summary>
        public string Text(string key) { return Lil ? LilLoc.T(key) : ML.T(key); }

        public GUIContent Content { get { RefreshCache(); return cachedContent; } }
        public bool IsVisible(Func<string, float> get) { return Visible == null || Visible(get); }

        // Offered options of a Popup row (OptionHidden removes some in the current state). Rebuilt only when the set
        // of offered options or the UI language changes.
        private int choiceMask = -1;
        private GUIContent[] choiceLabels;
        private float[] choiceValues;

        public GUIContent[] Choices(Func<string, float> get, out float[] values)
        {
            RefreshCache();
            if(OptionHidden == null || Values == null || cachedOptions == null)
            {
                values = Values;
                return cachedOptions;
            }
            int mask = 0;
            for(int i = 0; i < Values.Length && i < 31; i++) if(!OptionHidden(get, Values[i])) mask |= 1 << i;
            if(choiceLabels == null || mask != choiceMask)
            {
                var labels = new List<GUIContent>();
                var vals = new List<float>();
                for(int i = 0; i < Values.Length && i < cachedOptions.Length; i++)
                {
                    if(i < 31 && (mask & (1 << i)) == 0) continue;
                    labels.Add(cachedOptions[i]);
                    vals.Add(Values[i]);
                }
                choiceMask = mask;
                choiceLabels = labels.ToArray();
                choiceValues = vals.ToArray();
            }
            values = choiceValues;
            return choiceLabels;
        }

        /// <summary>The value a Popup row shows for a stored value (a hidden option shows as its HiddenAs value).</summary>
        public float ShownValue(float stored, Func<string, float> get)
        {
            return OptionHidden != null && HiddenAs != null && OptionHidden(get, stored) ? HiddenAs(stored) : stored;
        }
    }

    public sealed class MacaronSection
    {
        public string Id;
        public string Title;
        public bool Lil;                    // Title is a lilToon text key (LilLoc)
        public string DisplayTitle { get { return Lil ? LilLoc.T(Title) : ML.T(Title); } }
        public string EnableProp;
        public string Help;
        public List<MacaronProp> Props = new List<MacaronProp>();
    }
}
#endif
