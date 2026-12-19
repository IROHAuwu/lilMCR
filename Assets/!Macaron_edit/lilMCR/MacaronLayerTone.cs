#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace lilToon
{
    // Installed on the existing blend-mode field so HSVG lives in lilToon's native Main 2nd/3rd foldouts.
    public sealed class McrLayerToneEnumDrawer : lilEnum
    {
        private static float Line => EditorGUIUtility.singleLineHeight;
        private static float Step => Line + EditorGUIUtility.standardVerticalSpacing;

        public override float GetPropertyHeight(MaterialProperty prop, string label, MaterialEditor editor)
            => Line + 5 * Step;

        public override void OnGUI(Rect position, MaterialProperty prop, string label, MaterialEditor editor)
        {
            position.height = Line;
            base.OnGUI(position, prop, label, editor);

            string name = prop.name == "_Main2ndTexBlendMode" ? MacaronLayerToneBake.Second : MacaronLayerToneBake.Third;
            var tone = MaterialEditor.GetMaterialProperty(prop.targets, name);
            if(tone == null) return;

            position.y += Step;
            EditorGUI.LabelField(position, lilToonInspector.GetLoc("sColorAdjust"));
            position.y += Step;
            var region = position;
            region.height = Line + 3 * Step;
            MaterialEditor.BeginProperty(region, tone);
            bool mixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = tone.hasMixedValue;
            EditorGUI.indentLevel++;
            try
            {
                var labels = lilToonInspector.GetLoc("sHSVGs").Split('|');
                if(labels.Length != 4) labels = new[] { "Hue", "Saturation", "Value", "Gamma" };
                Vector4 value = tone.vectorValue;
                for(int i = 0; i < 4; i++)
                {
                    bool compMixed = false;
                    if(tone.targets != null && tone.targets.Length > 1)
                    {
                        float first = value[i];
                        for(int t = 0; t < tone.targets.Length; t++)
                        {
                            Material tm = tone.targets[t] as Material;
                            if(tm == null || !tm.HasProperty(name)) continue;
                            if(!Mathf.Approximately(tm.GetVector(name)[i], first)) { compMixed = true; break; }
                        }
                    }
                    EditorGUI.showMixedValue = compMixed;
                    string componentLabel = Event.current.alt ? name + "." + "xyzw"[i] : labels[i];
                    EditorGUI.BeginChangeCheck();
                    float next = EditorGUI.Slider(position, componentLabel, value[i], i == 0 ? -0.5f : i == 3 ? 0.01f : 0f, i == 0 ? 0.5f : 2f);
                    if(EditorGUI.EndChangeCheck())
                    {
                        if(tone.targets != null && tone.targets.Length > 1)
                        {
                            Undo.RecordObjects(tone.targets, "Edit " + name);
                            for(int t = 0; t < tone.targets.Length; t++)
                            {
                                Material tm = tone.targets[t] as Material;
                                if(tm == null || !tm.HasProperty(name)) continue;
                                Vector4 mv = tm.GetVector(name);
                                mv[i] = next;
                                tm.SetVector(name, mv);
                                EditorUtility.SetDirty(tm);
                            }
                            GUI.changed = true;
                        }
                        else
                        {
                            value[i] = next;
                            tone.vectorValue = value;
                        }
                    }
                    position.y += Step;
                }
            }
            finally
            {
                EditorGUI.indentLevel--;
                EditorGUI.showMixedValue = mixed;
                MaterialEditor.EndProperty();
            }
        }
    }

    // lilToon's inspector creates its own transient bake material; its baker shader is
    // an official public slot. Supply the extra vectors only during this inspector call.
    internal sealed class MacaronLayerToneBake : System.IDisposable
    {
        public const string Second = "_MCR_Main2ndTexHSVG";
        public const string Third = "_MCR_Main3rdTexHSVG";
        private static readonly Vector4 Neutral = new Vector4(0, 1, 1, 1);
        private static readonly int BakeSecond = Shader.PropertyToID("_MCR_BakeMain2ndHSVG");
        private static readonly int BakeThird = Shader.PropertyToID("_MCR_BakeMain3rdHSVG");

        private const string BakerShaderName = "Hidden/Macaron/LayerToneBaker";
        private const string Main = "_MainTex";
        private const string EnableSecond = "_UseMain2ndTex";
        private const string EnableThird = "_UseMain3rdTex";
        private static Shader cachedBaker;
#if UNITY_EDITOR
        private static bool warnedInvalidBaker;

        [InitializeOnLoadMethod]
        private static void RegisterBakerCacheCleanup()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= ClearBakerCache;
            AssemblyReloadEvents.beforeAssemblyReload += ClearBakerCache;
        }

        private static void ClearBakerCache()
        {
            cachedBaker = null;
        }

        private sealed class BakerCachePostprocessor : AssetPostprocessor
        {
            private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
            {
                if(HasShaderPath(importedAssets) || HasShaderPath(deletedAssets)
                || HasShaderPath(movedAssets) || HasShaderPath(movedFromAssetPaths))
                {
                    ClearBakerCache();
                }
            }

            private static bool HasShaderPath(string[] paths)
            {
                if(paths == null) return false;
                for(int i = 0; i < paths.Length; i++)
                {
                    string p = paths[i];
                    if(p != null && p.EndsWith(".shader", System.StringComparison.OrdinalIgnoreCase)) return true;
                }
                return false;
            }
        }
#endif
        private readonly Shader previous, sourceShader;
        private readonly Vector4 oldSecond, oldThird, sourceSecond, sourceThird;
        private readonly Material source;
        private readonly Texture sourceMain;

        private MacaronLayerToneBake(Material material, Shader baker, Vector4 second, Vector4 third)
        {
            source = material;
            sourceShader = material.shader;
            sourceMain = material.GetTexture(Main);
            sourceSecond = second;
            sourceThird = third;
            previous = lilShaderManager.ltsbaker;
            oldSecond = Shader.GetGlobalVector(BakeSecond);
            oldThird = Shader.GetGlobalVector(BakeThird);
            Shader.SetGlobalVector(BakeSecond, second);
            Shader.SetGlobalVector(BakeThird, third);
            lilShaderManager.ltsbaker = baker;
        }

        internal static MacaronLayerToneBake Begin(Material material)
        {
            if(material == null || !material.HasProperty(Main) || !material.HasProperty(Second) || !material.HasProperty(Third)) return null;
            Vector4 second = ReadTone(material, EnableSecond, Second);
            Vector4 third = ReadTone(material, EnableThird, Third);
            if(second.Equals(Neutral) && third.Equals(Neutral)) return null;
            Shader baker = cachedBaker;
            if(baker == null)
            {
                baker = Shader.Find(BakerShaderName);
                if(!IsBakerReady(baker))
                {
                    cachedBaker = null;
                    return null;
                }
                cachedBaker = baker;
            }
#if UNITY_EDITOR
            else if(!baker.isSupported)
            {
                cachedBaker = null;
                return null;
            }
#endif
            return new MacaronLayerToneBake(material, baker, second, third);
        }

        private static bool IsBakerReady(Shader baker)
        {
#if UNITY_EDITOR
            // Shader.Find still returns a non-null Error Shader when Packages/jp.lilxyzw.liltoon
            // includes fail to resolve (e.g. non-VPM .unitypackage lilToon installs under Assets/).
            // Keep lilShaderManager.ltsbaker untouched unless the custom baker compiled cleanly.
            if(baker == null || !baker.isSupported || ShaderUtil.ShaderHasError(baker))
            {
                if(!warnedInvalidBaker)
                {
                    warnedInvalidBaker = true;
                    Debug.LogWarning("[lilMCR] Hidden/Macaron/LayerToneBaker is unavailable or has compile errors (for example, non-VPM lilToon installed under Assets/). Keeping lilToon's default texture baker; Main 2nd/3rd layer HSVG will not be baked.");
                }
                return false;
            }
            warnedInvalidBaker = false;
            return true;
#else
            return baker != null;
#endif
        }

        // Native TextureBake records Undo before baking. A committed layer merge
        // assigns a new saved Main texture, disables that layer, and clears its
        // texture. Cancelling, conversions that don't update the source, and
        // ordinary Inspector edits do not have this combination of changes.
        internal void ResetBakedLayers()
        {
            if(source == null || source.shader != sourceShader) return;
            Texture output = source.GetTexture(Main);
            if(output == null || output == sourceMain || !AssetDatabase.Contains(output)) return;
            bool changed = ResetLayer(EnableSecond, "_Main2ndTex", Second, sourceSecond);
            changed |= ResetLayer(EnableThird, "_Main3rdTex", Third, sourceThird);
            if(changed) EditorUtility.SetDirty(source);
        }

        private bool ResetLayer(string enable, string texture, string hsvg, Vector4 before)
        {
            if(before.Equals(Neutral) || !source.HasProperty(enable) || !source.HasProperty(texture) ||
                source.GetFloat(enable) != 0f || source.GetTexture(texture) != null ||
                !source.GetVector(hsvg).Equals(before)) return false;
            source.SetVector(hsvg, Neutral);
            return true;
        }

        private static Vector4 ReadTone(Material material, string enable, string hsvg)
            => material.HasProperty(enable) && material.GetFloat(enable) != 0 ? material.GetVector(hsvg) : Neutral;

        public void Dispose()
        {
            lilShaderManager.ltsbaker = previous;
            Shader.SetGlobalVector(BakeSecond, oldSecond);
            Shader.SetGlobalVector(BakeThird, oldThird);
        }
    }
}
#endif
