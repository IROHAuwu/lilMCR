// lilMCR Body Studio: Edit-time GPU clearance and edge-strain heatmap preview shader.
// Compatible with Unity 2022.3 Built-in Render Pipeline (Scene/Game View & VR Single Pass Instanced)
// on D3D11 and Vulkan SM5.0 (AMD Radeon RX 7900 XT / DirectX 11 / Vulkan).
Shader "Hidden/Macaron/BodyStudioHeatmapPreview"
{
    Properties
    {
        _HeatmapMode ("Heatmap Mode (1=Clearance, 2=Strain, 3=Combined)", Int) = 1
        _NearContactMeters ("Near Contact Threshold (m)", Float) = 0.002
        _SafeClearanceMeters ("Safe Clearance Fade End (m)", Float) = 0.006
        _MaxPenetrationMeters ("Max Penetration Depth (m)", Float) = 0.005
        _StrainWarn ("Strain Warning Ratio", Float) = 0.10
        _StrainCrit ("Strain Critical Ratio", Float) = 0.35
        _DepthBiasEnable ("Penetration Depth Bias Enable", Float) = 1.0
        _UseHeatmapBuffer ("Read StructuredBuffer via SV_VertexID", Float) = 0.0
        _HeatmapBufferCount ("Heatmap Buffer Count", Int) = 0
        _Cull ("Cull Mode", Int) = 0
    }

    HLSLINCLUDE
    #include "UnityCG.cginc"

    int _HeatmapMode;
    float _NearContactMeters;
    float _SafeClearanceMeters;
    float _MaxPenetrationMeters;
    float _StrainWarn;
    float _StrainCrit;
    float _DepthBiasEnable;

    float3 McrHeatmapSrgbToTarget(float3 c)
    {
    #if defined(UNITY_COLORSPACE_GAMMA)
        return c;
    #else
        c = saturate(c);
        return c * (c * (c * 0.305306011 + 0.682171111) + 0.012522878);
    #endif
    }

    float4 McrComputeHeatmapClipPos(float3 posOS, float signedClearance)
    {
        float4 posVS = float4(UnityObjectToViewPos(posOS), 1.0);
        float4 clipPos = mul(UNITY_MATRIX_P, posVS);

        // Bias depth slightly toward the camera only for penetrating / flush-contact vertices
        // so negative-clearance regions remain visible through thin overlapping skin without X-raying far geometry.
        bool clearanceVisible = (_HeatmapMode == 1 || _HeatmapMode == 3);
        if (_DepthBiasEnable > 0.5 && clearanceVisible && signedClearance < 0.001)
        {
            float pen = max(0.0, 0.001 - signedClearance);
            float biasMeters = clamp(pen * 1.35 + 0.0005, 0.0, 0.025);
            float4 biasedVS = posVS;
            biasedVS.z += biasMeters;
            if (unity_OrthoParams.w < 0.5)
            {
                biasedVS.z = min(biasedVS.z, -_ProjectionParams.y * 1.02);
            }
            float4 biasedClip = mul(UNITY_MATRIX_P, biasedVS);
            if (abs(biasedClip.w) > 1e-6)
            {
                clipPos.z = biasedClip.z * (clipPos.w / biasedClip.w);
            }
        }
        return clipPos;
    }

    void McrEvaluateClearanceRamp(float signedClearance, out float3 srgbCol, out float alertWeight)
    {
        const float3 cSafe = float3(0.16, 0.19, 0.24);
        const float3 cCoolTransition = float3(0.24, 0.36, 0.42);
        const float3 cNearYellow = float3(0.98, 0.88, 0.22);
        const float3 cContactAmber = float3(1.00, 0.62, 0.08);
        const float3 cPenShallow = float3(0.96, 0.12, 0.28);
        const float3 cPenDeep = float3(1.00, 0.08, 0.78);

        float nearM = max(_NearContactMeters, 0.0002);
        float safeM = max(_SafeClearanceMeters, nearM + 0.0005);
        float maxPenM = max(_MaxPenetrationMeters, 0.0005);

        if (signedClearance < 0.0)
        {
            float penT = saturate(-signedClearance / maxPenM);
            float edgeSnap = smoothstep(0.0, 0.00015, -signedClearance);
            float3 penCol = lerp(cPenShallow, cPenDeep, penT);
            srgbCol = lerp(cContactAmber, penCol, max(0.75, edgeSnap));
            alertWeight = 1.0;
        }
        else if (signedClearance <= nearM)
        {
            float t = saturate(signedClearance / nearM);
            srgbCol = lerp(cContactAmber, cNearYellow, t);
            alertWeight = lerp(0.92, 0.78, t);
        }
        else if (signedClearance < safeM)
        {
            float t = saturate((signedClearance - nearM) / (safeM - nearM));
            float s = t * t * (3.0 - 2.0 * t);
            float3 mid = lerp(cNearYellow, cCoolTransition, saturate(s * 1.6));
            srgbCol = lerp(mid, cSafe, smoothstep(0.35, 1.0, s));
            alertWeight = 0.78 * (1.0 - s);
        }
        else
        {
            srgbCol = cSafe;
            alertWeight = 0.0;
        }
    }

    void McrEvaluateStrainRamp(float edgeStrain, out float3 srgbCol, out float alertWeight)
    {
        const float3 cSafe = float3(0.16, 0.19, 0.24);
        const float3 cCyan = float3(0.08, 0.84, 0.96);
        const float3 cOrange = float3(1.00, 0.56, 0.08);
        const float3 cRed = float3(0.98, 0.14, 0.16);
        const float3 cHotCrimson = float3(1.00, 0.30, 0.48);

        float warnS = max(_StrainWarn, 0.01);
        float critS = max(_StrainCrit, warnS + 0.02);
        float quietS = warnS * 0.30;
        float midS = 0.5 * (warnS + critS);
        float s = max(0.0, edgeStrain);

        if (s <= quietS)
        {
            srgbCol = cSafe;
            alertWeight = 0.0;
        }
        else if (s <= warnS)
        {
            float t = smoothstep(quietS, warnS, s);
            srgbCol = lerp(cSafe, cCyan, t);
            alertWeight = 0.65 * t;
        }
        else if (s <= midS)
        {
            float t = saturate((s - warnS) / max(midS - warnS, 1e-4));
            srgbCol = lerp(cCyan, cOrange, t);
            alertWeight = lerp(0.65, 0.88, t);
        }
        else if (s <= critS)
        {
            float t = saturate((s - midS) / max(critS - midS, 1e-4));
            srgbCol = lerp(cOrange, cRed, t);
            alertWeight = lerp(0.88, 1.0, t);
        }
        else
        {
            float t = saturate((s - critS) / max(critS, 0.10));
            srgbCol = lerp(cRed, cHotCrimson, t);
            alertWeight = 1.0;
        }
    }

    float4 McrShadeHeatmapFragment(float3 worldPos, float3 worldNormal, float2 heatmapData, bool isFrontFace)
    {
        float signedClearance = heatmapData.x;
        float maxEdgeStrain = heatmapData.y;

        float3 nSq = dot(worldNormal, worldNormal) > 1e-12 ? normalize(worldNormal) : float3(0.0, 1.0, 0.0);
        float3 N = isFrontFace ? nSq : -nSq;

        float3 V;
        if (unity_OrthoParams.w > 0.5)
        {
            float3 orthoToCam = UNITY_MATRIX_V[2].xyz;
            V = dot(orthoToCam, orthoToCam) > 1e-12 ? normalize(orthoToCam) : float3(0.0, 0.0, -1.0);
        }
        else
        {
            float3 toCam = _WorldSpaceCameraPos.xyz - worldPos;
            V = dot(toCam, toCam) > 1e-12 ? normalize(toCam) : float3(0.0, 0.0, 1.0);
        }

        float ndv = saturate(abs(dot(N, V)));
        float hemi = N.y * 0.5 + 0.5;
        float surfaceShade = lerp(0.60, 1.06, 0.65 * ndv + 0.35 * hemi);

        float3 srgbCol = float3(0.16, 0.19, 0.24);
        float alertWeight = 0.0;

        if (_HeatmapMode == 1)
        {
            McrEvaluateClearanceRamp(signedClearance, srgbCol, alertWeight);
        }
        else if (_HeatmapMode == 2)
        {
            McrEvaluateStrainRamp(maxEdgeStrain, srgbCol, alertWeight);
        }
        else if (_HeatmapMode == 3)
        {
            float3 colClear;
            float wClear;
            McrEvaluateClearanceRamp(signedClearance, colClear, wClear);

            float3 colStrain;
            float wStrain;
            McrEvaluateStrainRamp(maxEdgeStrain, colStrain, wStrain);

            if (signedClearance < 0.0)
            {
                // Penetration always takes top visual priority in Combined mode using vivid electric magenta-crimson.
                float maxPenM = max(_MaxPenetrationMeters, 0.0005);
                float penT = saturate(-signedClearance / maxPenM);
                srgbCol = lerp(float3(0.96, 0.10, 0.42), float3(1.00, 0.08, 0.80), penT);
                alertWeight = 1.0;
            }
            else
            {
                float blendToClear = saturate(wClear * (1.0 - 0.65 * wStrain));
                srgbCol = lerp(colStrain, colClear, blendToClear);
                alertWeight = max(wClear, wStrain);
            }
        }

        float effectiveShade = lerp(surfaceShade, lerp(0.86, 1.04, ndv), alertWeight * 0.72);
        float3 linearOrGamma = McrHeatmapSrgbToTarget(srgbCol) * effectiveShade;
        return float4(linearOrGamma, 1.0);
    }
    ENDHLSL

    SubShader
    {
        Tags
        {
            "Queue" = "Geometry"
            "RenderType" = "Opaque"
            "IgnoreProjector" = "True"
            "VRCFallback" = "Hidden"
        }

        Pass
        {
            Name "MCR_BODYSTUDIO_HEATMAP_SM50"
            Tags { "LightMode" = "ForwardBase" }
            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma target 5.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ _MCR_HEATMAP_BUFFER

            #if defined(_MCR_HEATMAP_BUFFER)
            StructuredBuffer<float2> _HeatmapBuffer;
            int _HeatmapBufferCount;
            float _UseHeatmapBuffer;
            #endif

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 heatmap : TEXCOORD7;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float2 heatmap : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            #if defined(_MCR_HEATMAP_BUFFER)
            v2f vert(appdata v, uint vid : SV_VertexID)
            #else
            v2f vert(appdata v)
            #endif
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float2 hm = v.heatmap;
                #if defined(_MCR_HEATMAP_BUFFER)
                if (_UseHeatmapBuffer > 0.5 && _HeatmapBufferCount > 0)
                {
                    uint safeIdx = min(vid, (uint)(_HeatmapBufferCount - 1));
                    hm = _HeatmapBuffer[safeIdx];
                }
                #endif

                o.pos = McrComputeHeatmapClipPos(v.vertex.xyz, hm.x);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.heatmap = hm;
                return o;
            }

            float4 frag(v2f i, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return McrShadeHeatmapFragment(i.worldPos, i.worldNormal, i.heatmap, isFrontFace);
            }
            ENDCG
        }
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Geometry"
            "RenderType" = "Opaque"
            "IgnoreProjector" = "True"
            "VRCFallback" = "Hidden"
        }

        Pass
        {
            Name "MCR_BODYSTUDIO_HEATMAP_FALLBACK"
            Tags { "LightMode" = "ForwardBase" }
            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma target 4.0
            #pragma vertex vertFallback
            #pragma fragment fragFallback
            #pragma multi_compile_instancing

            struct appdataFallback
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 heatmap : TEXCOORD7;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2fFallback
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float2 heatmap : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2fFallback vertFallback(appdataFallback v)
            {
                v2fFallback o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2fFallback, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float2 hm = v.heatmap;
                o.pos = McrComputeHeatmapClipPos(v.vertex.xyz, hm.x);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.heatmap = hm;
                return o;
            }

            float4 fragFallback(v2fFallback i, bool isFrontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                return McrShadeHeatmapFragment(i.worldPos, i.worldNormal, i.heatmap, isFrontFace);
            }
            ENDCG
        }
    }

    Fallback Off
}
