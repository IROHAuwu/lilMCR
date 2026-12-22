#ifndef MCR_LOOK_INCLUDED
#define MCR_LOOK_INCLUDED
// Procedural patterns of the "Other" section: manga halftone and water droplets. No texture is read.
// Shared by the forward pass (custom_insert.hlsl) and lilMCR PCSS (halftone of the cast shadow), so both draw the same
// dots at the same place. Plain functions of their arguments: no material property, no derivative and no camera value is
// read here, so both VR eyes get the same answer for the same surface point.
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
    if(kind == 0)
    {
        m = 1.0 - smoothstep(-aa, aa, length(g) - sqrt(sh) * 0.62);
    }
    else if(kind == 1)
    {
        m = MCR_ToneLine(p.x, sh * 0.85, aa);
    }
    else if(kind == 2)
    {
        m = max(MCR_ToneLine(p.x, min(sh * 1.1, 0.55), aa), MCR_ToneLine(p.y, saturate(sh - 0.35), aa) * saturate(sh * 8.0 - 2.8));
    }
    else if(kind == 3)
    {
        m = 1.0 - smoothstep(-aa, aa, abs(g.x) + abs(g.y) - sqrt(sh) * 0.74);
    }
    else if(kind == 4)
    {
        m = MCR_ToneLine(p.y + bend, sh * 0.85, aa);
    }
    else if(kind == 5)
    {
        float j = MCR_LookHash(float2(floor(p.y + 0.5) * oct * 7.3, 3.0));
        float gap = abs(frac(p.x * 0.16 + j * 7.0) - 0.5) * 2.0 - (1.0 - sh) * 0.30;
        float brush = smoothstep(0.0, 0.20, gap);
        m = MCR_ToneLine(p.y, sh * (0.65 + 0.5 * j) * brush, aa) * step(0.02, brush);
    }
    else if(kind == 6)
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

// Halftone coverage 0..1 of a surface point.
//   uv = mesh UV, angle in radians, meter = MCR_LookMeter, size = distance between two centers in meters,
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

    float m = MCR_ToneOctave(kind, p, coarse, aa, 1.0 / scale, bend);
    if(f > 0.0) m = max(m, MCR_ToneOctave(kind, p * 2.0, fine, aa * 2.0, 0.5 / scale, bend * 2.0));
    return lerp(m, sh, flatten);
}

//------------------------------------------------------------------------------------------------------------------------------
// Water droplets

// One layer of running drops: vertical lanes, one drop per cell of a lane.
//   side = position across the lanes, height = height in meters along world up, dens = lanes per meter,
//   travel = distance in meters a drop has run down.
// xy = normal push (across, up), z = coverage.
// height + travel is what decides where a drop is: as travel only grows, a drop can only move down. The stick-slip term
// changes the speed by less than 63%, so a drop never stops or climbs.
#define MCR_DROP_LANE_CELL 0.30     // drops per lane width of height
float3 MCR_DropLane(float side, float height, float dens, float amount, float travel, float seed)
{
    float u = side * dens + seed;
    float lane = floor(u);
    float2 r = MCR_LookHash2(float2(lane, seed + 1.3));
    float phase = travel * dens * MCR_DROP_LANE_CELL * (0.52 + 0.96 * r.x);
    phase += 0.10 * sin(6.28318531 * phase + r.y * 6.28318531);
    float h = height * dens * MCR_DROP_LANE_CELL + r.y * 13.0 + phase;
    float cell = floor(h);
    float fy = h - cell;
    float2 q = MCR_LookHash2(float2(lane + seed * 3.1, cell - seed * 5.7));
    float3 o = float3(0.0, 0.0, 0.0);
    // Real branches: most pixels are in an empty cell or beside the drop, and their neighbors are too.
    [branch]
    if(q.x <= amount)
    {
        float wiggle = 0.16 * sin(height * dens * 1.7 + r.x * 6.28318531) + 0.05 * sin(height * dens * 4.3 + r.y * 6.28318531);
        float x = u - lane - 0.5 - (q.y - 0.5) * 0.22 - wiggle;
        float radius = 0.13 + 0.08 * q.y;
        [branch]
        if(abs(x) < radius)             // neither the drop nor its trail is wider
        {
            float life = smoothstep(0.0, 0.08, fy) * smoothstep(1.0, 0.9, fy);
            float tail = fy - 0.22;     // above the drop: the wet trail it leaves
            float dy = tail / MCR_DROP_LANE_CELL;
            float2 d = float2(x, dy * (dy > 0.0 ? 0.62 : 1.0)) / radius;
            float l2 = dot(d, d);
            if(l2 < 1.0) o = float3(d * 0.9, smoothstep(0.0, 0.4, sqrt(1.0 - l2)) * life);
            float a = x / max(radius * 0.62 * (1.0 - smoothstep(0.0, 0.72, tail)), 1e-3);
            float m = tail > 0.0 ? sqrt(saturate(1.0 - a * a)) * 0.55 * life : 0.0;
            if(m > o.z) o = float3(a * 0.7, 0.0, m);
        }
    }
    return o;
}

