#ifndef MCR_TESSELLATION_INCLUDED
#define MCR_TESSELLATION_INCLUDED
// Macaron Contact Indent Hardware Tessellation (Plan A) + Native lilToon Rim/Phong Tessellation.
// When _MCR_INDENT_ON is NOT defined, degrades 100% identically to native lil_tessellation.hlsl
// without accessing uv6 or tangentOS.

struct lilTessellationFactors
{
    float edge[3] : SV_TessFactor;
    float inside : SV_InsideTessFactor;
};

#if defined(_MCR_INDENT_ON) && defined(MCR_INDENT_INCLUDED)
struct mcrTessControlPoint
{
    appdataCopy app;
    float4 mcrSmoothHand : TEXCOORD9;
};
#define MCR_TESS_CP mcrTessControlPoint
#define MCR_TESS_APP(cp) (cp).app
#define MCR_TRI_INTERP_CP(input, output, bary, field) output.field = MCR_TESS_APP(input[0]).field * bary.x + MCR_TESS_APP(input[1]).field * bary.y + MCR_TESS_APP(input[2]).field * bary.z
#else
#define MCR_TESS_CP appdataCopy
#define MCR_TESS_APP(cp) (cp)
#define MCR_TRI_INTERP_CP(input, output, bary, field) LIL_TRI_INTERPOLATION(input, output, bary, field)
#endif

MCR_TESS_CP vertTess(appdata input)
{
#if defined(_MCR_INDENT_ON) && defined(MCR_INDENT_INCLUDED)
    LIL_SETUP_INSTANCE_ID(input);
    mcrTessControlPoint o;
    LIL_INITIALIZE_STRUCT(mcrTessControlPoint, o);
    MCR_INDENT_UV6_NOW(input.uv6)
    o.app = appdataOriginalToCopy(input);
    if(MCR_IndentActive())
    {
        int h = 0;
        float3 s = MCR_IndentDecodeUV6(input.uv6, input.normalOS, input.tangentOS, h);
        o.mcrSmoothHand = float4(s, (float)h);
    }
    else
    {
        o.mcrSmoothHand = float4(input.normalOS, 0.0);
    }
    return o;
#else
    return input;
#endif
}

[domain("tri")]
#if defined(_MCR_INDENT_ON)
[partitioning("fractional_odd")]
#else
[partitioning("integer")]
#endif
[outputtopology("triangle_cw")]
[patchconstantfunc("hullConst")]
[outputcontrolpoints(3)]
MCR_TESS_CP hull(InputPatch<MCR_TESS_CP, 3> input, uint id : SV_OutputControlPointID)
{
    return input[id];
}

