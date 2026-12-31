// Direct3D 11 HLSL (Shader Model 5.0) port of Luno's instanced SDF UI shader.
// Matches Luno.Vulkan (shader.glsl) and Luno.Raster formulas pixel-for-pixel:
//   - 224-byte Inst struct in StructuredBuffer<Inst>
//   - Rounded rectangles, Core Animation continuous corners, dashed & gradient borders
//   - sRGB, Oklab, linear/conic/radial multi-stop gradients & stripes
//   - Outer & inset analytical box shadows (Evan Wallace erf approximation)
//   - Mask glyphs, color glyphs, ClearType dual-source subpixel text (DUAL)
//   - Images, pixelated filtering, grayscale, YUV NV12, affine/projective transforms
//   - 3-pass BackdropBlur (down + blur H/V) & scissor-clipped partial dirty-rect clear

struct Inst {
    float4 rect;       // x, y, width, height in pixels
    float4 radii;      // top-left, top-right, bottom-right, bottom-left (negative = continuous)
    float4 inner;      // border inner radii, shadow cast radii, or text (contrast, boost, 0, 0)
    float4 color;
    float4 color2;     // gradient end or (firstStop, stopCount, 0, 0)
    float4 border;     // border color
    float4 grad;       // gradient endpoints or stripes
    float4 uv;         // texture subrect, border widths, shadow cast rect, or inner shadow hole
    float4 clip;       // innermost clip rectangle
    float4 clipRadii;
    float4 params;     // kind, dashed/grayscale/inset, sigma/paint, opacity
    float4 transform0; // local-to-frame row 0, .w > 0.5 when transformed
    float4 transform1; // local-to-frame row 1, .w clip-skip / clip-mask flag
    float4 transform2; // projective row (g, h, behind, 0)
};

cbuffer DrawGlobals : register(b0) {
    float4 globals;    // (width, height, wide, 0)
    uint baseInst;
    uint3 _pad0;
};

cbuffer PassParams : register(b1) {
    int2 passOrigin;
    int2 passLimit;
    int2 passShift;
    int2 passDir;
    int passDown;
    int passRadius;
    float passSigma;
    int passMode;
};

cbuffer ClearParams : register(b2) {
    float4 clearColor;
};

StructuredBuffer<Inst> insts : register(t0);
Texture2D<float4> uMask : register(t1);
Texture2D<float4> uColor : register(t2);
StructuredBuffer<float4> stops : register(t3);
Texture2D<float4> uImage : register(t4);
Texture2D<float4> uChroma : register(t5);
Texture2D<float4> uClipMask : register(t6);
Texture2D<float4> uPassSrc : register(t7);

SamplerState sLinear : register(s0);

struct VSOut {
    float4 pos : SV_Position;
    float2 vP : TEXCOORD0;
    float3 vWorld : TEXCOORD1;
    float2 vTex : TEXCOORD2;
    nointerpolation uint vInst : TEXCOORD3;
};

#ifdef VERTEX

float3 frameH(Inst i, float2 p) {
    return float3(
        dot(i.transform0.xyz, float3(p, 1.0)),
        dot(i.transform1.xyz, float3(p, 1.0)),
        dot(float3(i.transform2.xy, 1.0 - 2.0 * i.transform2.z), float3(p, 1.0)));
}

VSOut main(uint vid : SV_VertexID, uint instId : SV_InstanceID) {
    uint iid = instId + baseInst;
    Inst i = insts[iid];
    float2 corner = float2((float)(vid & 1u), (float)(vid >> 1u));
    float4 r = i.rect;
    float kind = i.params.x;
    if (kind < 0.5 || kind > 5.5) {
        r = float4(r.xy - 1.0, r.zw + 2.0);
    } else if (kind < 1.5) {
        float e = 3.0 * i.params.z + 1.0;
        r = float4(r.xy - e, r.zw + 2.0 * e);
    }
    float3 h = frameH(i, r.xy + corner * r.zw);
    if (i.transform0.w > 0.5 && h.z > 0.0) {
        float2 s = h.xy / h.z;
        float a = (i.transform0.x - s.x * i.transform2.x) / h.z;
        float c = (i.transform0.y - s.x * i.transform2.y) / h.z;
        float b = (i.transform1.x - s.y * i.transform2.x) / h.z;
        float d = (i.transform1.y - s.y * i.transform2.y) / h.z;
        float2 e = float2(abs(d) + abs(c), abs(b) + abs(a)) / max(abs(a * d - b * c), 1e-6);
        r = float4(r.xy - e, r.zw + 2.0 * e);
    }
    float2 p = r.xy + corner * r.zw;
    h = frameH(i, p);

    VSOut o;
    // D3D11 NDC has Y pointing UP (+1 top, -1 bottom), while frame coords & SV_Position have Y pointing DOWN.
    o.pos = float4(
        h.x / globals.x * 2.0 - h.z,
        h.z - h.y / globals.y * 2.0,
        0.0,
        h.z);
    o.vP = p;
    o.vWorld = h;
    o.vTex = i.uv.xy + (p - i.rect.xy) / max(i.rect.zw, float2(1e-6, 1e-6)) * (i.uv.zw - i.uv.xy);
    o.vInst = iid;
    return o;
}

