#ifndef MCR_INDENT_INCLUDED
#define MCR_INDENT_INCLUDED
// Macaron Contact Indent: penetration-based C2 skin/cloth deformation, thin-mesh backface protection,
// and per-pixel pressure blush, crease, and proximity shading driven by VRChat Contacts.
// Self-contained ABI (no package .cginc include) so non-VRChat projects compile cleanly.

#include "mcr_local_only.hlsl"

#ifndef MCR_EPS
    #define MCR_EPS 0.000001
#endif
#ifndef MCR_TINY
    #define MCR_TINY 0.0001
#endif

#define MCR_INDENT_MAX_TARGETS      8
#define MCR_INDENT_SELF_INDEX       8
#define MCR_INDENT_TAG_FINGER       0u
#define MCR_INDENT_TAG_HAND         1u
#define MCR_INDENT_TAG_FINGER_LIT   2u
#define MCR_INDENT_TAG_CUSTOM       3u
#define MCR_INDENT_TAG_HAND_L       4u
#define MCR_INDENT_TAG_HAND_R       5u
#define MCR_INDENT_TAG_FINGER_L     6u
#define MCR_INDENT_TAG_FINGER_R     7u

int MCR_IndentTargetCount()
{
    return clamp(asint(_VRChatContact_Data_MCR_Indent[MCR_INDENT_SELF_INDEX].y), 0, MCR_INDENT_MAX_TARGETS);
}

bool MCR_IndentActive()
{
    return _MCR_IndentEnable > 0.5
        && _MCR_IndentAdjActive > 0.5
        && _MCR_Active > 0.5
        && _MCR_AdjActive > 0.5
        && Macaron_LocalVisible()
        && _MCR_IndentAmount > 0.0;
}

float3 MCR_IndentOctDecodeTS(float2 e)
{
    float3 n = float3(e.x, e.y, 1.0 - abs(e.x) - abs(e.y));
    float t = saturate(-n.z);
    n.x += (n.x >= 0.0) ? -t : t;
    n.y += (n.y >= 0.0) ? -t : t;
    float len2 = dot(n, n);
    return len2 > 1e-12 ? n * rsqrt(len2) : float3(0.0, 0.0, 1.0);
}

// Meshes with the breast profile carry one more value in UV6.y: how far below the outermost layer of clothes the vertex lies,
// in steps of 0.25 mm that are 4 apart. The remainder is the normal. See MacaronIndentLayers.
// UV6.x says how much of the breast bone's movement the vertex takes along, in steps of 1/64 that are 4 apart, negative on
// the left. The first step is left out, it means a hand. See MacaronIndentShares.
#if defined(_MCR_INDENT_ON) && defined(_MCR_INDENT_BREAST_ON)
#define MCR_INDENT_UV6_NORMAL(oy) oy -= 4.0 * floor(0.25 * oy + 0.5);
// 512 and more: that depends on what is worn in game, see MCR_IndentUV6Now. After it only what follows is left.
// 256 more: all the clothes above it are put away, so the skin is bare. The corners of a tessellated triangle may differ. The
// domain takes it off for each of them and keeps how much of the point is clothed. An arm is no part of the chest, however
// close to it. It is marked like a hand, which also has to be asked per corner: between two shares UV6.x passes that mark.
#define MCR_INDENT_UV6_BARE(y) ((y) > 192.0)
#define MCR_INDENT_UV6_LAYER(y) (MCR_INDENT_UV6_BARE(y) ? (y) - 256.0 : (y))
#define MCR_INDENT_UV6_CLOTHED(y) (MCR_INDENT_UV6_BARE(y) ? 0.0 : saturate(0.25 * ((y) - 1.0)))
static float mcrClothed = -1.0;
#define MCR_INDENT_UV6_CHEST(uv6) (abs(abs((uv6).x) - 4.0) > 2.0 ? MCR_INDENT_UV6_CLOTHED((uv6).y) : 0.0)
#define MCR_INDENT_UV6_TRI(layer, uv6A, uv6B, uv6C, bary) \
    { \
        float mcrBare = dot(bary, float3(MCR_INDENT_UV6_BARE((uv6A).y), MCR_INDENT_UV6_BARE((uv6B).y), MCR_INDENT_UV6_BARE((uv6C).y))); \
        layer -= 256.0 * mcrBare; \
        mcrClothed = dot(bary, float3(MCR_INDENT_UV6_CHEST(uv6A), MCR_INDENT_UV6_CHEST(uv6B), MCR_INDENT_UV6_CHEST(uv6C))); \
    }
#define MCR_INDENT_UV6_SHARE(ox, hand) if(abs(uv6.x) > 6.0) { hand = 0; ox = uv6.x - 4.0 * floor(0.25 * uv6.x + 0.5); }
#define MCR_INDENT_UV6_NO_HAND(x) if(abs(x) > 6.0) return 0;
// First of all, once per vertex of the mesh.
#define MCR_INDENT_UV6_NOW(uv6) MCR_IndentUV6Now(uv6);
// The direction in UV6 matters on every mesh here, so one without tangents gets the frame the build used for it.
#define MCR_INDENT_UV6_FRAME(t) if(dot(t.xyz, t.xyz) <= 1e-12) t = float4(1.0, 0.0, 0.0, 1.0);

// Is anything of this group worn? A column of the texture lists the clothes over it, below the shape of the breasts. A piece
// is there when everything it needs is on: eight switches in each of r, g and b. The first column says which were on when the
// avatar was built, and animations keep in _MCR_IndentSwitched which are the other way round now. MacaronIndentSwitches writes both.
// There it is the animated value of the object less what it was: up to 1 for one that was off, down to -1 for one that was on. An
// object is on as soon as its value is more than 0.001 away from zero, so while two animations blend it is there until the end.
#define MCR_INDENT_SWITCHED(v) dot(step(0.5, abs(v + 0.499)), bits)
bool MCR_IndentWorn(int group)
{
    const float4 bits = float4(1.0, 2.0, 4.0, 8.0);
    uint3 on = uint3(
        MCR_INDENT_SWITCHED(_MCR_IndentSwitched0) + 16.0 * MCR_INDENT_SWITCHED(_MCR_IndentSwitched1),
        MCR_INDENT_SWITCHED(_MCR_IndentSwitched2) + 16.0 * MCR_INDENT_SWITCHED(_MCR_IndentSwitched3),
        MCR_INDENT_SWITCHED(_MCR_IndentSwitched4) + 16.0 * MCR_INDENT_SWITCHED(_MCR_IndentSwitched5));
    on ^= uint3(_MCR_IndentBreastShape.Load(int3(0, 64, 0)).rgb + 0.5);
    bool worn = false;
    [loop]
    for(int i = 0; i < 64; i++)
    {
        float4 need = _MCR_IndentBreastShape.Load(int3(group, 64 + i, 0));
        if(need.a < 0.5) break;
        if(all((uint3(need.rgb + 0.5) & ~on) == 0u)) { worn = true; break; }
    }
    return worn;
}

// Under clothes that are off there is no layer to keep clear and nothing to step back from: only the direction is left.
void MCR_IndentUV6Now(inout float2 uv6)
{
    [branch]
    if(uv6.y > 448.0 && _MCR_IndentUV6Ready > 0.5 && MCR_IndentActive())      // switched off, nothing reads UV6
    {
        float group = floor(uv6.y / 256.0 + 0.25);
        uv6.y -= 256.0 * group;
        if(!MCR_IndentWorn((int)group)) uv6.y -= 4.0 * floor(0.25 * uv6.y + 0.5);
    }
}
#else
#define MCR_INDENT_UV6_NOW(uv6)
#define MCR_INDENT_UV6_NORMAL(oy)
#define MCR_INDENT_UV6_TRI(layer, uv6A, uv6B, uv6C, bary)
#define MCR_INDENT_UV6_SHARE(ox, hand)
#define MCR_INDENT_UV6_NO_HAND(x)
#define MCR_INDENT_UV6_FRAME(t)
#endif

float3 MCR_IndentDecodeUV6(float2 uv6, float3 normalOS, float4 tangentOS, out int vertexHand)
{
    vertexHand = 0;
    float nLen2 = dot(normalOS, normalOS);
    float3 nOS = nLen2 > 1e-12 ? normalOS * rsqrt(nLen2) : float3(0.0, 1.0, 0.0);
    if(_MCR_IndentUV6Ready < 0.5) return nOS;

    float ox = uv6.x;
    float oy = uv6.y;
    if(uv6.x > 2.0)       { vertexHand =  1; ox -= 4.0; }
    else if(uv6.x < -2.0) { vertexHand = -1; ox += 4.0; }
    MCR_INDENT_UV6_SHARE(ox, vertexHand)
    MCR_INDENT_UV6_NORMAL(oy)
    // Guard triangles straddling the wrist boundary under tessellation barycentric interpolation.
    if(abs(ox) > 1.02 || abs(oy) > 1.02) { ox = 0.0; oy = 0.0; }
    ox = clamp(ox, -1.0, 1.0);
    oy = clamp(oy, -1.0, 1.0);

    MCR_INDENT_UV6_FRAME(tangentOS)
    float3 tRaw = tangentOS.xyz - nOS * dot(nOS, tangentOS.xyz);
    float tLen2 = dot(tRaw, tRaw);
    if(tLen2 <= 1e-12) return nOS;

    float3 tOS = tRaw * rsqrt(tLen2);
    float3 bOS = cross(nOS, tOS) * (tangentOS.w >= 0.0 ? 1.0 : -1.0);
    float3 nTS = MCR_IndentOctDecodeTS(float2(ox, oy));
    float3 smoothOS = tOS * nTS.x + bOS * nTS.y + nOS * nTS.z;
    float sLen2 = dot(smoothOS, smoothOS);
    return sLen2 > 1e-12 ? smoothOS * rsqrt(sLen2) : nOS;
}

#if defined(_MCR_MASKS_ON) || !defined(LIL_PASS_FORWARD) || defined(LIL_PASS_FORWARDADD) || defined(LIL_OUTLINE) || defined(LIL_FUR) || defined(LIL_FAKESHADOW) || defined(LILMCR_PCSS_PASS) || defined(MCR_WORLD_CAPTURE_PASS)
    #define MCR_INDENT_MASKS
#endif

float MCR_IndentSampleMask(float2 uvMain)
{
    float mask = 1.0;
#if defined(MCR_INDENT_MASKS)
    if(_MCR_IndentMaskAmount > 0.0)
    {
        float m = 1.0;
        if(_MCR_IndentMaskSource > 0.5)
        {
            float2 gUV = uvMain * _MCR_GlobalMask_ST.xy + _MCR_GlobalMask_ST.zw;
            m = LIL_SAMPLE_2D_LOD(_MCR_GlobalMask, lil_sampler_linear_repeat, gUV, 0).g;
        }
        else
        {
            m = LIL_SAMPLE_2D_LOD(_MCR_IndentMask, lil_sampler_linear_repeat, uvMain, 0).r;
        }
        mask = lerp(1.0, saturate(m), saturate(_MCR_IndentMaskAmount));
    }
#endif
    return mask;
}

// Softness painted on the dedicated mask, whatever the source and the amount of the depth mask are: white in G keeps the
// softness, black takes the hardest one, gray lies between. It never gets wider than without the mask, so everything that
// leaves places out by the widest softness stays right.
float MCR_IndentSoftnessAt(float2 uvMain, float softness)
{
#if defined(MCR_INDENT_MASKS)
    [branch]
    if(_MCR_IndentSoftMask > 0.5)
    {
        float m = LIL_SAMPLE_2D_LOD(_MCR_IndentMask, lil_sampler_linear_repeat, uvMain, 0).g;
        softness = lerp(min(_MCR_IndentSoftMin, softness), softness, saturate(m));
    }
#endif
    return softness;
}

// Soft Physics adds the avatar's own arms behind the hands and fingers. They come through the receiver that also tells the
// breasts' places, so they never take one of the eight slots a finger needs. Everywhere else these are the plain arrays.
#if defined(_MCR_INDENT_ON) && defined(_MCR_INDENT_BREAST_ON)
#define MCR_BREAST_SELF_INDEX 8
#define MCR_INDENT_TAG_ARM 8u
#define MCR_INDENT_MAX_LOOP 16
static int mcrIndentHands = 0;
static float mcrIndentArmWeight = 0.0;      // arms press the breasts only, not themselves, whatever the hands may do elsewhere

// What the receiver holds, read once per vertex, patch or pixel. left / right: xyz = center (world), w = radius, 0 when missing.
static float4 mcrBreastLeft = float4(0.0, 0.0, 0.0, 0.0);
static float4 mcrBreastRight = float4(0.0, 0.0, 0.0, 0.0);
static float mcrIndentLookW = 1.0;          // share of the breast's own look: colors, shadow, normals
static uint mcrIndentArms = 0u;             // one bit for every entry that is an arm

