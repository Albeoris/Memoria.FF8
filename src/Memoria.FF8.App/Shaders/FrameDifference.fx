#if VULKAN || DIRECTX12
#define VS_PROFILE vs_6_0
#define PS_PROFILE ps_6_0
#define SAMPLE_TEXTURE(textureName, samplerName, uv) textureName.Sample(samplerName, uv)
#else
#define VS_PROFILE vs_4_0
#define PS_PROFILE ps_4_0
#define SAMPLE_TEXTURE(textureName, samplerName, uv) tex2D(samplerName, uv)
#endif

float2 InverseSize;
float2 ViewportOrigin;
float4 CentreBounds;
float2 CentreDestinationSize;
float4 CentreNativeViewport;
#if VULKAN || DIRECTX12
Texture2D CurrentTexture : register(t0);
#else
texture CurrentTexture;
#endif
#if VULKAN || DIRECTX12
Texture2D PreviousTexture : register(t1);
#else
texture PreviousTexture;
#endif
#if VULKAN || DIRECTX12
sampler CurrentSampler : register(s0) = sampler_state
#else
sampler CurrentSampler = sampler_state
#endif
{
    Texture = <CurrentTexture>;
    MinFilter = Point;
    MagFilter = Point;
    MipFilter = Point;
    AddressU = Clamp;
    AddressV = Clamp;
};
#if VULKAN || DIRECTX12
sampler PreviousSampler : register(s1) = sampler_state
#else
sampler PreviousSampler = sampler_state
#endif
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
    float3 difference = abs(SAMPLE_TEXTURE(CurrentTexture, CurrentSampler, uv).rgb - SAMPLE_TEXTURE(PreviousTexture, PreviousSampler, uv).rgb);
    // The output is quantized to bytes. A single RGB byte change must survive; alpha is not displayed.
    clip(max(difference.r, max(difference.g, difference.b)) - 0.5 / 255.0);
    return 0;
}

technique FrameDifference
{
    pass Pass0
    {
        PixelShader = compile PS_PROFILE DifferencePixel();
    }
}

float4 SampleCentreCapture(uint2 destination)
{
    uint2 extent = (uint2)CentreBounds.zw;
    uint2 denominator = (uint2)(CentreDestinationSize * 2);
    uint2 source = (uint2)CentreBounds.xy + min(extent - 1, ((destination * 2 + 1) * extent) / denominator);
    float2 uv = ((float2)source + 0.5) * InverseSize;
    return SAMPLE_TEXTURE(CurrentTexture, CurrentSampler, uv);
}

float4 CentreCapturePixel(float4 position : SV_POSITION) : SV_TARGET0
{
    return SampleCentreCapture((uint2)position.xy);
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
        PixelShader = compile PS_PROFILE NativePcCapturePixel();
    }
}

technique CentreCapture
{
    pass Pass0
    {
        PixelShader = compile PS_PROFILE CentreCapturePixel();
    }
}
