// lilMCR Eye AO Guard: depth only. The lid over the eye openings exists only in the camera depth texture (and the
// DepthNormals texture through RenderType Opaque), which is what post processing ambient occlusion reads. There is no
// ForwardBase pass, so it writes no color and no main depth: the eye highlights, tears and lashes behind it still draw.
// It also never writes a light's shadow map: the separate renderer has Cast Shadows Off, and when the lid is a submesh of
// the face (whose renderer casts shadows) the fragment is discarded in shadow map passes, so it does not shadow the eyes.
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

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Point light shadow cube, then directional and spot shadow maps (they set a shadow bias; the camera depth
                // texture pass leaves it zero).
                #if defined(SHADOWS_CUBE)
                discard;
                #endif
                if(any(unity_LightShadowBias != 0)) discard;
                SHADOW_CASTER_FRAGMENT(i)
            }
            ENDCG
        }
    }
    Fallback Off
}