// Both breasts pushed against each other. Everything is measured along the chest's own left-right axis, the one the colliders
// in the middle use: along the line between the breasts, one that hangs lower would push the other one up.
#define MCR_PRESS_ROUND 1.6                 // the edge of the contact is this round, as a share of how far the skin is pressed ...
#define MCR_PRESS_ROUNDEST 0.22             // ... and never more than this share of the radius
#define MCR_PRESS_THROUGH 0.3               // skin past the contact keeps this share of the way it is past it
#define MCR_PRESS_START 0.03                // it sets in this much of the radius before the skins meet
static bool mcrPairRead = false;
static bool mcrMeetOn = false;
static float3 mcrMeetAxis = float3(1.0, 0.0, 0.0);
static float3 mcrMeetOrigin = float3(0.0, 0.0, 0.0);    // in the middle, at the height and depth of the left mark at rest ...
static float mcrMeetScale = 1.0;                        // ... metres here for one metre there
static float3 mcrMeetUp = float3(0.0, 1.0, 0.0);
static float3 mcrMeetFront = float3(0.0, 0.0, 1.0);
static float2 mcrMeetPart = float2(0.5, 0.5);           // left, right: share of the way that side takes
static float3x4 mcrMeetLeft = (float3x4)0;              // how far the breast's bone carries a place of the chest at rest,
static float3x4 mcrMeetRight = (float3x4)0;             // across, up, forward, all in metres at rest
static float mcrMeetFade = 0.0;
static float2 mcrMeetYield = float2(0.0, 0.0);      // left, right: metres the whole breast gives way
static float2 mcrMeetPress = float2(0.0, 0.0);      // left, right: metres its skin is pressed flat after that

// What the bone of one side does to a place, given as x = across, y = up, z = forward from the middle. mark: its place and size.
// yields: how far the whole breast gives way to its own side.
float3x4 MCR_BreastWay(float4x4 mark, float3 rest, float3x3 chest, float yields)
{
    float3x3 turned = float3x3(normalize(mark._m00_m10_m20), normalize(mark._m01_m11_m21), normalize(mark._m02_m12_m22));
    float3x3 turn = mul(chest, transpose(turned));
    float3 now = mul(chest, mark._m03_m13_m23 - mcrMeetOrigin) / mcrMeetScale;
    float3 move = now - mul(turn, rest);
    move.x += yields;
    return float3x4(turn._m00 - 1.0, turn._m01, turn._m02, move.x,
                    turn._m10, turn._m11 - 1.0, turn._m12, move.y,
                    turn._m20, turn._m21, turn._m22 - 1.0, move.z);
}

// How far each breast has been carried away from its place at rest. Clothes take other weights along than the skin, so the
// further it goes, the further the skin may come out of them. See MCR_IndentStepBack.
static float3 mcrRestLeft = float3(0.0, 0.0, 0.0);
static float3 mcrRestRight = float3(0.0, 0.0, 0.0);
static float2 mcrStep = float2(0.0, 0.0);               // left, right: metres
static float2 mcrRestX = float2(0.0, 0.0);              // left, right: from the middle to the marks at rest
static float mcrDented = 0.0;                           // how far a hand or an arm has pushed this vertex, metres
#define MCR_STEP_SHARE 0.4          // of the way
#define MCR_STEP_MOST 0.5           // of the breast's radius
#define MCR_STEP_SLACK 0.02         // of the radius: breathing and rounding do nothing

float MCR_BreastStep(float4 breast, float3 rest)
{
    float3 way = breast.xyz - rest;
    return breast.w > 1e-5 ? clamp(MCR_STEP_SHARE * (sqrt(max(dot(way, way), 0.0)) - MCR_STEP_SLACK * breast.w), 0.0, MCR_STEP_MOST * breast.w) : 0.0;
}

void MCR_BreastMoves()
{
    mcrStep = float2(0.0, 0.0);
    if(_MCR_IndentBreastFrame.w <= 0.0) return;
    float4x4 self = _VRChatContact_Transforms_MCR_SoftPair[MCR_BREAST_SELF_INDEX];
    float3 across = self._m00_m10_m20, up = self._m01_m11_m21, front = self._m02_m12_m22;
    float3 len2 = float3(dot(across, across), dot(up, up), dot(front, front));
    if(min(len2.x, min(len2.y, len2.z)) <= 1e-12) return;
    float3 selfCol0 = _VRChatContact_Transforms_MCR_Indent[MCR_INDENT_SELF_INDEX]._m00_m10_m20;
    float scale = max(sqrt(max(dot(selfCol0, selfCol0), MCR_EPS)), 0.05);
    float3 origin = self._m03_m13_m23;
    float3 axis = across * rsqrt(len2.x);
    mcrRestLeft = origin - axis * mcrRestX.x;
    mcrRestRight = origin + axis * mcrRestX.y
        + (up * (rsqrt(len2.y) * _MCR_IndentBreastFrame.y) + front * (rsqrt(len2.z) * _MCR_IndentBreastFrame.z)) * scale;
    mcrStep = _MCR_IndentBreastFrame.w * float2(MCR_BreastStep(mcrBreastLeft, mcrRestLeft), MCR_BreastStep(mcrBreastRight, mcrRestRight));
}

// shape: distance from the middle to the skin's plane at rest, and how far it can come closer before the skins meet.
void MCR_BreastMeeting(float2 leftShape, float2 rightShape, float4x4 leftMark, float4x4 rightMark)
{
    mcrMeetOn = false;
    if(_MCR_IndentBreastPress <= 0.0 || mcrBreastLeft.w <= 0.0 || mcrBreastRight.w <= 0.0) return;
    float4x4 self = _VRChatContact_Transforms_MCR_SoftPair[MCR_BREAST_SELF_INDEX];
    float3 across = self._m00_m10_m20;
    float3 origin = self._m03_m13_m23;
    float len2 = dot(across, across);
    if(len2 <= 1e-12) return;
    float3 axis = across * rsqrt(len2);
    // How far the skin of each side is past the place where both would meet.
    float left = dot(mcrBreastLeft.xyz - origin, axis) + leftShape.x - leftShape.y;
    float right = rightShape.x - rightShape.y - dot(mcrBreastRight.xyz - origin, axis);
    float both = mcrBreastLeft.w + mcrBreastRight.w;
    float start = MCR_PRESS_START * both;
    float over = left + right + start;
    if(over <= 0.0) return;

    // Equally soft tissue is squashed by the same share of its size, so the larger side takes more of it, at any strength.
    float2 part = float2(mcrBreastLeft.w, mcrBreastRight.w) / both;
    float2 way = over * part;
    // The more it is squashed, the harder it gets: at first the skin alone goes flat, then more and more of the whole gives way.
    float3 selfCol0 = _VRChatContact_Transforms_MCR_Indent[MCR_INDENT_SELF_INDEX]._m00_m10_m20;
    float scale = max(sqrt(max(dot(selfCol0, selfCol0), MCR_EPS)), 0.05);
    float2 most = max(2.0 * part * _MCR_IndentBreastPress * scale, MCR_TINY);
    float2 soft = min(way, most);
    mcrMeetYield = _MCR_IndentBreastLook.w * (soft * soft / (2.0 * most) + (way - soft));
    mcrMeetPress = way - mcrMeetYield;
    mcrMeetPart = part;
    mcrMeetOrigin = origin;
    mcrMeetScale = scale;
    mcrMeetAxis = axis;
    mcrMeetUp = normalize(self._m01_m11_m21);
    mcrMeetFront = normalize(self._m02_m12_m22);
    float3x3 chest = float3x3(axis, mcrMeetUp, mcrMeetFront);
    mcrMeetFade = smoothstep(0.0, 0.5 * start, over);
    float2 yields = mcrMeetYield * (mcrMeetFade / scale);
    mcrMeetLeft = MCR_BreastWay(leftMark, float3(-leftShape.x / scale, 0.0, 0.0), chest, -yields.x);
    mcrMeetRight = MCR_BreastWay(rightMark, float3(rightShape.x / scale, _MCR_IndentBreastFrame.yz), chest, yields.y);
    mcrMeetOn = true;
}

float MCR_BreastFalloff(float3 posWS, float4 s)
{
    float3 d = posWS - s.xyz;
    return s.w > 1e-5 ? 1.0 - smoothstep(0.75, 1.3, sqrt(max(dot(d, d), 0.0)) / s.w) : 0.0;
}

// 1 on the breasts, smoothly 0 outside.
float MCR_BreastWeight(float3 posWS, float4 left, float4 right)
{
    return max(MCR_BreastFalloff(posWS, left), MCR_BreastFalloff(posWS, right));
}

static float mcrBreastShare = 0.0;

// Skin further than this from an arm gets neither a dent nor its shadow.
bool MCR_IndentArmNear(float4x4 m, float3 posWS, float margin, float shadowRange)
{
    float3 d = posWS - m._m03_m13_m23;
    float3 along = m._m01_m11_m21;          // as long as half of the arm
    float3 c0 = m._m00_m10_m20;
    float3 c2 = m._m02_m12_m22;
    float3 off = d - along * clamp(dot(d, along) / max(dot(along, along), 1e-10), -1.0, 1.0);
    float reach = (sqrt(max(dot(c0, c0), dot(c2, c2))) + 1.15 * margin) * shadowRange;
    return dot(off, off) < reach * reach;
}

// Returns how many places to look at. Without an arm nearby this is the number of hands and fingers, so the early exits stay
// as they are. The arms hang beside the breasts most of the time, so pixels leave out the ones that do not reach them.
int MCR_IndentReadSources(float3 posWS, bool onlyNear)
{
    mcrIndentHands = MCR_IndentTargetCount();
    mcrIndentArms = 0u;
    float2 leftShape = float2(0.0, 0.0);
    float2 rightShape = float2(0.0, 0.0);
    int pairs = clamp(asint(_VRChatContact_Data_MCR_SoftPair[MCR_BREAST_SELF_INDEX].y), 0, 8);
    float margin = 0.0;
    float shadowRange = max(max(_MCR_IndentShadowSoftness, _MCR_IndentBreastLook.x), 1.0);
    if(onlyNear)
    {
        float3 selfCol0 = _VRChatContact_Transforms_MCR_Indent[MCR_INDENT_SELF_INDEX]._m00_m10_m20;
        margin = max(max(_MCR_IndentSoftness, _MCR_IndentBreastSoftness), 0.001) * max(sqrt(max(dot(selfCol0, selfCol0), MCR_EPS)), 0.05);
    }
    float4x4 leftMark = (float4x4)0;
    float4x4 rightMark = (float4x4)0;
    int last = 0;
    [loop]
    for(int i = 0; i < pairs; i++)
    {
        uint tags = asuint(_VRChatContact_Data_MCR_SoftPair[i].y);
        float4x4 m = _VRChatContact_Transforms_MCR_SoftPair[i];
        if((tags & 3u) != 0u)
        {
            float3 c0 = m._m00_m10_m20;
            float3 c1 = m._m01_m11_m21;
            float3 c2 = m._m02_m12_m22;
            float4 breast = float4(m._m03_m13_m23, sqrt(max(dot(c0, c0), 0.0)));
            float2 shape = sqrt(max(float2(dot(c1, c1), dot(c2, c2)), 0.0));
            if((tags & 1u) != 0u) { mcrBreastLeft = breast; leftShape = shape; leftMark = m; }
            else { mcrBreastRight = breast; rightShape = shape; rightMark = m; }
        }
        else if((tags & 4u) != 0u)
        {
            mcrIndentArms |= 1u << (uint)i;
            last = i + 1;
        }
    }
    mcrRestX = float2(leftShape.x, rightShape.x);
    // Most pixels lie nowhere near a breast: there no arm and no contact between the breasts counts.
    [branch]
    if(onlyNear)
    {
        bool away = MCR_BreastWeight(posWS, mcrBreastLeft, mcrBreastRight) <= 0.0;
        [branch]
        if(away && _MCR_IndentBreastMode < 1.5 && abs(mcrBreastShare) < 0.004) return 0;
        uint all = away ? 0u : mcrIndentArms;
        mcrIndentArms = 0u;
        int end = last;
        last = 0;
        [loop]
        for(int k = 0; k < end; k++)
        {
            if(((all >> (uint)k) & 1u) != 0u && MCR_IndentArmNear(_VRChatContact_Transforms_MCR_SoftPair[k], posWS, margin, shadowRange))
            {
                mcrIndentArms |= 1u << (uint)k;
                last = k + 1;
            }
        }
    }
    MCR_BreastMeeting(leftShape, rightShape, leftMark, rightMark);
    mcrPairRead = true;
    return mcrIndentHands + last;
}

bool MCR_IndentPairIsArm(int i)
{
    return ((mcrIndentArms >> (uint)i) & 1u) != 0u;
}

// The tags of an arm are its own bit; 0 for the two marks of the breasts, which are no contact.
uint MCR_IndentSourceTags(int i)
{
    uint tags = 0u;
    if(i < mcrIndentHands) tags = asuint(_VRChatContact_Data_MCR_Indent[i].y);
    else if(MCR_IndentPairIsArm(i - mcrIndentHands)) tags = 1u << MCR_INDENT_TAG_ARM;
    return tags;
}

