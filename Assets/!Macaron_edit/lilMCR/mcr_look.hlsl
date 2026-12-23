#ifndef MCR_LOOK_INCLUDED
#define MCR_LOOK_INCLUDED
// Procedural patterns of the "Other" section: manga halftone and water droplets. No texture is read.
// Shared by the forward pass (custom_insert.hlsl) and lilMCR PCSS (halftone of the cast shadow), so both draw the same
// dots at the same place. No material property and no derivative is read here, and both VR eyes get the same answer for
// the same surface point (MCR_ToneView uses the point between the eyes).
//
// Even size: how many meters one UV unit covers is known from the screen derivatives (MCR_LookMeter), so a pattern drawn
// in UV space keeps one size in meters on every mesh and body part. Tilings are powers of two: the two nearest ones are
// nested (every center of the coarse one is also a center of the fine one), so where the UV density changes the old dots
// stay in place while new ones grow in the gaps.

float2 MCR_LookHash2(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yzx + 33.33);
    return frac((q.xx + q.yz) * q.zy);
}

float3 MCR_LookHash3(float2 p)
{
    float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    q += dot(q, q.yxz + 33.33);
    return frac((q.xxy + q.yzz) * q.zyx);
}

float MCR_LookHash(float2 p)
{
    float3 q = frac(p.xyx * 0.1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

// Meters covered by one UV unit (geometric mean of both axes). Constant on a flat triangle for any camera.
float MCR_LookMeter(float3 dpx, float3 dpy, float2 dux, float2 duy)
{
    return sqrt(length(cross(dpx, dpy)) / max(abs(dux.x * duy.y - dux.y * duy.x), 1e-12));
}

//------------------------------------------------------------------------------------------------------------------------------
// Halftone
//   kind : 0 dots, 1 lines, 2 cross lines, 3 diamonds, 4 waves, 5 hand-drawn hatching, 6 speckles, 7 stars

// Line centered on every integer of x; w = covered fraction.
float MCR_ToneLine(float x, float w, float aa)
{
    return 1.0 - smoothstep(w - aa, w + aa, abs(frac(x + 0.5) - 0.5) * 2.0);
}

// Coverage of one tiling. p is in cells with the centers on integers, sh = darkness 0..1, aa = half width of the soft
// edge in cells, oct = size of a cell in cells of the base tiling (keeps random values attached to their line / cell).
float MCR_ToneOctave(int kind, float2 p, float sh, float aa, float oct, float bend)
{
    float m = 0.0;
    float2 g = frac(p + 0.5) - 0.5;
    // Real branches: without them every style is computed for every pixel.
    [branch]
    if(kind == 0)
    {
        m = 1.0 - smoothstep(-aa, aa, length(g) - sqrt(sh) * 0.62);
    }
    else [branch] if(kind == 1)
    {
        m = MCR_ToneLine(p.x, sh * 0.85, aa);
    }
    else [branch] if(kind == 2)
    {
        m = max(MCR_ToneLine(p.x, min(sh * 1.1, 0.55), aa), MCR_ToneLine(p.y, saturate(sh - 0.35), aa) * saturate(sh * 8.0 - 2.8));
    }
    else [branch] if(kind == 3)
    {
        m = 1.0 - smoothstep(-aa, aa, abs(g.x) + abs(g.y) - sqrt(sh) * 0.74);
    }
    else [branch] if(kind == 4)
    {
        m = MCR_ToneLine(p.y + bend, sh * 0.85, aa);
    }
    else [branch] if(kind == 5)
    {
        float j = MCR_LookHash(float2(floor(p.y + 0.5) * oct * 7.3, 3.0));
        float gap = abs(frac(p.x * 0.16 + j * 7.0) - 0.5) * 2.0 - (1.0 - sh) * 0.30;
        float brush = smoothstep(0.0, 0.20, gap);
        m = MCR_ToneLine(p.y, sh * (0.65 + 0.5 * j) * brush, aa) * step(0.02, brush);
    }
    else [branch] if(kind == 6)
    {
        float2 q = p * 1.6;
        float2 r = MCR_LookHash2(floor(q) + oct * 17.0);
        float radius = (0.16 + 0.30 * r.x) * sqrt(sh) * 1.25;
        m = 1.0 - smoothstep(-aa, aa, length(frac(q) - 0.5 - (r - 0.5) * (1.0 - 2.0 * min(radius, 0.5))) - radius);
    }
    else
    {
        float a = atan2(g.x, -g.y) * (5.0 / 6.28318531);
        a = abs(frac(a + 0.5) - 0.5) * 2.0;
        m = 1.0 - smoothstep(-aa, aa, length(g) * (0.72 + 0.55 * a) - sqrt(sh) * 0.56);
    }
    return m * saturate(sh * 20.0);     // a center that is only starting to grow fades in instead of popping
}

// Halftone Density: the centers move closer together or apart (divide the size by it) while a dot keeps its size, so the
// covered part changes with it: dots by the square, lines in proportion. Gaps stay open up to a high density.
float MCR_ToneShade(int kind, float sh, float density)
{
    bool lines = kind == 1 || kind == 2 || kind == 4 || kind == 5;
    return min(sh * (lines ? density : density * density), max(sh, 0.8));
}

// Where a surface point lies on a sheet of screen tone that faces the viewer, in meters: x to the right, y up. Lines keep
// one direction on every face and body part, whatever the UV layout, like tone film laid over a drawing.
//   - The sheet passes through "anchor" (the origin of the mesh) and is upright in the world: the pattern goes along with
//     the avatar, and turning or tilting the head does not move it.
//   - Stereographic, so angles stay true and nothing stretches beside the viewer (own hands in first person).
//   - perPixel = change of the result over one screen pixel (dpx, dpy = screen derivatives of positionWS).
//   mirrorMode / mirrorPos = _VRChatMirrorMode / _VRChatMirrorCameraPos: a mirror draws the eyes with separate cameras.
float2 MCR_ToneView(float3 positionWS, float3 anchor, float3 dpx, float3 dpy, float mirrorMode, float3 mirrorPos, out float perPixel)
{
    #if defined(USING_STEREO_MATRICES)
        float3 eye = 0.5 * (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]);
        float4x4 view = unity_StereoMatrixV[0];
    #else
        float3 eye = _WorldSpaceCameraPos;
        float4x4 view = LIL_MATRIX_V;
    #endif
    float3 toAnchor = anchor - eye;
    float3 shift = mirrorPos - eye;
    // Only a point near this camera can be the middle of the eyes.
    if(mirrorMode > 0.5 && dot(shift, shift) < 0.04 * dot(toAnchor, toAnchor))
    {
        eye = mirrorPos;
        toAnchor = anchor - eye;
    }
    bool ortho = unity_OrthoParams.w > 0.5;
    float3 forward = ortho ? -view._m20_m21_m22 : toAnchor / max(length(toAnchor), 1e-3);
    // Distance at which the size in meters is exact. Height counts less: the origin is mostly at the hips, and a viewer in
    // front of the face is closer to the face than to the hips.
    float reach = max(length(toAnchor * float3(1.0, 0.6, 1.0)), 1e-3);

    // Upright in the world. Looking down on the anchor (own body in first person) "up" says nothing: there the sheet
    // turns with the camera instead.
    float3 right = float3(forward.z, 0.0, -forward.x);
    float side = length(right);
    right = lerp(float3(view._m00, 0.0, view._m02), right / max(side, 1e-4), smoothstep(0.2, 0.6, side));
    right -= forward * dot(right, forward);
    right /= max(length(right), 1e-4);
    float3 up = cross(forward, right);

    float3 ray = positionWS - (ortho ? anchor : eye);
    float dist = max(length(ray), 1e-4);
    float3 dir = ortho ? forward : ray / dist;
    float3 flatX = cross(dpx, dir);
    float3 flatY = cross(dpy, dir);
    perPixel = sqrt(max(dot(flatX, flatX), dot(flatY, flatY))) * (ortho ? 1.0 : reach / dist);
    float2 p = float2(dot(ray, right), dot(ray, up));
    return ortho ? p : p * (2.0 * reach / (dist * max(1.0 + dot(dir, forward), 0.02)));
}

// Less Shadow / Edge Gradient: how much of the shade is left 0..1 on a side turned away from the light.
//   depth = 0 at the edge of the shade, 1 opposite the light. "less" moves the edge into the shade, "soft" is the distance
//   over which the dots then grow to full size.
float MCR_ToneFade(float depth, float less, float soft)
{
    return smoothstep(less, less + max(soft, 0.02), depth);
}

// Halftone coverage 0..1 of a surface point.
//   uv = mesh UV (or the point on the sheet of MCR_ToneView in cells, then meter = size), angle in radians, meter = MCR_LookMeter, size = distance between two centers in meters,
//   sh = darkness 0..1, uvPerPixel = UV change over one screen pixel.
// Where the pattern gets too small on screen it turns into its plain average, so it cannot shimmer.
float MCR_Halftone(int kind, float2 uv, float angle, float meter, float size, float sh, float uvPerPixel)
{
    float level = clamp(log2(max(meter / size, 1e-6)), -8.0, 16.0);
    float lower = floor(level);
    float cellsPerPixel = uvPerPixel * exp2(level);
    float scale = exp2(lower);
    // Mostly one clean tiling (cells of 0.77 to 1.3 times the size), the two mixed only in between.
    float f = smoothstep(0.35, 0.65, level - lower);
    float flatten = smoothstep(0.30, 0.60, cellsPerPixel);
    if(flatten >= 1.0) return sh;

    // Dots, lines and cross lines start at 45 degrees, as printed manga screens do.
    float turn = angle + (kind <= 2 ? 0.785398163 : 0.0);
    float cs = cos(turn);
    float sn = sin(turn);
    float2 p = float2(uv.x * cs - uv.y * sn, uv.x * sn + uv.y * cs) * scale;
    float aa = max(uvPerPixel * scale * 1.6, 0.03);

    float bend = kind == 4 ? lerp(0.22 * sin(p.x * 3.14159265), 0.11 * sin(p.x * 6.28318531), f) : 0.0;
    // Darkness given to the coarse and the fine tiling, chosen so the average stays the same while f goes 0..1.
    float coarse;
    float fine = sh * f;
    if(kind == 5)
    {
        // Broken strokes: the gaps of the two tilings are at different places, so the coarse one fades out completely.
        float fill = 1.0 + 1.33 * f * (1.0 - f);
        coarse = sh * (1.0 - f) * fill;
        fine *= fill;
    }
    else if(kind == 6) coarse = sh * (1.0 - f);
    else if(kind == 1 || kind == 2 || kind == 4) coarse = sh * (1.0 - 0.5 * f);
    else coarse = sh * (1.0 - 0.75 * f);

    // A loop keeps one copy of the code. Away from the change of tiling one round is enough: at f = 1 the fine tiling
    // already contains the coarse one (except for cross lines, and for stars, whose tips reach into the next cell).
    float m = 0.0;
    int last = f > 0.0 ? 1 : 0;
    [loop]
    for(int i = f < 1.0 || kind == 2 || kind == 7 ? 0 : 1; i <= last; i++)
    {
        float k = i + 1.0;
        m = max(m, MCR_ToneOctave(kind, p * k, i == 0 ? coarse : fine, aa * k, 1.0 / (k * scale), bend * k));
    }
    return lerp(m, sh, flatten);
}

//------------------------------------------------------------------------------------------------------------------------------
// Water droplets

// Running drops: vertical lanes, one drop per cell of a lane.
//   side = position across the lanes, height = height in meters along world up, dens = lanes per meter,
//   travel = distance in meters a drop has run down, tight = how much narrower than usual the lanes are (>= 1),
//   pixel = size of a pixel in meters.
// xy = slope of the water surface (across, up), z = coverage.
// height + travel is what decides where a drop is: as travel only grows, a drop can only move down. The stick-slip term
// changes the speed by less than 63%, so a drop never stops or climbs.
// One layer only: the size varies from drop to drop (many small, few large) instead of stacking layers.
// A drop and its trail are one body of water: a round front, then a long neck in which width and thickness both shrink
// to those of the trail. Outline and slope are continuous everywhere, so there is no bead sitting on the end of the trail.
// The outline swells and thins with the height, differently on both sides; the old end of the trail breaks up into beads.
#define MCR_DROP_LANE_CELL 0.30     // drops per lane width of height
float3 MCR_DropLane(float side, float height, float dens, float tight, float amount, float travel, float seed, float pixel)
{
    float u = side * dens + seed;
    float lane = floor(u);
    float2 r = MCR_LookHash2(float2(lane, seed + 1.3));
    float phase = travel * dens * MCR_DROP_LANE_CELL * (0.52 + 0.96 * r.x);
    phase += 0.10 * sin(6.28318531 * phase + r.y * 6.28318531);
    float h = height * dens * MCR_DROP_LANE_CELL + r.y * 13.0 + phase;
    float cell = floor(h);
    float3 q = MCR_LookHash3(float2(lane + seed * 3.1, cell - seed * 5.7));
    float3 o = float3(0.0, 0.0, 0.0);
    // Real branches: most pixels are in an empty cell or beside the drop, and their neighbors are too.
    [branch]
    if(q.z <= amount)
    {
        float radius = min((0.09 + 0.22 * q.y * q.y * q.y) * tight, 0.38);
        // Drop, offset and wiggle together stay inside the lane.
        float bend = min((0.5 - radius) * 4.7, 1.0);
        float wiggle = 0.16 * sin(height * dens * 1.7 + r.x * 6.28318531) + 0.05 * sin(height * dens * 4.3 + r.y * 6.28318531);
        float x = u - lane - 0.5 - (q.x - 0.5) * 2.0 * max(0.29 - radius, 0.0) - wiggle * bend;
        [branch]
        if(abs(x) < radius)             // neither the drop nor its trail is wider
        {
            // Lane widths above the widest place of the drop; the front below it is 1.2 radii long and stays in the cell.
            float y = (h - cell - 0.15) / MCR_DROP_LANE_CELL;
            float up = max(y, 0.0) / radius;
            float neck = saturate(up / 4.5);
            neck = neck * neck * (3.0 - 2.0 * neck);
            float end = saturate(y * (MCR_DROP_LANE_CELL / 0.85));                      // 1 = upper end of the trail
            float swell = sin(height * dens * 9.0 + q.x * 40.0 + (x > 0.0 ? 1.9 : 0.0) + 1.5 * sin(height * dens * 3.7 + q.y * 30.0));
            float width = radius * lerp(0.88 + 0.12 * swell, (0.34 + 0.13 * swell) * saturate(1.15 - end - 0.9 * end * swell), neck);
            float2 d = float2(x / max(width, 1e-4), min(y, 0.0) / (radius * 1.2));
            float l = length(d);
            float thick = lerp(1.0, 0.45, neck);
            o.x = d.x * thick;
            o.y = d.y + neck * (1.0 - neck) * saturate(1.0 - d.x * d.x);                // the neck slopes up into the trail
            o.z = saturate((1.0 - l) * width / max(pixel * dens * 1.5, 1e-5)) * (1.0 - smoothstep(0.6, 1.0, end));
        }
    }
    return o;
}

// Running drops. p = position in meters (world axes, relative to the avatar), n = surface normal, axisA = a horizontal
// unit vector as (x, z). xyz = slope of the water surface (world), w = coverage. Down is world down (-y).
// Surfaces close to horizontal have no "down" to run to: nothing there.
// amount up to 1 = part of the places that have a drop, above 1 = the places move closer together (same cost).
float4 MCR_DropFlow(float3 p, float3 n, float2 axisA, float size, float amount, float travel, float pixel)
{
    // Lanes are laid out on the vertical plane that faces the surface most. Next to the switch between the two planes the
    // drops fade out, so none is cut.
    float2 axisB = float2(axisA.y, -axisA.x);
    float turn = abs(dot(n.xz, axisB)) - abs(dot(n.xz, axisA));
    float2 axis = turn > 0.0 ? axisA : axisB;
    float slope = smoothstep(0.30, 0.65, sqrt(saturate(1.0 - n.y * n.y))) * smoothstep(0.0, 0.06, abs(turn));
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    [branch]
    if(slope > 0.0)
    {
        float tight = sqrt(max(amount, 1.0));
        float3 s = MCR_DropLane(dot(p.xz, axis), p.y, 0.5 * tight / size, tight, amount, travel, turn > 0.0 ? 0.0 : 9.0, pixel);
        o = float4(axis.x * s.x, s.y, axis.y * s.x, s.z * slope);
    }
    return o;
}

// Beads that stay in place, of one size in meters whatever the UV stretch. The derivatives give the
// world vector of an offset in UV. xyz = slope of the water surface (world), w = coverage.
// On a steep surface a bead sags: narrower above, fuller below. Every bead is three blobs of random size and place that
// flow together like water does, so none is a plain circle; a blob that ends up too far away stays a small drop beside it.
// Some areas get more beads than others.
// One tiling: the power of two whose cell is 0.68 to 1.36 times the wanted width. The chance of a bead follows the area of
// the cell, so the number of beads per area stays the same; right where the tiling changes, the beads shrink away.
// A higher amount fills more of the cells; from 0.6 on the cells get smaller instead, so there are always empty ones and
// the grid does not show. That factor is the same for the whole material, so it stays out of the choice of the tiling: the
// places where the tiling changes do not depend on the amount. The cost is the same for every amount.
float4 MCR_DropBeads(float2 uv, float3 dpx, float3 dpy, float2 dux, float2 duy, float meter, float size, float amount, float pixel)
{
    float cell = size * 1.5;
    float more = max(amount * 1.6, 1.0);
    float level = clamp(log2(max(meter / (cell * 0.68), 1e-6)), -8.0, 16.0);
    float lower = floor(level);
    float f = level - lower;
    float scale = exp2(lower) * sqrt(more);
    float width = 0.68 * exp2(f);                   // of this cell, before "more"
    float2 g = uv * scale;
    g.y += 0.4 * sin(g.x * 0.83 + 0.6);             // wavy rows, shifted against each other: no lines to see
    g.x += frac(floor(g.y) * 0.618034);
    float2 id = floor(g);
    float3 r = MCR_LookHash3(id + scale * 0.37);
    // Chance of a bead in this cell. One that barely made it is smaller: the chance follows the UV density, which differs from
    // triangle to triangle, and a bead that lies on such an edge must not be cut in half.
    float chance = 1.25 * amount * width * width * (0.35 + 1.3 * MCR_LookHash(floor(id * 0.3333) + 7.7)) / more;
    // Many small ones, few large ones. A bead with its blobs reaches 1.6 radii.
    float radius = min(size * (0.12 + 0.40 * r.x * r.x), 0.30 * meter / scale) * smoothstep(0.0, 0.03, min(f, 1.0 - f))
        * saturate(4.0 - 4.0 * r.z / max(chance, 1e-4));
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    [branch]
    if(radius > 0.0)
    {
        float room = max(0.5 - 1.6 * radius * scale / meter, 0.0);
        float2 off = (g - id - 0.5 - (r.xy * 2.0 - 1.0) * room) / scale;
        float det = dux.x * duy.y - dux.y * duy.x;
        float inv = abs(det) > 1e-12 ? 1.0 / (det * radius) : 0.0;
        float3 tu = (dpx * duy.y - dpy * dux.y) * inv;      // world vectors of one UV unit, in radii
        float3 tv = (dpy * dux.x - dpx * duy.x) * inv;
        float3 d = tu * off.x + tv * off.y;
        [branch]
        if(inv != 0.0 && dot(d, d) < 2.56)
        {
            d.xz *= 1.0 + 0.3 * clamp(d.y, -1.0, 1.0);
            float3 k = MCR_LookHash3(id.yx + scale * 0.71 + 3.1);
            float2 turn;
            sincos(k.x * 6.28318531, turn.x, turn.y);
            float2 away = turn * (radius / meter);
            float r1 = 0.45 + 0.35 * k.y;
            float r2 = 0.25 + 0.40 * k.z;
            float3 d1 = (d - (tu * away.x + tv * away.y) * (0.40 + 0.40 * k.z)) / r1;
            float3 d2 = (d + (tu * (away.x * 0.6 - away.y * 0.8) + tv * (away.y * 0.6 + away.x * 0.8)) * (0.45 + 0.50 * k.y)) / r2;
            // Smooth maximum of the three domes, and the slope that belongs to it.
            float a = 1.0 - dot(d, d);
            float b = (1.0 - dot(d1, d1)) * r1;
            float h = saturate(0.5 + (a - b) * 0.7);
            a = lerp(b, a, h) + 0.71 * h * (1.0 - h);
            d = lerp(d1, d, h);
            b = (1.0 - dot(d2, d2)) * r2;
            h = saturate(0.5 + (a - b) * 0.7);
            a = lerp(b, a, h) + 0.71 * h * (1.0 - h);
            d = lerp(d2, d, h);
            o = float4(d * min(1.0, rsqrt(max(dot(d, d), 1e-6))), saturate(a * 0.35 * radius / max(pixel, 1e-6)));
        }
    }
    return o;
}

#endif
