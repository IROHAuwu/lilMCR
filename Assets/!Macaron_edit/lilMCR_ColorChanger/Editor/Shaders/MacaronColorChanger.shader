Shader "Hidden/lilMCR/ColorChanger"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _KeyTex ("Key (palette lookup)", 2D) = "white" {}
        _AnchorTex ("Piece anchors", 2D) = "black" {}
        _XferTex ("Transfer table", 2D) = "black" {}
        _FollowTex ("Follow table", 2D) = "black" {}
        _KeptTex ("Kept parts", 2D) = "black" {}
        _PieceTex ("Piece variants", 2D) = "black" {}
        _AttrA ("Attributes A", 2D) = "black" {}
        _AttrB ("Attributes B", 2D) = "black" {}
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    float4 _Tint;

    float3 SrgbToLinear3(float3 c)
    {
        return c <= 0.04045 ? c / 12.92 : pow(max((c + 0.055) / 1.055, 0.0), 2.4);
    }

    float3 LinearToSrgb3(float3 c)
    {
        c = max(c, 0);
        return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(max(c, 1e-12), 1.0 / 2.4) - 0.055;
    }

    float3 ReadLinear(float3 c)
    {
    #ifdef UNITY_COLORSPACE_GAMMA
        return SrgbToLinear3(c);
    #else
        return c;
    #endif
    }

    float3 WriteColor(float3 lin)
    {
    #ifdef UNITY_COLORSPACE_GAMMA
        return LinearToSrgb3(lin);
    #else
        return lin;
    #endif
    }

    float3 Cbrt3(float3 v)
    {
        float3 a = abs(v);
        return a > 0 ? sign(v) * pow(max(a, 1e-20), 1.0 / 3.0) : 0.0.xxx;
    }

    // OKLab: Björn Ottosson, https://bottosson.github.io/posts/oklab/
    static const float3x3 kRgbToLms = float3x3(
        0.4122214708, 0.5363325363, 0.0514459929,
        0.2119034982, 0.6806995451, 0.1073969566,
        0.0883024619, 0.2817188376, 0.6299787005);
    static const float3x3 kLmsToLab = float3x3(
        0.2104542553, 0.7936177850, -0.0040720468,
        1.9779984951, -2.4285922050, 0.4505937099,
        0.0259040371, 0.7827717662, -0.8086757660);
    static const float3x3 kLabToLms = float3x3(
        1.0, 0.3963377774, 0.2158037573,
        1.0, -0.1055613458, -0.0638541728,
        1.0, -0.0894841775, -1.2914855480);
    static const float3x3 kLmsToRgb = float3x3(
        4.0767416621, -3.3077115913, 0.2309699292,
        -1.2684380046, 2.6097574011, -0.3413193965,
        -0.0041960863, -0.7034186147, 1.7076147010);

    float3 LinToLab(float3 c) { return mul(kLmsToLab, Cbrt3(mul(kRgbToLms, c))); }

    float3 LabToLin(float3 lab)
    {
        float3 q = mul(kLabToLms, lab);
        return mul(kLmsToRgb, q * q * q);
    }

    // sRGB gamut clipping keeping lightness and hue, chroma lowered to the exact boundary.
    // Björn Ottosson, "sRGB gamut clipping" (2021), MIT License.
    float GamutMaxSaturation(float a, float b)
    {
        float k0, k1, k2, k3, k4; float3 w;
        if(-1.88170328 * a - 0.80936493 * b > 1)
        { k0 = 1.19086277; k1 = 1.76576728; k2 = 0.59662641; k3 = 0.75515197; k4 = 0.56771245; w = float3(4.0767416621, -3.3077115913, 0.2309699292); }
        else if(1.81444104 * a - 1.19445276 * b > 1)
        { k0 = 0.73956515; k1 = -0.45954404; k2 = 0.08285427; k3 = 0.12541070; k4 = 0.14503204; w = float3(-1.2684380046, 2.6097574011, -0.3413193965); }
        else
        { k0 = 1.35733652; k1 = -0.00915799; k2 = -1.15130210; k3 = -0.50559606; k4 = 0.00692167; w = float3(-0.0041960863, -0.7034186147, 1.7076147010); }
        float S = k0 + k1 * a + k2 * b + k3 * a * a + k4 * a * b;
        float3 k = float3(0.3963377774 * a + 0.2158037573 * b, -0.1055613458 * a - 0.0638541728 * b, -0.0894841775 * a - 1.2914855480 * b);
        float3 q = 1 + S * k;
        float3 v = q * q * q, d1 = 3 * k * q * q, d2 = 6 * k * k * q;
        float f = dot(w, v), f1 = dot(w, d1), f2 = dot(w, d2);
        return S - f * f1 / (f1 * f1 - 0.5 * f * f2);
    }

    float GamutIntersect(float a, float b, float L1, float C1, float L0)
    {
        float S = GamutMaxSaturation(a, b);
        float3 rgbMax = LabToLin(float3(1, S * a, S * b));
        float Lc = pow(1.0 / max(max(rgbMax.r, rgbMax.g), max(rgbMax.b, 1e-6)), 1.0 / 3.0);
        float Cc = Lc * S;
        if((L1 - L0) * Cc - (Lc - L0) * C1 <= 0) return Cc * L0 / (C1 * Lc + Cc * (L0 - L1));
        float t = Cc * (L0 - 1) / (C1 * (Lc - 1) + Cc * (L0 - L1));
        float3 k = float3(0.3963377774 * a + 0.2158037573 * b, -0.1055613458 * a - 0.0638541728 * b, -0.0894841775 * a - 1.2914855480 * b);
        float3 dt = (L1 - L0) + C1 * k;
        float L = L0 * (1 - t) + t * L1, C = t * C1;
        float3 q = L + C * k;
        float3 v = q * q * q, v1 = 3 * dt * q * q, v2 = 6 * dt * dt * q;
        float best = 1e9;
        [unroll] for(int i = 0; i < 3; i++)
        {
            float3 w = i == 0 ? float3(4.0767416621, -3.3077115913, 0.2309699292)
                     : i == 1 ? float3(-1.2684380046, 2.6097574011, -0.3413193965)
                              : float3(-0.0041960863, -0.7034186147, 1.7076147010);
            float r = dot(w, v) - 1, r1 = dot(w, v1), r2 = dot(w, v2);
            float u = r1 / (r1 * r1 - 0.5 * r * r2);
            if(u >= 0) best = min(best, -r * u);
        }
        return best < 1e8 ? t + best : t;
    }

    float3 LabToLinClipped(float3 lab)
    {
        float3 lin = LabToLin(lab);
        if(lab.x >= 0 && lab.x <= 1 && all(lin >= -1e-6) && all(lin <= 1 + 1e-6)) return saturate(lin);
        float C = max(1e-5, length(lab.yz));
        float2 ab = lab.yz / C;
        float L0 = saturate(lab.x);
        float t = saturate(GamutIntersect(ab.x, ab.y, lab.x, C, L0));
        return saturate(LabToLin(float3(L0 * (1 - t) + t * lab.x, ab * (t * C))));
    }

    float3 ReadKeyLab(sampler2D tex, float2 uv, float2 texel, float3 tint)
    {
        float3 c = tex2D(tex, uv).rgb * 0.36;
        c += tex2D(tex, uv + float2(texel.x, 0)).rgb * 0.16;
        c += tex2D(tex, uv - float2(texel.x, 0)).rgb * 0.16;
        c += tex2D(tex, uv + float2(0, texel.y)).rgb * 0.16;
        c += tex2D(tex, uv - float2(0, texel.y)).rgb * 0.16;
        return LinToLab(max(ReadLinear(c) * tint, 0));
    }

    float3 ReadLab(sampler2D tex, float2 uv, float3 tint, out float alpha)
    {
        float4 c = tex2D(tex, uv);
        alpha = c.a;
        return LinToLab(max(ReadLinear(c.rgb) * tint, 0));
    }

    float4 OutLab(float3 lab, float alpha)
    {
        return float4(WriteColor(LabToLinClipped(lab)), alpha);
    }

    // Color transfer (see CCXfer in CCMath.cs).
    // x0 = (srcL, srcK.xy, dstL), x1 = (dstK.xy, active, adjust), x2 = detail matrix (d00, d01, d10, d11).
    float LFloor(float L) { return sqrt(L * L + 0.01); }

    float3 ApplyXfer(float3 lab, float4 x0, float4 x1, float4 x2, bool keepL)
    {
        if(x1.z < 0.5) return lab;
        float d = lab.x - x0.x;
        float lo = max(x0.w, 1e-3), hi = max(1.0 - x0.w, 1e-3);
        float L = keepL ? lab.x : saturate(d < 0 ? lo * exp(d / lo) : 1.0 - hi * exp(-d / hi));
        float2 k = lab.yz / LFloor(max(lab.x, 0)) - x0.yz;
        float2 ko = x1.xy + float2(x2.x * k.x + x2.y * k.y, x2.z * k.x + x2.w * k.y);
        return float3(L, ko * LFloor(L));
    }

    struct RasterIn
    {
        float4 vertex : POSITION;
        float4 attrA : TEXCOORD1;
        float4 attrB : TEXCOORD2;
    };

    struct RasterV2F
    {
        float4 pos : SV_POSITION;
        float4 attrA : TEXCOORD0;
        float4 attrB : TEXCOORD1;
    };

    float _FlipY;

    RasterV2F RasterVert(RasterIn v)
    {
        RasterV2F o;
        float2 p = v.vertex.xy * 2.0 - 1.0;
        if(_FlipY > 0.5) p.y = -p.y;
        o.pos = float4(p, 0.5, 1.0);
        o.attrA = v.attrA;
        o.attrB = v.attrB;
        return o;
    }

    #define PALETTE_SIZE 16
    float4 _Entries[PALETTE_SIZE];
    float _Count;
    float _BlendWidth;
    float _Brightness;
    float _Contrast;
    float _Pivot;
    float _Saturation;

    float3 Adjust(float3 lab)
    {
        lab.x = (lab.x - _Pivot) * _Contrast + _Pivot + _Brightness;
        lab.yz *= _Saturation;
        return lab;
    }
    // Color space for comparisons (see CCSpace): x = shade-aware, y = reference lightness, z = sigma.
    // _Entries.xyz are already embedded on the C# side.
    float4 _Space;

    float3 EmbedLab(float3 lab)
    {
        if(_Space.x < 0.5) return lab;
        float L = max(lab.x, 0);
        float k = _Space.y / LFloor(L);
        return float3(_Space.z * log(L + 0.05), lab.yz * k);
    }

    float PaletteWeights(float3 keyLab, bool allowEarlyExit, out float w[PALETTE_SIZE])
    {
        int count = (int)_Count;
        float3 key = EmbedLab(keyLab);
        float width = _BlendWidth > 0 ? _BlendWidth : 0.47;
        float d2[PALETTE_SIZE];
        [unroll] for(int k = 0; k < PALETTE_SIZE; k++)
        {
            float3 d = key - _Entries[k].xyz;
            d2[k] = k < count ? dot(d, d) : 1e9;
        }
        float sum = 0;
        [unroll] for(int a = 0; a < PALETTE_SIZE; a++)
        {
            w[a] = 0;
            if(a >= count) continue;
            float wa = 1;
            [loop] for(int b = 0; b < count; b++)
            {
                if(b == a || d2[b] >= d2[a]) continue;
                float3 gap = _Entries[a].xyz - _Entries[b].xyz;
                float t = (d2[a] - d2[b]) / (2.0 * max(dot(gap, gap), 1e-8));
                wa *= 1.0 - smoothstep(0.0, width, t);
                if(allowEarlyExit && wa == 0.0) break;
            }
            w[a] = wa;
            sum += wa;
        }
        return max(sum, 1e-6);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex RasterVert
            #pragma fragment frag
            #pragma target 3.5
            float4 frag(RasterV2F i) : SV_Target { return i.attrA; }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex RasterVert
            #pragma fragment frag
            #pragma target 3.5
            float4 frag(RasterV2F i) : SV_Target { return i.attrB; }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            float _Average;
            float4 frag(v2f_img i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                if(c.a > 0.5) return c;
                float2 t = _MainTex_TexelSize.xy;
                float4 acc = 0;
                float n = 0;
                float4 first = 0;
                [unroll] for(int y = -1; y <= 1; y++)
                {
                    [unroll] for(int x = -1; x <= 1; x++)
                    {
                        float4 s = tex2Dlod(_MainTex, float4(i.uv + float2(x, y) * t, 0, 0));
                        if(s.a > 0.5)
                        {
                            if(n < 0.5) first = s;
                            acc += s;
                            n += 1;
                        }
                    }
                }
                if(n < 0.5) return c;
                return _Average > 0.5 ? float4((acc / n).rgb, 1) : float4(first.rgb, 1);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            sampler2D _KeyTex;
            float4 _KeyTex_TexelSize;
            sampler2D _AnchorTex;
            sampler2D _XferTex;
            sampler2D _FollowTex;
            sampler2D _KeptTex;
            sampler2D _PieceTex;
            float4 _KeyTint;
            float _HasAnchors;
            float4 frag(v2f_img i) : SV_Target
            {
                float alpha;
                float3 lab = ReadLab(_MainTex, i.uv, _Tint.rgb, alpha);
                float3 key = ReadKeyLab(_KeyTex, i.uv, _KeyTex_TexelSize.xy * 1.5, _KeyTint.rgb);
                // Anchor texel: r = anchor entry as a row coordinate (negative: none), g = part column, b = piece column.
                float4 an = _HasAnchors > 0.5 ? tex2Dlod(_AnchorTex, float4(i.uv, 0, 0)) : float4(-1, 0, 0, 0);
                float kept = _HasAnchors > 0.5 && an.a > 0.5 ? tex2Dlod(_KeptTex, float4(an.g, 0.5, 0, 0)).r : 0;
                float3 o = lab;
                if(_Count > 0.5 && kept < 0.5)
                {
                    float w[PALETTE_SIZE];
                    float sum = PaletteWeights(key, true, w);
                    float3 acc = 0;
                    int count = (int)_Count;
                    float anchor = an.r >= 0 ? floor(an.r * PALETTE_SIZE) : -1;
                    // Piece variant: 0 normal, 1 fitting, 2 balanced to Pair, 3 balanced to Pop.
                    float variant = _HasAnchors > 0.5 && an.a > 0.5 ? round(tex2Dlod(_PieceTex, float4(an.b, 0.5, 0, 0)).r * 4) : 0;
                    [unroll] for(int k = 0; k < PALETTE_SIZE; k++)
                    {
                        [branch] if(k < count && w[k] > 0.0)
                        {
                            // Inside a piece, a color that is a lighter / darker version of the piece's anchor
                            // takes the anchor's transfer.
                            float follows = anchor >= 0 ? tex2Dlod(_FollowTex, float4((k + 0.5) / PALETTE_SIZE, an.r, 0, 0)).r : 0;
                            float entry = follows > 0.5 ? anchor : k;
                            float v = (entry * 4 + variant + 0.5) / (PALETTE_SIZE * 4);
                            float4 x0 = tex2Dlod(_XferTex, float4(0.5 / 3, v, 0, 0));
                            float4 x1 = tex2Dlod(_XferTex, float4(1.5 / 3, v, 0, 0));
                            float4 x2 = tex2Dlod(_XferTex, float4(2.5 / 3, v, 0, 0));
                            acc += w[k] * ApplyXfer(lab, x0, x1, x2, false);
                        }
                    }
                    o = Adjust(acc / sum);
                }
                return OutLab(o, alpha);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            float4 _X0, _X1, _X2;
            float _KeepL;
            float4 frag(v2f_img i) : SV_Target
            {
                float alpha;
                float3 lab = ReadLab(_MainTex, i.uv, _Tint.rgb, alpha);
                return OutLab(ApplyXfer(lab, _X0, _X1, _X2, _KeepL > 0.5), alpha);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            sampler2D _AttrA;
            sampler2D _AttrB;
            float4 _Ref;
            float _Shading;
            float _HairLightness;
            float _BaseOn;
            float4 _BaseTarget;
            float _EarMode;
            float4 _EarTarget;
            float _InnerOn;
            float4 _InnerTarget;
            float _InnerSoft;
            float _InnerRange;
            float _GCount;
            float4 _GKind[8];
            float4 _GA[8];
            float4 _GB[8];
            float4 _GRange[8];

            float3 Dye(float3 lab, float3 target)
            {
                float3 o;
                o.x = lerp(_Ref.x, target.x, _HairLightness) + (lab.x - _Ref.x) * _Shading;
                o.yz = target.yz + (lab.yz - _Ref.yz) * 0.35;
                float c = length(lab.yz);
                float hl = smoothstep(0.86, 0.97, lab.x) * (1 - smoothstep(0.03, 0.08, c));
                o.yz = lerp(o.yz, lab.yz + (target.yz - _Ref.yz) * 0.25, hl * 0.7);
                return o;
            }

            sampler2D _AttrC;

            float GradientT(float kind, float4 a, float4 b, float4 c, float perMesh)
            {
                if(kind < 0.5) return a.z;
                if(perMesh > 0.5)
                {
                    if(kind < 1.5) return 1 - c.y;
                    if(kind < 2.5) return c.x * 0.5 + 0.5;
                    return c.z * 0.5 + 0.5;
                }
                if(kind < 1.5) return 1 - a.y;
                if(kind < 2.5) return a.x * 0.5 + 0.5;
                return b.z * 0.5 + 0.5;
            }

            float4 frag(v2f_img i) : SV_Target
            {
                float alpha;
                float3 lab = ReadLab(_MainTex, i.uv, _Tint.rgb, alpha);
                float4 a = tex2D(_AttrA, i.uv);
                float4 b = tex2D(_AttrB, i.uv);
                if(b.a < 0.5) return OutLab(lab, alpha);
                bool ear = b.y > 0.5;

                float3 col = lab;
                if(ear)
                {
                    if(_EarMode < 0.5) { if(_BaseOn > 0.5) col = Dye(lab, _BaseTarget.xyz); }
                    else if(_EarMode < 1.5) col = Dye(lab, _EarTarget.xyz);
                }
                else if(_BaseOn > 0.5) col = Dye(lab, _BaseTarget.xyz);

                if(_InnerOn > 0.5 && !ear)
                {
                    float soft = max(_InnerSoft, 0.02);
                    float center = 0.5 - _InnerRange * 0.42;
                    float w = smoothstep(center - soft * 0.5, center + soft * 0.5, b.x);
                    col = lerp(col, Dye(lab, _InnerTarget.xyz), w);
                }

                int n = (int)_GCount;
                float4 cAttr = 0;
                bool cAttrLoaded = false;
                [unroll] for(int g = 0; g < 8; g++)
                {
                    if(g < n && (!ear || _GKind[g].y > 0.5))
                    {
                        if(_GKind[g].z > 0.5 && _GKind[g].x >= 0.5 && !cAttrLoaded)
                        {
                            cAttr = tex2Dlod(_AttrC, float4(i.uv, 0, 0));
                            cAttrLoaded = true;
                        }
                        float t = GradientT(_GKind[g].x, a, b, cAttr, _GKind[g].z);
                        float s = smoothstep(_GRange[g].x, max(_GRange[g].y, _GRange[g].x + 0.001), t);
                        float3 ca = _GA[g].w > 0.5 ? col : Dye(lab, _GA[g].xyz);
                        float3 cb = _GB[g].w > 0.5 ? col : Dye(lab, _GB[g].xyz);
                        col = lerp(col, lerp(ca, cb, s), _GRange[g].z);
                    }
                }
                if(!ear || _EarMode < 1.5) col = Adjust(col);
                return OutLab(col, alpha);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            sampler2D _AttrA;
            sampler2D _AttrB;
            float4 _Ref;
            float4 _TopL, _BotL, _TopR, _BotR;
            float _TwoTone, _Odd, _Lightness, _UseAttr, _EyeShading, _AllIris, _ProtectWhite, _GradLo, _GradHi, _Outside, _UseSrc;
            sampler2D _SrcTex;
            float4 _SrcTint;

            float4 frag(v2f_img i) : SV_Target
            {
                float alpha;
                float3 lab = ReadLab(_MainTex, i.uv, _Tint.rgb, alpha);
                float4 a = tex2D(_AttrA, i.uv);
                float4 b = tex2D(_AttrB, i.uv);
                bool outside = _UseAttr > 0.5 && b.a < 0.5;
                if(_UseSrc > 0.5 && !outside) { float4 srcColor = tex2Dlod(_SrcTex, float4(i.uv, 0, 0)); lab = LinToLab(max(ReadLinear(srcColor.rgb) * _SrcTint.rgb, 0)); }
                if(outside && _Outside < 0.5) return OutLab(lab, alpha);
                float w[PALETTE_SIZE];
                float sum = PaletteWeights(lab, false, w);
                float iris = 0;
                int count = (int)_Count;
                [unroll] for(int j = 0; j < PALETTE_SIZE; j++) if(j < count) iris += w[j] * _Entries[j].w;
                iris /= sum;
                if(!outside && _AllIris < 0.5 && length(_Ref.yz) > 0.03)
                {
                    float pcI = length(lab.yz);
                    float dhI = atan2(lab.z, lab.y) - atan2(_Ref.z, _Ref.y);
                    dhI = abs(dhI - 6.2831853 * floor((dhI + 3.14159265) / 6.2831853));
                    iris = max(iris, (1 - smoothstep(0.6, 0.85, dhI)) * smoothstep(0.015, 0.03, pcI));
                }
                if(outside)
                {
                    float rcO = length(_Ref.yz), pcO = length(lab.yz);
                    float dh = atan2(lab.z, lab.y) - atan2(_Ref.z, _Ref.y);
                    dh = abs(dh - 6.2831853 * floor((dh + 3.14159265) / 6.2831853));
                    float strict = smoothstep(0.025, 0.04, pcO) * (1 - smoothstep(0.35, 0.5, dh)) * step(0.03, rcO);
                    iris *= strict;
                    if(iris < 0.001) return OutLab(lab, alpha);
                }
                if(_AllIris > 0.5) iris = 1;
                float pcN = length(lab.yz);
                if(_ProtectWhite > 0.5) iris *= 1 - smoothstep(0.86, 0.95, lab.x) * (1 - smoothstep(0.012, 0.03, pcN));

                bool right = _Odd > 0.5 && b.y > 0;
                float3 top = right ? _TopR.xyz : _TopL.xyz;
                float3 bot = right ? _BotR.xyz : _BotL.xyz;
                float v = _UseAttr > 0.5 ? saturate(a.y * 0.5 + 0.5) : 0.5;
                float3 target = _TwoTone > 0.5 ? lerp(bot, top, smoothstep(_GradLo, max(_GradHi, _GradLo + 0.001), v)) : top;

                float rl = clamp(_Ref.x, 0.05, 0.95);
                float center = clamp(lerp(rl, target.x, _Lightness), 0.04, 0.97);
                float3 o;
                if(lab.x <= rl) o.x = center * pow(saturate(lab.x / rl), max(_EyeShading, 0.05));
                else o.x = 1 - (1 - center) * pow(saturate((1 - lab.x) / (1 - rl)), max(_EyeShading, 0.05));

                float rc = length(_Ref.yz), tc = length(target.yz), pc = length(lab.yz);
                float th = atan2(target.z, target.y);
                float dev = 0;
                if(rc > 0.02 && pc > 0.02)
                {
                    dev = atan2(lab.z, lab.y) - atan2(_Ref.z, _Ref.y);
                    dev = dev - 6.2831853 * floor((dev + 3.14159265) / 6.2831853);
                }
                float h = th + dev * 0.25;
                float c = rc > 0.02 ? tc * clamp(pc / rc, 0.25, 1.6) : tc;
                o.yz = float2(cos(h), sin(h)) * c;
                o = Adjust(o);
                return OutLab(lerp(lab, o, iris), alpha);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            sampler2D _AnchorTex;
            float _HasAnchors;
            float4 frag(v2f_img i) : SV_Target
            {
                float3 key = ReadKeyLab(_MainTex, i.uv, _MainTex_TexelSize.xy * 1.5, _Tint.rgb);
                float w[PALETTE_SIZE];
                float sum = PaletteWeights(key, true, w);
                float m = 0;
                int count = (int)_Count;
                [unroll] for(int k = 0; k < PALETTE_SIZE; k++) if(k < count) m += w[k] * _Entries[k].w;
                m /= sum;
                if(_HasAnchors > 0.5 && tex2Dlod(_AnchorTex, float4(i.uv, 0, 0)).a < 0.5) m = 0;
                return float4(m, m, m, 1);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            float4 _HSVG;
            // lilToon reads the adjust mask with the sampler of the main texture, not with the mask's own.
            UNITY_DECLARE_TEX2D(_BaseTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_HsvgMask);

            // Same math and color space as lilToneCorrection (lil_common_functions.hlsl), so the result matches the avatar.
            float3 ToneCorrection(float3 c)
            {
                c = pow(abs(c), _HSVG.w);
                float4 p = (c.b > c.g) ? float4(c.bg, -1.0, 2.0 / 3.0) : float4(c.gb, 0.0, -1.0 / 3.0);
                float4 q = (p.x > c.r) ? float4(p.xyw, c.r) : float4(c.r, p.yzx);
                float d = q.x - min(q.w, q.y);
                float e = 1.0e-10;
                float3 hsv = float3(abs(q.z + (q.w - q.y) / (6.0 * d + e)), d / (q.x + e), q.x);
                hsv = float3(hsv.x + _HSVG.x, saturate(hsv.y * _HSVG.y), saturate(hsv.z * _HSVG.z));
                return hsv.z - hsv.z * hsv.y + hsv.z * hsv.y * saturate(abs(frac(hsv.x + float3(1.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0);
            }

            float4 frag(v2f_img i) : SV_Target
            {
                float4 c = UNITY_SAMPLE_TEX2D(_BaseTex, i.uv);
                float3 toned = lerp(c.rgb, ToneCorrection(c.rgb), UNITY_SAMPLE_TEX2D_SAMPLER(_HsvgMask, _BaseTex, i.uv).r);
                return float4(WriteColor(ReadLinear(saturate(toned)) * _Tint.rgb), c.a);
            }
            ENDCG
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.5
            sampler2D _LayerTex;
            // The layer mask uses the sampler of the main texture as well.
            UNITY_DECLARE_TEX2D(_BaseTex);
            UNITY_DECLARE_TEX2D_NOSAMPLER(_LayerMask);
            float4 _LayerST;
            float4 _LayerColor;
            float _HasMask;
            float _BlendMode;

            float4 frag(v2f_img i) : SV_Target
            {
                float4 c = UNITY_SAMPLE_TEX2D(_BaseTex, i.uv);
                float3 dst = ReadLinear(c.rgb) * _Tint.rgb;
                float4 src = tex2D(_LayerTex, i.uv * _LayerST.xy + _LayerST.zw);
                src.rgb = ReadLinear(src.rgb) * _LayerColor.rgb;
                float a = src.a * _LayerColor.a;
                if(_HasMask > 0.5) a *= _LayerMask.SampleLevel(sampler_BaseTex, i.uv, 0).r;
                float3 o;
                if(_BlendMode < 0.5)      o = lerp(dst, src.rgb, a);
                else if(_BlendMode < 1.5) o = dst + src.rgb * a;
                else if(_BlendMode < 2.5) o = lerp(dst, 1 - (1 - dst) * (1 - src.rgb), a);
                else                      o = lerp(dst, dst * src.rgb, a);
                return float4(WriteColor(saturate(o)), c.a);
            }
            ENDCG
        }

        // Visibility capture: the mesh drawn with its UVs and a job index as color, depth tested.
        Pass
        {
            ZWrite On
            ZTest LEqual
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            float _CCJob;
            float4 _CCUvST;
            struct VisIn { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct VisOut { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            VisOut vert(VisIn v) { VisOut o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.uv * _CCUvST.xy + _CCUvST.zw; return o; }
            float4 frag(VisOut i) : SV_Target { return float4(i.uv, _CCJob, 1); }
            ENDCG
        }
    }
}