float4x4 MCR_IndentSourceMatrix(int i)
{
    float4x4 m;
    if(i < mcrIndentHands) m = _VRChatContact_Transforms_MCR_Indent[i];
    else m = _VRChatContact_Transforms_MCR_SoftPair[i - mcrIndentHands];
    return m;
}

// Soft Physics pushes the breast away before the depth is used up. Until then the skin has to keep up with the hand or arm.
#define MCR_INDENT_KNEE(ratio) sqrt(rsqrt(1.0 + (ratio) * (ratio) * (ratio) * (ratio)))
// The round profile is narrower than the hand or arm that made it, which would show through beside the middle. Skin that is
// still inside goes on until it lies on the surface. The gradient changes over gradually, so no line shows where the two meet.
void MCR_IndentFit(float radius, float h, float dAxis, float rho, float penSoft, float maxD, float frontGate, float reach3D,
    inout float u_i, inout float gLatScalar)
{
    if(dAxis >= radius) return;
    float across = sqrt(max(radius * radius - rho * rho, MCR_EPS));
    float way = min(across - h, 3.0 * (radius - dAxis));    // 0 on the surface from every direction
    if(way <= 0.0) return;
    float ratio = way / maxD;
    float knee = MCR_INDENT_KNEE(ratio);
    float fit = saturate(ratio * knee * frontGate);
    float full = max(penSoft / maxD, MCR_TINY);
    float knee2 = knee * knee;
    float slope = -(knee2 * knee2 * knee) / (across * maxD * full * max(reach3D, MCR_TINY));
    gLatScalar = lerp(gLatScalar, slope, saturate((fit - u_i) / (0.2 * full)));
    u_i = max(u_i, fit);
}
#define MCR_INDENT_FIT MCR_IndentFit(radius, h, dAxis, rho, penSoft, maxD, frontGate, reach3D, u_i, gLatScalar);
#define MCR_INDENT_COUNT      MCR_IndentReadSources(float3(0.0, 0.0, 0.0), false)
#define MCR_INDENT_COUNT_FS(p) MCR_IndentReadSources(p, true)
#define MCR_INDENT_TAGS(i)    MCR_IndentSourceTags(i)
#define MCR_INDENT_MATRIX(i)  MCR_IndentSourceMatrix(i)
// An arm belongs to the avatar and is no hand: it never counts as "own hand to skip".
#define MCR_INDENT_PLAYER(i)  ((i) < mcrIndentHands ? asint(_VRChatContact_Data_MCR_Indent[i].x) : -2)
#define MCR_INDENT_NO_SOURCE(i, tags) if((i) >= mcrIndentHands && (tags) == 0u) continue;
#define MCR_INDENT_IS_ARM(tags) (((tags) >> MCR_INDENT_TAG_ARM) & 1u)
// An arm is a tapered bar: the scale of its transform is the radius at the shoulder end, half the length, the radius at the hand end.
#define MCR_INDENT_ARM_SHAPE(tags, axisScale, radius, halfSeg) \
    if(MCR_INDENT_IS_ARM(tags) != 0u) { radius = max(axisScale.x, axisScale.z); halfSeg = axisScale.y; return; }
#define MCR_INDENT_ARM_AWAY(tags) if(MCR_INDENT_IS_ARM(tags) != 0u && mcrIndentArmWeight <= 0.0) return false;
#define MCR_INDENT_ARM_GATE(tags, gate) if(MCR_INDENT_IS_ARM(tags) != 0u) gate *= mcrIndentArmWeight;
#define MCR_INDENT_ARM_TAPER(tags, axisScale, along, radius) \
    if(MCR_INDENT_IS_ARM(tags) != 0u) radius = lerp(axisScale.x, axisScale.z, saturate(0.5 + 0.5 * (along) / max(axisScale.y, MCR_TINY)));
#else
#define MCR_INDENT_MAX_LOOP MCR_INDENT_MAX_TARGETS
#define MCR_INDENT_KNEE(ratio) rsqrt(1.0 + ratio * ratio)
#define MCR_INDENT_FIT
#define MCR_INDENT_COUNT      MCR_IndentTargetCount()
#define MCR_INDENT_COUNT_FS(p) MCR_IndentTargetCount()
#define MCR_INDENT_TAGS(i)    asuint(_VRChatContact_Data_MCR_Indent[i].y)
#define MCR_INDENT_MATRIX(i)  _VRChatContact_Transforms_MCR_Indent[i]
#define MCR_INDENT_PLAYER(i)  asint(_VRChatContact_Data_MCR_Indent[i].x)
#define MCR_INDENT_NO_SOURCE(i, tags)
#define MCR_INDENT_ARM_SHAPE(tags, axisScale, radius, halfSeg)
#define MCR_INDENT_ARM_AWAY(tags)
#define MCR_INDENT_ARM_GATE(tags, gate)
#define MCR_INDENT_ARM_TAPER(tags, axisScale, along, radius)
#endif

// axisScale: lengths of the contact transform's local X / Y / Z axes.
void MCR_IndentTargetShape(uint tags, float maxScale, float3 axisScale, out float radius, out float halfSeg)
{
    radius = 0.0;
    halfSeg = 0.0;
    MCR_INDENT_ARM_SHAPE(tags, axisScale, radius, halfSeg)
    bool hasFinger = ((tags >> MCR_INDENT_TAG_FINGER) & 1u) != 0u;
    bool hasHand   = ((tags >> MCR_INDENT_TAG_HAND)   & 1u) != 0u;
    bool hasLittle = ((tags >> MCR_INDENT_TAG_FINGER_LIT) & 1u) != 0u;

    if(hasHand)
    {
        // VRChat CalcPalmCollider baseline (r=0.014m, h=0.056m; Capsule along local +Y).
        float rBase = 0.014 * max(_MCR_IndentPalmScale, 0.05);
        float hBase = 0.056 * max(_MCR_IndentPalmScale, 0.05);
        radius = rBase * maxScale;
        halfSeg = max(0.0, 0.5 * hBase - rBase) * maxScale;
    }
    else if(hasFinger)
    {
        // Distal finger phalanx effective contact sphere matching VRChat CalcFingerCollider & preview gizmo (0.6cm).
        // A transform stretched along its local +Y (the editor test hand's finger) is a capsule along the finger:
        // the cross-section scale sets the radius, the extra Y length the segment. A uniform scale (every in-game
        // finger contact) gives the same sphere as before.
        float rBase = (hasLittle ? 0.0045 : 0.006) * max(_MCR_IndentRadiusScale, 0.05);
        float crossScale = min(axisScale.x, axisScale.z);
        radius = rBase * crossScale;
        halfSeg = max(axisScale.y - crossScale, 0.0) * rBase;
    }
    else
    {
        // Custom VRCContactSender ("MCR_Indent" tag): Capsule along local +Y (or Sphere when height <= 2*radius).
        float rBase = max(_MCR_IndentCustomRadius, 0.001);
        float hBase = max(_MCR_IndentCustomHeight, 0.0);
        radius = rBase * maxScale;
        halfSeg = max(0.0, 0.5 * hBase - rBase) * maxScale;
    }
}

bool MCR_IndentShouldSkipSelf(uint tags, int pid, int selfPid, int vertexHand, bool excludeOwn)
{
    if(!excludeOwn) return false;
    bool isCustom = ((tags >> MCR_INDENT_TAG_CUSTOM) & 1u) != 0u;
    bool isSelf = (selfPid >= 0) ? (pid == selfPid) : !isCustom;
    if(!isSelf) return false;

    bool isLeftSender  = (((tags >> MCR_INDENT_TAG_HAND_L) | (tags >> MCR_INDENT_TAG_FINGER_L)) & 1u) != 0u;
    bool isRightSender = (((tags >> MCR_INDENT_TAG_HAND_R) | (tags >> MCR_INDENT_TAG_FINGER_R)) & 1u) != 0u;
    if(vertexHand > 0 && isLeftSender)  return true;
    if(vertexHand < 0 && isRightSender) return true;
    return false;
}

// Smooth radial profile with zero derivative at both t=0 and t=1 for any sharpness in [0.25, 2.5].
// Also returns gradLatScalar such that dw/d(latVec) = gradLatScalar * latVec (rho cancels cleanly at center).
float MCR_IndentProfileWeight(float tLat, float funnelR, out float gradLatScalar)
{
    float t = saturate(tLat);
    float u = 1.0 - t;
    float wBase = u * u * u * (u * (6.0 * u - 15.0) + 10.0);
    float gBase = (-30.0 * u * u * t) / max(funnelR * funnelR, 1e-10);

    float sharp = clamp(_MCR_IndentSharpness, 0.25, 2.5);
    if(sharp < 0.999)
    {
        float s = saturate((1.0 - sharp) / 0.75);
        float wSoft = u * u * (3.0 - 2.0 * u);
        float gSoft = (-6.0 * u) / max(funnelR * funnelR, 1e-10);
        gradLatScalar = lerp(gBase, gSoft, s);
        return lerp(wBase, wSoft, s);
    }
    if(sharp > 1.001)
    {
        float s = saturate((sharp - 1.0) / 1.5);
        float wSharp = wBase * wBase;
        float gSharp = 2.0 * wBase * gBase;
        gradLatScalar = lerp(gBase, gSharp, s);
        return lerp(wBase, wSharp, s);
    }
    gradLatScalar = gBase;
    return wBase;
}

// Evaluates tangent-plane contact geometry and soft penetration factor u_i for one target.
// Returns true if within lateral/front influence; always outputs shadowW and h for fragment shading.
bool MCR_IndentContactTerms(
    int index,
    float3 origPosWS,
    float3 smoothWS,
    float softMargin,
    float maxDepth,
    out float radius,
    out float h,
    out float dAxis,
    out float3 latVec,
    out float penSoft,
    out float funnelR,
    out float tLat,
    out float frontGate,
    out float reach3D,
    out float u_i,
    out float gLatScalar)
{
    radius = 0.0;
    h = 0.0;
    dAxis = 1e6;
    latVec = float3(0.0, 0.0, 0.0);
    penSoft = 0.0;
    funnelR = MCR_TINY;
    tLat = 2.0;
    frontGate = 0.0;
    reach3D = 0.0;
    u_i = 0.0;
    gLatScalar = 0.0;

    float4x4 m = MCR_INDENT_MATRIX(index);
    float3 c0 = m._m00_m10_m20;
    float3 c1 = m._m01_m11_m21;
    float3 c2 = m._m02_m12_m22;
    float len0 = sqrt(max(dot(c0, c0), MCR_EPS));
    float len1 = sqrt(max(dot(c1, c1), MCR_EPS));
    float len2 = sqrt(max(dot(c2, c2), MCR_EPS));
    float maxScale = max(len0, max(len1, len2));
    if(maxScale <= 0.0001) return false;

    float3 u0 = c0 / len0;
    float3 u1 = c1 / len1;
    float3 u2 = c2 / len2;
    float3 origin = m._m03_m13_m23;
    float3 delta = origPosWS - origin;

    uint tags = MCR_INDENT_TAGS(index);
    MCR_INDENT_ARM_AWAY(tags)
    float halfSeg = 0.0;
    MCR_IndentTargetShape(tags, maxScale, float3(len0, len1, len2), radius, halfSeg);

    float3 q = float3(dot(delta, u0), dot(delta, u1), dot(delta, u2));
    MCR_INDENT_ARM_TAPER(tags, float3(len0, len1, len2), q.y, radius)
    float3 qClamp = float3(q.x, q.y - clamp(q.y, -halfSeg, halfSeg), q.z);
    float3 vFromAxis = u0 * qClamp.x + u1 * qClamp.y + u2 * qClamp.z;
    dAxis = sqrt(max(dot(vFromAxis, vFromAxis), 0.0));

    // Decompose along smooth surface normal: h > 0 means contact center is in front of the surface.
    h = -dot(vFromAxis, smoothWS);
    // Keep h and dAxis available to the shadow path even on a miss.
    float dSurf = max(0.0, dAxis - radius);
    float reachOuter = softMargin * 1.15;
    [branch] if(dSurf >= reachOuter) return false;
    latVec = vFromAxis + smoothWS * h;
    float rho = sqrt(max(dot(latVec, latVec), 0.0));

    // Thin-sheet / backface gate: suppresses faces whose normal points away from the contact or far behind.
    float backFade = saturate(_MCR_IndentBackFade);
    float backAllow = lerp(radius * 2.5 + maxDepth, max(0.55 * radius, 0.55 * maxDepth), backFade);
    frontGate = smoothstep(-backAllow - 0.35 * radius, 0.12 * radius, h);
    MCR_INDENT_ARM_GATE(tags, frontGate)

    // True contact penetration depth: strictly zero until the sphere/capsule crosses the surface (h < radius).
    float rawPen = max(0.0, radius - h);
    if(rawPen <= 0.0 || frontGate <= 0.0001) return false;

    float maxD = max(maxDepth, MCR_TINY);
    float ratio = rawPen / maxD;
    penSoft = rawPen * MCR_INDENT_KNEE(ratio);

    // Physical spherical-cap contact radius plus penetration-scaled skirt (zero at initial touch h = radius).
    // Prevents oblique normals on convex cheeks/limbs from triggering false indentation or bulge while hovering.
    float penC = min(rawPen, radius);
    float patchR = sqrt(max(penC * (2.0 * radius - penC), 0.0));
    float touchFrac = saturate(rawPen / max(radius, MCR_TINY));
    funnelR = max(patchR + softMargin * touchFrac, MCR_TINY);
    tLat = rho / funnelR;

    // Tight 3D surface-gap envelope prevents deep side-approaches from pulling nearby disconnected geometry.
    reach3D = 1.0 - smoothstep(softMargin * 0.45, reachOuter, dSurf);
    if(tLat >= 1.0 || reach3D <= 0.0001) return false;

    float wLat = MCR_IndentProfileWeight(tLat, funnelR, gLatScalar);
    u_i = saturate((penSoft / maxD) * frontGate * wLat * reach3D);
    MCR_INDENT_FIT
    return true;
}