#endif

#ifdef FRAGMENT

#ifndef PLAIN_ONLY
#define PLAIN_ONLY 0
#endif

static const float contExtent = 1.528665;

struct ContCorner {
    float r, e, eff, cx, cy;
};

float sdRoundRect(float2 p, float4 rect, float4 radii) {
    float2 h = rect.zw * 0.5;
    float2 q = p - rect.xy - h;
    float r = q.x < 0.0 ? (q.y < 0.0 ? radii.x : radii.w) : (q.y < 0.0 ? radii.y : radii.z);
    float2 a = abs(q) - h + r;
    return length(max(a, float2(0.0, 0.0))) + min(max(a.x, a.y), 0.0) - r;
}

float coverageFn(float d) { return saturate(0.5 - d); }

ContCorner contCorner(float r, float rh, float rv, float w, float h) {
    ContCorner c;
    c.r = r;
    c.e = contExtent * r;
    c.cx = saturate((contExtent - w / max(r + rh, 1e-6)) / (contExtent - 1.0));
    c.cy = saturate((contExtent - h / max(r + rv, 1e-6)) / (contExtent - 1.0));
    c.eff = c.e + (r - c.e) * max(c.cx, c.cy);
    return c;
}

float contDist(ContCorner c, float u, float v) {
    float2 a = max(float2(0.0, 0.0), 1.0 - float2(u, v) / max(c.e, 1e-6));
    float l = length(a);
    float hi = max(a.x, a.y);
    float rho = hi > 0.0 ? min(min(a.x, a.y) / hi, 1.0) : 0.0;
    float p = (((-0.926054 * rho + 3.15601) * rho - 3.64122) * rho + 1.26803) * rho + 0.268531;
    float f1 = l + 1.0 - 1.0 / max(1.0 - rho * rho * min(l, 1.0) * p, 1e-6);
    float f2 = length(max(float2(0.0, 0.0), a * contExtent - (contExtent - 1.0))) * 0.654166 + 0.345834;
    float s = a.y > a.x ? 1.0 : -1.0;
    float w = saturate(0.5 - s + s * rho);
    float fx = f1 + (f2 - f1) * c.cx;
    float fy = f1 + (f2 - f1) * c.cy;
    return min(max(c.eff - u, c.eff - v), 0.0) + c.e * (fx + (fy - fx) * w - 1.0);
}

float contInset(ContCorner c, float v) {
    if (v >= c.e || c.r <= 0.0) return 0.0;
    float lo = v < c.r ? c.r - sqrt(v * (2.0 * c.r - v)) : 0.0;
    float hi = c.e - sqrt(v * (2.0 * c.e - v));
    float dlo = contDist(c, lo, v);
    float dhi = contDist(c, hi, v);
    if (dlo <= 0.0) return lo;
    if (dhi >= 0.0) return hi;
    int side = 0;
    [loop]
    for (int n = 0; n < 5; n++) {
        float m = (lo * dhi - hi * dlo) / (dhi - dlo);
        float dm = contDist(c, m, v);
        if (dm > 0.0) {
            lo = m;
            dlo = dm;
            if (side == 1) dhi *= 0.5;
            side = 1;
        } else {
            hi = m;
            dhi = dm;
            if (side == -1) dlo *= 0.5;
            side = -1;
        }
    }
    return (lo * dhi - hi * dlo) / (dhi - dlo);
}

float areaCoverage(float2 p, float4 rect) {
    float2 c = saturate(min(rect.xy + rect.zw, p + 0.5) - max(rect.xy, p - 0.5));
    return c.x * c.y;
}

