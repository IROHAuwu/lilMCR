// lilMCR Sheer Hair: depth of the hair over the eye / brow area (no color).
// The opaque hair skips the area, so nothing there has hair depth yet. The translucent copies do not write depth
// either, and with several hair layers (front strands, the strands behind them, the inside of double-sided
// strands) the one drawn first would win, whatever its distance; at high opacity that shows as wrong strands on
// top. This pass writes the nearest hair surface first, so the translucent copies (drawn right after, ZTest
// LEqual) only draw that surface. Texture alpha below the cutoff writes nothing, so strand tips stay soft.
Shader "Hidden/Macaron/HairDepth"
{
    Properties
    {
        _MainTex ("Hair texture (alpha)", 2D) = "white" {}
        _Color ("Hair color (alpha)", Color) = (1, 1, 1, 1)
        _MHAlphaMask ("Alpha Mask", 2D) = "white" {}
        _MHAlphaMaskMode ("Alpha Mask Mode", Float) = 0
        _MHAlphaMaskScale ("Alpha Mask Scale", Float) = 1
        _MHAlphaMaskValue ("Alpha Mask Value", Float) = 0
        _MHCutoff ("Alpha cutoff", Float) = 0.5
        _MHUseAlpha ("Use texture alpha", Float) = 1
        _MHRef ("Stencil Ref", Int) = 24
        _MHRead ("Stencil ReadMask", Int) = 24
        _MHCull ("Cull", Int) = 2
        [HideInInspector] _MCR_Active ("MCR Active", Float) = 1
        [HideInInspector] _MCR_AdjActive ("MCR Adj Active", Float) = 1
        [HideInInspector] _MCR_LocalOnly ("MCR Local Only", Float) = 0
        [HideInInspector] _MCR_AdjLocalOnly ("MCR Adj Local Only", Float) = 0
        [HideInInspector] _MCR_UzuIsLocal ("MCR IsLocal", Float) = 0
        [HideInInspector] _MCR_GlobalMask ("MCR Global Mask", 2D) = "white" {}
        [HideInInspector] _MCR_IndentEnable ("Indent Enable", Float) = 0
        [HideInInspector] _MCR_IndentAdjActive ("Indent Adj Active", Float) = 1
        [HideInInspector] _MCR_IndentAmount ("Indent Amount", Float) = 1
        [HideInInspector] _MCR_IndentMaxDepth ("Indent Max Depth", Float) = 0.015
        [HideInInspector] _MCR_IndentSoftness ("Indent Softness", Float) = 0.018
        [HideInInspector] _MCR_IndentSharpness ("Indent Sharpness", Float) = 1
        [HideInInspector] _MCR_IndentBulge ("Indent Bulge", Float) = 0.3
        [HideInInspector] _MCR_IndentSideSquish ("Indent Side Squish", Float) = 0.2
        [HideInInspector] _MCR_IndentNormalStrength ("Indent Normal Strength", Float) = 1
        [HideInInspector] _MCR_IndentBackFade ("Indent Back Fade", Float) = 0.75
        [HideInInspector] _MCR_IndentRadiusScale ("Indent Radius Scale", Float) = 1
        [HideInInspector] _MCR_IndentPalmScale ("Indent Palm Scale", Float) = 1
        [HideInInspector] _MCR_IndentCustomRadius ("Indent Custom Radius", Float) = 0.015
        [HideInInspector] _MCR_IndentCustomHeight ("Indent Custom Height", Float) = 0
        [HideInInspector] _MCR_IndentExcludeOwnHands ("Indent Exclude Own Hands", Float) = 0
        [HideInInspector] _MCR_IndentShadowSoftness ("Indent Shadow Softness", Float) = 1.5
        [HideInInspector] _MCR_IndentMask ("Indent Mask", 2D) = "white" {}
        [HideInInspector] _MCR_IndentMaskAmount ("Indent Mask Amount", Float) = 1
        [HideInInspector] _MCR_IndentMaskSource ("Indent Mask Source", Float) = 0
        [HideInInspector] _MCR_IndentSoftMask ("Indent Softness From Mask", Float) = 0
        [HideInInspector] _MCR_IndentSoftMin ("Indent Hardest Softness", Float) = 0.003
        [HideInInspector] _MCR_IndentUV6Ready ("Indent UV6 Ready", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+3" "RenderType" = "Opaque" "IgnoreProjector" = "True" "DisableBatching" = "True" "VRCFallback" = "Hidden" }
        Pass
        {
            Name "MACARON_HAIR_DEPTH"
            Tags { "LightMode" = "ForwardBase" }
            Cull [_MHCull]
            ZWrite On
            ZTest LEqual
            ColorMask 0
            // Slightly behind the true depth, so the copy's own surface always passes LEqual (the two shaders may
            // round the same vertex a little differently); the layers behind it are much farther away.
            Offset 1, 1
            Stencil
            {
                Ref [_MHRef]
                ReadMask [_MHRead]
                Comp Equal
                Pass Keep
            }

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ _MCR_INDENT_ON
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            sampler2D _MHAlphaMask;
            float4 _MHAlphaMask_ST;
            float4 _Color;
            float _MHAlphaMaskMode;
            float _MHAlphaMaskScale;
            float _MHAlphaMaskValue;
            float _MHCutoff;
            float _MHUseAlpha;

            #if defined(_MCR_INDENT_ON)
                sampler2D _MCR_GlobalMask;
                float4 _MCR_GlobalMask_ST;
                sampler2D _MCR_IndentMask;
                float _MCR_Active, _MCR_AdjActive, _MCR_LocalOnly, _MCR_AdjLocalOnly, _MCR_UzuIsLocal;
                float _MCR_IndentEnable, _MCR_IndentAdjActive, _MCR_IndentAmount, _MCR_IndentMaxDepth, _MCR_IndentSoftness;
                float _MCR_IndentSharpness, _MCR_IndentBulge, _MCR_IndentSideSquish, _MCR_IndentNormalStrength, _MCR_IndentBackFade;
                float _MCR_IndentRadiusScale, _MCR_IndentPalmScale, _MCR_IndentCustomRadius, _MCR_IndentCustomHeight;
                float _MCR_IndentExcludeOwnHands, _MCR_IndentShadowSoftness, _MCR_IndentMaskAmount, _MCR_IndentMaskSource, _MCR_IndentUV6Ready;
                float _MCR_IndentSoftMask, _MCR_IndentSoftMin;
                uniform float4x4 _VRChatContact_Transforms_MCR_Indent[9];
                uniform float4 _VRChatContact_Data_MCR_Indent[9];
                #define LIL_MATRIX_M unity_ObjectToWorld
                #define LIL_SAMPLE_2D_LOD(tex, samp, uv, lod) tex2Dlod(tex, float4(uv, 0.0, lod))
                float3 lilTransformOStoWS(float3 posOS) { return mul(unity_ObjectToWorld, float4(posOS, 1.0)).xyz; }
                float3 lilTransformWStoOS(float3 posWS) { return mul(unity_WorldToObject, float4(posWS, 1.0)).xyz; }
                float3 lilTransformNormalOStoWS(float3 nOS, bool doNormalize) { return UnityObjectToWorldNormal(nOS); }
                #define MCR_INDENT_NO_TESSELLATION // the _MCR_IndentTess* properties do not exist here
                #include "../../lilMCR/mcr_indent.hlsl"
            #endif

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            #if defined(_MCR_INDENT_ON)
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv6 : TEXCOORD6;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float2 mainUV = TRANSFORM_TEX(v.uv, _MainTex);
            #if defined(_MCR_INDENT_ON)
                float mcrIndShadow = 0.0;
                Macaron_IndentOS(v.vertex, v.normal, v.tangent, v.uv6, mainUV, false, mcrIndShadow);
            #endif
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = mainUV;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_MHUseAlpha > 0.5)
                {
                    float alpha = tex2D(_MainTex, i.uv).a * _Color.a;
                    if (_MHAlphaMaskMode > 0.5)
                    {
                        float mask = saturate(tex2D(_MHAlphaMask, i.uv * _MHAlphaMask_ST.xy + _MHAlphaMask_ST.zw).r * _MHAlphaMaskScale + _MHAlphaMaskValue);
                        if (_MHAlphaMaskMode < 1.5) alpha = mask;
                        else if (_MHAlphaMaskMode < 2.5) alpha *= mask;
                        else if (_MHAlphaMaskMode < 3.5) alpha = saturate(alpha + mask);
                        else alpha = saturate(alpha - mask);
                    }
                    clip(alpha - _MHCutoff);
                }
                return 0;
            }
            ENDCG
        }
    }
    Fallback Off
}