#if defined(_MCR_INDENT_ON)
#define MCR_INDENT_HAS_PATCH_HELPER 1

// Breast profile, set up by lilMCR Soft Physics on the build copy. Two of the avatar's own contact senders carry the
// place and size of each breast (the transform's scale is the radius), so the region follows the bones without vertex data.
// Without _MCR_INDENT_BREAST_ON every macro below is the plain material property and the shader is unchanged.
#if defined(_MCR_INDENT_BREAST_ON)

// _MCR_IndentBreastMode 1: the effect exists on the breasts only. 2: the material's own values, blended to the breast values.
void MCR_BreastProfile(float weight, out float softness, out float depth, out float bulge, out float amount)
{
    bool only = _MCR_IndentBreastMode < 1.5;
    float w = only ? 1.0 : weight;
    softness = lerp(_MCR_IndentSoftness, _MCR_IndentBreastSoftness, w);
    depth = lerp(_MCR_IndentMaxDepth, _MCR_IndentBreastDepth, w);
    bulge = lerp(_MCR_IndentBulge, _MCR_IndentBreastBulge, w);
    amount = _MCR_IndentAmount * (only ? weight : 1.0);
}

// Share of the breast bone's movement, negative on the left. Between two corners of a triangle it carries less than half a
// step of the normal.
float MCR_BreastShare(float2 uv6, int vertexHand)
{
    return _MCR_IndentUV6Ready > 0.5 && vertexHand == 0 ? clamp(uv6.x / 256.0, -1.0, 1.0) : 0.0;
}
// The pixels get it together with the hand, which is a whole number.
#define MCR_BREAST_SHARE_PACK 0.4

// The skin between the breasts at rest, as the build saw it from the other side: a grid over height and depth, left half and
// right half. at: height and depth. slopes: the lower half of the picture holds how everything changes with them.
#define MCR_PRESS_CELLS 32.0
float4 MCR_BreastShape(float2 at, float right, float slopes)
{
    float2 cell = clamp((at / max(_MCR_IndentBreastFrame.x, MCR_TINY) * 0.5 + 0.5) * MCR_PRESS_CELLS, 0.5, MCR_PRESS_CELLS - 0.5);
    cell += MCR_PRESS_CELLS * float2(right > 0.0 ? 1.0 : 0.0, slopes);
    return LIL_SAMPLE_2D_LOD(_MCR_IndentBreastShape, lil_sampler_linear_repeat, cell * float2(0.5, 0.25) / MCR_PRESS_CELLS, 0);
}

// Where the inner skin of one side is now at this height and depth, from the middle (x), how that changes with them (yz), and
// how open the valley is there (w). The place it had at rest is found by one step of Newton's method.
float4 MCR_BreastSkin(float2 at, float3x4 way, float right)
{
    float2 rest = at;
    float4 result = float4(0.0, 0.0, 0.0, 0.0);
    [unroll]
    for(int i = 0; i < 2; i++)
    {
        float4 skin = MCR_BreastShape(rest, right, 0.0);      // distance to the middle, share of the bone's movement, open
        float4 grows = MCR_BreastShape(rest, right, 1.0);     // distance: upwards, forward; share: upwards, forward
        float2 inner = right * grows.xy;
        float3 move = mul(way, float4(right * skin.x, rest, 1.0));
        // Change of the place now, for a step upwards (up) and forward (front) at rest.
        float3 up = skin.y * (way._m01_m11_m21 + way._m00_m10_m20 * inner.x) + move * grows.z;
        float3 front = skin.y * (way._m02_m12_m22 + way._m00_m10_m20 * inner.y) + move * grows.w;
        up += float3(inner.x, 1.0, 0.0);
        front += float3(inner.y, 0.0, 1.0);
        float turns = 1.0 / max(up.y * front.z - front.y * up.z, 0.35);
        result = float4(right * skin.x + skin.y * move.x,
            turns * float2(front.z * up.x - up.z * front.x, up.y * front.x - front.y * up.x), skin.z);
        float2 miss = rest + skin.y * move.yz - at;
        float2 step = turns * float2(front.z * miss.x - front.y * miss.y, up.y * miss.y - up.z * miss.x);
        rest -= step * min(1.0, 0.32 * _MCR_IndentBreastFrame.x * rsqrt(max(dot(step, step), 1e-10)));
    }
    return result;
}

// Where both skins meet at this place: x = from the middle along the axis, in metres, yz = its slope upwards and forward,
// w = 0 where clothes span the valley. Each side brings its own shape and movement, so a side that is pushed over the middle
// finds the other one there, and where they do not touch the contact lies between them. The place alone decides, so it is the
// same for both sides and nothing comes through.
float4 MCR_BreastContact(float3 posWS)
{
    float3 d = (posWS - mcrMeetOrigin) / mcrMeetScale;
    float2 at = float2(dot(d, mcrMeetUp), dot(d, mcrMeetFront));
    float4 left = MCR_BreastSkin(at, mcrMeetLeft, -1.0), right = MCR_BreastSkin(at, mcrMeetRight, 1.0);
    float3 meet = left.xyz * mcrMeetPart.y + right.xyz * mcrMeetPart.x;
    return float4(meet.x * mcrMeetScale, meet.yz, min(left.w, right.w));
}

// The contact at the last place asked for: vertices and pixels need it more than once.
static float3 mcrPressedAt = float3(0.0, 0.0, 0.0);
static float4 mcrMeetAt = float4(0.0, 0.0, 0.0, 0.0);

// True when the ball around the whole contact ends before it can dent (or, where that is drawn, shade) this place.
bool MCR_IndentOutOfReach(int i, uint tags, float3 p, float softMargin, float range, float pad)
{
    float4x4 m = MCR_INDENT_MATRIX(i);
    float3 c0 = m._m00_m10_m20, c1 = m._m01_m11_m21, c2 = m._m02_m12_m22, d = p - m._m03_m13_m23;
    float size = sqrt(max(max(dot(c0, c0), max(dot(c1, c1), dot(c2, c2))), MCR_EPS));
    float2 shape = MCR_INDENT_IS_ARM(tags) != 0u ? float2(1.0, 1.0)
        : ((tags >> MCR_INDENT_TAG_HAND) & 1u) != 0u ? float2(0.014, 0.014) * max(_MCR_IndentPalmScale, 0.05)
        : ((tags >> MCR_INDENT_TAG_FINGER) & 1u) != 0u ? float2(0.006, 0.006) * max(_MCR_IndentRadiusScale, 0.05)
        : float2(max(_MCR_IndentCustomRadius, 0.001), 0.5 * max(_MCR_IndentCustomHeight, 0.0));
    float reach = 1.001 * (size * (shape.x * range + shape.y) + 1.15 * softMargin * range + pad);
    return dot(d, d) > reach * reach;
}

// How much skin is held at the contact. What hardly follows its breast stays in the valley, and clothes that span it mostly fold.
float MCR_BreastHeld(float share, float open) { return mcrMeetFade * (0.2 + 0.8 * open) * smoothstep(0.0, 0.5, abs(share)); }

float MCR_BreastPressed(float share) { return (share < 0.0 ? mcrMeetPress.x : mcrMeetPress.y) * abs(share); }

float MCR_BreastRound(float pressed, float radius)
{
    return max(MCR_PRESS_ROUND * pressed / (1.0 + pressed * (MCR_PRESS_ROUND / MCR_PRESS_ROUNDEST) / max(radius, MCR_TINY)), MCR_TINY);
}

// The whole breast gives way a little, away from the other one.
float3 MCR_BreastYield(float share)
{
    return mcrMeetOn ? mcrMeetAxis * (share * mcrMeetFade * (share < 0.0 ? mcrMeetYield.x : mcrMeetYield.y)) : float3(0.0, 0.0, 0.0);
}

// Skin that comes closer to the contact than this slows down smoothly, and past it only a part of the way is left. It is never
// stopped dead: skin clipped to a wall shows every triangle and a hard seam, while the little that goes on lies inside the
// other breast, where nobody sees it. x = how far it moves back, y = how much is left of the distance between two neighbours.
float2 MCR_BreastSoft(float before, float g, float held)
{
    float t = max(g - before, 0.0);
    float past = saturate(t / (2.0 * g));
    held *= 1.0 - MCR_PRESS_THROUGH;
    return float2(held * (past < 1.0 ? past * past * g : -before), 1.0 - held * past);
}

// How much wider the breast gets all around the axis, as a share. Evenly for the whole breast, less towards its outer side:
// a ring that comes out beside the contact would stand there as a lump.
float MCR_BreastWider(float before, float pressed, float radius, float bulge)
{
    float t = saturate(before / (1.8 * radius));
    return _MCR_IndentBreastLook.w > 0.0 ? mcrMeetFade * min(2.0 * bulge, 1.0) * pressed / (radius + 2.0 * pressed) * (1.0 - t * t * (3.0 - 2.0 * t)) : 0.0;
}

// The two breasts press each other. The mesh says which side a vertex belongs to, so the far side of the other breast is never
// mistaken for skin that is past the contact.
float3 MCR_BreastPress(float3 posWS, float share, float bulge)
{
    if(!mcrMeetOn || abs(share) < 0.004) return float3(0.0, 0.0, 0.0);
    float pressed = MCR_BreastPressed(share);
    float4 breast = share < 0.0 ? mcrBreastLeft : mcrBreastRight;
    float radius = max(breast.w, MCR_TINY);
    float side = share < 0.0 ? -1.0 : 1.0;
    float4 meet = MCR_BreastContact(posWS);
    mcrPressedAt = posWS;
    mcrMeetAt = meet;
    float before = (dot(posWS - mcrMeetOrigin, mcrMeetAxis) - meet.x) * side;
    float3 around = posWS - breast.xyz;
    around -= mcrMeetAxis * dot(around, mcrMeetAxis);
    around *= MCR_BreastWider(before, pressed, radius, bulge);
    before -= side * (dot(around, mcrMeetUp) * meet.y + dot(around, mcrMeetFront) * meet.z);     // the contact is not straight
    return around + mcrMeetAxis * (side * MCR_BreastSoft(before, MCR_BreastRound(pressed, radius), MCR_BreastHeld(share, meet.w)).x);
}

// Normals of skin that is pressed turn to the other side, as the skin does.
float3 MCR_BreastTurn(float3 n, float3 posWS, float share, float bulge, float4 meet)
{
    if(!mcrMeetOn || abs(share) < 0.004) return n;
    float pressed = MCR_BreastPressed(share);
    float radius = max(share < 0.0 ? mcrBreastLeft.w : mcrBreastRight.w, MCR_TINY);
    float before = (dot(posWS - mcrMeetOrigin, mcrMeetAxis) - meet.x) * (share < 0.0 ? -1.0 : 1.0);
    float left = MCR_BreastSoft(before, MCR_BreastRound(pressed, radius), MCR_BreastHeld(share, meet.w)).y;
    float across = dot(n, mcrMeetAxis);
    float3 plane = mcrMeetAxis - mcrMeetUp * meet.y - mcrMeetFront * meet.z;
    float3 turned = n + plane * (across * (1.0 / left - 1.0)) + mcrMeetAxis * (across * MCR_BreastWider(before, pressed, radius, bulge));
    return turned * rsqrt(max(dot(turned, turned), MCR_EPS));
}

// How closed in the skin next to the contact is.
float MCR_BreastClose(float3 posWS, float share)
{
    if(!mcrMeetOn || abs(share) < 0.004) return 0.0;
    float radius = share < 0.0 ? mcrBreastLeft.w : mcrBreastRight.w;
    float pressed = MCR_BreastPressed(share);
    float4 meet = mcrMeetAt;
    float before = (dot(posWS - mcrMeetOrigin, mcrMeetAxis) - meet.x) * (share < 0.0 ? -1.0 : 1.0);
    // Darkest where both skins really meet. It comes gradually over a good part of the breast, so no line shows.
    float t = saturate(1.0 - max(before, 0.0) / (2.0 * pressed + 0.12 * radius));
    return mcrMeetFade * smoothstep(0.0, 0.3, abs(share)) * t * t;
}

