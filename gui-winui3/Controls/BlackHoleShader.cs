namespace RuApp.Controls;

/// <summary>
/// The black hole, as one full-screen HLSL pixel shader run every frame on the GPU.
/// <para>
/// Each pixel traces a light ray from a camera falling toward the hole through Schwarzschild
/// spacetime (M = 1; in the ray's plane u'' = 3u² − u, u = 1/r). Far rays use the weak-field
/// bending 4M/b. A ray that falls in is the shadow; one that skims r = 3 lights the photon ring;
/// one that passes through the flared accretion slab gathers glowing gas on the way (filaments
/// sheared by Keplerian rotation, relativistic beaming, plasma flares); one that escapes looks up
/// the "sky", which is a snapshot of the window itself. So the real interface is lensed around
/// the hole into an Einstein ring, spirals in and is swallowed, and after the explosion the window returns behind a slow shockwave that
/// refracts it and puts it back.
/// </para>
/// </summary>
internal static class BlackHoleShader
{
    public const string Source = """
cbuffer Scene : register(b0)
{
    float2 Resolution; float Time; float CameraDistance;
    float2 Center; float TanHalf; float Disk;
    float Swirl; float Pull; float Phase; float Flash;
    float Shock; float Heat; float HoleOn; float ShadowPx;
    float2 ShakeOffset; float MaxShock; float Fade;
    float Elevation; float Azimuth; float Roll; float Jets;
    float Waves; float WavePhase; float Tear; float Streak;
    float Rebuild; float Shatter; float Dim; float ScenePad;
};

Texture2D Ui : register(t0);
SamplerState LinearClamp : register(s0);

struct VsOut { float4 Position : SV_Position; };

VsOut VSMain(uint id : SV_VertexID)
{
    VsOut o;
    float2 p = float2((id << 1) & 2, id & 2);
    o.Position = float4(p * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

static const float InnerRadius = 3.15;
static const float Pi = 3.14159265;

float Hash31(float3 p)
{
    p = frac(p * 0.3183099 + 0.1);
    p *= 17.0;
    return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float Noise3(float3 x)
{
    float3 i = floor(x);
    float3 f = frac(x);
    f = f * f * (3 - 2 * f);
    return lerp(
        lerp(lerp(Hash31(i), Hash31(i + float3(1, 0, 0)), f.x),
             lerp(Hash31(i + float3(0, 1, 0)), Hash31(i + float3(1, 1, 0)), f.x), f.y),
        lerp(lerp(Hash31(i + float3(0, 0, 1)), Hash31(i + float3(1, 0, 1)), f.x),
             lerp(Hash31(i + float3(0, 1, 1)), Hash31(i + float3(1, 1, 1)), f.x), f.y), f.z);
}

// Gas filaments: many cells across the radius, few around the orbit, so they are long fibres.
float Fibres(float r, float ang, float level)
{
    float3 p = float3(r * 2.4, cos(ang) * 1.7, sin(ang) * 1.7) + level * 0.45;
    float n = 0, a = 0.5;
    [unroll] for (int o = 0; o < 4; o++)
    {
        // Fine structure boils over time while the large filaments are carried round.
        float v = Noise3(p + Time * 0.09 * o);
        n += a * (1 - abs(2 * v - 1));
        p = p * float3(2.3, 1.55, 1.55) + 7.13;
        a *= 0.55;
    }
    return saturate((n - 0.38) * 2.0);
}

float3 Ramp(float heat)
{
    float3 c = lerp(float3(0.32, 0.07, 0.03), float3(0.96, 0.42, 0.2), saturate(heat * 2.0));
    c = lerp(c, float3(1.0, 0.72, 0.5), saturate(heat * 1.4 - 0.45));
    c = lerp(c, float3(1.0, 0.94, 0.86), saturate(heat * 1.1 - 0.95));
    return c;
}

float3 Filmic(float3 x)
{
    return saturate(x * (2.51 * x + 0.03) / (x * (2.43 * x + 0.59) + 0.14));
}

float3 Space(float3 d)
{
    float3 g = floor(d * 260);
    float h = Hash31(g);
    float star = h > 0.9965 ? pow(Hash31(g + 3.1), 6) * 1.6 : 0;
    return float3(0.014, 0.009, 0.008) + star * float3(0.9, 0.92, 1.0);
}

// The sky is the window: a direction becomes a pixel of the snapshot, after the suction warp.
float3 Sky(float3 d, float3 camF, float3 camR, float3 camU)
{
    float z = dot(d, camF);
    if (z <= 0.05) return Space(d);
    float2 s = float2(dot(d, camR), dot(d, camU)) / z / TanHalf;
    float2 q = float2(s.x, -s.y) * Resolution.y * 0.5;
    float2 screen = Center + q;
    float rr = length(q) + 1e-3;
    float2 radial = q / rr;
    float angle = atan2(q.y, q.x);

    // Gravitational waves: rings of stretched space running out from the hole.
    float wave = sin(rr * 0.035 - WavePhase) * exp(-rr / (Resolution.y * 0.9)) * Waves;
    q += radial * wave * 14;

    // Behind the shockwave the window is whole again.
    float restore = Shock >= 0 ? smoothstep(Shock - 260, Shock + 30, rr) : 1;

    // Tidal tearing: streams of the window are dragged in at different rates and sheared into
    // fibres. Noise around the circle (cos, sin) keeps it smooth and seamless.
    float2 around = float2(cos(angle), sin(angle));
    float coarse = Noise3(float3(around * 3.2, rr * 0.004 + Time * 0.35));
    float fine = Noise3(float3(around * 15, rr * 0.02 - Time * 0.8));
    float drag = 1 + Tear * restore * 1.1 * (coarse - 0.5);
    float twist = Tear * restore * (0.5 * (Noise3(float3(around * 5, 9 + rr * 0.002)) - 0.5) + 0.06 * (fine - 0.5));

    float swirl = (Swirl * drag + twist) * restore * exp(-rr / (Resolution.y * 0.38));
    float sn, cs;
    sincos(swirl, sn, cs);
    q = float2(cs * q.x - sn * q.y, sn * q.x + cs * q.y);
    q *= 1 + Pull * drag * restore * (Resolution.y * 0.42) / (rr + 24);

    float2 uv = (Center + q) / Resolution;
    if (any(uv < 0) || any(uv > 1)) return Space(d);
    float3 ui = Ui.SampleLevel(LinearClamp, uv, 0).rgb;
    float edge = smoothstep(0, 0.006, min(min(uv.x, uv.y), min(1 - uv.x, 1 - uv.y)));

    // Close to the hole the window crumbles: each small cell shrinks to a grain, and some are
    // lost outright. The grains live in window coordinates, so the warp draws them into threads.
    float crumble = saturate(Shatter * 1.9 - rr / (Resolution.y * 0.75));
    if (crumble > 0)
    {
        float2 source = (Center + q) / 7;
        float2 cell = floor(source);
        float2 inside = abs(frac(source) - 0.5) * 2;
        float h = Hash31(float3(cell, 11));
        float size = 1 - crumble * (0.35 + 0.55 * h);
        float grain = 1 - smoothstep(size - 0.12, size + 0.12, max(inside.x, inside.y));
        edge *= grain * step(crumble * 0.45, Hash31(float3(cell, 23)));
    }
    return lerp(Space(d), ui, edge);
}

// After the blast the window comes back behind the shock front: bent where the front is
// passing, still rippling just inside it, then still.
float3 Reveal(float2 frag, float3 d)
{
    float2 q = frag - Center;
    float rr = length(q) + 1e-3;
    float2 radial = q / rr;
    float w = rr - Shock;
    float strength = 1 - Shock / MaxShock;
    q += radial * strength * (30 * exp(-w * w / 5200) + 7 * sin(w * 0.03) * step(w, 0) * exp(w / 240));
    float2 uv = (Center + q) / Resolution;
    if (any(uv < 0) || any(uv > 1)) return Space(d);
    float shown = (1 - smoothstep(Shock - 150, Shock + 10, rr)) * smoothstep(0, 0.35, Rebuild);
    return lerp(Space(d), Ui.SampleLevel(LinearClamp, uv, 0).rgb, shown);
}

struct SceneOut
{
    float4 Background : SV_Target0; // the lensed window, plain colour
    float4 Light : SV_Target1;      // everything that glows, in HDR, for bloom and tone mapping
};

SceneOut PSScene(VsOut input)
{
    float2 frag = input.Position.xy + ShakeOffset;
    // The camera falls in on an orbit: azimuth sweeps round, elevation sinks toward the disk.
    float ce = cos(Elevation);
    float3 camPos = float3(ce * sin(Azimuth), sin(Elevation), ce * cos(Azimuth)) * CameraDistance;
    float3 f = -normalize(camPos);
    float3 right0 = normalize(cross(f, float3(0, 1, 0)));
    float3 up0 = cross(right0, f);
    float sr, cr;
    sincos(Roll, sr, cr);
    float3 camR = cr * right0 + sr * up0;
    float3 camU = cr * up0 - sr * right0;

    float2 p = (frag - Center) / (Resolution.y * 0.5);
    float3 d = normalize(f + p.x * TanHalf * camR - p.y * TanHalf * camU);

    float3 emission = 0;
    float transmit = 1;
    bool captured = false;
    float3 dOut = d;
    float ring = 0;

    if (HoleOn > 0.5)
    {
        float3 e1 = normalize(camPos);
        float along = dot(d, e1);
        float3 perp = d - along * e1;
        float side = length(perp);
        float b = side * CameraDistance;
        if (side < 1e-6)
        {
            captured = true;
        }
        else if (b > 48)
        {
            // Weak field: bend toward the hole by 4M/b (+ second order).
            float3 e2 = perp / side;
            float3 n = normalize(e2 - dot(e2, d) * d);
            float bend = 4 / b + 11.78 / (b * b);
            dOut = normalize(cos(bend) * d - sin(bend) * n);
        }
        else
        {
            float3 e2 = perp / side;
            float u = 1 / CameraDistance;
            float v = -along / (side * CameraDistance);
            float phi = 0;
            float rmin = CameraDistance;
            float rOut = 5.5 + 15 * Disk;
            [loop] for (int s = 0; s < 190; s++)
            {
                float h = u > 0.2 ? 0.012 : u > 0.1 ? 0.022 : u > 0.045 ? 0.04 : 0.075;
                float mu = u + 0.5 * h * v;
                float mv = v + 0.5 * h * (3 * u * u - u);
                u += h * mv;
                v += h * (3 * mu * mu - mu);
                phi += h;
                if (u >= 0.5) { captured = true; break; }
                float rad = 1 / u;
                rmin = min(rmin, rad);
                if (v < 0 && rad > CameraDistance * 1.3 + 40) break;
                if (phi > 12.5) { captured = true; break; }

                float sn0, cs0;
                sincos(phi, sn0, cs0);
                float3 P0 = rad * (cs0 * e1 + sn0 * e2);
                float ds0 = h * sqrt(v * v / (u * u * u * u) + rad * rad);

                // Relativistic jets along the poles: knots of plasma racing outward.
                if (Jets > 0.001 && abs(P0.y) > 2.5 && abs(P0.y) < 46)
                {
                    float ry = length(P0.xz);
                    float width = 0.35 + 0.07 * abs(P0.y);
                    float core = exp(-ry * ry / (width * width));
                    if (core > 0.002)
                    {
                        float knots = 0.45 + 0.55 * Noise3(float3(abs(P0.y) * 0.55 - Time * 9, P0.y > 0 ? 3 : 7, 1));
                        float fall = exp(-abs(P0.y) / 22) * smoothstep(2.5, 5, abs(P0.y));
                        emission += transmit * float3(0.45, 0.62, 1.4) * core * knots * fall * Jets * ds0 * 0.9;
                    }
                }

                // Plasma plumes erupting from the inner disk, rising and fading in cycles.
                if (Disk > 0.001 && rad > 3.4 && rad < 7.2 && abs(P0.y) < 2.2)
                {
                    float th = atan2(P0.z, P0.x);
                    [unroll] for (int m = 0; m < 3; m++)
                    {
                        float cycle = frac(Time * (0.55 + 0.17 * m) + m * 0.37);
                        float pr = 4.1 + m * 0.9;
                        float pa = 1.1 + m * 2.3 - Phase * 1.3 * pow(InnerRadius / pr, 1.5);
                        float da = th - pa;
                        da -= 2 * Pi * round(da / (2 * Pi));
                        float lift = cycle * 1.7 * (m == 1 ? -1 : 1);
                        float g = exp(-pow((rad - pr) / 0.45, 2) - pow(da * rad / 0.5, 2) - pow((P0.y - lift) / 0.35, 2));
                        emission += transmit * float3(0.55, 0.75, 1.3) * g * pow(1 - cycle, 1.5) * Disk * 2.6 * ds0;
                    }
                }

                if (Disk > 0.001 && rad < rOut && rad > InnerRadius)
                {
                    float sn = sn0, cs = cs0;
                    float3 outward = cs * e1 + sn * e2;
                    float3 P = P0;
                    float H = 0.12 + 0.048 * rad;
                    float level = P.y / H;
                    if (abs(level) < 1)
                    {
                        float3 around = -sn * e1 + cs * e2;
                        float drdphi = -v / (u * u);
                        float3 tangent = normalize(drdphi * outward + rad * around);
                        float ds = h * sqrt(drdphi * drdphi + rad * rad);

                        float theta = atan2(P.z, P.x);
                        float omega = 1.3 * pow(InnerRadius / rad, 1.5);
                        float ang = theta - Phase * omega;
                        float fib = Fibres(rad, ang, level);
                        float profile = pow(InnerRadius / rad, 1.25)
                            * smoothstep(InnerRadius, InnerRadius + 0.6, rad)
                            * (1 - smoothstep(rOut * 0.42, rOut, rad));

                        // Relativistic beaming: the side moving toward us is far brighter.
                        float speed = min(0.6, sqrt(1 / max(rad - 1.5, 1)));
                        float3 velocity = float3(-sin(theta), 0, cos(theta));
                        float doppler = sqrt(1 - speed * speed) / (1 - speed * dot(velocity, -tangent));
                        float boost = clamp(pow(doppler, 2.0), 0.18, 3.0);

                        float dens = Disk * profile * exp(-2.6 * level * level) * (0.22 + 1.5 * fib);
                        float heat = dens * (1.0 + Heat * 0.45) * boost;
                        float3 glow = Ramp(heat * 0.85) * heat * 2.1;

                        // Blue-white plasma flares riding the inner disk.
                        [unroll] for (int k = 0; k < 3; k++)
                        {
                            float fr = 3.9 + k * 0.85;
                            float fa = 2.4 + k * 2.1 - Phase * 1.3 * pow(InnerRadius / fr, 1.5);
                            float da = theta - fa;
                            da -= 2 * Pi * round(da / (2 * Pi));
                            float dr = (rad - fr) / 0.5;
                            // A comet-like trail behind each hotspot as it orbits.
                            float across = da > 0 ? da * rad / 3.2 : da * rad / 0.6;
                            float g = exp(-dr * dr - across * across) * Disk
                                * (0.55 + 0.45 * sin(Time * (5.3 + k * 1.7) + k)) * (0.5 + fib);
                            glow += float3(0.5, 0.72, 1.35) * g * 3.2 + g * g * 2.5;
                        }

                        emission += transmit * glow * ds * 0.85;
                        transmit *= exp(-dens * ds * 1.15);
                        if (transmit < 0.01) break;
                    }
                }
            }

            float sn, cs;
            sincos(phi, sn, cs);
            float3 outward = cs * e1 + sn * e2;
            float3 around = -sn * e1 + cs * e2;
            dOut = normalize((-v / (u * u)) * outward + (1 / u) * around);
            ring = rmin >= 3 ? exp(-(rmin - 3) / 0.016) : 0;
        }
    }

    float3 bg = captured ? 0 : Rebuild >= 0 ? Reveal(frag, d) : Sky(dOut, f, camR, camU);
    // The window darkens and reddens as the hole grows and feeds.
    // Strong enough that a light theme still sinks into darkness and the disk keeps its contrast.
    bg *= lerp(float3(1, 1, 1), float3(0.3, 0.21, 0.17), saturate(Disk * 0.95 + Heat * 0.3)) * (1 - 0.45 * Heat);
    float3 light = emission * (0.8 - 0.25 * Heat);

    if (HoleOn > 0.5)
    {
        float2 ringDir = normalize(frag - Center + 1e-4);
        float side = pow(0.5 + 0.5 * dot(ringDir, normalize(float2(1, -0.35))), 2);
        float flicker = 0.55 + 0.9 * Noise3(float3(ringDir * 5, Phase * 1.4));
        light += lerp(float3(1.0, 0.62, 0.36), float3(0.95, 0.96, 1.0), side) * ring * (0.35 + 2.6 * side) * flicker * transmit;
        float rr = length(frag - Center);
        float halo = exp(-max(rr - ShadowPx, 0) / (ShadowPx * 1.1 + 1)) * (0.08 + 0.3 * Heat) * Disk;
        // Glow around the hole, never inside its shadow.
        light += float3(1.0, 0.5, 0.26) * halo * (captured ? 0 : 1) * smoothstep(ShadowPx * 0.95, ShadowPx * 1.2, rr);
    }

    if (Shock >= 0)
    {
        // One thin round front with a faint even wake. Noise on its radius or wake reads as
        // a cartoon starburst, so only its brightness varies, and only slightly.
        float rr = length(frag - Center);
        float2 dir = (frag - Center) / (rr + 1e-3);
        float fade = pow(saturate(1 - Shock / MaxShock), 2.2) * smoothstep(10, 90, Shock);
        float vary = 0.8 + 0.4 * Noise3(float3(dir * 2.5, 2));
        float w = rr - Shock;
        light += float3(0.96, 0.95, 0.94) * exp(-w * w / 7) * fade * vary * 0.9;
        light += float3(0.8, 0.5, 0.3) * exp(-max(-w, 0) / 40) * step(w, 0) * fade * 0.07;
    }

    bg *= 1 - Dim;
    light *= 1 - Dim;

    SceneOut o;
    o.Background = float4(bg * transmit, 1);
    // Alpha marks the shadow, so the composite can keep bloom out of it.
    o.Light = float4(light, captured ? 1 : 0);
    return o;
}

// ── Bloom ────────────────────────────────────────────────────────────────

cbuffer BloomPass : register(b1)
{
    float2 Direction; float2 SourceTexel;
    float2 TargetTexel; float2 PassPad;
};

Texture2D Source : register(t1);

// 4× downsample: four bilinear taps cover a 4×4 block.
float4 PSDown(VsOut input) : SV_Target
{
    float2 uv = input.Position.xy * TargetTexel;
    float3 sum = 0;
    sum += Source.SampleLevel(LinearClamp, uv + SourceTexel * float2(-1, -1), 0).rgb;
    sum += Source.SampleLevel(LinearClamp, uv + SourceTexel * float2(1, -1), 0).rgb;
    sum += Source.SampleLevel(LinearClamp, uv + SourceTexel * float2(-1, 1), 0).rgb;
    sum += Source.SampleLevel(LinearClamp, uv + SourceTexel * float2(1, 1), 0).rgb;
    return float4(sum * 0.25, 1);
}

// Separable Gaussian, 9 bilinear taps (≈17 texels) along Direction.
float4 PSBlur(VsOut input) : SV_Target
{
    float2 uv = input.Position.xy * TargetTexel;
    static const float weights[5] = { 0.2270270, 0.3162162, 0.0702703, 0.0315315, 0.0081081 };
    static const float offsets[5] = { 0.0, 1.3846154, 3.2307692, 5.0769231, 6.9230769 };
    float3 sum = Source.SampleLevel(LinearClamp, uv, 0).rgb * weights[0];
    [unroll] for (int i = 1; i < 5; i++)
    {
        float2 delta = Direction * SourceTexel * offsets[i] * 1.6;
        sum += Source.SampleLevel(LinearClamp, uv + delta, 0).rgb * weights[i];
        sum += Source.SampleLevel(LinearClamp, uv - delta, 0).rgb * weights[i];
    }
    return float4(sum, 1);
}

// ── Final image ──────────────────────────────────────────────────────────

Texture2D BackgroundTex : register(t2);
Texture2D LightTex : register(t3);
Texture2D BloomNear : register(t4);
Texture2D BloomFar : register(t5);

float4 PSComposite(VsOut input) : SV_Target
{
    float2 uv = input.Position.xy / Resolution;
    float2 fromCenter = uv - 0.5;
    // Lens: colours split toward the edges as the hole and the blast overdrive the optics.
    // No colour fringes once it has blown: they turned the shock front into a rainbow ring.
    float split = Rebuild >= 0 ? 0 : 0.0012 + 0.006 * Heat + 0.004 * Disk;
    float2 shift = fromCenter * split;
    float3 light;
    light.r = LightTex.SampleLevel(LinearClamp, uv + shift, 0).r;
    light.g = LightTex.SampleLevel(LinearClamp, uv, 0).g;
    light.b = LightTex.SampleLevel(LinearClamp, uv - shift, 0).b;
    float shadow = LightTex.SampleLevel(LinearClamp, uv, 0).a;
    float3 bloom = (BloomNear.SampleLevel(LinearClamp, uv, 0).rgb * 0.55
        + BloomFar.SampleLevel(LinearClamp, uv, 0).rgb * 0.75) * (1 - 0.9 * shadow);
    float3 bg;
    float bgSplit = split * saturate(Disk + Flash);
    bg.r = BackgroundTex.SampleLevel(LinearClamp, uv + fromCenter * bgSplit, 0).r;
    bg.g = BackgroundTex.SampleLevel(LinearClamp, uv, 0).g;
    bg.b = BackgroundTex.SampleLevel(LinearClamp, uv - fromCenter * bgSplit, 0).b;

    // Anamorphic streaks: bright things smear into long horizontal lines, as on film.
    float3 streak = 0;
    [unroll] for (int k = 1; k <= 8; k++)
    {
        float dx = k * k * 0.0035;
        float wk = exp(-k * 0.42);
        streak += (BloomNear.SampleLevel(LinearClamp, uv + float2(dx, 0), 0).rgb
            + BloomNear.SampleLevel(LinearClamp, uv - float2(dx, 0), 0).rgb) * wk;
    }
    bloom += streak * float3(0.55, 0.7, 1.0) * Streak * 0.22 * (1 - 0.9 * shadow);

    float3 col = bg + Filmic(light + bloom);

    // Vignette and grain, only while the hole is on screen.
    float intensity = saturate(Disk + Heat * 0.5);
    float edge = length(fromCenter * float2(Resolution.x / Resolution.y, 1));
    col *= 1 - intensity * 0.45 * smoothstep(0.35, 1.05, edge);
    col += (Hash31(float3(input.Position.xy, floor(Time * 48))) - 0.5) * 0.04 * saturate(intensity + Flash);

    float away = length(fromCenter * float2(Resolution.x / Resolution.y, 1));
    col += float3(1.0, 0.92, 0.82) * Flash * (exp(-away * away * 38) + 0.06);
    // Fade hands back to the real window on the last frames.
    float3 ui = Ui.SampleLevel(LinearClamp, uv, 0).rgb;
    col = lerp(col, ui, Fade);
    return float4(col, 1);
}
""";
}