float contValue(float2 p, float4 rect, float4 r, out bool curved) {
    float4 d = float4(p - rect.xy, rect.xy + rect.zw - p);
    float value = max(max(-d.x, -d.y), max(-d.z, -d.w));
    curved = false;
    bool left = d.x <= d.z;
    bool top = d.y <= d.w;
    float u = left ? d.x : d.z;
    float v = top ? d.y : d.w;
    float cr = left ? (top ? r.x : r.w) : (top ? r.y : r.z);
    float rh = left ? (top ? r.y : r.z) : (top ? r.x : r.w);
    float rv = left ? (top ? r.w : r.x) : (top ? r.z : r.y);
    [branch]
    if (cr > 0.0) {
        ContCorner c = contCorner(cr, rh, rv, rect.z, rect.w);
        if (u < c.e && v < c.e) {
            value = max(value, contDist(c, u, v));
            curved = true;
        }
    }
    return value;
}

float contCoverage(float2 p, float4 rect, float4 r) {
    const float h = 1.0 / 16.0;
    float vals[3] = { 0.0, 0.0, 0.0 };
    bool curved0 = false;
    [loop]
    for (int s = 0; s < 3; s++) {
        float2 sp = p + float2(s == 1 ? h : 0.0, s == 2 ? h : 0.0);
        bool c = false;
        vals[s] = contValue(sp, rect, r, c);
        if (s == 0) {
            curved0 = c;
            if (!c || abs(vals[0]) > 2.0) break;
        }
    }
    if (!curved0) return areaCoverage(p, rect);
    float d = vals[0];
    if (abs(d) > 2.0) return d < 0.0 ? 1.0 : 0.0;
    return saturate(0.5 - d * h / max(abs(vals[1] - d) + abs(vals[2] - d), 1e-6));
}

float rectCoverage(float2 p, float4 rect, float4 radii) {
    [branch]
    if (any(radii < 0.0)) {
        return contCoverage(p, rect, -radii);
    }
    float2 q = p - rect.xy - rect.zw * 0.5;
    float r = q.x < 0.0 ? (q.y < 0.0 ? radii.x : radii.w) : (q.y < 0.0 ? radii.y : radii.z);
    if (r > 0.0) {
        return coverageFn(sdRoundRect(p, rect, radii));
    }
    return areaCoverage(p, rect);
}

float localValue(float2 p, float4 rect, float4 r) {
    [branch]
    if (!any(r < 0.0)) return sdRoundRect(p, rect, r);
    bool curved;
    return contValue(p, rect, abs(r), curved);
}

struct Frame {
    float2 s;
    float3 c0, c1, c2;
    bool persp;
};

Frame frameOf(Inst i, float2 fragCoord, float3 vWorld) {
    Frame f;
    if (i.transform0.w < 0.5) {
        f.s = fragCoord;
        f.c0 = f.c1 = f.c2 = float3(0.0, 0.0, 0.0);
        f.persp = false;
        return f;
    }
    f.persp = any(i.transform2.xy != 0.0);
    f.s = f.persp ? fragCoord : vWorld.xy / vWorld.z;
    float3 r0 = i.transform0.xyz;
    float3 r1 = i.transform1.xyz;
    float3 r2 = float3(i.transform2.xy, 1.0 - 2.0 * i.transform2.z);
    f.c0 = cross(r1, r2);
    f.c1 = cross(r2, r0);
    f.c2 = cross(r0, r1);
    return f;
}

float2 localOf(Frame f, float2 s) {
    float3 q = f.c0 * s.x + f.c1 * s.y + f.c2;
    return q.xy / q.z;
}

float localCoverage(float2 p, float4 rect, float4 radii, float affine, Frame fr, float2 gDx, float2 gDy) {
    [branch]
    if (affine < 0.5) return rectCoverage(p, rect, radii);
    float2 dx = gDx, dy = gDy;
    float reach;
    if (fr.persp) {
        p = localOf(fr, fr.s);
        dx = localOf(fr, fr.s + float2(0.5, 0.5)) - p;
        dy = localOf(fr, fr.s + float2(0.5, -0.5)) - p;
        reach = max(abs(dx.x) + abs(dx.y), abs(dy.x) + abs(dy.y)) * 2.0;
    } else {
        float2 a = (dx + dy) * 0.5;
        float2 b = (dx - dy) * 0.5;
        reach = max(abs(a.x) + abs(a.y), abs(b.x) + abs(b.y)) * 2.0;
    }
    float d = localValue(p, rect, radii);
    if (d < -reach) return 1.0;
    if (d > reach) return 0.0;
    float n = 0.0;
    [loop]
    for (int y = 0; y < 4; y++) {
        [loop]
        for (int x = 0; x < 4; x++) {
            float fx = ((float)x + 0.5) / 4.0 - 0.5;
            float fy = ((float)y + 0.5) / 4.0 - 0.5;
            float2 q = fr.persp ? localOf(fr, fr.s + float2(fx, fy)) : (p + dx * fx + dy * fy);
            n += localValue(q, rect, radii) <= 0.0 ? 1.0 : 0.0;
        }
    }
    return n / 16.0;
}