// Most vertices are nowhere near a breast. Passes whose pixels want nothing from them leave before anything is decoded.
static bool mcrIndentOutputs = true;
#define MCR_INDENT_NO_OUTPUTS mcrIndentOutputs = false;
#define MCR_INDENT_ELSEWHERE \
    [branch] \
    if(!mcrIndentOutputs && _MCR_IndentBreastMode < 1.5 && !(mcrMeetOn && abs(uv6.x) >= 1.0) \
        && MCR_BreastWeight(lilTransformOStoWS(positionOS.xyz), mcrBreastLeft, mcrBreastRight) <= 0.0) return;

// Without a hand or arm near and with the breasts apart there is nothing to do. Every vertex and pixel comes to the same answer.
#define MCR_INDENT_NO_CONTACT(count) ((count) <= 0 && mcrPairRead && !mcrMeetOn)
#define MCR_INDENT_NO_CONTACT_FS(count, p) ((count) <= 0 && (!mcrMeetOn || abs(mcrBreastShare) < 0.004))
#define MCR_INDENT_SHARE_OF(uv6, hand) mcrBreastShare = MCR_BreastShare(uv6, hand);
#define MCR_INDENT_SHARE_PACK(w) if(abs(w) < 0.5) w = MCR_BREAST_SHARE_PACK * mcrBreastShare;
#define MCR_INDENT_SHARE_FS(w) mcrBreastShare = abs(w) < 0.5 ? clamp(w / MCR_BREAST_SHARE_PACK, -1.0, 1.0) : 0.0;
#define MCR_INDENT_LOCAL(p) \
    float mcrBreastW = MCR_BreastWeight(p, mcrBreastLeft, mcrBreastRight); \
    float mcrLocalSoftness, mcrLocalDepth, mcrLocalBulge, mcrLocalAmount; \
    MCR_BreastProfile(mcrBreastW, mcrLocalSoftness, mcrLocalDepth, mcrLocalBulge, mcrLocalAmount); \
    mcrIndentArmWeight = vertexHand == 0 ? mcrBreastW : 0.0; \
    mcrIndentLookW = _MCR_IndentBreastMode < 1.5 ? 1.0 : mcrBreastW; \
    if(mcrLocalAmount <= 0.0) \
    { \
        if(!MCR_INDENT_PRESS_TURNS) return; \
        count = 0;      /* no hand counts here, only the other breast */ \
    }
// Skin, underwear and clothes would all be pressed onto the same surface and show through each other. A lower layer is
// evaluated where the outermost one lies and makes the same way, so the distance between them stays.
// Between the corners of a tessellated triangle UV6.y also holds a little of the normal, which is below 0.07 mm here.
#define MCR_INDENT_OUTSIDE(uv6, posHand) \
    float3 mcrLayer = smoothWS * (_MCR_IndentUV6Ready > 0.5 ? max(MCR_INDENT_UV6_LAYER(uv6.y) - 1.0, 0.0) * 6.25e-5 * selfScale : 0.0); \
    origPosWS += mcrLayer + MCR_BreastYield(mcrBreastShare) * mask; \
    posHand.xyz = origPosWS;
#define MCR_INDENT_INSIDE(p) p -= mcrLayer;
// On the breasts UV6 holds one direction for everything at a place: skin, both sides of the clothes, their edges and folds
// (MacaronIndentLayers). What is pressed moves together, so nothing turns over or comes apart. n: the surface's own normal,
// which is not that direction. Skin moved by -d * f turns to n + dot(n, d) * grad f.
#define MCR_INDENT_TILTED(d, slope, n) ((n) + (slope) * dot(n, d))
#define MCR_INDENT_OWN(d, n) d = n;
#define MCR_INDENT_LOOK(plain, breast) lerp(plain, breast, mcrIndentLookW)
#define MCR_INDENT_SHADOW_RANGE   MCR_INDENT_LOOK(_MCR_IndentShadowSoftness, _MCR_IndentBreastLook.x)
#define MCR_INDENT_SHADOW_FALLOFF MCR_INDENT_LOOK(_MCR_IndentShadowFalloff, _MCR_IndentBreastLook.y)
#define MCR_INDENT_NORMALS        MCR_INDENT_LOOK(_MCR_IndentNormalStrength, _MCR_IndentBreastLook.z)
#define MCR_INDENT_TINT           MCR_INDENT_LOOK(float4(_MCR_IndentTintColor.rgb, _MCR_IndentTintColor.a * _MCR_IndentTintStrength), _MCR_IndentBreastTint)
#define MCR_INDENT_CREASE         MCR_INDENT_LOOK(float4(_MCR_IndentCreaseColor.rgb, _MCR_IndentCreaseColor.a * _MCR_IndentCreaseStrength), _MCR_IndentBreastCrease)
#define MCR_INDENT_SHADOW         MCR_INDENT_LOOK(float4(_MCR_IndentShadowColor.rgb, _MCR_IndentShadowColor.a * _MCR_IndentShadowIntensity), _MCR_IndentBreastShadow)
#define MCR_INDENT_TINT_STRENGTH   saturate(MCR_INDENT_TINT.a)
#define MCR_INDENT_CREASE_STRENGTH saturate(MCR_INDENT_CREASE.a)
#define MCR_INDENT_SHADOW_STRENGTH saturate(MCR_INDENT_SHADOW.a)
#define MCR_INDENT_SOFTNESS mcrLocalSoftness
#define MCR_INDENT_DEPTH    mcrLocalDepth
#define MCR_INDENT_BULGE    mcrLocalBulge
#define MCR_INDENT_AMOUNT   mcrLocalAmount
// Comes last: a hand or an arm may have pushed the skin towards the other side.
#define MCR_INDENT_PRESS_OS(push, len2, net) \
    { \
        mcrDented = abs(net) + sqrt(max(len2, 0.0)); \
        push += MCR_BreastPress(origPosWS - smoothWS * (net) + push, mcrBreastShare, mcrLocalBulge) * mask; \
        len2 = mcrMeetOn ? 1.0 : dot(push, push); \
    }
#define MCR_INDENT_PRESS_FS(slope) \
    { \
        [branch] if(MCR_INDENT_PRESS_TURNS) mcrMeetAt = MCR_BreastContact(origPosWS); \
        float mcrClose = MCR_BreastClose(origPosWS, mcrBreastShare); \
        slope = max(slope * (_MCR_IndentBreastMode < 1.5 ? mcrBreastW : 1.0), 0.45 * mcrClose); \
        shadowProd *= 1.0 - 0.5 * mcrClose; \
    }
#define MCR_INDENT_REACH(range) if(MCR_IndentOutOfReach(i, tags, origPosWS, softMargin, range, 0.0)) continue;
#define MCR_INDENT_REACH_PATCH if(MCR_IndentOutOfReach(i, tags, posWS0, 0.0, 1.0, mcrPad)) continue;
#define MCR_INDENT_PRESS_TURNS (mcrMeetOn && abs(mcrBreastShare) >= 0.004)
#define MCR_INDENT_PRESS_TURN(n) \
    { \
        [branch] \
        if(MCR_INDENT_PRESS_TURNS) \
        { \
            [branch] if(any(mcrPressedAt != origPosWS)) mcrMeetAt = MCR_BreastContact(origPosWS); \
            n = MCR_BreastTurn(n, origPosWS, mcrBreastShare, mcrLocalBulge, mcrMeetAt); \
        } \
    }
// Pixels have it from MCR_INDENT_PRESS_FS.
#define MCR_INDENT_PRESS_TURN_FS(n) n = MCR_BreastTurn(n, origPosWS, mcrBreastShare, mcrLocalBulge, mcrMeetAt);
// Skin that has clothes on it takes a step back from the camera, along the line of sight. It stays where it is on the screen and
// keeps its shape, but where a large movement has brought it out of the clothes, they are in front again. At rest nothing
// moves, skin without clothes on it never does, and what is behind the skin by more than the step stays behind it.
#if defined(LIL_MATRIX_V) && defined(LIL_MATRIX_P)
// 1 on the breast, 0 further out. What counts is the place at rest: up to twice the radius from there the build knows what
// lies on what, and nothing may step back without what is under it.
float MCR_StepNear(float3 p, float4 breast, float3 rest, float share)
{
    float3 d = p - rest - (breast.xyz - rest) * saturate(share);
    return 1.0 - smoothstep(1.1, 1.7, sqrt(max(dot(d, d), 0.0)) / max(breast.w, 1e-5));
}

// True when the place moves.
bool MCR_IndentStepBack(inout float3 p, float2 uv6)
{
    float covered = _MCR_IndentUV6Ready <= 0.5 ? 0.0 : mcrClothed >= 0.0 ? mcrClothed : MCR_INDENT_UV6_CHEST(uv6);
    float most = _MCR_IndentBreastFrame.w * MCR_STEP_MOST * max(mcrBreastLeft.w, mcrBreastRight.w);
    if(covered <= 0.0 || most <= 0.0) return false;
    MCR_BreastMoves();
    [branch] if(mcrStep.x + mcrStep.y + mcrDented <= 1e-6) return false;
    float step = 0.0, share = MCR_BreastShare(uv6, 0);
    if(mcrStep.x > 0.0) step = mcrStep.x * MCR_StepNear(p, mcrBreastLeft, mcrRestLeft, -share);
    if(mcrStep.y > 0.0) step = max(step, mcrStep.y * MCR_StepNear(p, mcrBreastRight, mcrRestRight, share));
    step = min(step + MCR_STEP_SHARE * _MCR_IndentBreastFrame.w * mcrDented, most) * covered;
    if(step <= 1e-6) return false;
    // From the matrix, so each eye and a mirror get their own. Perspective: away from the camera; orthographic: straight ahead.
    float3x3 turn = (float3x3)LIL_MATRIX_V;
    float3 sight = -turn[2];
    if(abs(LIL_MATRIX_P._m33) < 0.5)
    {
        sight = p + mul(LIL_MATRIX_V._m03_m13_m23, turn);
        sight *= rsqrt(max(dot(sight, sight), 1e-8));
    }
    p += sight * step;
    return true;
}
// Only the depth that is compared changes: place, light and textures stay those of the skin itself, and w its real distance.
#define MCR_INDENT_STEP_CS(positionCS, positionWS, uv6) \
    { \
        float3 mcrStepped = positionWS; \
        if(MCR_IndentStepBack(mcrStepped, uv6)) \
        { \
            float4 mcrSteppedCS = lilTransformWStoCS(mcrStepped); \
            if(positionCS.w > MCR_TINY && mcrSteppedCS.w > MCR_TINY) positionCS.z = mcrSteppedCS.z / mcrSteppedCS.w * positionCS.w; \
        } \
    }
// The camera depth texture shows the same. Lights look from somewhere else, so their shadow maps keep the real place.
#define MCR_INDENT_STEP_OS(positionOS, uv6) \
    if(Macaron_IsCameraDepthView()) \
    { \
        float3 mcrStepped = lilTransformOStoWS(positionOS.xyz); \
        if(MCR_IndentStepBack(mcrStepped, uv6)) positionOS.xyz = lilTransformWStoOS(mcrStepped); \
    }
// What the screen-space shadows measure from: the skin itself, not where it was put behind its clothes.
#define MCR_INDENT_STEP_DEPTH(depth, w) if(abs(LIL_MATRIX_P._m33) < 0.5 && depth - w > 0.0005) depth = w;
#endif
// Tessellation: the widest softness anywhere on the material, and nothing outside the breasts when the effect is only there.
// Both ends decide together, so an edge shared by two triangles keeps one factor.
#define MCR_INDENT_EDGE_SOFTNESS max(_MCR_IndentSoftness, _MCR_IndentBreastSoftness)
// A triangle outside the breasts leaves at once. mcrNear: the weight of edge 0, 1, 2.
#define MCR_INDENT_PATCH(a, b, c) \
    float3 mcrAt = float3(MCR_BreastWeight(a, mcrBreastLeft, mcrBreastRight), MCR_BreastWeight(b, mcrBreastLeft, mcrBreastRight), MCR_BreastWeight(c, mcrBreastLeft, mcrBreastRight)); \
    float3 mcrNear = saturate(4.0 * max(mcrAt.yzx, mcrAt.zxy)); \
    bool mcrOnly = _MCR_IndentBreastMode < 1.5; \
    [branch] if(mcrOnly && !any(mcrNear > 0.0)) return float3(1.0, 1.0, 1.0);
