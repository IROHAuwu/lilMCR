Shader "Hidden/liltoon_MCR/WorldShadow"
{
    Properties
    {
        [HideInInspector] _CaptureKey ("Capture owner key", Float) = 0
        _ShadowMap ("Depth", 2D) = "white" {}
        _Strength ("Strength", Range(0,1)) = 0.4
        _Tint ("Transmission", Color) = (0.35,0.38,0.43,1)
        _Softness ("Softness (texels)", Range(0,6)) = 1.5
        _Bias ("Depth bias (m)", Float) = 0.015
        _Extent ("Half width", Float) = 2
        _Near ("Near", Float) = 0.01
        _Far ("Far", Float) = 8
        _EdgeFade ("Edge fade", Range(0.01,0.3)) = 0.08
        [Toggle] _FlipY ("Flip capture Y", Float) = 0
        [HideInInspector] _VolumeScale ("Meters per mesh unit", Float) = 1
        [HideInInspector] _ReceiverMask ("Avatar exclusion bit", Float) = 128
    }
    SubShader
    {
        // VRCFallback: with this avatar's shaders blocked (Safety) the volume must vanish, not turn into a solid box.
        Tags { "Queue"="AlphaTest+49" "RenderType"="Transparent" "IgnoreProjector"="True" "DisableBatching"="True" "VRCFallback"="Hidden" }
        Pass
        {
            Blend DstColor Zero
            Cull Front
            ZWrite Off
            ZTest LEqual
            // Marked avatar pixels keep their own lilMCR/PCSS shading. Only receivers
            // without this bit are multiplied; other stencil bits are left untouched.
            Stencil { Ref [_ReceiverMask] ReadMask [_ReceiverMask] Comp NotEqual Pass Keep }
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            UNITY_DECLARE_SCREENSPACE_TEXTURE(_CameraDepthTexture);
            sampler2D _ShadowMap;
            float4 _ShadowMap_TexelSize;
            float4 _Tint;
            float _CaptureKey;
            float _Strength, _Softness, _Bias, _Extent, _Near, _Far, _EdgeFade, _FlipY, _VolumeScale;
            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float4 screen : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                // Suppress the projection volume only in World Shadow capture cameras (ours or another lilMCR avatar's),
                // keeping Scene View orthographic mode and ordinary orthographic cameras working.
                if(unity_OrthoParams.w > 0.5)
                {
                    float orthoY = max(unity_OrthoParams.y, 1e-5);
                    float k = orthoY / max(_Extent, 1e-5);
                    bool isOwnCapture = _CaptureKey > 0.5 && k > 0.01 && k < 1000.0
                        && abs(_ProjectionParams.y / k - _Near) < 1e-4
                        && abs(_ProjectionParams.z / k - _Far) < 0.01;
                    bool isSquareOrtho = abs(unity_OrthoParams.x - unity_OrthoParams.y) < max(orthoY, 1.0) * 1e-4;
                    // Every lilMCR World Shadow capture camera has aspect 1, far/extent == (3 + 2/0.15) / 1.5 == 98/9, and tiny near/extent (< 0.04).
                    bool isAnyMcrCapture = isSquareOrtho
                        && abs(_ProjectionParams.z / orthoY - (98.0 / 9.0)) < 0.02
                        && (_ProjectionParams.y / orthoY) < 0.04;
                    if(isOwnCapture || isAnyMcrCapture)
                        o.pos = float4(0,0,0,1);
                }
                // Keep this eye-local; apply the stereo texture rectangle exactly once in frag.
                // The fragment output is neutral for these draws (Blend DstColor Zero).
                if(_CaptureKey < 1.0 || _Strength <= 0.0) o.pos = float4(0,0,0,1);
                o.screen = ComputeNonStereoScreenPos(o.pos);
                return o;
            }
            float sampleShadow(float2 uv, float receiver, float nowTick)
            {
                if(!(all(uv > 0) && all(uv < 1))) return 0;
                float4 data = tex2D(_ShadowMap, uv);
                // Ordinary avatar/world colors cannot become depth samples (capture key in G). R holds the depth plus
                // 2 x a quarter-second tick: a stale map (VRChat removed or disabled the capture camera) stops casting.
                if(abs(data.g + _CaptureKey) > 0.25) return 0;
                float tick = floor(data.r * 0.5);
                float depth01 = data.r - 2.0 * tick;
                float age = fmod(nowTick - tick + 256.0, 256.0);
                if(tick < 0 || age > 1.5) return 0;
                float caster = lerp(_Near, _Far, depth01);
                return depth01 >= 0 && depth01 < 0.99999 && receiver > caster + _Bias;
            }
            struct FragmentOutput { half4 color : SV_Target; float depth : SV_Depth; };
            FragmentOutput frag(v2f i)
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                bool invalidW = abs(i.screen.w) < 1e-6;
                float2 uv = invalidW ? 0.5.xx : (i.screen.xy / i.screen.w);
                // One read: deviceDepth is written back with a small MSAA slope bias as SV_Depth; raw is converted for projection.
                float deviceDepth = UNITY_SAMPLE_SCREENSPACE_TEXTURE(_CameraDepthTexture, UnityStereoTransformScreenSpaceTex(uv)).r;
                float depthBiasMSAA = min(0.5 * fwidth(deviceDepth), 1e-5);
                if(invalidW) discard;
                float raw = deviceDepth;
                #if defined(UNITY_REVERSED_Z)
                    if(raw < 0.000001) discard;
                #else
                    if(raw > 0.999999) discard;
                    raw = lerp(UNITY_NEAR_CLIP_VALUE, 1, raw);
                #endif
                float2 ndc = uv * 2 - 1;
                ndc.y *= _ProjectionParams.x;
                // Solve the active GPU projection rather than mixing raw device depth with
                // unity_CameraInvProjection (which uses a different depth convention).
                float3 view;
                if(unity_OrthoParams.w > 0.5)
                {
                    view.xy = (ndc - float2(UNITY_MATRIX_P._m03, UNITY_MATRIX_P._m13)) / float2(UNITY_MATRIX_P._m00, UNITY_MATRIX_P._m11);
                    view.z = (raw - dot(float2(UNITY_MATRIX_P._m20,UNITY_MATRIX_P._m21),view.xy) - UNITY_MATRIX_P._m23) / UNITY_MATRIX_P._m22;
                }
                else
                {
                    float2 ray = -(ndc + float2(UNITY_MATRIX_P._m02,UNITY_MATRIX_P._m12)) / float2(UNITY_MATRIX_P._m00,UNITY_MATRIX_P._m11);
                    float denom = raw + dot(float2(UNITY_MATRIX_P._m20,UNITY_MATRIX_P._m21),ray) + UNITY_MATRIX_P._m22;
                    if(abs(denom) < 1e-6) discard;
                    view.z = -UNITY_MATRIX_P._m23 / denom;
                    view.xy = ray * view.z;
                }
                float3 world = mul(UNITY_MATRIX_I_V, float4(view, 1)).xyz;
                float3 p = mul(unity_WorldToObject, float4(world,1)).xyz * _VolumeScale;
                float2 suv = p.xy / (2 * _Extent) + 0.5;
                if(!(all(suv > 0) && all(suv < 1) && p.z > _Near && p.z < _Far)) discard;
                float edge = min(min(suv.x, suv.y), min(1-suv.x, 1-suv.y));
                float fade = smoothstep(0, _EdgeFade, edge) * (1-smoothstep(_Far*0.85, _Far, p.z));
                suv.y = lerp(suv.y, 1-suv.y, _FlipY);
                float2 texelStep = abs(_ShadowMap_TexelSize.xy);
                float shadow = 0;
                float nowTick = fmod(floor(_Time.y * 4.0), 256.0);
                if(_CaptureKey < 1.0) shadow = 0.0;
                else if(_Softness <= 0.0)
                {
                    shadow = sampleShadow(suv, p.z, nowTick);
                }
                else if(_Softness <= 1.0)
                {
                    // 4-tap manual bilinear depth comparison: removes blocky Point texels without 9-tap cost.
                    float2 mapSize = rcp(max(texelStep, 1e-6));
                    float2 coord = suv * mapSize - 0.5;
                    float2 baseUV = (floor(coord) + 0.5) * texelStep;
                    float2 f = frac(coord);
                    float s00 = sampleShadow(baseUV, p.z, nowTick);
                    float s10 = sampleShadow(baseUV + float2(texelStep.x, 0), p.z, nowTick);
                    float s01 = sampleShadow(baseUV + float2(0, texelStep.y), p.z, nowTick);
                    float s11 = sampleShadow(baseUV + texelStep, p.z, nowTick);
                    float bilerp = lerp(lerp(s00, s10, f.x), lerp(s01, s11, f.x), f.y);
                    float nearest = f.x < 0.5 ? (f.y < 0.5 ? s00 : s01) : (f.y < 0.5 ? s10 : s11);
                    shadow = lerp(nearest, bilerp, saturate(_Softness));
                }
                else
                {
                    // Center + 8-point Vogel disk rotated by object-space quantized IGN (VR stereo invariant, zero axial ghosting).
                    static const float2 vogel8[8] = {
                        float2( 0.23570226,  0.00000000),
                        float2(-0.30102958,  0.27576776),
                        float2( 0.04607740, -0.52502824),
                        float2( 0.37942829,  0.49489702),
                        float2(-0.69629758, -0.12316524),
                        float2( 0.65959386, -0.41957962),
                        float2(-0.22062124,  0.82070000),
                        float2(-0.42074862, -0.81012587)
                    };
                    float angle = frac(52.9829189 * frac(dot(floor(p.xy * 128.0), float2(0.06711056, 0.00583715)))) * 6.2831853;
                    float2 rot;
                    sincos(angle, rot.y, rot.x);
                    float2 radius = texelStep * _Softness;
                    shadow = sampleShadow(suv, p.z, nowTick);
                    [unroll] for(int k = 0; k < 8; k++)
                    {
                        float2 o = vogel8[k];
                        float2 r = float2(o.x * rot.x - o.y * rot.y, o.x * rot.y + o.y * rot.x);
                        shadow += sampleShadow(suv + r * radius, p.z, nowTick);
                    }
                    shadow *= (1.0 / 9.0);
                }
                shadow *= saturate(_Strength) * fade;
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                    // The receiver is already fogged: the shadow fades by the receiver's own fog factor, so it does not darken the fog.
                    UNITY_CALC_FOG_FACTOR(mul(UNITY_MATRIX_P, float4(view, 1)).z);
                    shadow *= saturate(unityFogFactor);
                #endif
                half3 outCol = lerp(1.0.xxx, saturate(_Tint.rgb), shadow);
                if(shadow > 0.001)
                {
                    float ign = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(0.06711056, 0.00583715))));
                    outCol = saturate(outCol + (ign - 0.5) / 255.0);
                }
                FragmentOutput output;
                output.color = half4(outCol, 1);
                // Compare reconstructed receiver depth to the LIVE depth buffer (with tiny MSAA slope tolerance).
                #if defined(UNITY_REVERSED_Z)
                    output.depth = saturate(deviceDepth + depthBiasMSAA);
                #else
                    output.depth = saturate(deviceDepth - depthBiasMSAA);
                #endif
                return output;
            }
            ENDCG
        }
    }
    Fallback Off
}