float clipCoverage(Inst i, float2 fragCoord, float3 vWorld, float2 gP, float2 gDx, float2 gDy) {
    if (i.transform1.w > 2.5) return 1.0;
#if PLAIN_ONLY
    return rectCoverage(fragCoord, i.clip, i.clipRadii);
#else
    Frame fr = frameOf(i, fragCoord, vWorld);
    float2 world = fr.s;
    [branch]
    if (i.transform1.w < 0.5) return rectCoverage(world, i.clip, i.clipRadii);
    if (i.transform1.w > 1.5) {
        return localCoverage(gP, i.clip, float4(0.0, 0.0, 0.0, 0.0), i.transform0.w, fr, gDx, gDy) *
               uClipMask.SampleLevel(sLinear, (world - i.clipRadii.xy) / i.clipRadii.zw, 0.0).a;
    }
    return uClipMask.SampleLevel(sLinear, (world - i.clip.xy) / i.clip.zw, 0.0).a;
#endif
}

float4 sampleLocal(Texture2D<float4> t, float2 uv, float4 src, float affine) {
    if (affine > 0.5) {
        uint tw, th;
        t.GetDimensions(tw, th);
        float2 halfPixel = 0.5 / max(float2((float)tw, (float)th), float2(1.0, 1.0));
        uv = clamp(uv, src.xy + halfPixel, src.zw - halfPixel);
    }
    return t.SampleLevel(sLinear, uv, 0.0);
}

float4 sampleImage(Texture2D<float4> t, float2 uv, float4 src, float pixelated, float2 dtex) {
    uint tw, th;
    t.GetDimensions(tw, th);
    float2 size = max(float2((float)tw, (float)th), float2(1.0, 1.0));
    float2 lo = min(src.xy, src.zw);
    float2 hi = max(src.xy, src.zw);
    if (pixelated > 0.5) {
        float2 tc = uv * size - 0.5;
        float2 idx = floor(tc);
        float2 f = saturate((tc - idx - 0.5) / clamp(dtex * size, 1e-5, 1.0) + 0.5);
        uv = (idx + f + 0.5) / size;
    }
    return t.SampleLevel(sLinear, clamp(uv, lo + 0.5 / size, hi - 0.5 / size), 0.0);
}

float4 tintFn(float4 c, float4 t) { return c * float4(t.rgb * t.a, t.a); }
float4 premul(float4 c) { return float4(c.rgb * c.a, c.a); }
float3 unpremul(float4 c) { return c.a > 0.0 ? c.rgb / c.a : float3(0.0, 0.0, 0.0); }

float textCoverage(float a, float3 c, float contrast, float boost, float4 g) {
    float k = contrast * saturate(3.0 - 4.0 * dot(c, float3(0.30, 0.59, 0.11))) + boost;
    a = a * (k + 1.0) / (a * k + 1.0);
    float f = dot(c, float3(0.25, 0.5, 0.25));
    return saturate(a + a * (1.0 - a) * ((g.x * f + g.y) * a + (g.z * f + g.w)));
}

float3 subpixelCoverage(float3 a, float3 c, float contrast, float boost, float4 g) {
    float k = contrast * saturate(3.0 - 4.0 * dot(c, float3(0.30, 0.59, 0.11))) + boost;
    a = a * (k + 1.0) / (a * k + 1.0);
    return saturate(a + a * (1.0 - a) * ((g.x * c + g.y) * a + (g.z * c + g.w)));
}

float3 yuvToRGB(float y, float2 c, float m) {
    float full = m > 2.5 ? 1.0 : 0.0;
    float std = m - 3.0 * full;
    float2 k = std < 0.5 ? float2(0.299, 0.114) : (std < 1.5 ? float2(0.2126, 0.0722) : float2(0.2627, 0.0593));
    c -= 128.0 / 255.0;
    if (full < 0.5) {
        y = (y - 16.0 / 255.0) * (255.0 / 219.0);
        c *= 255.0 / 224.0;
    }
    float r = y + 2.0 * (1.0 - k.x) * c.y;
    float b = y + 2.0 * (1.0 - k.y) * c.x;
    float g = (y - k.x * r - k.y * b) / (1.0 - k.x - k.y);
    return saturate(float3(r, g, b));
}