#define MCR_INDENT_NEED(e) && (!mcrOnly || mcrNear.e > 0.0)
// The contact between the breasts is as good a reason for finer triangles as a hand. Only the two ends count, in any order.
float MCR_BreastEdgePress(float da, float db, float len, float weight)
{
    float near = da * db <= 0.0 ? 0.0 : min(abs(da), abs(db));
    float g = MCR_BreastRound(max(mcrMeetPress.x, mcrMeetPress.y), max(mcrBreastLeft.w, mcrBreastRight.w)) + MCR_PRESS_START * min(mcrBreastLeft.w, mcrBreastRight.w);
    return mcrMeetFade * weight * (1.0 - smoothstep(g, 2.0 * g + 0.5 * len, near));
}
float MCR_BreastPast(float3 p) { return dot(p - mcrMeetOrigin, mcrMeetAxis) - MCR_BreastContact(p).x; }
float3 MCR_BreastEdgesPress(float3 a, float3 b, float3 c, float3 len, float3 weight)
{
    if(!mcrMeetOn || !any(weight > 0.0)) return float3(0.0, 0.0, 0.0);
    float3 past = float3(MCR_BreastPast(a), MCR_BreastPast(b), MCR_BreastPast(c));
    // Neighbours have the same edge in another place of the three and must still get the very same number.
    precise float3 press = float3(MCR_BreastEdgePress(past.y, past.z, len.x, weight.x), MCR_BreastEdgePress(past.z, past.x, len.y, weight.y), MCR_BreastEdgePress(past.x, past.y, len.z, weight.z));
    return press;
}
// From one corner to everything the loop over the contacts could still find for the whole triangle.
#define MCR_INDENT_PAD \
    float mcrLongest = max(L0, max(L1, L2)); \
    float mcrPad = 1.4 * m_soft + max(0.8 * m_soft, 0.5 * mcrLongest) + mcrLongest;
#define MCR_INDENT_EDGES \
    if(mcrOnly) { p0 *= mcrNear.x; p1 *= mcrNear.y; p2 *= mcrNear.z; } \
    float3 mcrPress = MCR_BreastEdgesPress(posWS0, posWS1, posWS2, float3(L0, L1, L2), mcrNear); \
    p0 = max(p0, mcrPress.x); p1 = max(p1, mcrPress.y); p2 = max(p2, mcrPress.z);
#define MCR_INDENT_NOR_BREAST && _MCR_IndentBreastDepth <= 0.0
#else
#define MCR_INDENT_NO_CONTACT(count) ((count) <= 0)
#define MCR_INDENT_NO_CONTACT_FS(count, p) ((count) <= 0)
#define MCR_INDENT_SHARE_OF(uv6, hand)
#define MCR_INDENT_SHARE_PACK(w)
#define MCR_INDENT_SHARE_FS(w)
#define MCR_INDENT_LOCAL(p)
#define MCR_INDENT_OUTSIDE(uv6, posHand)
#define MCR_INDENT_INSIDE(p)
#define MCR_INDENT_TILTED(d, slope, n) ((d) + (slope))
#define MCR_INDENT_OWN(d, n)
#define MCR_INDENT_SHADOW_RANGE   _MCR_IndentShadowSoftness
#define MCR_INDENT_SHADOW_FALLOFF _MCR_IndentShadowFalloff
#define MCR_INDENT_NORMALS        _MCR_IndentNormalStrength
#define MCR_INDENT_TINT           _MCR_IndentTintColor
#define MCR_INDENT_CREASE         _MCR_IndentCreaseColor
#define MCR_INDENT_SHADOW         _MCR_IndentShadowColor
#define MCR_INDENT_TINT_STRENGTH   saturate(_MCR_IndentTintStrength) * saturate(_MCR_IndentTintColor.a)
#define MCR_INDENT_CREASE_STRENGTH saturate(_MCR_IndentCreaseStrength) * saturate(_MCR_IndentCreaseColor.a)
#define MCR_INDENT_SHADOW_STRENGTH saturate(_MCR_IndentShadowIntensity) * saturate(_MCR_IndentShadowColor.a)
#define MCR_INDENT_SOFTNESS _MCR_IndentSoftness
#define MCR_INDENT_DEPTH    _MCR_IndentMaxDepth
#define MCR_INDENT_BULGE    _MCR_IndentBulge
#define MCR_INDENT_AMOUNT   _MCR_IndentAmount
#define MCR_INDENT_PRESS_OS(push, len2, net)
#define MCR_INDENT_PRESS_FS(slope)
#define MCR_INDENT_PRESS_TURNS false
#define MCR_INDENT_PRESS_TURN(n)
#define MCR_INDENT_EDGE_SOFTNESS _MCR_IndentSoftness
#define MCR_INDENT_PRESS_TURN_FS(n)
#define MCR_INDENT_REACH(range)
#define MCR_INDENT_REACH_PATCH
#define MCR_INDENT_PAD
#define MCR_INDENT_PATCH(a, b, c)
#define MCR_INDENT_NEED(e)
#define MCR_INDENT_EDGES
#define MCR_INDENT_NO_OUTPUTS
#define MCR_INDENT_ELSEWHERE
#define MCR_INDENT_NOR_BREAST
#endif
#if !defined(MCR_INDENT_STEP_CS)
    #define MCR_INDENT_STEP_CS(positionCS, positionWS, uv6)
    #define MCR_INDENT_STEP_OS(positionOS, uv6)
    #define MCR_INDENT_STEP_DEPTH(depth, w)
#endif

// Thread-local predecoded UV6 state populated by Tessellation domain() before calling vert(output) once.
static bool mcrTessHasPredecoded = false;
static float3 mcrTessSmoothOS = float3(0.0, 1.0, 0.0);
static float mcrTessHand = 0.0;

int MCR_IndentDecodeHand(float2 uv6)
{
    if(_MCR_IndentUV6Ready < 0.5) return 0;
    MCR_INDENT_UV6_NO_HAND(uv6.x)
    if(uv6.x > 2.0) return 1;
    if(uv6.x < -2.0) return -1;
    return 0;
}

// Exact shortest distance between 3D segments [p1, q1] and [p2, q2] (Ericson, RTCD 5.1.9, scale-invariant).
float MCR_IndentSegmentDistance(float3 p1, float3 q1, float3 p2, float3 q2)
{
    float3 d1 = q1 - p1;
    float3 d2 = q2 - p2;
    float3 r  = p1 - p2;
    float a = dot(d1, d1);
    float e = dot(d2, d2);
    float f = dot(d2, r);

    float s = 0.0;
    float t = 0.0;
    if(a <= 1e-14 && e <= 1e-14)
    {
        return sqrt(max(dot(r, r), 0.0));
    }
    if(a <= 1e-14)
    {
        t = saturate(f / e);
    }
    else
    {
        float c = dot(d1, r);
        if(e <= 1e-14)
        {
            s = saturate(-c / a);
        }
        else
        {
            float b = dot(d1, d2);
            float denom = a * e - b * b;
            if(denom > (a * e) * 1e-6)
            {
                s = saturate((b * f - c * e) / denom);
            }
            else
            {
                s = 0.0;
            }
            t = (b * s + f) / e;
            if(t < 0.0)
            {
                t = 0.0;
                s = saturate(-c / a);
            }
            else if(t > 1.0)
            {
                t = 1.0;
                s = saturate((b - c) / a);
            }
        }
    }
    float3 diff = (p1 + d1 * s) - (p2 + d2 * t);
    return sqrt(max(dot(diff, diff), 0.0));
}

// Deterministic lexicographical endpoint ordering guarantees bit-identical results across shared opposite-winding edges.
void MCR_IndentSortEdgeEndpointsWS(float3 w0, float3 w1, out float3 pA, out float3 pB)
{
    bool swapEnds = (w1.x < w0.x)
        || (w1.x == w0.x && (w1.y < w0.y || (w1.y == w0.y && w1.z < w0.z)));
    pA = swapEnds ? w1 : w0;
    pB = swapEnds ? w0 : w1;
}

#if !defined(MCR_INDENT_NO_TESSELLATION)
// Watertight world-space contact tessellation edge factors (edge[0]=(1,2), edge[1]=(2,0), edge[2]=(0,1)).
float3 MCR_IndentCalcPatchEdgeFactors(
    float3 posWS0,
    float3 posWS1,
    float3 posWS2,
    float2 uv6_0,
    float2 uv6_1,
    float2 uv6_2)
{
    if(_MCR_IndentTessEnable <= 0.5 || !MCR_IndentActive() || _MCR_IndentMaxDepth <= 0.0 MCR_INDENT_NOR_BREAST)
        return float3(1.0, 1.0, 1.0);

    int count = MCR_INDENT_COUNT;
    if(MCR_INDENT_NO_CONTACT(count))
        return float3(1.0, 1.0, 1.0);

    MCR_INDENT_PATCH(posWS0, posWS1, posWS2)
    float maxFactor = clamp(_MCR_IndentTessMaxFactor, 1.0, 16.0);
    float targetEdge = max(_MCR_IndentTessTargetEdge, 0.002);

    float3 e0A, e0B, e1A, e1B, e2A, e2B;
    MCR_IndentSortEdgeEndpointsWS(posWS1, posWS2, e0A, e0B);
    MCR_IndentSortEdgeEndpointsWS(posWS2, posWS0, e1A, e1B);
    MCR_IndentSortEdgeEndpointsWS(posWS0, posWS1, e2A, e2B);

    float3 edgeVec0 = e0B - e0A;
    float3 edgeVec1 = e1B - e1A;
    float3 edgeVec2 = e2B - e2A;
    float L0 = sqrt(max(dot(edgeVec0, edgeVec0), 0.0));
    float L1 = sqrt(max(dot(edgeVec1, edgeVec1), 0.0));
    float L2 = sqrt(max(dot(edgeVec2, edgeVec2), 0.0));

    float full0 = clamp(L0 / targetEdge, 1.0, maxFactor);
    float full1 = clamp(L1 / targetEdge, 1.0, maxFactor);
    float full2 = clamp(L2 / targetEdge, 1.0, maxFactor);
    bool need0 = full0 > 1.0 MCR_INDENT_NEED(x);
    bool need1 = full1 > 1.0 MCR_INDENT_NEED(y);
    bool need2 = full2 > 1.0 MCR_INDENT_NEED(z);
    if(!(need0 || need1 || need2))
        return float3(1.0, 1.0, 1.0);

    float3 selfCol0 = _VRChatContact_Transforms_MCR_Indent[MCR_INDENT_SELF_INDEX]._m00_m10_m20;
    float selfScale = max(sqrt(max(dot(selfCol0, selfCol0), MCR_EPS)), 0.05);
    float m_soft = max(MCR_INDENT_EDGE_SOFTNESS, 0.001) * selfScale;
    int selfPid = asint(_VRChatContact_Data_MCR_Indent[MCR_INDENT_SELF_INDEX].x);
    bool excludeOwn = _MCR_IndentExcludeOwnHands > 0.5;

    int h0 = MCR_IndentDecodeHand(uv6_0);
    int h1 = MCR_IndentDecodeHand(uv6_1);
    int h2 = MCR_IndentDecodeHand(uv6_2);

    float outerPad0 = max(0.8 * m_soft, 0.5 * L0);
    float outerPad1 = max(0.8 * m_soft, 0.5 * L1);
    float outerPad2 = max(0.8 * m_soft, 0.5 * L2);

    MCR_INDENT_PAD
    float p0 = 0.0;
    float p1 = 0.0;
    float p2 = 0.0;
    for(int i = 0; i < MCR_INDENT_MAX_LOOP; i++)
    {
        if(i >= count) break;

        uint tags = MCR_INDENT_TAGS(i);
        MCR_INDENT_NO_SOURCE(i, tags)
        int pid = MCR_INDENT_PLAYER(i);
        bool skip0 = MCR_IndentShouldSkipSelf(tags, pid, selfPid, h0, excludeOwn);
        bool skip1 = MCR_IndentShouldSkipSelf(tags, pid, selfPid, h1, excludeOwn);
        bool skip2 = MCR_IndentShouldSkipSelf(tags, pid, selfPid, h2, excludeOwn);
        bool eval0 = need0 && !(skip1 && skip2);
        bool eval1 = need1 && !(skip2 && skip0);
        bool eval2 = need2 && !(skip0 && skip1);
        if(!(eval0 || eval1 || eval2)) continue;

        MCR_INDENT_REACH_PATCH
        float4x4 m = MCR_INDENT_MATRIX(i);
        float3 c0 = m._m00_m10_m20;
        float3 c1 = m._m01_m11_m21;
        float3 c2 = m._m02_m12_m22;
        float len0 = sqrt(max(dot(c0, c0), MCR_EPS));
        float len1 = sqrt(max(dot(c1, c1), MCR_EPS));
        float len2 = sqrt(max(dot(c2, c2), MCR_EPS));
        float maxScale = max(len0, max(len1, len2));
        if(maxScale <= 0.0001) continue;

        float3 u1 = c1 / len1;
        float3 origin = m._m03_m13_m23;
        float r_i = 0.0;
        float halfSeg = 0.0;
        MCR_IndentTargetShape(tags, maxScale, float3(len0, len1, len2), r_i, halfSeg);

        float3 capHalf = u1 * halfSeg;
        float3 capA = origin - capHalf;
        float3 capB = origin + capHalf;
        float R_inner = r_i + 1.4 * m_soft;

        if(eval0)
        {
            float d_edge = MCR_IndentSegmentDistance(e0A, e0B, capA, capB);
            float p_i = 1.0 - smoothstep(R_inner, R_inner + outerPad0, d_edge);
            p0 = max(p0, p_i);
        }
        if(eval1)
        {
            float d_edge = MCR_IndentSegmentDistance(e1A, e1B, capA, capB);
            float p_i = 1.0 - smoothstep(R_inner, R_inner + outerPad1, d_edge);
            p1 = max(p1, p_i);
        }
        if(eval2)
        {
            float d_edge = MCR_IndentSegmentDistance(e2A, e2B, capA, capB);
            float p_i = 1.0 - smoothstep(R_inner, R_inner + outerPad2, d_edge);
            p2 = max(p2, p_i);
        }
    }

    MCR_INDENT_EDGES
    return float3(
        (p0 < 1e-4) ? 1.0 : lerp(1.0, full0, p0),
        (p1 < 1e-4) ? 1.0 : lerp(1.0, full1, p1),
        (p2 < 1e-4) ? 1.0 : lerp(1.0, full2, p2));
}
#endif // MCR_INDENT_NO_TESSELLATION

