// lilMCR Eye AO Guard: depth only. The lid over the eye openings exists only in the camera depth texture (and the
// DepthNormals texture through RenderType Opaque), which is what post processing ambient occlusion reads. There is no
// ForwardBase pass, so it writes no color and no main depth: the eye highlights, tears and lashes behind it still draw.
// It also never writes a light's shadow map: the separate renderer has Cast Shadows Off, and when the lid is a submesh of
// the face (whose renderer casts shadows) non-camera ShadowCaster passes collapse vertices in vert and discard in frag,
// including zero-bias Spot Light shadow maps such as lilMCR PCSS.
Shader "Hidden/Macaron/EyeAOCapDepth"
{
    SubShader
    {
        // Queue 2499: still in the opaque range, so the camera depth texture includes it.
        Tags { "Queue" = "AlphaTest+49" "RenderType" = "Opaque" "IgnoreProjector" = "True" "VRCFallback" = "Hidden" }
        Pass
        {
            Name "MACARON_EYE_AO_CAP"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                V2F_SHADOW_CASTER;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // True only when rendering the active camera's depth texture, not any light's shadow map.
            // Point shadows define SHADOWS_CUBE; directional and biased spot shadows set non-zero
            // unity_LightShadowBias (directional always sets .y = 1); zero-bias spot shadows (e.g.
            // lilMCR PCSS) place the view origin at the light rather than the active camera, and
            // matching ortho/perspective flags rejects mismatched projections while keeping ortho SceneView working.
            bool IsCameraDepthView()
            {
                #if defined(SHADOWS_CUBE)
                    return false;
                #else
                    if (!all(unity_LightShadowBias == 0.0)) return false;
                    bool isOrthoProj = abs(UNITY_MATRIX_P._m33) > 0.5;
                    bool isOrthoCam = unity_OrthoParams.w > 0.5;
                    if (isOrthoProj != isOrthoCam) return false;

                    float3x3 rot = (float3x3)UNITY_MATRIX_V;
                    float3 viewPos = -mul(transpose(rot), UNITY_MATRIX_V._m03_m13_m23);
                    #if defined(USING_STEREO_MATRICES)
                        float3 camPos = unity_StereoWorldSpaceCameraPos[unity_StereoEyeIndex];
                    #else
                        float3 camPos = _WorldSpaceCameraPos;
                    #endif
                    float3 d = viewPos - camPos;
                    float tolSq = max(0.0001, dot(camPos, camPos) * 1e-12);
                    return dot(d, d) < tolSq;
                #endif
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                #if defined(SHADOWS_CUBE)
                    o.pos = float4(0, 0, 0, 1);
                #else
                    if (IsCameraDepthView())
                    {
                        TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                    }
                    else
                    {
                        o.pos = float4(0, 0, 0, 1);
                    }
                #endif
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Defense in depth: discard in any non-camera ShadowCaster pass (point, directional, spot, or PCSS).
                #if defined(SHADOWS_CUBE)
                    discard;
                #else
                    if (!IsCameraDepthView()) discard;
                #endif
                SHADOW_CASTER_FRAGMENT(i)
            }
            ENDCG
        }
    }
    Fallback Off
}
