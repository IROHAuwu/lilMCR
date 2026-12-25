#ifndef MCR_HIDDEN_PARTS_INCLUDED
#define MCR_HIDDEN_PARTS_INCLUDED
// The parts of a mesh that lilToon's UDIM Discard and ID Mask hide (lil_common_vert.hlsl, lil_common_frag.hlsl), for the
// passes that have a vertex function of their own. Same conditions as lilToon. Include after lil_common.hlsl.
#if defined(LIL_FEATURE_UDIMDISCARD) && !defined(LIL_LITE)
    #define MCR_HIDE_UDIM
#endif
#if defined(LIL_FEATURE_IDMASK) && !defined(LIL_NOT_SUPPORT_VERTEXID) && !defined(LIL_LITE)
    #define MCR_HIDE_ID
#endif

// Members for the vertex input struct. It declares uv0 itself, and uv6 when Skin Press is on.
#if defined(MCR_HIDE_UDIM) || defined(MCR_HIDE_ID)
    #define MCR_HIDDEN_APPDATA_UV float2 uv1 : TEXCOORD1; float2 uv2 : TEXCOORD2; float2 uv3 : TEXCOORD3;
#else
    #define MCR_HIDDEN_APPDATA_UV
#endif
#if defined(MCR_HIDE_ID)
    #define MCR_HIDDEN_APPDATA_ID float2 uv4 : TEXCOORD4; float2 uv5 : TEXCOORD5; float2 uv7 : TEXCOORD7; uint vertexID : SV_VertexID;
#else
    #define MCR_HIDDEN_APPDATA_ID
#endif
#if defined(MCR_HIDE_ID) && !defined(_MCR_INDENT_ON)
    #define MCR_HIDDEN_APPDATA_UV6 float2 uv6 : TEXCOORD6;
#else
    #define MCR_HIDDEN_APPDATA_UV6
#endif
#define MCR_HIDDEN_APPDATA MCR_HIDDEN_APPDATA_UV MCR_HIDDEN_APPDATA_ID MCR_HIDDEN_APPDATA_UV6

#if defined(MCR_HIDE_UDIM)
struct mcrUdimInput
{
    float2 uv0;
    float2 uv1;
    float2 uv2;
    float2 uv3;
};

// Mode 0: whole triangles.
bool Macaron_UdimHidden(float2 uv0, float2 uv1, float2 uv2, float2 uv3)
{
    bool hidden = false;
    [branch]
    if(_UDIMDiscardMode == 0 && _UDIMDiscardCompile == 1)
    {
        mcrUdimInput u = {uv0, uv1, uv2, uv3};
        hidden = LIL_CHECK_UDIMDISCARD(u);
    }
    return hidden;
}

// Mode 1: per pixel. Only the UV set that the tiles are read from is interpolated.
float2 Macaron_UdimUV(float2 uv0, float2 uv1, float2 uv2, float2 uv3)
{
    return _UDIMDiscardUV == 1 ? uv1 : (_UDIMDiscardUV == 2 ? uv2 : (_UDIMDiscardUV == 3 ? uv3 : uv0));
}
void Macaron_ClipUdim(float2 udimUV)
{
    [branch]
    if(_UDIMDiscardMode == 1)
    {
        mcrUdimInput u = {udimUV, udimUV, udimUV, udimUV};
        if(LIL_CHECK_UDIMDISCARD(u)) discard;
    }
}
    #define MCR_UDIM_HIDDEN(i) Macaron_UdimHidden(i.uv0, i.uv1, i.uv2, i.uv3)
#else
    #define MCR_UDIM_HIDDEN(i) false
#endif

#if defined(MCR_HIDE_ID)
// u: the x of uv0-3 and uv4-7.
bool Macaron_IDHidden(float4 u0123, float4 u4567, uint vertexID)
{
    float flags[8] = {_IDMask1,_IDMask2,_IDMask3,_IDMask4,_IDMask5,_IDMask6,_IDMask7,_IDMask8};
    bool hidden = false;
    [branch]
    if(any(float4(_IDMask1, _IDMask2, _IDMask3, _IDMask4)) || any(float4(_IDMask5, _IDMask6, _IDMask7, _IDMask8)))
    {
        int indices[8] = {_IDMaskIndex1,_IDMaskIndex2,_IDMaskIndex3,_IDMaskIndex4,_IDMaskIndex5,_IDMaskIndex6,_IDMaskIndex7,_IDMaskIndex8};
        // Vertex inputs cannot be indexed with a variable (X4576).
        float4 u4 = _IDMaskFrom < 4 ? u0123 : u4567;
        float2 u2 = (_IDMaskFrom & 2) ? u4.zw : u4.xy;
        uint id = _IDMaskFrom < 8 ? (uint)((_IDMaskFrom & 1) ? u2.y : u2.x) : vertexID;
        hidden = IDMask(id, _IDMaskIsBitmap, indices, flags);
        // lilToon dissolves the part between the two states: it is gone only when both hide it.
        if(_IDMaskControlsDissolve)
        {
            float prior[8] = {_IDMaskPrior1,_IDMaskPrior2,_IDMaskPrior3,_IDMaskPrior4,_IDMaskPrior5,_IDMaskPrior6,_IDMaskPrior7,_IDMaskPrior8};
            hidden = hidden && IDMask(id, _IDMaskIsBitmap, indices, prior);
        }
    }
    return hidden;
}
    #define MCR_ID_HIDDEN(i) Macaron_IDHidden(float4(i.uv0.x, i.uv1.x, i.uv2.x, i.uv3.x), float4(i.uv4.x, i.uv5.x, i.uv6.x, i.uv7.x), i.vertexID)
#else
    #define MCR_ID_HIDDEN(i) false
#endif

// True for a vertex of a hidden part. Make its position NaN (0.0/0.0) as lilToon does: that removes every triangle that uses
// the vertex. A finite position would stretch the triangles that also have visible vertices.
#define MCR_VERTEX_HIDDEN(i) (MCR_UDIM_HIDDEN(i) || MCR_ID_HIDDEN(i))
#endif
