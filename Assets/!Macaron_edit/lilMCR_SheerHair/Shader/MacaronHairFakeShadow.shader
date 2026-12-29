// lilMCR Sheer Hair: fake hair shadow on the face.
// The hair mesh is slid across the view, away from the light, and multiplied onto the face.
//   - Only where receiving face materials marked the stencil. Placed just before the hair when the hair already
//     draws after the face (the hair then covers it with its real alpha); when hair and face share a queue, the
//     opaque / cutout hair clears the mark where it is drawn and the shadow is drawn after it (the lilToon
//     FakeShadow arrangement). Either way the hair keeps its render queue in the common setups.
//   - The slide is the part of the light direction that lies across the view: on screen it moves exactly as
//     far as a full offset along the light would, but it never sinks into the face when the light comes from
//     behind the camera. A small pull toward the camera keeps it in front of the face for the depth test.
//   - A dedicated "shaded" stencil bit is flipped by the first draw, so overlapping hair layers darken a pixel
//     once while the receiver mark itself stays for later passes.
//   - Optional clipping by the hair texture alpha, so card / transparent hair casts strands instead of rectangles.
Shader "Hidden/Macaron/HairFakeShadow"
{
    Properties
    {
        _Color ("Color", Color) = (0.906, 0.812, 0.871, 1)
        _MainTex ("Shadow color texture", 2D) = "white" {}
        _MHAlphaTex ("Hair alpha", 2D) = "white" {}
        _MHAlphaColor ("Hair color (alpha)", Color) = (1, 1, 1, 1)
        _MHAlphaMask ("Alpha Mask", 2D) = "white" {}
        _MHAlphaMaskMode ("Alpha Mask Mode", Float) = 0
        _MHAlphaMaskScale ("Alpha Mask Scale", Float) = 1
        _MHAlphaMaskValue ("Alpha Mask Value", Float) = 0
        _MHCutoff ("Hair alpha cutoff", Float) = 0.5
        _MHUseAlpha ("Use hair alpha", Float) = 1
        _FakeShadowVector ("Direction (xyz) / Offset (w)", Vector) = (-0.11, 0, 0.6, 0.002)
        _MHCull ("Cull", Int) = 2
        _MHRef ("Stencil Ref", Int) = 72
        _MHRead ("Stencil ReadMask", Int) = 104
        _MHWrite ("Stencil WriteMask", Int) = 32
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
        Tags { "Queue" = "Geometry+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" "DisableBatching" = "True" "VRCFallback" = "Hidden" }
        Pass
        {
            Name "MACARON_HAIR_FAKESHADOW"
            Tags { "LightMode" = "ForwardBase" }
            Cull [_MHCull]
            ZWrite Off
            ZTest LEqual
            ColorMask RGB
            Blend DstColor Zero
            Stencil
            {
                Ref [_MHRef]
                ReadMask [_MHRead]
                WriteMask [_MHWrite]
                Comp Equal
                Pass Invert
            }

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma shader_feature_local _ _MCR_INDENT_ON
            #include "UnityCG.cginc"

            sampler2D _MainTex;     float4 _MainTex_ST;
            sampler2D _MHAlphaTex;  float4 _MHAlphaTex_ST;
            sampler2D _MHAlphaMask; float4 _MHAlphaMask_ST;
            float4 _Color, _MHAlphaColor, _FakeShadowVector, _LightColor0;
            float _MHAlphaMaskMode, _MHAlphaMaskScale, _MHAlphaMaskValue;
            float _MHCutoff, _MHUseAlpha;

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
                float4 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            static const float3 kLuma = float3(0.2126, 0.7152, 0.0722);

            float3 CenterCameraPos()
            {
                #if defined(USING_STEREO_MATRICES)
                    return (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]) * 0.5;
                #else
                    return _WorldSpaceCameraPos;
                #endif
            }

            // Where the light comes from: the main light scaled by its luminance, plus the ambient light's
            // dominant direction (first-order SH, each color band weighted by its luminance share).
            float3 SceneLight()
            {
                float3 ambient = unity_SHAr.xyz * kLuma.r + unity_SHAg.xyz * kLuma.g + unity_SHAb.xyz * kLuma.b;
                float3 d = _WorldSpaceLightPos0.xyz * dot(_LightColor0.rgb, kLuma) + ambient;
                return dot(d, d) > 1e-8 ? normalize(d) : float3(0, 1, 0);
            }

            // The user's direction (object space, as in lilToon's FakeShadow vector) leans the light by its length.
            float3 ShadowLight()
            {
                float3 d = SceneLight();
                float lean = length(_FakeShadowVector.xyz);
                if (lean > 1e-6)
                {
                    float3 wd = mul((float3x3)unity_ObjectToWorld, _FakeShadowVector.xyz);
                    float wd2 = dot(wd, wd);
                    if (wd2 > 1e-10)
                    {
                        float3 combined = d + wd * (rsqrt(wd2) * lean);
                        float c2 = dot(combined, combined);
                        if (c2 > 1e-10) d = combined * rsqrt(c2);
                    }
                }
                return d;
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Suppress fake shadow only in lilMCR World Shadow capture cameras, keeping Scene View
                // orthographic mode and ordinary orthographic cameras working.
                if (unity_OrthoParams.w > 0.5)
                {
                    float orthoY = max(unity_OrthoParams.y, 1e-5);
                    bool isSquareOrtho = abs(unity_OrthoParams.x - unity_OrthoParams.y) < max(orthoY, 1.0) * 1e-4;
                    bool isAnyMcrCapture = isSquareOrtho
                        && abs(_ProjectionParams.z / orthoY - (98.0 / 9.0)) < 0.02
                        && (_ProjectionParams.y / orthoY) < 0.04;
                    if (isAnyMcrCapture)
                    {
                        o.pos = float4(0, 0, 0, 1);
                        return o;
                    }
                }
                float2 alphaUV = TRANSFORM_TEX(v.uv, _MHAlphaTex);
            #if defined(_MCR_INDENT_ON)
                float mcrIndShadow = 0.0;
                Macaron_IndentOS(v.vertex, v.normal, v.tangent, v.uv6, alphaUV, false, mcrIndShadow);
            #endif
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 toCamVec = CenterCameraPos() - world;
                float toCam2 = dot(toCamVec, toCamVec);
                float3 toCamera = toCam2 > 1e-10 ? toCamVec * rsqrt(toCam2) : float3(0, 0, 1);
                float3 light = ShadowLight();
                float3 across = light - toCamera * dot(light, toCamera);
                float distance = _FakeShadowVector.w;
                world += toCamera * (distance * 0.25) - across * distance;
                o.pos = UnityWorldToClipPos(world);
                o.uv.xy = TRANSFORM_TEX(v.uv, _MainTex);
                o.uv.zw = alphaUV;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                if (_MHUseAlpha > 0.5)
                {
                    float alpha = tex2D(_MHAlphaTex, i.uv.zw).a * _MHAlphaColor.a;
                    if (_MHAlphaMaskMode > 0.5)
                    {
                        float mask = saturate(tex2D(_MHAlphaMask, i.uv.zw * _MHAlphaMask_ST.xy + _MHAlphaMask_ST.zw).r * _MHAlphaMaskScale + _MHAlphaMaskValue);
                        if (_MHAlphaMaskMode < 1.5) alpha = mask;
                        else if (_MHAlphaMaskMode < 2.5) alpha *= mask;
                        else if (_MHAlphaMaskMode < 3.5) alpha = saturate(alpha + mask);
                        else alpha = saturate(alpha - mask);
                    }
                    clip(alpha - _MHCutoff);
                }
                fixed4 c = tex2D(_MainTex, i.uv.xy) * _Color;
                c.rgb = lerp(1.0.xxx, c.rgb, c.a);
                c.a = 1;
                UNITY_APPLY_FOG_COLOR(i.fogCoord, c, fixed4(1, 1, 1, 1));
                return c;
            }
            ENDCG
        }
    }
    Fallback Off
}