float2 erf2(float2 x) {
    float2 s = sign(x);
    float2 a = abs(x);
    x = 1.0 + (0.278393 + (0.230389 + 0.078108 * (a * a)) * a) * a;
    x *= x;
    return s - s / (x * x);
}

float gaussian(float x, float sigma) {
    return exp(-(x * x) / (2.0 * sigma * sigma)) / (2.50662827463 * sigma);
}

float shadowX(float x, float y, float sigma, float corner, float2 h, bool continuous, ContCorner cc) {
    float curved;
    if (continuous) {
        float v = h.y - abs(y);
        curved = v < cc.e ? h.x - contInset(cc, v) : h.x;
    } else {
        float delta = min(h.y - corner - abs(y), 0.0);
        curved = h.x - corner + sqrt(max(0.0, corner * corner - delta * delta));
    }
    float2 integral = 0.5 + 0.5 * erf2((x + float2(-curved, curved)) * (sqrt(0.5) / sigma));
    return integral.y - integral.x;
}

float boxShadow(float2 p, float4 rect, float sigma, float4 radii) {
    float4 r = abs(radii);
    float corner = max(max(r.x, r.y), max(r.z, r.w));
    bool continuous = any(radii < 0.0) && corner > 0.0;
    ContCorner cc = contCorner(corner, corner, corner, rect.z, rect.w);
    float2 h = rect.zw * 0.5;
    p -= rect.xy + h;
    float low = p.y - h.y;
    float high = p.y + h.y;
    float from = clamp(-3.0 * sigma, low, high);
    float to = clamp(3.0 * sigma, low, high);
    float dy = (to - from) / 4.0;
    float y = from + dy * 0.5;
    float v = 0.0;
    [loop]
    for (int n = 0; n < 4; n++) {
        v += shadowX(p.x, p.y - y, sigma, corner, h, continuous, cc) * gaussian(y, sigma) * dy;
        y += dy;
    }
    return v;
}

float3 toLinear(float3 c) {
    float3 a = abs(c);
    float3 hi = pow(max((a + 0.055) / 1.055, float3(0.0, 0.0, 0.0)), float3(2.4, 2.4, 2.4));
    float3 lo = a / 12.92;
    return sign(c) * (a <= 0.04045 ? lo : hi);
}

float3 toSRGB(float3 c) {
    float3 a = abs(c);
    float3 hi = 1.055 * pow(max(a, float3(0.0, 0.0, 0.0)), float3(1.0 / 2.4, 1.0 / 2.4, 1.0 / 2.4)) - 0.055;
    float3 lo = a * 12.92;
    return sign(c) * (a <= 0.0031308 ? lo : hi);
}

float3 cbrt3(float3 v) {
    return sign(v) * pow(max(abs(v), float3(0.0, 0.0, 0.0)), float3(1.0 / 3.0, 1.0 / 3.0, 1.0 / 3.0));
}

float3 oklab(float3 srgb) {
    float3 c = toLinear(srgb);
    float3 lms = cbrt3(float3(
        0.4122214708 * c.r + 0.5363325363 * c.g + 0.0514459929 * c.b,
        0.2119034982 * c.r + 0.6806995451 * c.g + 0.1073969566 * c.b,
        0.0883024619 * c.r + 0.2817188376 * c.g + 0.6299787005 * c.b));
    return float3(
        0.2104542553 * lms.x + 0.7936177850 * lms.y - 0.0040720468 * lms.z,
        1.9779984951 * lms.x - 2.4285922050 * lms.y + 0.4505937099 * lms.z,
        0.0259040371 * lms.x + 0.7827717662 * lms.y - 0.8086757660 * lms.z);
}

float3 fromOklab(float3 lab) {
    float3 lms = float3(
        lab.x + 0.3963377774 * lab.y + 0.2158037573 * lab.z,
        lab.x - 0.1055613458 * lab.y - 0.0638541728 * lab.z,
        lab.x - 0.0894841775 * lab.y - 1.2914855480 * lab.z);
    lms = lms * lms * lms;
    return toSRGB(float3(
        4.0767416621 * lms.x - 3.3077115913 * lms.y + 0.2309699292 * lms.z,
        -1.2684380046 * lms.x + 2.6097574011 * lms.y - 0.3413193965 * lms.z,
        -0.0041960863 * lms.x - 0.7034186147 * lms.y + 1.7076147010 * lms.z));
}