float3 MCR_DropLanes(float side, float height, float dens, float amount, float travel, float seed)
{
    float3 a = MCR_DropLane(side, height, dens, amount, travel, seed);
    float3 b = MCR_DropLane(side, height, dens * 1.9, amount * 0.8, travel * 1.2, seed + 5.0);
    b.z *= 0.9;
    return b.z > a.z ? b : a;
}

// Running drops. p = position in meters (world axes, relative to the avatar), n = surface normal, axisA = a horizontal
// unit vector, up = world up. xyz = normal push (world), w = coverage.
// Surfaces close to horizontal have no "down" to run to: nothing there.
float4 MCR_DropFlow(float3 p, float3 n, float3 axisA, float3 up, float size, float amount, float travel)
{
    float nu = dot(n, up);
    float slope = smoothstep(0.30, 0.65, sqrt(saturate(1.0 - nu * nu)));
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    float3 axisB = cross(up, axisA);
    float dens = 1.0 / (size * 3.5);
    float height = dot(p, up);
    // Lanes are laid out on the two vertical planes; a narrow zone between them draws both.
    float w = smoothstep(-0.10, 0.10, abs(dot(n, axisB)) - abs(dot(n, axisA)));
    [branch]
    if(slope > 0.0 && w > 0.0)
    {
        float3 s = MCR_DropLanes(dot(p, axisA), height, dens, amount, travel, 0.0);
        o = float4(axisA * s.x + up * s.y, s.z * w);
    }
    [branch]
    if(slope > 0.0 && w < 1.0)
    {
        float3 s = MCR_DropLanes(dot(p, axisB), height, dens, amount, travel, 9.0);
        s.z *= 1.0 - w;
        if(s.z > o.w) o = float4(axisB * s.x + up * s.y, s.z);
    }
    o.w *= slope;
    return o;
}

// Beads that stay in place, round in meters whatever the UV stretch. du / dv = world vectors of one UV unit.
// xyz = normal push (world), w = coverage.
float4 MCR_DropBeads(float2 uv, float3 du, float3 dv, float meter, float size, float amount)
{
    float cell = size * 1.5;
    float level = clamp(log2(max(meter / cell, 1e-6)), -8.0, 16.0);
    float lower = floor(level);
    float f = level - lower;
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    [unroll]
    for(int k = 0; k < 2; k++)
    {
        // The two tilings trade places by shrinking.
        float weight = k == 0 ? 1.0 - f : f;
        float scale = exp2(lower + float(k));
        float2 g = uv * scale;
        float2 id = floor(g);
        float2 r = MCR_LookHash2(id + scale * 0.37);
        float radius = cell * (0.10 + 0.24 * r.x * r.x) * sqrt(weight);
        [branch]
        if(radius > 0.0 && MCR_LookHash(id + scale * 0.11 + 5.3) <= amount)
        {
            float room = max(0.5 - radius * scale / meter, 0.0);
            float2 off = (g - id - 0.5 - (r - 0.5) * room) / scale;
            float3 d = (du * off.x + dv * off.y) / radius;
            float l2 = dot(d, d);
            if(l2 < 1.0)
            {
                float h = smoothstep(0.0, 0.35, sqrt(1.0 - l2));
                if(h > o.w) o = float4(d * 0.9, h);
            }
        }
    }
    return o;
}

#endif
