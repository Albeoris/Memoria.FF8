float2 InverseSize;
float2 Pivot;
float4 Rush;
Texture2D SourceFrame : register(t0);
sampler PointSampler : register(s0) = sampler_state
{
    Texture = <SourceFrame>;
    MinFilter = Point;
    MagFilter = Point;
    MipFilter = Point;
    AddressU = Clamp;
    AddressV = Clamp;
};

float4 SpiralPixel(float4 position : SV_POSITION) : SV_TARGET0
{
    float2 uv = position.xy * InverseSize;
    float3 base = SourceFrame.Sample(PointSampler, uv).rgb;
    float loss = Rush.z * (1.0 + length(2.0 * uv - 1.0));
    // The subtractive pass originally wrote a UNORM surface before blending.
    float3 dark = round(saturate(base - loss) * 255.0) / 255.0;
    float2 radial = (uv - Pivot) * Rush.y;
    float twist = sin(Rush.x * length(radial));
    float s, c;
    sincos(twist, s, c);
    float2 rotated = c * radial + s * float2(-radial.y, radial.x);
    float3 trail = SourceFrame.Sample(PointSampler, Pivot + rotated).rgb;
    return float4(dark + Rush.w * trail, 1.0);
}

technique Spiral
{
    pass Pass0
    {
        PixelShader = compile ps_6_0 SpiralPixel();
    }
}