lilTessellationFactors hullConst(InputPatch<MCR_TESS_CP, 3> input)
{
    lilTessellationFactors output;
    LIL_INITIALIZE_STRUCT(lilTessellationFactors, output);
    LIL_SETUP_INSTANCE_ID(MCR_TESS_APP(input[0]));

    bool cullPatch = (_Invisible != 0);
    if(Macaron_IsWorldCapture()) cullPatch = true;
    #if defined(LIL_OUTLINE) && !defined(LIL_LITE) && !defined(LIL_PASS_SHADOWCASTER)
        #if defined(USING_STEREO_MATRICES)
            if(_OutlineDisableInVR) cullPatch = true;
        #else
            if(_OutlineDisableInVR && (abs(LIL_MATRIX_P._m02) > 0.000001)) cullPatch = true;
        #endif
    #endif
    #if defined(MCR_HAS_SKIP_BLACK_FORWARDADD)
        if(Macaron_SkipBlackForwardAdd()) cullPatch = true;
    #endif

    if(!cullPatch)
    {
        LIL_VERTEX_POSITION_INPUTS(MCR_TESS_APP(input[0]).positionOS, vertexInput_0);
        LIL_VERTEX_POSITION_INPUTS(MCR_TESS_APP(input[1]).positionOS, vertexInput_1);
        LIL_VERTEX_POSITION_INPUTS(MCR_TESS_APP(input[2]).positionOS, vertexInput_2);

        #if defined(_MCR_INDENT_ON) && defined(MCR_INDENT_INCLUDED)
            #if !defined(LIL_PASS_SHADOWCASTER)
                if(vertexInput_0.positionCS.w > 0.0 && vertexInput_1.positionCS.w > 0.0 && vertexInput_2.positionCS.w > 0.0)
                {
                    float lim0 = vertexInput_0.positionCS.w * 1.25;
                    float lim1 = vertexInput_1.positionCS.w * 1.25;
                    float lim2 = vertexInput_2.positionCS.w * 1.25;
                    bool outOfScreen =
                        (vertexInput_0.positionCS.x >  lim0 && vertexInput_1.positionCS.x >  lim1 && vertexInput_2.positionCS.x >  lim2) ||
                        (vertexInput_0.positionCS.x < -lim0 && vertexInput_1.positionCS.x < -lim1 && vertexInput_2.positionCS.x < -lim2) ||
                        (vertexInput_0.positionCS.y >  lim0 && vertexInput_1.positionCS.y >  lim1 && vertexInput_2.positionCS.y >  lim2) ||
                        (vertexInput_0.positionCS.y < -lim0 && vertexInput_1.positionCS.y < -lim1 && vertexInput_2.positionCS.y < -lim2);
                    if(outOfScreen)
                    {
                        output.edge[0] = 0.0;
                        output.edge[1] = 0.0;
                        output.edge[2] = 0.0;
                        output.inside  = 0.0;
                        return output;
                    }
                }
            #endif

            float3 indentEdge = MCR_IndentCalcPatchEdgeFactors(
                vertexInput_0.positionWS,
                vertexInput_1.positionWS,
                vertexInput_2.positionWS,
                MCR_TESS_APP(input[0]).uv6,
                MCR_TESS_APP(input[1]).uv6,
                MCR_TESS_APP(input[2]).uv6);

            float3 edgeFactors = indentEdge;
            if(_MCR_IndentTessMode <= 0.5)
            {
                LIL_VERTEX_NORMAL_INPUTS(MCR_TESS_APP(input[0]).normalOS, vertexNormalInput_0);
                LIL_VERTEX_NORMAL_INPUTS(MCR_TESS_APP(input[1]).normalOS, vertexNormalInput_1);
                LIL_VERTEX_NORMAL_INPUTS(MCR_TESS_APP(input[2]).normalOS, vertexNormalInput_2);

                float3 rimFactor;
                rimFactor.x = lilCalcEdgeTessFactor(vertexInput_1.positionWS, vertexInput_2.positionWS, _TessEdge);
                rimFactor.y = lilCalcEdgeTessFactor(vertexInput_2.positionWS, vertexInput_0.positionWS, _TessEdge);
                rimFactor.z = lilCalcEdgeTessFactor(vertexInput_0.positionWS, vertexInput_1.positionWS, _TessEdge);
                rimFactor = min(rimFactor, _TessFactorMax);

                float3 nv = float3(
                    abs(dot(vertexNormalInput_0.normalWS, normalize(lilViewDirection(lilToAbsolutePositionWS(vertexInput_0.positionWS))))),
                    abs(dot(vertexNormalInput_1.normalWS, normalize(lilViewDirection(lilToAbsolutePositionWS(vertexInput_1.positionWS))))),
                    abs(dot(vertexNormalInput_2.normalWS, normalize(lilViewDirection(lilToAbsolutePositionWS(vertexInput_2.positionWS))))));
                nv = saturate(1.0 - float3(nv.y + nv.z, nv.z + nv.x, nv.x + nv.y) * 0.5);
                rimFactor = max(rimFactor * nv * nv, 1.0);
                edgeFactors = max(rimFactor, indentEdge);
            }

            float4 tessFactor;
            tessFactor.xyz = edgeFactors;
            tessFactor.w = (edgeFactors.x <= 1.0 && edgeFactors.y <= 1.0 && edgeFactors.z <= 1.0)
                ? 1.0
                : (edgeFactors.x + edgeFactors.y + edgeFactors.z) / 3.0;

            output.edge[0] = tessFactor.x;
            output.edge[1] = tessFactor.y;
            output.edge[2] = tessFactor.z;
            output.inside  = tessFactor.w;
        #else
            LIL_VERTEX_NORMAL_INPUTS(MCR_TESS_APP(input[0]).normalOS, vertexNormalInput_0);
            LIL_VERTEX_NORMAL_INPUTS(MCR_TESS_APP(input[1]).normalOS, vertexNormalInput_1);
            LIL_VERTEX_NORMAL_INPUTS(MCR_TESS_APP(input[2]).normalOS, vertexNormalInput_2);

            float4 tessFactor;
            tessFactor.x = lilCalcEdgeTessFactor(vertexInput_1.positionWS, vertexInput_2.positionWS, _TessEdge);
            tessFactor.y = lilCalcEdgeTessFactor(vertexInput_2.positionWS, vertexInput_0.positionWS, _TessEdge);
            tessFactor.z = lilCalcEdgeTessFactor(vertexInput_0.positionWS, vertexInput_1.positionWS, _TessEdge);
            tessFactor.xyz = min(tessFactor.xyz, _TessFactorMax);

            // Rim
            float3 nv = float3(
                abs(dot(vertexNormalInput_0.normalWS, normalize(lilViewDirection(lilToAbsolutePositionWS(vertexInput_0.positionWS))))),
                abs(dot(vertexNormalInput_1.normalWS, normalize(lilViewDirection(lilToAbsolutePositionWS(vertexInput_1.positionWS))))),
                abs(dot(vertexNormalInput_2.normalWS, normalize(lilViewDirection(lilToAbsolutePositionWS(vertexInput_2.positionWS))))));
            nv = saturate(1.0 - float3(nv.y + nv.z, nv.z + nv.x, nv.x + nv.y) * 0.5);
            tessFactor.xyz = max(tessFactor.xyz * nv * nv, 1.0);
            tessFactor.w = (tessFactor.x + tessFactor.y + tessFactor.z) / 3.0;

            #if !defined(LIL_PASS_SHADOWCASTER)
                // Cull out of screen
                float4 pos[3] = {vertexInput_0.positionCS, vertexInput_1.positionCS, vertexInput_2.positionCS};
                pos[0].xy = pos[0].xy / abs(pos[0].w);
                pos[1].xy = pos[1].xy / abs(pos[1].w);
                pos[2].xy = pos[2].xy / abs(pos[2].w);
                tessFactor = (pos[0].x >  1.01 && pos[1].x >  1.01 && pos[2].x >  1.01) ||
                             (pos[0].x < -1.01 && pos[1].x < -1.01 && pos[2].x < -1.01) ||
                             (pos[0].y >  1.01 && pos[1].y >  1.01 && pos[2].y >  1.01) ||
                             (pos[0].y < -1.01 && pos[1].y < -1.01 && pos[2].y < -1.01) ? 0.0 : tessFactor;
            #endif

            output.edge[0] = tessFactor.x;
            output.edge[1] = tessFactor.y;
            output.edge[2] = tessFactor.z;
            output.inside  = tessFactor.w;
        #endif
    }

    return output;
}