float4 stopsAt(float4 c2, float t, bool lab, bool wide) {
    int first = (int)c2.x;
    int n = (int)c2.y;
    if (n <= 0) return float4(0.0, 0.0, 0.0, 0.0);
    int k = 2 * first;
    float4 a = stops[k], ap = stops[k + 1];
    if (t <= ap.x) return premul(a);
    k = 2 * (first + n - 1);
    float4 last = stops[k], lastp = stops[k + 1];
    if (t >= lastp.x) return premul(last);
    float4 b = last, bp = lastp;
    [loop]
    for (int i = 1; i < n - 1; i++) {
        k = 2 * (first + i);
        float4 c = stops[k], cp = stops[k + 1];
        if (t < cp.x) {
            b = c;
            bp = cp;
            break;
        }
        a = c;
        ap = cp;
    }
    float f = saturate((t - ap.x) / max(bp.x - ap.x, 1e-6));
    float alpha = lerp(a.a, b.a, f);
    if (!lab) {
        return float4(lerp(a.rgb * a.a, b.rgb * b.a, f), alpha);
    }
    if (alpha <= 0.0) return float4(0.0, 0.0, 0.0, 0.0);
    float3 rgb = fromOklab(lerp(ap.yzw * a.a, bp.yzw * b.a, f) / alpha);
    return float4((wide ? rgb : saturate(rgb)) * alpha, alpha);
}

float4 paintFn(float2 p, float mode, float4 rect, float4 c1, float4 c2, float4 g, bool wide) {
    if (mode < 0.5) return premul(c1);
    if (mode > 3.5) {
        float t;
        if (mode < 5.5) {
            float2 d = g.zw - g.xy;
            t = dot(p - g.xy, d) / max(dot(d, d), 0.0001);
        } else if (mode < 7.5) {
            float2 d = p - g.xy;
            t = (atan2(d.x, -d.y) - g.z) * 0.15915494309189535;
            t -= floor(t);
        } else {
            t = length(p - g.xy) / max(g.z, 0.0001);
        }
        bool lab = (mode > 4.5 && mode < 5.5) || (mode > 6.5 && mode < 7.5) || mode > 8.5;
        return stopsAt(c2, t, lab, wide);
    }
    if (mode < 2.5) {
        float2 d = g.zw - g.xy;
        float t = saturate(dot(p - g.xy, d) / max(dot(d, d), 0.0001));
        float a = lerp(c1.a, c2.a, t);
        if (mode < 1.5) {
            return float4(lerp(c1.rgb * c1.a, c2.rgb * c2.a, t), a);
        }
        float3 lab = lerp(oklab(c1.rgb) * c1.a, oklab(c2.rgb) * c2.a, t);
        if (a <= 0.0) return float4(0.0, 0.0, 0.0, 0.0);
        float3 rgb = fromOklab(lab / a);
        return float4((wide ? rgb : saturate(rgb)) * a, a);
    }
    float s = dot(p - rect.xy, g.xy);
    float phase = s - g.w * floor(s / g.w);
    float cov = coverageFn(min(max(-phase, phase - g.z), g.w - phase));
    return premul(c1) * cov + premul(c2) * (1.0 - cov);
}

float dashFn(float2 p, float4 rect, float4 w) {
    float2 q = p - rect.xy;
    float dt = w.x > 0.0 ? q.y / w.x : 1e9;
    float dr = w.y > 0.0 ? (rect.z - q.x) / w.y : 1e9;
    float db = w.z > 0.0 ? (rect.w - q.y) / w.z : 1e9;
    float dl = w.w > 0.0 ? q.x / w.w : 1e9;
    float s, len, bw;
    if (dt <= dr && dt <= db && dt <= dl) {
        s = q.x; len = rect.z; bw = w.x;
    } else if (dr <= db && dr <= dl) {
        s = q.y; len = rect.w; bw = w.y;
    } else if (db <= dl) {
        s = rect.z - q.x; len = rect.z; bw = w.z;
    } else {
        s = rect.w - q.y; len = rect.w; bw = w.w;
    }
    float n = max(1.0, floor((len / (3.0 * bw) + 1.0) * 0.5 + 0.5));
    float period = 6.0 * bw;
    n += n * period <= len ? 1.0 : 0.0;
    n -= (n - 1.0) * period > len ? 1.0 : 0.0;
    float seg = len / (2.0 * n - 1.0);
    float k = floor(s / seg);
    float f = s - k * seg;
    float edge = min(f, seg - f);
    return coverageFn(k - 2.0 * floor(k * 0.5) < 0.5 ? -edge : edge);
}

