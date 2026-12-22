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
//   travel = distance in meters a drop has run down, tight = how much narrower than usual the lanes are (>= 1).
// xy = normal push (across, up), z = coverage.
// height + travel is what decides where a drop is: as travel only grows, a drop can only move down. The stick-slip term
// changes the speed by less than 63%, so a drop never stops or climbs.
// One layer only: the size varies from drop to drop (many small, few large) instead of stacking layers.
#define MCR_DROP_LANE_CELL 0.30     // drops per lane width of height
float3 MCR_DropLane(float side, float height, float dens, float tight, float amount, float travel, float seed)
{
    float u = side * dens + seed;
    float lane = floor(u);
    float2 r = MCR_LookHash2(float2(lane, seed + 1.3));
    float phase = travel * dens * MCR_DROP_LANE_CELL * (0.52 + 0.96 * r.x);
    phase += 0.10 * sin(6.28318531 * phase + r.y * 6.28318531);
    float h = height * dens * MCR_DROP_LANE_CELL + r.y * 13.0 + phase;
    float cell = floor(h);
    float fy = h - cell;
    float3 q = MCR_LookHash3(float2(lane + seed * 3.1, cell - seed * 5.7));
    float3 o = float3(0.0, 0.0, 0.0);
    // Real branches: most pixels are in an empty cell or beside the drop, and their neighbors are too.
    [branch]
    if(q.z <= amount)
    {
        float radius = min((0.11 + 0.18 * q.y * q.y) * tight, 0.40);
        // Drop, offset and wiggle together stay inside the lane.
        float bend = min((0.5 - radius) * 4.7, 1.0);
        float wiggle = 0.16 * sin(height * dens * 1.7 + r.x * 6.28318531) + 0.05 * sin(height * dens * 4.3 + r.y * 6.28318531);
        float x = u - lane - 0.5 - (q.x - 0.5) * 2.0 * max(0.29 - radius, 0.0) - wiggle * bend;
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

// Running drops. p = position in meters (world axes, relative to the avatar), n = surface normal, axisA = a horizontal
// unit vector as (x, z). xyz = normal push (world), w = coverage. Down is world down (-y).
// Surfaces close to horizontal have no "down" to run to: nothing there.
// amount up to 1 = part of the places that have a drop, above 1 = the places move closer together (same cost).
float4 MCR_DropFlow(float3 p, float3 n, float2 axisA, float size, float amount, float travel)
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
        float3 s = MCR_DropLane(dot(p.xz, axis), p.y, 0.5 * tight / size, tight, amount, travel, turn > 0.0 ? 0.0 : 9.0);
        o = float4(axis.x * s.x, s.y, axis.y * s.x, s.z * slope);
    }
    return o;
}

// Beads that stay in place, round and of one size in meters whatever the UV stretch. The derivatives give the
// world vector of an offset in UV. xyz = normal push (world), w = coverage.
// One tiling: the power of two whose cell is 0.68 to 1.36 times the wanted width. The chance of a bead follows the area of
// the cell, so the number of beads per area stays the same; right where the tiling changes, the beads shrink away.
// A higher amount fills more of the cells; from 0.6 on the cells get smaller instead, so there are always empty ones and
// the grid does not show. That factor is the same for the whole material, so it stays out of the choice of the tiling: the
// places where the tiling changes do not depend on the amount. The cost is the same for every amount.
float4 MCR_DropBeads(float2 uv, float3 dpx, float3 dpy, float2 dux, float2 duy, float meter, float size, float amount)
{
    float cell = size * 1.5;
    float more = max(amount * 1.6, 1.0);
    float level = clamp(log2(max(meter / (cell * 0.68), 1e-6)), -8.0, 16.0);
    float lower = floor(level);
    float f = level - lower;
    float scale = exp2(lower) * sqrt(more);
    float width = 0.68 * exp2(f);                   // of this cell, before "more"
    float2 g = uv * scale;
    g.x += frac(floor(g.y) * 0.618034);             // shifted rows: no columns
    float2 id = floor(g);
    float3 r = MCR_LookHash3(id + scale * 0.37);
    float radius = min(size * (0.15 + 0.36 * r.x * r.x), 0.48 * meter / scale) * smoothstep(0.0, 0.03, min(f, 1.0 - f));
    float4 o = float4(0.0, 0.0, 0.0, 0.0);
    [branch]
    if(r.z * more <= amount * width * width && radius > 0.0)
    {
        float room = max(0.5 - radius * scale / meter, 0.0);
        float2 off = (g - id - 0.5 - (r.xy * 2.0 - 1.0) * room) / scale;
        float det = dux.x * duy.y - dux.y * duy.x;
        off = float2(off.x * duy.y - off.y * duy.x, off.y * dux.x - off.x * dux.y) / (abs(det) > 1e-12 ? det * radius : 1e12);
        float3 d = dpx * off.x + dpy * off.y;
        float l2 = dot(d, d);
        if(l2 < 1.0) o = float4(d * 0.9, smoothstep(0.0, 0.35, sqrt(1.0 - l2)));
    }
    return o;
}

#endif
