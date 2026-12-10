namespace RuApp.Controls;

/// <summary>
/// The Nebula theme's night sky. <c>PSClouds</c> draws the drifting galaxy and dark clouds
/// (soft, so it runs at a reduced size), <c>PSStars</c> draws the fixed stars once per size,
/// <c>PSSky</c> puts the two together, and the sprite pair draws meteors and twinkles over it.
/// Coordinates are DIPs from the chat area's top-left corner, so the sky lines up with the
/// conversation however wide the sidebar is.
/// </summary>
internal static class NebulaShader
{
    public const string Source = """
cbuffer Frame : register(b0)
{
    float2 Origin;          // chat area top-left, in window DIPs
    float DipsPerPixel;     // of the target being drawn
    float AreaHeight;       // chat area height in DIPs
    float4 Calm;            // greeting centre and half size, chat DIPs
    float4 Canvas;          // theme canvas colour, for the title bar shade
    float2 TargetSize;      // window size in DIPs
    float Time;             // cloud phase
    uint FirstSprite;
};

Texture2D Clouds : register(t0);
Texture2D Stars : register(t1);
SamplerState LinearClamp : register(s0);

struct Full { float4 Position : SV_Position; };

Full VSFull(uint id : SV_VertexID)
{
    Full o;
    float2 p = float2((id << 1) & 2, id & 2);
    o.Position = float4(p * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

float Hash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float Noise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x),
                lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
}

float Fbm(float2 p)
{
    float v = 0, a = 0.5;
    for (int i = 0; i < 6; i++)
    {
        v += a * Noise(p);
        p = float2(1.6 * p.x - 1.2 * p.y, 1.2 * p.x + 1.6 * p.y);
        a *= 0.5;
    }
    return v;
}

// The galaxy's fixed path: s runs along it, t across it.
void Band(float2 u, out float s, out float t, out float w, out float core, out float halo)
{
    float2 a = float2(0.02, -0.12), d = normalize(float2(1.78, 0.74) - a), n = float2(-d.y, d.x);
    s = dot(u - a, d);
    t = dot(u - a, n) + (Fbm(float2(s * 2.3, 1.7)) - 0.5) * 0.16;
    w = 0.074 + 0.105 * Fbm(float2(s * 2.1, 8.3));
    core = exp(-t * t / (w * w));
    halo = exp(-t * t / (w * w * 7));
}

float Quiet(float2 px)
{
    float2 q = (px - Calm.xy) / Calm.zw;
    return exp(-dot(q * q, q * q));
}

// rgb: sky without stars. a: how much of the starlight gets through the clouds here.
float4 PSClouds(Full input) : SV_Target
{
    float2 px = input.Position.xy * DipsPerPixel - Origin;
    float2 u = px / AreaHeight;
    float T = Time;

    // Deep indigo overhead, a bluer night toward the middle, darker again at the foot.
    float3 base = lerp(float3(0.010, 0.013, 0.040), float3(0.040, 0.050, 0.130), smoothstep(0.0, 0.70, u.y));
    base = lerp(base, float3(0.016, 0.022, 0.060), smoothstep(0.70, 1.0, u.y));

    float s, t, w, core, halo;
    Band(u, s, t, w, core, halo);

    float2 q = float2(s * 4.2, t * 9);
    float2 wp = float2(Fbm(q + float2(2.1, 9.4) + T * float2(0.9, 0.35)), Fbm(q + float2(7.9, 3.3) - T * float2(0.4, 0.8)));
    float c = Fbm(q + 2.2 * wp - float2(T * 0.8, 0));
    float cl = smoothstep(0.30, 0.74, c);
    float fine = Fbm(float2(s * 19, t * 34) + 3 * wp - float2(T * 1.6, 0));
    float hue = Fbm(q * 0.6 + 4 + wp - float2(T * 0.5, 0));

    // A wide blue glow, then the azure-to-white core in bright clumps.
    float glow = exp(-t * t / (w * w * 16));
    float3 L = float3(0.010, 0.026, 0.110) * glow * (0.6 + 0.7 * hue);
    L += float3(0.040, 0.080, 0.240) * halo * (0.25 + 1.2 * hue);
    L += float3(0.020, 0.110, 0.130) * halo * (1 - core) * smoothstep(0.35, 0.7, fine);
    float3 lit = lerp(float3(0.10, 0.32, 1.00), float3(0.86, 0.95, 1.15), cl * cl);
    L += lit * core * (0.18 + 1.9 * cl) * (0.45 + 1.1 * fine);
    float bulge = exp(-(s - 0.66) * (s - 0.66) / 0.09) * exp(-t * t / (w * w * 0.8));
    L += float3(0.60, 0.72, 1.00) * bulge * (0.25 + 1.2 * cl) * (0.5 + fine);

    // Violet and rose knots strung along the band.
    float knots = smoothstep(0.56, 0.76, hue) * (core + 0.2 * halo) * (0.3 + 1.2 * fine);
    L += lerp(float3(0.34, 0.14, 0.80), float3(0.95, 0.20, 0.52), smoothstep(0.35, 0.70, fine)) * knots * 0.6;
    float2 rp = u - float2(0.47, 0.155) + (wp - 0.5) * 0.12;
    L += float3(0.90, 0.22, 0.48) * exp(-dot(rp, rp) / 0.0042) * (0.35 + 1.3 * fine * fine);

    // Dust lanes cut the band down to night blue.
    float dn = Fbm(float2(s * 5.5, t * 15) + wp * 2.8 + 31 - float2(T * 0.7, 0));
    float lane = smoothstep(0.47, 0.66, dn) * exp(-(t - 0.012) * (t - 0.012) / (w * w * 0.5625));
    float dn2 = Fbm(float2(s * 13, t * 30) + wp * 4 + 57);
    lane += 0.55 * smoothstep(0.52, 0.70, dn2) * core;
    L *= exp(-lane * float3(2.3, 2.0, 1.6));

    L *= 1 - 0.42 * Quiet(px);

    float3 col = base + (1 - exp(-L * float3(1.5, 1.7, 1.9))) * (1 - base);

    // Dark clouds drift across the sky; the edges facing the band catch its light.
    float2 warp = float2(Fbm(u * 3 + T * 0.25), Fbm(u * 3 + 5 - T * 0.2));
    float dk = Fbm(float2(u.x * 2.1 - T * 0.7, u.y * 6.4) + 1.6 * warp + 13);
    float zone = smoothstep(0.10, 0.40, u.y) * (1 - 0.5 * smoothstep(0.85, 1.05, u.y));
    float cm = smoothstep(0.44, 0.74, dk) * zone * (1 - 0.70 * smoothstep(0.2, 1.0, core));
    float rim = smoothstep(0.36, 0.50, dk) * (1 - smoothstep(0.50, 0.66, dk)) * zone;
    float3 body = lerp(float3(0.006, 0.009, 0.026), float3(0.030, 0.050, 0.120), saturate(halo + 0.4 * glow));
    col = lerp(col, body, cm * 0.92);
    col += lerp(float3(0.016, 0.030, 0.080), float3(0.16, 0.30, 0.62), saturate(halo * 1.4)) * rim * (0.5 + warp.x);

    return float4(col, (1 - 0.45 * saturate(lane)) * (1 - 0.94 * cm));
}

float3 StarLayer(float2 px, float cell, float chance, float radius, float amount, float seed, float spikes = 0)
{
    float2 id = floor(px / cell);
    if (Hash(id + seed) > chance) return 0;
    float2 pos = (id + 0.2 + 0.6 * float2(Hash(id + seed + 3.1), Hash(id + seed + 7.7))) * cell;
    float m = pow(abs(Hash(id + seed + 11.3)), 5);
    float r = radius * (1 + m), d = length(px - pos), tint = Hash(id + seed + 19.9);
    float3 c = tint < 0.22 ? float3(1.0, 0.82, 0.66) : tint < 0.55 ? float3(0.70, 0.82, 1.0) : float3(0.93, 0.95, 1.0);
    float3 light = c * exp(-d * d / (r * r)) * amount * (0.25 + 1.5 * m);
    // The brightest few wear a soft halo and four thin spikes.
    if (spikes > 0 && m > 0.4)
    {
        float2 o = abs(px - pos);
        float arm = spikes * m;
        float cross_ = exp(-o.x / arm - o.y * o.y / 0.35) + exp(-o.y / arm - o.x * o.x / 0.35);
        light += c * (cross_ * 0.9 + exp(-d * d / (r * r * 16)) * 0.35) * amount * m;
    }
    return light;
}

float4 PSStars(Full input) : SV_Target
{
    float2 px = input.Position.xy * DipsPerPixel - Origin;
    float s, t, w, core, halo;
    Band(px / AreaHeight, s, t, w, core, halo);

    float calm = Quiet(px);
    // Star clouds: far denser inside the band, and clumped there.
    float clump = 0.6 + 0.8 * Noise(px / 46);
    float density = 0.03 + 0.85 * halo * clump;
    float3 light = StarLayer(px, 4, density * 0.6, 0.48, 0.6, 1);
    light += StarLayer(px, 13, 0.08 + 0.55 * halo * clump, 0.7, 0.95, 40);
    light += StarLayer(px, 61, 0.40, 1.1, 1.4, 90, 22);
    light *= 1 - 0.55 * calm;

    // The grain of unresolved stars along the band.
    float grain = pow(abs(Noise(px * 0.85)), 6) + pow(abs(Noise(px * 0.47 + 91)), 8);
    light += float3(0.70, 0.84, 1.0) * grain * (core + 0.3 * halo) * 0.65 * (1 - 0.42 * calm);
    return float4(light, 1);
}

float4 PSSky(Full input) : SV_Target
{
    float2 window = input.Position.xy * DipsPerPixel;
    float4 sky = Clouds.Sample(LinearClamp, window / TargetSize);
    float3 col = sky.rgb + Stars.Load(int3(input.Position.xy, 0)).rgb * sky.a;
    // A film grade: muted, cooler shadows, a gentle S-curve, and a vignette that pulls the eye in.
    float luma = dot(col, float3(0.2126, 0.7152, 0.0722));
    col = lerp(lerp(luma * float3(0.78, 0.84, 1.12), col, 0.72), col, smoothstep(0.18, 0.6, luma));
    col = pow(saturate(col), 1.12) * 1.08;
    float2 v = (window / TargetSize - float2(0.55, 0.42)) * float2(1.0, 1.25);
    col *= 1 - 0.62 * smoothstep(0.10, 0.62, dot(v, v));
    col = lerp(col, Canvas.rgb, 0.45 * (1 - smoothstep(36.0, 56.0, window.y)));
    col += (Hash(input.Position.xy) - 0.5) / 160;
    return float4(col, 1);
}

struct Sprite
{
    float4 Arc;    // centre, radius, start angle
    float4 Shape;  // head and tail distance along the arc, width, alpha
    float4 Color;  // rgb, kind: 0 streak, 1 meteor head, 2 twinkling star
};

StructuredBuffer<Sprite> Sprites : register(t2);

struct SpriteOut
{
    float4 Position : SV_Position;
    float4 Color : COLOR0;
    float4 Local : TEXCOORD0; // streak: along, across, half width. head: offset, width
    float Alpha : TEXCOORD1;
};

// A streak is a strip of 16 rungs along its arc; the last rung is the pointed tip.
SpriteOut VSSprite(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    Sprite sprite = Sprites[FirstSprite + instance];
    float head = sprite.Shape.x, tail = sprite.Shape.y, width = sprite.Shape.z;
    SpriteOut o;
    o.Color = sprite.Color;
    o.Alpha = sprite.Shape.w;
    float2 p;

    if (sprite.Color.w < 0.5)
    {
        uint rung = vertex / 2;
        float side = (vertex & 1) ? 1 : -1;
        float f = min(rung / 14.0, 1.0);
        float angle = sprite.Arc.w - (tail + (head - tail) * f) / sprite.Arc.z;
        float2 radial = float2(cos(angle), sin(angle));
        float halfWidth = rung > 14 ? 0 : width * 0.5 * f;
        float padded = rung > 14 ? 0 : halfWidth + DipsPerPixel;
        p = sprite.Arc.xy + radial * (sprite.Arc.z + side * padded);
        if (rung > 14) p += float2(radial.y, -radial.x) * width;
        o.Local = float4(f, side * padded, halfWidth, 0);
    }
    else
    {
        // Heads sit at the arc's start angle minus the distance travelled; twinkles are given directly.
        float angle = sprite.Arc.w - head / sprite.Arc.z;
        p = sprite.Color.w > 1.5 ? sprite.Arc.xy : sprite.Arc.xy + float2(cos(angle), sin(angle)) * sprite.Arc.z;
        float size = sprite.Color.w > 1.5 ? width : width * 9;
        float2 corner = float2((vertex & 1) ? 1 : -1, (vertex & 2) ? 1 : -1) * size;
        p += corner;
        o.Local = float4(corner, width, size);
    }

    float2 window = p + Origin;
    o.Position = float4(window / TargetSize * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

// Output is added to the sky, so it is already multiplied by its alpha.
float4 PSSprite(SpriteOut i) : SV_Target
{
    float3 color = i.Color.rgb;
    if (i.Color.w < 0.5)
    {
        float f = i.Local.x;
        float a = f < 0.6 ? f / 0.6 * 0.55 : f < 0.93 ? lerp(0.55, 1.0, (f - 0.6) / 0.33) : 1;
        color = lerp(color, 1, saturate((f - 0.93) / 0.07));
        float coverage = saturate((i.Local.z - abs(i.Local.y)) / DipsPerPixel + 0.5);
        return float4(color * a * i.Alpha * coverage, 0);
    }

    float2 offset = i.Local.xy;
    float d = length(offset) / i.Local.w;
    if (i.Color.w > 1.5)
    {
        float3 glow = d < 0.3 ? lerp(float3(1, 1, 1), color * 0.35, d / 0.3) : color * 0.35 * saturate((1 - d) / 0.7);
        return float4(glow * i.Alpha, 0);
    }

    // A white-hot core in a coloured bloom that fades out before the quad's edge.
    float3 light = 1.1 * exp(-d * d / 0.003) + color * (1.3 * exp(-d * d / 0.015) + 0.55 * exp(-d * d / 0.07));
    light *= saturate((1 - d) / 0.35);
    // The four-point sparkle.
    float arm = i.Local.z * 6.5;
    float cross_ = max(saturate(1 - (abs(offset.x) / arm + abs(offset.y) / 0.6)),
                       saturate(1 - (abs(offset.y) / arm + abs(offset.x) / 0.6)));
    light += lerp(float3(1.0, 0.97, 0.94), color, 0.3) * saturate(cross_ * 3) * 0.8;
    return float4(light * i.Alpha, 0);
}
""";
}