void Macaron_IndentOS_Ex(
    inout float4 positionOS,
    inout float3 normalOS,
    inout float4 tangentOS,
    float2 uv6,
    float2 uvMain,
    bool updateNormals,
    out float outShadow,
    out float4 outPosHand,
    out float3 outSmoothWS)
{
    outShadow = 0.0;
    outPosHand = float4(0.0, 0.0, 0.0, 0.0);
    outSmoothWS = float3(0.0, 1.0, 0.0);
    [branch]
    if(!MCR_IndentActive()) return;

    int count = MCR_INDENT_COUNT;
    [branch]
    if(MCR_INDENT_NO_CONTACT(count)) return;

    MCR_INDENT_ELSEWHERE
    int vertexHand = 0;
    float3 smoothOS;
    float outHandVal = 0.0;
    if(mcrTessHasPredecoded)
    {
        smoothOS = mcrTessSmoothOS;
        outHandVal = mcrTessHand;
        vertexHand = (mcrTessHand > 0.5) ? 1 : ((mcrTessHand < -0.5) ? -1 : 0);
    }
    else
    {
        smoothOS = MCR_IndentDecodeUV6(uv6, normalOS, tangentOS, vertexHand);
        outHandVal = (float)vertexHand;
    }
    float3 origPosWS = lilTransformOStoWS(positionOS.xyz);
    float3 smoothWS = lilTransformNormalOStoWS(smoothOS, true);
    MCR_INDENT_SHARE_OF(uv6, vertexHand)
    MCR_INDENT_SHARE_PACK(outHandVal)
    outPosHand = float4(origPosWS, outHandVal);
    outSmoothWS = smoothWS;

    float mask = MCR_IndentSampleMask(uvMain);
    [branch]
    if(mask <= 0.0001) return;

    float3 selfCol0 = _VRChatContact_Transforms_MCR_Indent[MCR_INDENT_SELF_INDEX]._m00_m10_m20;
    float selfScale = max(sqrt(max(dot(selfCol0, selfCol0), MCR_EPS)), 0.05);
    MCR_INDENT_LOCAL(origPosWS)
    MCR_INDENT_OUTSIDE(uv6, outPosHand)
    float softMargin = max(MCR_IndentSoftnessAt(uvMain, MCR_INDENT_SOFTNESS), 0.001) * selfScale;
    float maxDepth = max(MCR_INDENT_DEPTH, 0.0) * selfScale;
    float shadowRangeScale = max(MCR_INDENT_SHADOW_RANGE, 0.5);
    int selfPid = asint(_VRChatContact_Data_MCR_Indent[MCR_INDENT_SELF_INDEX].x);
    bool excludeOwn = _MCR_IndentExcludeOwnHands > 0.5;
    float sideSquish = saturate(_MCR_IndentSideSquish);
    bool useBulge = MCR_INDENT_BULGE > 0.0001;

    float prod = 1.0;
    float3 gradW_WS = float3(0.0, 0.0, 0.0);
    float bulgeProd = 1.0;
    float3 bulgeGradWS = float3(0.0, 0.0, 0.0);
    float3 sidePushWS = float3(0.0, 0.0, 0.0);
    float shadowProd = 1.0;

    for(int i = 0; i < MCR_INDENT_MAX_LOOP; i++)
    {
        if(i >= count) break;

        uint tags = MCR_INDENT_TAGS(i);
        MCR_INDENT_NO_SOURCE(i, tags)
        int pid = MCR_INDENT_PLAYER(i);
        if(MCR_IndentShouldSkipSelf(tags, pid, selfPid, vertexHand, excludeOwn)) continue;

        MCR_INDENT_REACH(1.0)
        float radius, h, dAxis, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar;
        float3 latVec;
        bool inside = MCR_IndentContactTerms(
            i, origPosWS, smoothWS, softMargin, maxDepth,
            radius, h, dAxis, latVec, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar);

        if(dAxis < 1e5)
        {
            float shadowFront = smoothstep(-0.45 * radius, 0.20 * radius, h);
            float rShadow = max((radius + softMargin) * shadowRangeScale, MCR_TINY);
            float rs = saturate(dAxis / rShadow);
            float us = 1.0 - rs;
            float ws = us * us * (3.0 - 2.0 * us) * shadowFront;
            shadowProd *= (1.0 - ws);
        }

        if(inside && u_i > 0.0)
        {
            float oneMinusU = 1.0 - clamp(u_i, 0.0, 0.9999);
            if(updateNormals)
            {
                float depthRatio = penSoft / max(maxDepth, MCR_TINY);
                float3 g_i = latVec * (gLatScalar * depthRatio * frontGate * reach3D);
                // Exact O(N) smooth-union product-rule gradient without indexable temp arrays.
                gradW_WS = gradW_WS * oneMinusU + prod * g_i;
            }
            prod *= oneMinusU;

            if(sideSquish > 0.0001)
            {
                float rho2 = dot(latVec, latVec);
                if(rho2 > 1e-10)
                {
                    float3 latDir = latVec * rsqrt(rho2);
                    float uLat = 1.0 - tLat;
                    float sideBell = 16.0 * tLat * tLat * uLat * uLat;
                    sidePushWS += latDir * (penSoft * frontGate * reach3D * sideSquish * 0.45 * sideBell);
                }
            }
        }

        // Optional volume-preserving bulge ring proportional to actual contact penetration.
        // Uses smooth-union product (1 - prod(1 - b_i)) matching MCR_IndentEvalFS_Full for C1 continuity.
        if(useBulge && penSoft > 0.0 && frontGate > 0.0001 && reach3D > 0.0001 && tLat > 0.65 && tLat < 1.35)
        {
            float tB = saturate((tLat - 0.65) / 0.7);
            float omt = 1.0 - tB;
            float depthFrac = penSoft / max(maxDepth, MCR_TINY);
            float b = clamp(16.0 * tB * tB * omt * omt * depthFrac * frontGate * reach3D, 0.0, 0.9999);
            if(updateNormals)
            {
                float dbdt = 32.0 * tB * omt * (1.0 - 2.0 * tB);
                float dbdtLat = dbdt / 0.7;
                float divF = max(funnelR * funnelR * max(tLat, MCR_EPS), 1e-10);
                float3 gB = latVec * ((dbdtLat * depthFrac * frontGate * reach3D) / divF);
                bulgeGradWS = bulgeGradWS * (1.0 - b) + bulgeProd * gB;
            }
            bulgeProd *= (1.0 - b);
        }
    }

    float W = saturate(1.0 - prod);
    float bulgeSum = saturate(1.0 - bulgeProd);
    float amt = saturate(MCR_INDENT_AMOUNT) * mask;
    outShadow = saturate((1.0 - shadowProd) * amt);

    float indentDepth = maxDepth * amt * W;
    float bulgeHeight = 0.0;
    if(useBulge && bulgeSum > 0.0)
    {
        float bulgeCoeff = min(saturate(MCR_INDENT_BULGE) * 0.3638, 0.25);
        bulgeHeight = maxDepth * amt * bulgeCoeff * bulgeSum * (1.0 - W);
    }

    sidePushWS *= amt;
    float sideLen2 = dot(sidePushWS, sidePushWS);
    float maxSide = maxDepth * amt * 0.55;
    if(sideLen2 > maxSide * maxSide && sideLen2 > 1e-14)
    {
        sidePushWS *= maxSide * rsqrt(sideLen2);
    }
    float netDisp = indentDepth - bulgeHeight;
    MCR_INDENT_PRESS_OS(sidePushWS, sideLen2, netDisp)
    if(abs(netDisp) > 1e-7 || sideLen2 > 1e-14)
    {
        float3 displacedWS = origPosWS - smoothWS * netDisp + sidePushWS;
        MCR_INDENT_INSIDE(displacedWS)
        positionOS.xyz = lilTransformWStoOS(displacedWS);
    }

    if(updateNormals && (W > 0.0001 || bulgeHeight > 0.0 || MCR_INDENT_PRESS_TURNS))
    {
        float3 gradD_WS = (maxDepth * amt) * gradW_WS;
        if(useBulge && (bulgeSum > 0.0 || dot(bulgeGradWS, bulgeGradWS) > 0.0))
        {
            float bulgeCoeff = min(saturate(MCR_INDENT_BULGE) * 0.3638, 0.25);
            gradD_WS += (maxDepth * amt * bulgeCoeff) * (bulgeSum * gradW_WS - (1.0 - W) * bulgeGradWS);
        }
        gradD_WS *= max(MCR_INDENT_NORMALS, 0.0);

        // Tangent-plane projection with soft slope compression so low-poly rims never flip across cel-shadow thresholds.
        float3 gradTanWS = gradD_WS - smoothWS * dot(gradD_WS, smoothWS);
        float g2 = dot(gradTanWS, gradTanWS);
        if(g2 > 1e-12)
        {
            gradTanWS *= rsqrt(1.0 + g2 / 0.4225); // soft slope cap around 0.65 (~33 deg)
        }

        float3 perturbedWS = MCR_INDENT_TILTED(smoothWS, gradTanWS, lilTransformNormalOStoWS(normalOS, true));
        float pLen2 = dot(perturbedWS, perturbedWS);
        if(pLen2 > 1e-12)
        {
            perturbedWS *= rsqrt(pLen2);
            MCR_INDENT_PRESS_TURN(perturbedWS)
            float3 newNormalOS = mul(perturbedWS, (float3x3)LIL_MATRIX_M);
            float nnLen2 = dot(newNormalOS, newNormalOS);
            if(nnLen2 > 1e-12)
            {
                normalOS = newNormalOS * rsqrt(nnLen2);
                float3 tOrtho = tangentOS.xyz - normalOS * dot(normalOS, tangentOS.xyz);
                float toLen2 = dot(tOrtho, tOrtho);
                if(toLen2 > 1e-12) tangentOS.xyz = tOrtho * rsqrt(toLen2);
            }
        }
    }
}

void Macaron_IndentOS(
    inout float4 positionOS,
    inout float3 normalOS,
    inout float4 tangentOS,
    float2 uv6,
    float2 uvMain,
    bool updateNormals,
    out float outShadow)
{
    float4 unusedPosHand;
    float3 unusedSmoothWS;
    MCR_INDENT_NO_OUTPUTS
    Macaron_IndentOS_Ex(positionOS, normalOS, tangentOS, uv6, uvMain, updateNormals, outShadow, unusedPosHand, unusedSmoothWS);
}

// Per-pixel evaluation for blush, crease shading, and proximity hand shadow (eliminates coarse polygon banding).
void MCR_IndentEvalFS(
    float3 origPosWS,
    float3 smoothWS,
    int vertexHand,
    float2 uvMain,
    out float outPress,
    out float outSlope,
    out float outShadow)
{
    outPress = 0.0;
    outSlope = 0.0;
    outShadow = 0.0;
    [branch]
    if(!MCR_IndentActive()) return;

    int count = MCR_INDENT_COUNT_FS(origPosWS);
    [branch]
    if(MCR_INDENT_NO_CONTACT_FS(count, origPosWS)) return;

    float mask = MCR_IndentSampleMask(uvMain);
    [branch]
    if(mask <= 0.0001) return;

    float3 selfCol0 = _VRChatContact_Transforms_MCR_Indent[MCR_INDENT_SELF_INDEX]._m00_m10_m20;
    float selfScale = max(sqrt(max(dot(selfCol0, selfCol0), MCR_EPS)), 0.05);
    MCR_INDENT_LOCAL(origPosWS)
    float softMargin = max(MCR_IndentSoftnessAt(uvMain, MCR_INDENT_SOFTNESS), 0.001) * selfScale;
    float maxDepth = max(MCR_INDENT_DEPTH, 0.0) * selfScale;
    float shadowRangeScale = max(MCR_INDENT_SHADOW_RANGE, 0.5);
    int selfPid = asint(_VRChatContact_Data_MCR_Indent[MCR_INDENT_SELF_INDEX].x);
    bool excludeOwn = _MCR_IndentExcludeOwnHands > 0.5;

    float pressProd = 1.0;
    float slopeMax = 0.0;
    float shadowProd = 1.0;

    for(int i = 0; i < MCR_INDENT_MAX_LOOP; i++)
    {
        if(i >= count) break;

        uint tags = MCR_INDENT_TAGS(i);
        MCR_INDENT_NO_SOURCE(i, tags)
        int pid = MCR_INDENT_PLAYER(i);
        if(MCR_IndentShouldSkipSelf(tags, pid, selfPid, vertexHand, excludeOwn)) continue;

        MCR_INDENT_REACH(max(shadowRangeScale, 1.0))
        float radius, h, dAxis, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar;
        float3 latVec;
        bool inside = MCR_IndentContactTerms(
            i, origPosWS, smoothWS, softMargin, maxDepth,
            radius, h, dAxis, latVec, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar);

        if(dAxis < 1e5)
        {
            float shadowFront = smoothstep(-0.45 * radius, 0.20 * radius, h);
            float rShadow = max((radius + softMargin) * shadowRangeScale, MCR_TINY);
            float rs = saturate(dAxis / rShadow);
            float us = 1.0 - rs;
            float ws = us * us * (3.0 - 2.0 * us) * shadowFront;
            shadowProd *= (1.0 - ws);
        }

        if(inside && u_i > 0.0)
        {
            pressProd *= (1.0 - clamp(u_i, 0.0, 0.9999));
            float slopeCue = saturate(3.2 * u_i * (1.0 - u_i) * (1.0 - tLat) + 0.55 * u_i);
            slopeMax = max(slopeMax, slopeCue);
        }
    }

    float amt = saturate(MCR_INDENT_AMOUNT) * mask;
    outPress = saturate((1.0 - pressProd) * amt);
    MCR_INDENT_PRESS_FS(slopeMax)
    outSlope = saturate(slopeMax * mask);
    outShadow = saturate((1.0 - shadowProd) * amt);
}

