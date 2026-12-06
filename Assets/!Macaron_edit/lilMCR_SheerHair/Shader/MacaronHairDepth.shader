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
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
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

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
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
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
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
