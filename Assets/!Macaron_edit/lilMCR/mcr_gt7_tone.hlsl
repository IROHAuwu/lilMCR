// GT7 Tone Mapping, ICtCp / SDR, adapted for linear Rec.709 materials.
// K. Yasutomi, K. Suzuki & H. Uchimura, SIGGRAPH 2025.
// Adapted from Polyphony Digital's GT7 reference 1.0 (2025-08-10):
// https://blog.selfshadow.com/publications/s2025-shading-course/pdi/supplemental/gt7_tone_mapping.cpp
// Adaptations: fixed SDR constants, vector curve, folded matrices, D65 primary
// conversion, nonnegative input and hard gamut clipping for SDR Rec.709 output.
// MIT License
//
// Copyright (c) 2025 Polyphony Digital Inc.
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

#ifndef MCR_GT7_TONE_INCLUDED
#define MCR_GT7_TONE_INCLUDED

// Linear framebuffer 1.0 = 100 cd/m^2. PQ is internal to ICtCp only.
float3 MCR_GT7_PQ(float3 v)
{
    float3 p = pow(max(v, 0.0) * 0.01, 0.1593017578125);
    return pow((0.8359375 + 18.8515625 * p) / (1.0 + 18.6875 * p), 78.84375);
}

float3 MCR_GT7_UnPQ_Unit(float3 n)
{
    float3 p = pow(saturate(n), 1.0 / 78.84375);
    float3 r = max(p - 0.8359375, 0.0) / (18.8515625 - 18.6875 * p);
    return pow(r, 1.0 / 0.1593017578125);
}

float3 MCR_GT7_UnPQ(float3 n)
{
    return 100.0 * MCR_GT7_UnPQ_Unit(n);
}

float3 MCR_GT7_LmsPQ(float3 rgb2020)
{
    const float3x3 rgbToLms = float3x3(
        1688.0, 2146.0,  262.0,
         683.0, 2951.0,  462.0,
          99.0,  309.0, 3688.0) * (1.0 / 4096.0);
    return MCR_GT7_PQ(mul(rgbToLms, rgb2020));
}

float3 MCR_GT7_CurveV2(float3 x)
{
    // Fixed SDR paper white 250 nits; shoulder begins at 0.444 of peak.
    const float start = 2.5 * 0.444;
    const float span = 2.5 * (1.0 - 0.444) / (1.0 - 0.25);
    const float kShRate = -1.44269504089 / span;
    const float kShBias = -start * kShRate;
    const float kShAsym = start + span;
    // Avoid cancellation between a large linear value and the toe outside the toe domain.
    float3 low = min(x, 0.538);
    float3 u = low * (1.0 / 0.538);
    float3 toe = 0.538 * pow(u, 1.28);
    float3 body = lerp(toe, min(x, start), u * u * (3.0 - 2.0 * u));
    float3 shoulder = mad(-span, exp2(mad(x, kShRate, kShBias)), kShAsym);
    return lerp(body, shoulder, step(start, x));
}

// Call on unpremultiplied, linear-lit Rec.709 RGB, not on alpha or encoded sRGB.
// SDR gain matches initializeAsSDR(); expose / blend externally if desired.
float3 MCR_GT7Tone(float3 linear709)
{
    const float3x3 to2020 = float3x3(
        0.627403896, 0.329283038, 0.043313066,
        0.069097289, 0.919540395, 0.011362316,
        0.016391439, 0.088013308, 0.895595253);
    const float3x3 to709Sdr = float3x3(
         1.660491002, -0.587641139, -0.072849863,
        -0.124550475,  1.132899897, -0.008349423,
        -0.018150763, -0.100578898,  1.118729661) * 0.4;
    const float3x3 fromLms100 = float3x3(
         3.43661,   -2.50645,    0.0698454,
        -0.79133,    1.98360,   -0.1922710,
        -0.0259499, -0.0989137,  1.1248600) * 100.0;

    float3 rgb = mul(to2020, clamp(linear709, 0.0, 65504.0));
    float3 skewed = MCR_GT7_CurveV2(rgb);
    // Only the mapped intensity is used. The compiler can discard its S lane.
    float2 lm = MCR_GT7_LmsPQ(skewed).xy;
    float iNew = 0.5 * (lm.x + lm.y);
    // Exact cancellation of toLmsPQ * toICtCp = I with column 0 of toLmsPQ = (1, 1, 1).
    float3 lmsPQ = MCR_GT7_LmsPQ(rgb);
    float iSrc = 0.5 * (lmsPQ.x + lmsPQ.y);
    const float kFadeScale = 1.0 / (0.18 * 0.602559155); // PQ(250 nits)
    const float kFadeBias = -0.98 / 0.18;
    float ft = saturate(mad(iSrc, kFadeScale, kFadeBias));
    float fade = 1.0 - ft * ft * (3.0 - 2.0 * ft);
    float3 corrected = mad(fade, lmsPQ - iSrc, iNew);
    float3 scaled = max(mul(fromLms100, MCR_GT7_UnPQ_Unit(corrected)), 0.0);
    return saturate(mul(to709Sdr, min(lerp(skewed, scaled, 0.6), 2.5)));
}
#endif
