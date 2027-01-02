float Time;
float Aspect;
float InverseHeight;
float4 Wave;
float2 Frequency;
float4 Skyline;
Texture2D Texture : register(t0);
sampler TextureSampler : register(s0) = sampler_state
{
    Texture = <Texture>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};

// The density field repeats every 256 cells. The wind advances by an integer
// number of tiles in 1024 seconds and the octaves preserve both lattice axes.
float lattice(float2 cell)
{
    float2 wrapped = cell - 256 * floor(cell / 256);
    float3 h = frac(wrapped.xyx * float3(0.1031, 0.1030, 0.0973));
    h += dot(h, h.yzx + 33.33);
    return frac((h.x + h.y) * h.z);
}

float noise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(lattice(i), lattice(i + float2(1, 0)), f.x), lerp(lattice(i + float2(0, 1)), lattice(i + 1), f.x), f.y);
}

float clouds(float2 p)
{
    float density = 0;
    float weight = 0.515;
    [unroll]
    for (int i = 0; i < 5; i++)
    {
        density += noise(p) * weight;
        p = float2(p.x - 2 * p.y, 2 * p.x + p.y) + 13.7;
        weight *= 0.5;
    }
    return density;
}

float gaussian(float d)
{
    return exp(-d * d);
}

// Advection along the arc and turbulence across it run at different speeds.
float3 sky(float2 uv)
{
    // Sample one continuous cloud field along the arc. Only its brightness
    // and width depend on distance from the crystal.
    float x = uv.x * 2 - 1;
    float side = abs(x);
    const float seed = 72;
    float y = uv.y - (0.408 - 0.56 * x * x);
    float wind = Time * 0.25;
    float flow = clouds(float2(5 * x + wind, 9 * y + seed));
    float height = y + (flow - 0.5) * 0.099;
    float silk = clouds(float2(12 * x + wind, 66 * height + seed + flow * 2));
    float fibres = clouds(float2(19 * x + wind, 151 * height + seed + silk * 2));
    float belt = smoothstep(0.045, 0.52, side) * gaussian(height / (0.032 + side * 0.048));
    float rim = gaussian((height + silk * 0.03 - 0.026) * 100) * silk;
    float3 zenith = float3(0.004, 0.015, 0.047) + float3(0.036, 0.07, 0.16) * flow;
    float3 haze = float3(0.058, 0.113, 0.235) * gaussian(height * 5.7) * (0.3 + flow) * smoothstep(0, 0.4, side);
    float3 high = float3(0.36, 0.45, 0.61) * (silk * silk * 0.95 + fibres * 0.31 + rim * 0.45) * belt;
    float3 veil = float3(0.15, 0.25, 0.44) * gaussian((uv.y - 0.335) * 7) * smoothstep(0.35, 0.76, side) * (0.4 + flow);
    return zenith + haze + high + veil;
}

float4 SurfacePixel(float4 position : SV_POSITION, float4 color : COLOR0, float2 uv : TEXCOORD0) : SV_TARGET
{
    [branch]
    if (uv.y > 0.58)
    {
        return float4(0, 0, 0, 1);
    }

    float3 result = sky(uv);
    // Keep the architecture and the glint on the blade registered at all
    // aspect ratios. Only sample the skyline on the right of the painting.
    float2 city = (uv - float2(0.89, 0.4)) * float2(clamp(Aspect, 1.26, 2.45) * 941 / 1672, 1) + float2(0.89, 0.4);
    float2 skylineUV = (city * float2(1672, 941) - Skyline.xy) / Skyline.zw;
    float3 towers = Texture.Sample(TextureSampler, skylineUV).rgb;
    float skyline = smoothstep(0.70, 0.75, city.x) * (1 - smoothstep(0.99, 1.04, city.x));
    float top = lerp(0.325, 0.058, smoothstep(0.80, 0.884, city.x));
    skyline *= smoothstep(top, top + 0.071, city.y) * (1 - smoothstep(0.44, 0.555, city.y));
    float pulse = sin(Time * 6.28318530718 * (171.0 / 1024));
    float2 glint = (city - float2(1491.0 / 1672, 151.0 / 941)) * float2(1.777, 1);
    towers += float3(0.42, 0.51, 0.65) * (0.46 + 0.41 * pulse) * exp(-length(glint) * 125);
    result = lerp(result, towers, skyline);
    result *= 1 - smoothstep(0.435, 0.58, uv.y);
    return float4(result, 1);
}

float4 CompositePixel(float4 position : SV_POSITION, float4 color : COLOR0, float2 uv : TEXCOORD0) : SV_TARGET
{
    float3 result = Texture.Sample(TextureSampler, uv).rgb;
    float side = abs(uv.x * 2 - 1);
    float scale = min(1.0 / 941, Aspect / 760);
    float x = (uv.x * Aspect - max(0.145 * Aspect, 115 * scale)) / scale;
    float2 phase = x * Frequency;
    float wave = dot(Wave, float4(cos(phase.x), sin(phase.x), cos(phase.y), sin(phase.y)));
    float waterline = 0.338 + scale * (65 + wave);
    float y = uv.y - waterline;
    [branch]
    if (side > 0.24 && abs(y) < 0.16)
    {
        float wind = Time * 0.25;
        float2 p = float2(uv.x * 16 + wind, 28 * y);
        float billow = clouds(p);
        float curl = clouds(float2(uv.x * 43 - wind, p.y * 3.2 + billow * 3));
        float distance = y + (billow - 0.5) * 0.066 + (curl - 0.5) * 0.022;
        float envelope = smoothstep(0.24, 0.63, side) * (1 - smoothstep(0.102, 0.155, abs(y)));
        float opacity = gaussian(distance / 0.043) * envelope;
        // The hull disappears into the bank below the crest. Let the bridge
        // on the far shore show through its thinner, more distant veil.
        opacity = max(opacity, smoothstep(-0.02, 0.002, y) * gaussian(y * 19) * gaussian(x / 143));
        opacity *= 1 - 0.46 * smoothstep(0.63, 0.79, uv.x);
        float density = saturate(0.26 + billow * 0.64 + curl * 0.45);
        float3 mist = lerp(float3(0.054, 0.124, 0.27), float3(0.5, 0.64, 0.88), pow(saturate(curl * 0.71 + billow * 0.63), 3));
        result = lerp(result, mist, density * opacity);
        result += float3(0.17, 0.27, 0.46) * envelope * gaussian((distance + 0.021) * 75) * curl * curl;
    }
    [branch]
    if (side > 0.56 && uv.y > 0.81)
    {
        float wisp = clouds(float2(uv.x * 15 - Time * 0.25, uv.y * 42));
        float fringe = gaussian((uv.y - 1.105 + 0.23 * side + 0.09 * (wisp - 0.5)) * 29);
        result += float3(0.079, 0.155, 0.32) * smoothstep(0.56, 1.0, side) * wisp * fringe;
    }

    float tracking = min(1, Aspect * 0.5625);
    float lineY = uv.y - (522 + 89 * tracking) / 900;
    float glow = exp(-abs(lineY) / max(InverseHeight * 0.77, 0.00055)) + 0.07 * exp(-abs(lineY) * 150);
    result += float3(0.85, 0.52, 0.19) * glow * (1 - smoothstep(0.08, 0.9, side * Aspect * 0.5625 / tracking));
    return float4(result, 1);
}

technique Surface
{
    pass Pass0
    {
        PixelShader = compile ps_6_0 SurfacePixel();
    }
}

technique Composite
{
    pass Pass0
    {
        PixelShader = compile ps_6_0 CompositePixel();
    }
}