#ifdef DUAL
struct PSOut {
    float4 color : SV_Target0;
    float4 alpha : SV_Target1;
};
#else
struct PSOut {
    float4 color : SV_Target0;
};
#endif

PSOut main(VSOut inp) {
    Inst i = insts[inp.vInst];
    float2 fragCoord = inp.pos.xy;
    float2 gDx = ddx(inp.vP);
    float2 gDy = ddy(inp.vP);
    float2 gP = i.transform0.w < 0.5 ? fragCoord : inp.vP;
    float2 dtex = fwidth(inp.vTex);
    float2 p = gP;
    float kind = i.params.x;

    PSOut o;
    float4 res = float4(0.0, 0.0, 0.0, 0.0);

#if PLAIN_ONLY
    res = premul(i.color) * rectCoverage(p, i.rect, i.radii);
    res *= clipCoverage(i, fragCoord, inp.vWorld, gP, gDx, gDy) * i.params.w;
    o.color = res;
    return o;
#else
    [branch]
    if (kind < 0.5 && i.transform0.w < 0.5 && i.params.z < 0.5 && !any(i.uv > 0.0)) {
        res = premul(i.color) * rectCoverage(p, i.rect, i.radii);
    } else {
        Frame fr = frameOf(i, fragCoord, inp.vWorld);
        bool wide = globals.z > 0.5;
        float glyphCov = 1.0;
        [branch]
        if (i.transform0.w > 0.5) {
            glyphCov = localCoverage(p, i.rect, float4(0.0, 0.0, 0.0, 0.0), 1.0, fr, gDx, gDy);
        }

        [branch]
        if (kind < 0.5) {
            float outer = localCoverage(p, i.rect, i.radii, i.transform0.w, fr, gDx, gDy);
            bool borderPaint = i.params.y > 1.5;
            float4 pc = paintFn(p, i.params.z, i.rect, i.color, i.color2, i.grad, wide);
            res = (borderPaint ? premul(i.color) : pc) * outer;
            float4 bw = i.uv;
            if (any(bw > 0.0)) {
                float4 ir = float4(i.rect.xy + bw.wx, i.rect.zw - bw.yz - bw.wx);
                float innerCov = (ir.z > 0.0 && ir.w > 0.0) ? localCoverage(p, ir, i.inner, i.transform0.w, fr, gDx, gDy) : 0.0;
                float bc = saturate(outer - innerCov);
                float dashed = i.params.y - (borderPaint ? 2.0 : 0.0);
                if (dashed > 0.5) {
                    bc *= dashFn(p, i.rect, bw);
                }
                float4 b = (borderPaint ? pc * float4(i.border.rgb * i.border.a, i.border.a) : premul(i.border)) * bc;
                res = b + res * (1.0 - b.a);
            }
        } else if (kind < 1.5 && i.params.y > 0.5) {
            float sigma = i.params.z;
            float hole = 0.0;
            if (i.uv.z > 0.0 && i.uv.w > 0.0) {
                hole = sigma > 0.0 ? boxShadow(p, i.uv, sigma, i.inner) : localCoverage(p, i.uv, i.inner, i.transform0.w, fr, gDx, gDy);
            }
            res = premul(i.color) * (localCoverage(p, i.rect, i.radii, i.transform0.w, fr, gDx, gDy) * (1.0 - hole));
        } else if (kind < 1.5) {
            float sigma = i.params.z;
            float s = sigma > 0.0 ? boxShadow(p, i.rect, sigma, i.radii) : localCoverage(p, i.rect, i.radii, i.transform0.w, fr, gDx, gDy);
            if (i.uv.z > 0.0 && i.uv.w > 0.0) {
                s *= 1.0 - localCoverage(p, i.uv, i.inner, i.transform0.w, fr, gDx, gDy);
            }
            res = premul(i.color) * s;
        } else if (kind < 2.5) {
            float4 c = paintFn(p, i.params.z, i.rect, i.color, i.color2, i.grad, wide);
            res = c * textCoverage(sampleLocal(uMask, inp.vTex, i.uv, i.transform0.w).r, unpremul(c), i.inner.x, i.inner.y, i.radii) * glyphCov;
        } else if (kind < 3.5) {
            res = sampleLocal(uColor, inp.vTex, i.uv, i.transform0.w) * i.color.a * glyphCov;
        } else if (kind < 4.5) {
            if (i.params.y > 1.5) {
                float code = i.params.y - 2.0;
                float gray = code > 7.5 ? 1.0 : 0.0;
                uint iw, ih, cw, ch;
                uImage.GetDimensions(iw, ih);
                uChroma.GetDimensions(cw, ch);
                float2 cs = float2((float)iw, (float)ih) / max(2.0 * float2((float)cw, (float)ch), float2(1.0, 1.0));
                res = float4(yuvToRGB(
                    sampleImage(uImage, inp.vTex, i.uv, i.params.z, dtex).r,
                    sampleImage(uChroma, inp.vTex * cs, i.uv * cs.xyxy, i.params.z, dtex * cs).rg,
                    code - 8.0 * gray), 1.0);
                if (gray > 0.5) {
                    res.rgb = dot(res.rgb, float3(0.2126, 0.7152, 0.0722)).xxx;
                }
            } else {
                res = sampleImage(uImage, inp.vTex, i.uv, i.params.z, dtex);
                if (i.params.y > 0.5) {
                    res.rgb = dot(res.rgb, float3(0.2126, 0.7152, 0.0722)).xxx;
                }
            }
            res = tintFn(res, i.color) * localCoverage(p, i.rect, i.radii, i.transform0.w, fr, gDx, gDy);
        } else {
            float4 c = paintFn(p, i.params.z, i.rect, i.color, i.color2, i.grad, wide);
            float3 straight = unpremul(c);
            if (i.transform0.w > 0.5) {
                float3 rgb = sampleLocal(uColor, inp.vTex, i.uv, 1.0).rgb;
                res = c * textCoverage((rgb.r + rgb.g + rgb.b) / 3.0, straight, i.inner.x, i.inner.y, i.radii) * glyphCov;
                res *= clipCoverage(i, fragCoord, inp.vWorld, gP, gDx, gDy) * i.params.w;
                o.color = res;
#ifdef DUAL
                o.alpha = res.aaaa;
#endif
                return o;
            }
            float3 a = subpixelCoverage(sampleLocal(uColor, inp.vTex, i.uv, i.transform0.w).rgb, straight, i.inner.x, i.inner.y, i.radii);
            float3 w = a * c.a * clipCoverage(i, fragCoord, inp.vWorld, gP, gDx, gDy) * i.params.w;
            float wa = (w.r + w.g + w.b) / 3.0;
#ifdef DUAL
            o.color = float4(straight * w, wa);
            o.alpha = float4(w, wa);
#else
            o.color = float4(straight * wa, wa);
#endif
            return o;
        }
    }

    res *= clipCoverage(i, fragCoord, inp.vWorld, gP, gDx, gDy) * i.params.w;
    o.color = res;
#ifdef DUAL
    o.alpha = res.aaaa;
#endif
    return o;
#endif
}

