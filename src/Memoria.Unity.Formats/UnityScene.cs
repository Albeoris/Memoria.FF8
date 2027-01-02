using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed record UnityCamera(UnityReference Owner, bool Enabled, uint ClearFlags, Vector4 BackgroundColor, Vector4 Viewport, float Near, float Far, float FieldOfView, bool Orthographic, float OrthographicSize, float Depth, uint CullingMask, int RenderingPath, UnityReference TargetTexture, uint TargetDisplay, int TargetEye, bool Hdr, bool OcclusionCulling, float StereoConvergence, float StereoSeparation, bool StereoMirror);
public readonly record struct UnityLightShadows(int Type, int Resolution, float Strength, float Bias, float NormalBias);
public sealed record UnityLight(UnityReference Owner, bool Enabled, int Type, Vector4 Color, float Intensity, float Range, float SpotAngle, float CookieSize, UnityLightShadows Shadows, UnityReference Cookie, bool DrawHalo, UnityReference Flare, int RenderMode, uint CullingMask, int Lightmapping, float BounceIntensity);

public readonly record struct UnitySceneFog(bool Enabled, Vector4 Color, int Mode, float Density, float Start, float End);
public readonly record struct UnitySceneAmbient(Vector4 Sky, Vector4 Equator, Vector4 Ground, float Intensity, int Mode);
public readonly record struct UnitySceneReflections(int Mode, int Resolution, int Bounces, float Intensity, UnityReference Cubemap);
public sealed record UnityRenderSettings(UnitySceneFog Fog, UnitySceneAmbient Ambient, UnityReference Skybox, float HaloStrength, float FlareStrength, float FlareFadeSpeed, UnityReference HaloTexture, UnityReference SpotCookie, UnitySceneReflections Reflections, UnityAmbientProbe AmbientProbe, UnityAmbientProbe AmbientProbeInGamma, UnityReference GeneratedSkyboxReflection, UnityReference Sun);

/// <summary>Three channels of nine real spherical harmonic coefficients in Unity serialization order.</summary>
public sealed record UnityAmbientProbe(IReadOnlyList<float> Coefficients);

public sealed partial class UnityArchive
{
    public UnityCamera ReadCamera(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 20);
        UnityReference owner = reader.Pointer();
        bool enabled = AlignedFlag(reader);
        uint clear = (uint)reader.Int32();
        Vector4 background = reader.Point4();
        Vector4 viewport = reader.Point4();
        float near = reader.Number();
        float far = reader.Number();
        float fov = reader.Number();
        bool orthographic = AlignedFlag(reader);
        float size = reader.Number();
        float depth = reader.Number();
        uint mask = (uint)reader.Int32();
        int path = reader.Int32();
        UnityReference texture = reader.Pointer();
        uint display = (uint)reader.Int32();
        int eye = reader.Int32();
        bool hdr = reader.Byte() != 0;
        bool occlusion = AlignedFlag(reader);
        float convergence = reader.Number();
        float separation = reader.Number();
        bool mirror = reader.Byte() != 0;
        reader.Finish();
        return new UnityCamera(owner, enabled, clear, background, viewport, near, far, fov, orthographic, size, depth, mask, path, texture, display, eye, hdr, occlusion, convergence, separation, mirror);
    }

    public UnityLight ReadLight(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 108);
        UnityReference owner = reader.Pointer();
        bool enabled = AlignedFlag(reader);
        int type = reader.Int32();
        Vector4 color = reader.Point4();
        float intensity = reader.Number();
        float range = reader.Number();
        float angle = reader.Number();
        float cookieSize = reader.Number();
        UnityLightShadows shadows = new(reader.Int32(), reader.Int32(), reader.Number(), reader.Number(), reader.Number());
        UnityReference cookie = reader.Pointer();
        bool halo = AlignedFlag(reader);
        UnityReference flare = reader.Pointer();
        int mode = reader.Int32();
        uint mask = (uint)reader.Int32();
        int lightmapping = reader.Int32();
        float bounce = reader.Number();
        reader.Finish();
        return new UnityLight(owner, enabled, type, color, intensity, range, angle, cookieSize, shadows, cookie, halo, flare, mode, mask, lightmapping, bounce);
    }

    public UnityRenderSettings ReadRenderSettings(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 104);
        UnitySceneFog fog = new(AlignedFlag(reader), reader.Point4(), reader.Int32(), reader.Number(), reader.Number(), reader.Number());
        UnitySceneAmbient ambient = new(reader.Point4(), reader.Point4(), reader.Point4(), reader.Number(), reader.Int32());
        UnityReference skybox = reader.Pointer();
        float halo = reader.Number();
        float flare = reader.Number();
        float fade = reader.Number();
        UnityReference haloTexture = reader.Pointer();
        UnityReference spotCookie = reader.Pointer();
        UnitySceneReflections reflections = new(reader.Int32(), reader.Int32(), reader.Int32(), reader.Number(), reader.Pointer());
        UnityAmbientProbe probe = ReadAmbientProbe(reader);
        UnityAmbientProbe gamma = ReadAmbientProbe(reader);
        UnityReference reflection = reader.Pointer();
        UnityReference sun = reader.Pointer();
        reader.Finish();
        return new UnityRenderSettings(fog, ambient, skybox, halo, flare, fade, haloTexture, spotCookie, reflections, probe, gamma, reflection, sun);
    }

    private static bool AlignedFlag(UnityReader reader)
    {
        bool flag = reader.Byte() != 0;
        reader.Align();
        return flag;
    }

    private static UnityAmbientProbe ReadAmbientProbe(UnityReader reader)
    {
        float[] coefficients = new float[27];
        for (int i = 0; i < coefficients.Length; i++)
        {
            coefficients[i] = reader.Number();
        }
        return new UnityAmbientProbe(coefficients);
    }
}
