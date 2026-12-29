// lilMCR Sheer Hair: marks the selected eye / brow area in the stencil buffer (no color, no depth).
// Drawn right after the face, before the hair. The hair later tests this mark: opaque hair skips the area and a
// translucent copy of the hair is drawn there instead, so the eyes show through the bangs.
// Side fade: per vertex, TEXCOORD7.xyz holds the head's forward direction in the vertex tangent frame, so it turns
// with the skinned head. The view angle picks one of 3 sheer levels (low 2 stencil bits); each level has its
// own translucent hair copy, and only the step between two neighbouring levels is dithered (fine, low contrast).
// The mask material of level _MHLevel draws exactly the pixels of that level, so draw order does not matter.
// _MH_ALPHA_ON: the alpha of the eye / brow material scales the level the same way, so the bangs are opaque again where
// the material fades out (Edge Fade). They have to be opaque well before it is gone: a half faded brow is mostly skin,
// and skin seen through darker hair is a bright line around the brow.
Shader "Hidden/Macaron/HairMask"
{
    Properties
    {
        _MHRef ("Stencil Ref", Int) = 24
        _MHWrite ("Stencil WriteMask", Int) = 24
        _MHCull ("Cull", Int) = 2
        _MHFade ("Side fade (on, cos start, cos end)", Vector) = (0, 1, 0, 0)
        _MHLevel ("Level", Float) = 3
        _MainTex ("Eye / brow texture (alpha)", 2D) = "white" {}
        _Color ("Eye / brow color (alpha)", Color) = (1, 1, 1, 1)
        _MHAlphaMask ("Alpha Mask", 2D) = "white" {}
        _MHAlphaMaskMode ("Alpha Mask Mode", Float) = 0
        _MHAlphaMaskScale ("Alpha Mask Scale", Float) = 1
        _MHAlphaMaskValue ("Alpha Mask Value", Float) = 0
        _MHCutoff ("Alpha cutoff", Float) = 0.001
        _MHCutout ("Cutout", Float) = 0
        _MHFull ("Highest alpha of the area", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+1" "RenderType" = "Opaque" "IgnoreProjector" = "True" "DisableBatching" = "True" "VRCFallback" = "Hidden" }
        Pass
        {
            Name "MACARON_HAIR_MASK"
            Tags { "LightMode" = "ForwardBase" }
            Cull [_MHCull]
            ZWrite Off
            ZTest LEqual
            ColorMask 0
            Offset -1, -1
            Stencil
            {
                Ref [_MHRef]
                WriteMask [_MHWrite]
                Comp Always
                Pass Replace
            }

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ _MH_ALPHA_ON
            #include "UnityCG.cginc"

            float4 _MHFade;
            float _MHLevel;
            #if defined(_MH_ALPHA_ON)
                sampler2D _MainTex;     float4 _MainTex_ST;
                sampler2D _MHAlphaMask; float4 _MHAlphaMask_ST;
                float4 _Color;
                float _MHAlphaMaskMode, _MHAlphaMaskScale, _MHAlphaMaskValue, _MHCutoff, _MHCutout, _MHFull;
            #endif

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float4 forward : TEXCOORD7;
            #if defined(_MH_ALPHA_ON)
                float2 uv : TEXCOORD0;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 forwardWS : TEXCOORD1;
            #if defined(_MH_ALPHA_ON)
                float2 uv : TEXCOORD2;
            #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 n = UnityObjectToWorldNormal(v.normal);
                float3 t = UnityObjectToWorldDir(v.tangent.xyz);
                float3 b = cross(n, t) * (v.tangent.w * unity_WorldTransformParams.w);
                o.forwardWS = t * v.forward.x + b * v.forward.y + n * v.forward.z;
            #if defined(_MH_ALPHA_ON)
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
            #endif
                return o;
            }

            float3 CenterCameraPos()
            {
                #if defined(USING_STEREO_MATRICES)
                    return (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
                #else
                    return _WorldSpaceCameraPos;
                #endif
            }

            float Bayer4(float2 p)
            {
                uint2 q = (uint2)p & 3u;
                uint i = q.x + q.y * 4u;
                // 4x4 ordered dither, values (n + 0.5) / 16
                const float m[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
                return (m[i] + 0.5) / 16.0;
            }

            #if defined(_MH_ALPHA_ON)
            // How sheer the bangs are here, from the alpha of lilToon's main texture and alpha mask. Relative to the highest
            // alpha of the area, so a brow that is translucent as a whole stays visible: opaque below 80 %, sheer from 98 %.
            float FaceSheer(float2 uv)
            {
                float alpha = tex2D(_MainTex, uv).a * _Color.a;
                if (_MHAlphaMaskMode > 0.5)
                {
                    float mask = saturate(tex2D(_MHAlphaMask, uv * _MHAlphaMask_ST.xy + _MHAlphaMask_ST.zw).r * _MHAlphaMaskScale + _MHAlphaMaskValue);
                    if (_MHAlphaMaskMode < 1.5) alpha = mask;
                    else if (_MHAlphaMaskMode < 2.5) alpha *= mask;
                    else if (_MHAlphaMaskMode < 3.5) alpha = saturate(alpha + mask);
                    else alpha = saturate(alpha - mask);
                }
                if (alpha < _MHCutoff) return 0.0;
                return _MHCutout > 0.5 ? 1.0 : saturate((alpha / _MHFull - 0.8) / 0.18);
            }
            #endif

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float level = 3.0;
            #if defined(_MH_ALPHA_ON)
                float sheer = FaceSheer(i.uv);
                level = min(floor(sheer * 3.0 + Bayer4(i.pos.xy)), 3.0);
            #endif
                if (_MHFade.x > 0.5)
                {
                    float len2 = dot(i.forwardWS, i.forwardWS);
                    if (len2 > 1e-8)
                    {
                        float c = dot(i.forwardWS * rsqrt(len2), normalize(CenterCameraPos() - i.worldPos));
                        float k = saturate((c - _MHFade.z) / max(_MHFade.y - _MHFade.z, 1e-4));
                    #if defined(_MH_ALPHA_ON)
                        k *= sheer;
                    #endif
                        level = min(floor(k * 3.0 + Bayer4(i.pos.xy)), 3.0);
                    }
                }
                clip(0.5 - abs(level - _MHLevel));
                return 0;
            }
            ENDCG
        }
    }
    Fallback Off
}