#endif

#ifdef PASS_VERTEX

float4 main(uint vid : SV_VertexID) : SV_Position {
    float2 corner = float2((float)(vid & 1u), (float)(vid >> 1u));
    return float4(corner.x * 2.0 - 1.0, 1.0 - corner.y * 2.0, 0.0, 1.0);
}

#endif

#ifdef CLEAR

float4 main(float4 pos : SV_Position) : SV_Target0 {
    return clearColor;
}

#endif

#ifdef DOWN

float4 main(float4 pos : SV_Position) : SV_Target0 {
    int2 o = passOrigin + int2(pos.xy) * passDown;
    float4 c = float4(0.0, 0.0, 0.0, 0.0);
    [loop]
    for (int y = 0; y < passDown; y++) {
        [loop]
        for (int x = 0; x < passDown; x++) {
            int2 at = o + int2(x, y);
            if ((passMode & 1) != 0 && (at.x > passLimit.x || at.y > passLimit.y)) {
                continue;
            }
            int2 tc = min(at, passLimit) - passShift;
            c += uPassSrc.Load(int3(tc, 0));
        }
    }
    return c * (1.0 / (float)(passDown * passDown));
}

#endif

#ifdef BLUR

float4 main(float4 pos : SV_Position) : SV_Target0 {
    int2 at = int2(pos.xy);
    float4 c = float4(0.0, 0.0, 0.0, 0.0);
    float sum = 0.0;
    [loop]
    for (int o = -passRadius; o <= passRadius; o++) {
        float x = (float)o;
        float w = passSigma > 0.0 ? exp(-(x * x) / (2.0 * passSigma * passSigma)) : 1.0;
        int2 q = at + passDir * o;
        sum += w;
        if ((passMode & 1) != 0 && (any(q < 0) || any(q > passLimit))) {
            continue;
        }
        c += uPassSrc.Load(int3(clamp(q, int2(0, 0), passLimit), 0)) * w;
    }
    return c / sum;
}

#endif