[domain("tri")]
#if defined(LIL_ONEPASS_OUTLINE)
v2g domain(lilTessellationFactors hsConst, const OutputPatch<MCR_TESS_CP, 3> input, float3 bary : SV_DomainLocation)
#else
v2f domain(lilTessellationFactors hsConst, const OutputPatch<MCR_TESS_CP, 3> input, float3 bary : SV_DomainLocation)
#endif
{
    appdata output;
    LIL_INITIALIZE_STRUCT(appdata, output);
    LIL_TRANSFER_INSTANCE_ID(MCR_TESS_APP(input[0]), output);

    #if defined(LIL_APP_POSITION)
        MCR_TRI_INTERP_CP(input,output,bary,positionOS);
    #endif
    #if defined(LIL_APP_TEXCOORD0)
        MCR_TRI_INTERP_CP(input,output,bary,uv0);
    #endif
    #if defined(LIL_APP_TEXCOORD1)
        MCR_TRI_INTERP_CP(input,output,bary,uv1);
    #endif
    #if defined(LIL_APP_TEXCOORD2)
        MCR_TRI_INTERP_CP(input,output,bary,uv2);
    #endif
    #if defined(LIL_APP_TEXCOORD3)
        MCR_TRI_INTERP_CP(input,output,bary,uv3);
    #endif
    #if defined(LIL_APP_TEXCOORD4)
        MCR_TRI_INTERP_CP(input,output,bary,uv4);
    #endif
    #if defined(LIL_APP_TEXCOORD5)
        MCR_TRI_INTERP_CP(input,output,bary,uv5);
    #endif
    #if defined(LIL_APP_TEXCOORD6)
        MCR_TRI_INTERP_CP(input,output,bary,uv6);
    #if defined(_MCR_INDENT_ON)
        MCR_INDENT_UV6_TRI(output.uv6.y, MCR_TESS_APP(input[0]).uv6, MCR_TESS_APP(input[1]).uv6, MCR_TESS_APP(input[2]).uv6, bary)
    #endif
    #endif
    #if defined(LIL_APP_TEXCOORD7)
        MCR_TRI_INTERP_CP(input,output,bary,uv7);
    #endif
    #if defined(LIL_APP_COLOR)
        MCR_TRI_INTERP_CP(input,output,bary,color);
    #endif
    #if defined(LIL_APP_NORMAL)
        MCR_TRI_INTERP_CP(input,output,bary,normalOS);
    #endif
    #if defined(LIL_APP_TANGENT)
        MCR_TRI_INTERP_CP(input,output,bary,tangentOS);
    #endif
    #if defined(LIL_APP_VERTEXID)
        output.vertexID = MCR_TESS_APP(input[0]).vertexID;
    #endif
    #if defined(LIL_APP_PREVPOS)
        MCR_TRI_INTERP_CP(input,output,bary,previousPositionOS);
    #endif
    #if defined(LIL_APP_PREVEL)
        MCR_TRI_INTERP_CP(input,output,bary,precomputedVelocity);
    #endif

    #if defined(_MCR_INDENT_ON) && defined(MCR_INDENT_INCLUDED)
        output.normalOS = normalize(output.normalOS);
        #if defined(LIL_APP_TANGENT)
            if(dot(output.tangentOS.xyz, output.tangentOS.xyz) <= 1e-12) output.tangentOS.xyz = float3(1.0, 0.0, 0.0);
            output.tangentOS.w = (output.tangentOS.w >= 0.0) ? 1.0 : -1.0;
        #endif
        if(_MCR_IndentTessMode <= 0.5)
        {
            float3 pt[3];
            for(int i = 0; i < 3; i++)
                pt[i] = MCR_TESS_APP(input[i]).normalOS * (dot(MCR_TESS_APP(input[i]).positionOS.xyz, MCR_TESS_APP(input[i]).normalOS) - dot(output.positionOS.xyz, MCR_TESS_APP(input[i]).normalOS) - _TessShrink * 0.01);
            output.positionOS.xyz += (pt[0] * bary.x + pt[1] * bary.y + pt[2] * bary.z) * _TessStrength;
        }
        mcrTessHasPredecoded = false;
        if(MCR_IndentActive())
        {
            float3 s0 = input[0].mcrSmoothHand.xyz;
            float3 s1 = input[1].mcrSmoothHand.xyz;
            float3 s2 = input[2].mcrSmoothHand.xyz;
            float3 sInterp = bary.x * s0 + bary.y * s1 + bary.z * s2;
            float sLen2 = dot(sInterp, sInterp);
            mcrTessSmoothOS = sLen2 > 1e-12 ? sInterp * rsqrt(sLen2) : s0;
            mcrTessHand = bary.x * input[0].mcrSmoothHand.w + bary.y * input[1].mcrSmoothHand.w + bary.z * input[2].mcrSmoothHand.w;
            mcrTessHasPredecoded = true;
        }
        #if defined(LIL_ONEPASS_OUTLINE)
            v2g domOut = vert(output);
        #else
            v2f domOut = vert(output);
        #endif
        mcrTessHasPredecoded = false;
        return domOut;
    #else
        output.normalOS = normalize(output.normalOS);
        float3 pt[3];
        for(int i = 0; i < 3; i++)
            pt[i] = MCR_TESS_APP(input[i]).normalOS * (dot(MCR_TESS_APP(input[i]).positionOS.xyz, MCR_TESS_APP(input[i]).normalOS) - dot(output.positionOS.xyz, MCR_TESS_APP(input[i]).normalOS) - _TessShrink*0.01);
        output.positionOS.xyz += (pt[0] * bary.x + pt[1] * bary.y + pt[2] * bary.z) * _TessStrength;
        return vert(output);
    #endif
}

#endif
