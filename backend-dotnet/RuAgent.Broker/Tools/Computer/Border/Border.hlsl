// The agent border's kernel (ADR 0073), after DeepSeek Harness v0.3.0-rc.2 Border.hlsl (MIT; the
// licence is in BorderColor.hlsli). One draw fills one strip of the border: a full-viewport triangle whose
// pixels sample the colour function at their position in the target window.
#include "BorderColor.hlsli"

cbuffer BorderParameters : register(b0) {
    float2 strip;    // the strip's origin in the window, device pixels
    float2 unused;
    float4 window;   // logical width, height, corner radius and scale
    float4 timing;   // x: seconds since the border appeared; 2 or more is the settled border
    float4 base;     // the mode colour's three stops, straight sRGB with alpha 1
    float4 mid;
    float4 accent;
};

struct BorderVertex {
    float4 position : SV_Position;
    nointerpolation float4 metrics0 : METRICS0;
    nointerpolation float4 metrics1 : METRICS1;
};

BorderVertex borderVertex(uint id : SV_VertexID) {
    BorderVertex result;
    result.position = float4(id == 1 ? 3.f : -1.f, id == 2 ? 3.f : -1.f, 0.f, 1.f);
    result.metrics0 = border_metrics0(window.x, window.y, timing.x);
    result.metrics1 = border_metrics1(window.x, window.y, window.z);
    return result;
}

float4 borderFragment(BorderVertex input) : SV_Target {
    float2 sampleAt = (strip + floor(input.position.xy) + 0.5f) / window.w;
    return round(255.f * saturate(border_pixel(sampleAt.x, sampleAt.y, window.x, window.y, window.z, window.w,
                                               timing.x, input.metrics0, input.metrics1, base, mid, accent))) / 255.f;
}
