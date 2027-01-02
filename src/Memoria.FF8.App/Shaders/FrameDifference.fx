float2 InverseSize;
float2 ViewportOrigin;
float4 CentreBounds;
float2 CentreDestinationSize;
float4 CentreNativeViewport;
float2 CentreOutput;
Texture2D CurrentTexture : register(t0);
Texture2D PreviousTexture : register(t1);
sampler CurrentSampler : register(s0) = sampler_state
{
    Texture = <CurrentTexture>;
    MinFilter = Point;
    MagFilter = Point;
    MipFilter = Point;
    AddressU = Clamp;
    AddressV = Clamp;
};
sampler PreviousSampler : register(s1) = sampler_state
{
    Texture = <PreviousTexture>;
    MinFilter = Point;
    MagFilter = Point;
    MipFilter = Point;
    AddressU = Clamp;
    AddressV = Clamp;
};

float4 DifferencePixel(float4 position : SV_POSITION) : SV_TARGET0
{
    float2 uv = (position.xy - ViewportOrigin) * InverseSize;
    float3 difference = abs(CurrentTexture.Sample(CurrentSampler, uv).rgb - PreviousTexture.Sample(PreviousSampler, uv).rgb);
    // The output is quantized to bytes. A single RGB byte change must survive; alpha is not displayed.
    clip(max(difference.r, max(difference.g, difference.b)) - 0.5 / 255.0);
    return 0;
}

technique FrameDifference
{
    pass Pass0
    {
        PixelShader = compile ps_6_0 DifferencePixel();
    }
}

float4 SampleCentreCapture(uint2 destination)
{
    uint2 extent = (uint2)CentreBounds.zw;
    uint2 denominator = (uint2)(CentreDestinationSize * 2);
    uint2 source = (uint2)CentreBounds.xy + min(extent - 1, ((destination * 2 + 1) * extent) / denominator);
    float2 uv = ((float2)source + 0.5) * InverseSize;
    return CurrentTexture.Sample(CurrentSampler, uv);
}

float4 CentreCapturePixel(float4 position : SV_POSITION) : SV_TARGET0
{
    uint2 pixel = (uint2)position.xy;
    if (CentreOutput.y != 0)
    {
        pixel.y = (uint)CentreDestinationSize.y - 1 - pixel.y;
    }
    float4 color = SampleCentreCapture(pixel);
    if (CentreOutput.x == 2)
    {
        // Truncate to 5:6:5, then replicate high bits into the vacant low bits.
        uint3 rgb = (uint3)round(color.rgb * 255);
        color.rgb = ((rgb & uint3(248, 252, 248)) | (rgb >> uint3(5, 6, 5))) / 255.0;
    }
    if (CentreOutput.x != 0)
    {
        color.a = 1;
    }
    return color;
}

float4 NativePcCapturePixel(float4 position : SV_POSITION) : SV_TARGET0
{
    // 56D530 addresses integer native surface pixels by a 16.16 point step.
    uint2 fixedSample = (uint2)CentreNativeViewport.xy + (uint2)position.xy * (uint2)CentreNativeViewport.zw;
    return SampleCentreCapture(fixedSample >> 16);
}

technique NativePcCapture
{
    pass Pass0
    {
        PixelShader = compile ps_6_0 NativePcCapturePixel();
    }
}

technique CentreCapture
{
    pass Pass0
    {
        PixelShader = compile ps_6_0 CentreCapturePixel();
    }
}
