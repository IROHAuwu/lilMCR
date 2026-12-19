// lilMCR Sheer Hair: marks the selected eye / brow area in the stencil buffer (no color, no depth).
// Drawn right after the face, before the hair. The hair later tests this mark: opaque hair skips the area and a
// translucent copy of the hair is drawn there instead, so the eyes show through the bangs.
// Side fade: per vertex, TEXCOORD7.xyz holds the head's forward direction in the vertex tangent frame, so it turns
// with the skinned head. The view angle picks one of 3 sheer levels (low 2 stencil bits); each level has its
// own translucent hair copy, and only the step between two neighbouring levels is dithered (fine, low contrast).
// The mask material of level _MHLevel draws exactly the pixels of that level, so draw order does not matter.
Shader "Hidden/Macaron/HairMask"
{
    Properties
    {
        _MHRef ("Stencil Ref", Int) = 24
        _MHWrite ("Stencil WriteMask", Int) = 24
        _MHCull ("Cull", Int) = 2
        _MHFade ("Side fade (on, cos start, cos end)", Vector) = (0, 1, 0, 0)
        _MHLevel ("Level", Float) = 3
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
            #include "UnityCG.cginc"

            float4 _MHFade;
            float _MHLevel;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float4 forward : TEXCOORD7;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 forwardWS : TEXCOORD1;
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

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float level = 3.0;
                if (_MHFade.x > 0.5)
                {
                    float len2 = dot(i.forwardWS, i.forwardWS);
                    if (len2 > 1e-8)
                    {
                        float c = dot(i.forwardWS * rsqrt(len2), normalize(CenterCameraPos() - i.worldPos));
                        float k = saturate((c - _MHFade.z) / max(_MHFade.y - _MHFade.z, 1e-4));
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
