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
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;     float4 _MainTex_ST;
            sampler2D _MHAlphaTex;  float4 _MHAlphaTex_ST;
            sampler2D _MHAlphaMask; float4 _MHAlphaMask_ST;
            float4 _Color, _MHAlphaColor, _FakeShadowVector, _LightColor0;
            float _MHAlphaMaskMode, _MHAlphaMaskScale, _MHAlphaMaskValue;
            float _MHCutoff, _MHUseAlpha;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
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
                o.uv.zw = TRANSFORM_TEX(v.uv, _MHAlphaTex);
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
