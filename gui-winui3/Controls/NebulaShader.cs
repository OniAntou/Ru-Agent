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

    float3 base = lerp(float3(0.018, 0.028, 0.066), float3(0.043, 0.072, 0.160), smoothstep(0.0, 0.72, u.y));
    base = lerp(base, float3(0.034, 0.046, 0.092), smoothstep(0.72, 1.0, u.y));

    float s, t, w, core, halo;
    Band(u, s, t, w, core, halo);

    float2 q = float2(s * 4.2, t * 9);
    float2 wp = float2(Fbm(q + float2(2.1, 9.4) + T * float2(0.9, 0.35)), Fbm(q + float2(7.9, 3.3) - T * float2(0.4, 0.8)));
    float c = Fbm(q + 2.2 * wp - float2(T * 0.8, 0));
    float cl = smoothstep(0.34, 0.78, c);
    float fine = Fbm(float2(s * 19, t * 34) + 3 * wp - float2(T * 1.6, 0));

    float3 L = float3(0.030, 0.070, 0.190) * halo * (0.45 + 1.1 * Fbm(q * 0.6 + 4 - float2(T * 0.5, 0)));
    L += lerp(float3(0.065, 0.150, 0.420), float3(0.50, 0.66, 0.98), cl * cl) * core * (0.12 + 1.15 * cl) * (0.55 + 0.9 * fine);
    float bulge = exp(-(s - 0.66) * (s - 0.66) / 0.09) * exp(-t * t / (w * w * 0.8));
    L += float3(0.50, 0.42, 0.39) * bulge * (0.15 + 0.95 * cl) * (0.5 + fine);
    float2 rp = u - float2(0.47, 0.155) + (wp - 0.5) * 0.12;
    L += float3(0.56, 0.15, 0.24) * exp(-dot(rp, rp) / 0.0042) * (0.35 + 1.3 * fine * fine);

    // Dust lanes absorb the band, blue first.
    float dn = Fbm(float2(s * 5.5, t * 15) + wp * 2.8 + 31 - float2(T * 0.7, 0));
    float lane = smoothstep(0.47, 0.66, dn) * exp(-(t - 0.012) * (t - 0.012) / (w * w * 0.5625));
    float dn2 = Fbm(float2(s * 13, t * 30) + wp * 4 + 57);
    lane += 0.55 * smoothstep(0.52, 0.70, dn2) * core;
    L *= exp(-lane * float3(1.35, 1.65, 2.05));

    L *= 1 - 0.42 * Quiet(px);

    float3 col = base + (1 - exp(-L * float3(1.55, 1.72, 1.9))) * (1 - base);

    // Dark clouds drifting under the band.
    float2 warp = float2(Fbm(u * 3 + T * 0.25), Fbm(u * 3 + 5 - T * 0.2));
    float dk = Fbm(float2(u.x * 2.1 - T * 0.7, u.y * 6.4) + 1.6 * warp + 13);
    float zone = smoothstep(0.20, 0.46, u.y) * (1 - smoothstep(0.80, 1.02, u.y));
    float cm = smoothstep(0.45, 0.80, dk) * zone * (1 - 0.65 * smoothstep(0.2, 1.0, core));
    float rim = smoothstep(0.34, 0.52, dk) * (1 - smoothstep(0.52, 0.72, dk)) * zone;
    col = lerp(col, float3(0.017, 0.024, 0.058), cm * 0.82);
    col += float3(0.010, 0.018, 0.042) * rim;

    return float4(col, (1 - 0.45 * saturate(lane)) * (1 - 0.92 * cm));
}

float3 StarLayer(float2 px, float cell, float chance, float radius, float amount, float seed)
{
    float2 id = floor(px / cell);
    if (Hash(id + seed) > chance) return 0;
    float2 pos = (id + 0.2 + 0.6 * float2(Hash(id + seed + 3.1), Hash(id + seed + 7.7))) * cell;
    float m = pow(abs(Hash(id + seed + 11.3)), 5);
    float r = radius * (1 + m), d = length(px - pos), tint = Hash(id + seed + 19.9);
    float3 c = tint < 0.22 ? float3(1.0, 0.82, 0.66) : tint < 0.55 ? float3(0.70, 0.82, 1.0) : float3(0.93, 0.95, 1.0);
    return c * exp(-d * d / (r * r)) * amount * (0.25 + 1.5 * m);
}

float4 PSStars(Full input) : SV_Target
{
    float2 px = input.Position.xy * DipsPerPixel - Origin;
    float s, t, w, core, halo;
    Band(px / AreaHeight, s, t, w, core, halo);

    float calm = Quiet(px);
    float density = 0.025 + 0.72 * halo;
    float3 light = StarLayer(px, 5, density * 0.55, 0.52, 0.55, 1);
    light += StarLayer(px, 17, 0.09 + 0.42 * halo, 0.75, 0.9, 40);
    light += StarLayer(px, 83, 0.42, 1.15, 1.35, 90);
    light *= 1 - 0.55 * calm;

    // The grain of unresolved stars along the band.
    float grain = pow(abs(Noise(px * 0.85)), 7) + pow(abs(Noise(px * 0.47 + 91)), 9);
    light += float3(0.75, 0.82, 1.0) * grain * core * 0.4 * (1 - 0.42 * calm);
    return float4(light, 1);
}

float4 PSSky(Full input) : SV_Target
{
    float2 window = input.Position.xy * DipsPerPixel;
    float4 sky = Clouds.Sample(LinearClamp, window / TargetSize);
    float3 col = sky.rgb + Stars.Load(int3(input.Position.xy, 0)).rgb * sky.a;
    col = lerp(col, Canvas.rgb, 0.45 * (1 - smoothstep(36.0, 56.0, window.y)));
    col += (Hash(input.Position.xy) - 0.5) / 200;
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
        float size = sprite.Color.w > 1.5 ? width : width * 5;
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

    float3 light = d < 0.14 ? lerp(float3(0.9, 0.9, 0.9), color * 0.8, d / 0.14)
                 : d < 0.4 ? lerp(color * 0.8, color * 0.2, (d - 0.14) / 0.26)
                 : color * 0.2 * saturate((1 - d) / 0.6);
    // The four-point sparkle.
    float arm = i.Local.z * 4.2;
    float cross_ = max(saturate(1 - (abs(offset.x) / arm + abs(offset.y) / 0.6)),
                       saturate(1 - (abs(offset.y) / arm + abs(offset.x) / 0.6)));
    light += float3(1.0, 0.96, 0.92) * saturate(cross_ * 3) * 0.75;
    return float4(light * i.Alpha, 0);
}
""";
}