// Per-fragment thread-local cache populated at BEFORE_ANISOTROPY and read at BEFORE_FOG (zero duplicate contact loops).
static float3 mcrIndentCachedFS = float3(0.0, 0.0, 0.0);
static bool mcrIndentHasCachedFS = false;

// Applies minimal-arc proper rotation R(s -> sPrime) in SO(3) (det = +1, cancellation-free incremental quaternion/Rodrigues form).
// Guarded for near-identity (c > 0.999999) and antipodal 180-deg singularity (c < -0.9999 via unit antiAxis _|_ s).
float3 MCR_IndentApplyRotation(float3 v, float c, float3 rotK, float invOnePlusC, float3 antiAxis)
{
    if(c > 0.999999) return v;
    if(c < -0.9999) return antiAxis * (2.0 * dot(antiAxis, v)) - v;
    float3 kv = cross(rotK, v);
    return v + kv + cross(rotK, kv) * invOnePlusC;
}

#if defined(LIL_COMMON_INCLUDED)
// Analytical per-pixel contact evaluation at BEFORE_ANISOTROPY (Plan C):
// 1) Evaluates (press, slope, shadow) in a single O(N) contact loop on unpressed origPosWS and caches them for BEFORE_FOG,
// 2) Computes exact O(N) smooth-union bowl gradient + C1-continuous bulge-ring gradient across tLat in (0.65, 1.35),
// 3) Rotates fd.N, fd.origN, and fd.TBN[0..2] by minimal-arc SO(3) rotation R(s -> sPrime) and refreshes derived fd vectors.
void MCR_IndentEvalFS_Full(inout lilFragData fd, float4 indentPosHand, float3 indentSmoothWS)
{
    mcrIndentCachedFS = float3(0.0, 0.0, 0.0);
    mcrIndentHasCachedFS = true;

    [branch]
    if(!MCR_IndentActive()) return;
    MCR_INDENT_SHARE_FS(indentPosHand.w)

    int count = MCR_INDENT_COUNT_FS(indentPosHand.xyz);
    [branch]
    if(MCR_INDENT_NO_CONTACT_FS(count, indentPosHand.xyz)) return;

    float mask = MCR_IndentSampleMask(fd.uvMain);
    [branch]
    if(mask <= 0.0001) return;

    int vertexHand = (indentPosHand.w > 0.5) ? 1 : ((indentPosHand.w < -0.5) ? -1 : 0);
    float sLen2 = dot(indentSmoothWS, indentSmoothWS);
    float oLen2 = dot(fd.origN, fd.origN);
    float3 fallbackN = oLen2 > 1e-12 ? fd.origN * rsqrt(oLen2) : float3(0.0, 1.0, 0.0);
    float3 smoothWS = sLen2 > 1e-12 ? indentSmoothWS * rsqrt(sLen2) : fallbackN;
    float3 origPosWS = indentPosHand.xyz;

    float3 selfCol0 = _VRChatContact_Transforms_MCR_Indent[MCR_INDENT_SELF_INDEX]._m00_m10_m20;
    float selfScale = max(sqrt(max(dot(selfCol0, selfCol0), MCR_EPS)), 0.05);
    MCR_INDENT_LOCAL(origPosWS)
    float softMargin = max(MCR_IndentSoftnessAt(fd.uvMain, MCR_INDENT_SOFTNESS), 0.001) * selfScale;
    float maxDepth = max(MCR_INDENT_DEPTH, 0.0) * selfScale;
    float shadowRangeScale = max(MCR_INDENT_SHADOW_RANGE, 0.5);
    int selfPid = asint(_VRChatContact_Data_MCR_Indent[MCR_INDENT_SELF_INDEX].x);
    bool excludeOwn = _MCR_IndentExcludeOwnHands > 0.5;
    float normalStr = max(MCR_INDENT_NORMALS, 0.0);
    bool evalNormals = (normalStr > 0.0001) && (maxDepth > 1e-7);
    bool useBulge = evalNormals && (MCR_INDENT_BULGE > 0.0001);
    float invMaxDepth = 1.0 / max(maxDepth, MCR_TINY);

    float pressProd = 1.0;
    float slopeMax = 0.0;
    float shadowProd = 1.0;
    float3 gradW_WS = float3(0.0, 0.0, 0.0);
    float bulgeProd = 1.0;
    float3 bulgeGradWS = float3(0.0, 0.0, 0.0);

    for(int i = 0; i < MCR_INDENT_MAX_LOOP; i++)
    {
        if(i >= count) break;

        uint tags = MCR_INDENT_TAGS(i);
        MCR_INDENT_NO_SOURCE(i, tags)
        int pid = MCR_INDENT_PLAYER(i);
        if(MCR_IndentShouldSkipSelf(tags, pid, selfPid, vertexHand, excludeOwn)) continue;

        MCR_INDENT_REACH(max(shadowRangeScale, 1.0))
        float radius, h, dAxis, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar;
        float3 latVec;
        bool inside = MCR_IndentContactTerms(
            i, origPosWS, smoothWS, softMargin, maxDepth,
            radius, h, dAxis, latVec, penSoft, funnelR, tLat, frontGate, reach3D, u_i, gLatScalar);

        if(dAxis < 1e5)
        {
            float shadowFront = smoothstep(-0.45 * radius, 0.20 * radius, h);
            float rShadow = max((radius + softMargin) * shadowRangeScale, MCR_TINY);
            float rs = saturate(dAxis / rShadow);
            float us = 1.0 - rs;
            float ws = us * us * (3.0 - 2.0 * us) * shadowFront;
            shadowProd *= (1.0 - ws);
        }

        if(inside && u_i > 0.0)
        {
            float oneMinusU = 1.0 - clamp(u_i, 0.0, 0.9999);
            if(evalNormals)
            {
                float3 g_i = latVec * (gLatScalar * (penSoft * invMaxDepth) * frontGate * reach3D);
                // Exact O(N) smooth-union product-rule gradient (algebraically identical to prefix*suffix sum, zero indexable arrays).
                gradW_WS = gradW_WS * oneMinusU + pressProd * g_i;
            }
            pressProd *= oneMinusU;
            float slopeCue = saturate(3.2 * u_i * (1.0 - u_i) * (1.0 - tLat) + 0.55 * u_i);
            slopeMax = max(slopeMax, slopeCue);
        }

        // Volume-preserving bulge-ring gradient across the full ring tLat in (0.65, 1.35), independent of inside (tLat < 1.0)
        // so gradD_WS is strictly C1-continuous across tLat == 1.0 (zero ddx(fd.N) / GSAA / Skin geoVar ring artifacts).
        if(useBulge && penSoft > 0.0 && frontGate > 0.0001 && reach3D > 0.0001 && tLat > 0.65 && tLat < 1.35)
        {
            float tB = saturate((tLat - 0.65) / 0.7);
            float omt = 1.0 - tB;
            float depthFrac = penSoft * invMaxDepth;
            float b = clamp(16.0 * tB * tB * omt * omt * depthFrac * frontGate * reach3D, 0.0, 0.9999);
            float dbdt = 32.0 * tB * omt * (1.0 - 2.0 * tB);
            float dbdtLat = dbdt / 0.7;
            float divF = max(funnelR * funnelR * max(tLat, MCR_EPS), 1e-10);
            float3 gB = latVec * ((dbdtLat * depthFrac * frontGate * reach3D) / divF);
            bulgeGradWS = bulgeGradWS * (1.0 - b) + bulgeProd * gB;
            bulgeProd *= (1.0 - b);
        }
    }

    float W = saturate(1.0 - pressProd);
    float amt = saturate(MCR_INDENT_AMOUNT) * mask;
    float outPress = saturate(W * amt);
    MCR_INDENT_PRESS_FS(slopeMax)
    float outSlope = saturate(slopeMax * mask);
    float outShadow = saturate((1.0 - shadowProd) * amt);
    mcrIndentCachedFS = float3(outPress, outSlope, outShadow);

    if((!evalNormals && !MCR_INDENT_PRESS_TURNS) || amt <= 1e-6) return;

    float bulgeSum = saturate(1.0 - bulgeProd);
    float3 gradD_WS = (maxDepth * amt) * gradW_WS;
    if(useBulge && (bulgeSum > 0.0 || dot(bulgeGradWS, bulgeGradWS) > 0.0))
    {
        float bulgeCoeff = min(saturate(MCR_INDENT_BULGE) * 0.3638, 0.25);
        gradD_WS += (maxDepth * amt * bulgeCoeff) * (bulgeSum * gradW_WS - (1.0 - W) * bulgeGradWS);
    }
    gradD_WS *= normalStr;

    // Project onto tangent plane of smooth geometric base normal s and soft-clamp slope (<= ~33 deg).
    float3 gradTanWS = gradD_WS - smoothWS * dot(gradD_WS, smoothWS);
    float g2 = dot(gradTanWS, gradTanWS);
    if(g2 <= 1e-12 && !MCR_INDENT_PRESS_TURNS) return;

    gradTanWS *= rsqrt(1.0 + g2 / 0.4225);
    float3 sPrime = normalize(MCR_INDENT_TILTED(smoothWS, gradTanWS, fallbackN));
    MCR_INDENT_OWN(smoothWS, fallbackN)
    MCR_INDENT_PRESS_TURN_FS(sPrime)

    float c = dot(smoothWS, sPrime);
    if(c > 0.999999) return;

    float3 rotK = float3(0.0, 0.0, 0.0);
    float invOnePlusC = 0.0;
    float3 antiAxis = float3(1.0, 0.0, 0.0);
    if(c < -0.9999)
    {
        float3 refAxis = abs(smoothWS.z) < 0.9 ? float3(0.0, 0.0, 1.0) : float3(1.0, 0.0, 0.0);
        antiAxis = normalize(cross(smoothWS, refAxis));
    }
    else
    {
        rotK = cross(smoothWS, sPrime);
        invOnePlusC = 1.0 / (1.0 + c);
    }

    float3 rotN = MCR_IndentApplyRotation(fd.N, c, rotK, invOnePlusC, antiAxis);
    float nLen2 = dot(rotN, rotN);
    if(nLen2 > 1e-12) fd.N = rotN * rsqrt(nLen2);

    float3 rotOrigN = MCR_IndentApplyRotation(fd.origN, c, rotK, invOnePlusC, antiAxis);
    float onLen2 = dot(rotOrigN, rotOrigN);
    if(onLen2 > 1e-12) fd.origN = rotOrigN * rsqrt(onLen2);

    float3 tbn0 = MCR_IndentApplyRotation(fd.TBN[0], c, rotK, invOnePlusC, antiAxis);
    float3 tbn1 = MCR_IndentApplyRotation(fd.TBN[1], c, rotK, invOnePlusC, antiAxis);
    float3 tbn2 = MCR_IndentApplyRotation(fd.TBN[2], c, rotK, invOnePlusC, antiAxis);
    fd.TBN = float3x3(tbn0, tbn1, tbn2);

    fd.ln = dot(fd.L, fd.N);
    fd.nvabs = abs(dot(fd.N, fd.V));
#if defined(LIL_GEM)
    fd.nv = fd.nvabs;
#else
    fd.nv = saturate(dot(fd.N, fd.V));
#endif
    fd.uvRim = float2(fd.nvabs, fd.nvabs);
    fd.uvMat = mul(fd.cameraMatrix, fd.N).xy * 0.5 + 0.5;
    fd.reflectionN = fd.N;
    fd.matcapN = fd.N;
    fd.matcap2ndN = fd.N;
}
#endif // LIL_COMMON_INCLUDED
#endif // _MCR_INDENT_ON

#endif // MCR_INDENT_INCLUDED
