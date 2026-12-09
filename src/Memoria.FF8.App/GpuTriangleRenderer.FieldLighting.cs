using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    private const int FieldShadowMapSize = 1024;
    private readonly Vector4[] fieldLightPositions = new Vector4[8];
    private readonly Vector4[] fieldLightDirections = new Vector4[8];
    private readonly Vector4[] fieldLightColors = new Vector4[8];
    private readonly Vector4[] fieldLightCones = new Vector4[8];
    private readonly List<FieldShadowTriangle> previousShadowCasters = [];
    private readonly Dictionary<PixelImage, LinkedListNode<CachedTexture>> previousShadowTextures = new(ReferenceEqualityComparer.Instance);
    private FieldLight? previousShadowLight;
    private System.Numerics.Matrix4x4 previousShadowMatrix;
    private FieldLightingScene? fieldLightingScene;
    private RenderTarget2D? fieldShadowTarget;
    private bool fieldShadowPass;
    private int fieldPrimaryIndex = -1;

    public bool FieldLightingSupported => effect.Parameters["FieldLightCount"] is not null && effect.Parameters["FieldShadowMatrix"] is not null && effect.Techniques["FieldLightingTechnique"] is not null && effect.Techniques["FieldShadowTechnique"] is not null;
    internal bool PreviewGrayFieldMaterial { get; set; }
    internal bool PreviewWrappedFieldDiffuse { get; set; }

    public string? FieldLightingUnavailableReason => FieldLightingSupported ? null : "This graphics effect has no field lighting shader.";

    public void SetFieldLighting(FieldLightingScene? scene)
    {
        if (!active)
        {
            throw new InvalidOperationException("Field lighting must be configured inside an active scene.");
        }
        Flush();
        fieldLightingScene = scene;
        if (scene is null)
        {
            InvalidateFieldShadow();
        }
        fieldPrimaryIndex = -1;
        int count = 0;
        Array.Clear(fieldLightPositions);
        Array.Clear(fieldLightDirections);
        Array.Clear(fieldLightColors);
        Array.Clear(fieldLightCones);
        if (scene is not null)
        {
            foreach (FieldLight light in scene.Lights.Where(light => light.Enabled))
            {
                if (count >= fieldLightPositions.Length)
                {
                    throw new InvalidDataException("Field lighting supports at most eight enabled lights.");
                }
                if (light.Id == scene.PrimaryLightId)
                {
                    fieldPrimaryIndex = count;
                }
                System.Numerics.Vector3 color = FieldLightingMath.LinearColor(light.Color);
                fieldLightDirections[count] = new(light.Direction.X, light.Direction.Y, light.Direction.Z, light.Intensity);
                fieldLightColors[count] = new(color.X, color.Y, color.Z, 0);
                if (light.IsSunlight)
                {
                    fieldLightCones[count].Z = 1;
                }
                else
                {
                    fieldLightPositions[count] = new(light.Position.X, light.Position.Y, light.Position.Z, light.Range);
                    fieldLightCones[count] = new(MathF.Cos(light.InnerConeDegrees * MathF.PI / 180), MathF.Cos(light.OuterConeDegrees * MathF.PI / 180), 0, 0);
                }
                count++;
            }
        }
        effect.Parameters["FieldLightCount"].SetValue(count);
        effect.Parameters["FieldLightPositionRange"].SetValue(fieldLightPositions);
        effect.Parameters["FieldLightDirectionIntensity"].SetValue(fieldLightDirections);
        effect.Parameters["FieldLightColor"].SetValue(fieldLightColors);
        effect.Parameters["FieldLightCone"].SetValue(fieldLightCones);
        effect.Parameters["FieldPrimaryIndex"].SetValue(fieldPrimaryIndex);
        effect.Parameters["FieldShadowParameters"].SetValue(Vector4.Zero);
        effect.Parameters["FieldLightingPass"].SetValue(0f);
        effect.Parameters["FieldLightingPreview"].SetValue(new Vector2(PreviewGrayFieldMaterial ? 1f : 0f, PreviewWrappedFieldDiffuse ? 0.3f : 0f));
        effect.Parameters["FieldShadowTexture"].SetValue((Texture2D?)null);
        device.Textures[FieldShadowTextureSlot] = null;
    }

    public bool PrepareFieldShadow(IReadOnlyList<FieldShadowTriangle> casters, out string? reason, IReadOnlyList<System.Numerics.Vector3>? receivers = null)
    {
        reason = null;
        if (fieldLightingScene is null || fieldPrimaryIndex < 0 || casters.Count == 0)
        {
            return true;
        }
        Flush();
        FieldLight light = fieldLightingScene.Lights.First(light => light.Id == fieldLightingScene.PrimaryLightId);
        RenderTargetBinding[]? savedTargets = null;
        Viewport savedViewport = default;
        try
        {
            System.Numerics.Matrix4x4 matrix = light.IsSunlight ? FieldLightingMath.SunlightShadowViewProjection(light, casters, receivers ?? []) : FieldLightingMath.ShadowViewProjection(light);
            effect.Parameters["FieldShadowMatrix"].SetValue(new Matrix(matrix.M11, matrix.M12, matrix.M13, matrix.M14, matrix.M21, matrix.M22, matrix.M23, matrix.M24, matrix.M31, matrix.M32, matrix.M33, matrix.M34, matrix.M41, matrix.M42, matrix.M43, matrix.M44));
            if (CanReuseFieldShadow(light, matrix, casters))
            {
                BindFieldShadow();
                return true;
            }

            InvalidateFieldShadow();
            savedTargets = device.GetRenderTargets();
            savedViewport = device.Viewport;
            if (fieldShadowTarget is not { IsDisposed: false })
            {
                device.Adapter.QueryRenderTargetFormat(device.GraphicsProfile, SurfaceFormat.Vector2, DepthFormat.Depth24, 0, out SurfaceFormat colorFormat, out DepthFormat depthFormat, out int samples);
                if (colorFormat != SurfaceFormat.Vector2 || depthFormat != DepthFormat.Depth24 || samples != 0)
                {
                    reason = "The graphics backend does not support the required single-sample floating-point shadow color target and depth attachment.";
                    return false;
                }
                fieldShadowTarget = new RenderTarget2D(device, FieldShadowMapSize, FieldShadowMapSize, false, SurfaceFormat.Vector2, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
            }
            effect.Parameters["FieldShadowTexture"].SetValue((Texture2D?)null);
            device.Textures[FieldShadowTextureSlot] = null;
            device.SetRenderTarget(fieldShadowTarget);
            device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, new Color(0f, 0, 0, 1), 1, 0);
            device.RasterizerState = RasterizerState.CullNone;
            fieldShadowPass = true;
            foreach (FieldShadowTriangle caster in casters)
            {
                // The floating-point depth/level target contains no scene alpha and requires an opaque write, without blending.
                TriangleMaterial material = caster.Material with { Blend = TriangleBlend.Replace, PreserveTargetAlpha = false, DepthWrite = true, ColorWrite = true, DepthComparison = TriangleDepthComparison.LessEqual };
                Draw(caster.A, caster.B, caster.C, material);
            }
            Flush();
            RememberFieldShadow(light, matrix, casters);
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
        {
            vertexCount = 0;
            reason = $"Field shadow target unavailable: {exception.Message}";
            effect.Parameters["FieldShadowParameters"].SetValue(Vector4.Zero);
            return false;
        }
        finally
        {
            fieldShadowPass = false;
            if (savedTargets is not null)
            {
                device.SetRenderTargets(savedTargets);
                device.Viewport = savedViewport;
            }
        }
        BindFieldShadow();
        return true;
    }

    private bool CanReuseFieldShadow(FieldLight light, System.Numerics.Matrix4x4 matrix, IReadOnlyList<FieldShadowTriangle> casters)
    {
        if (fieldShadowTarget is not { IsDisposed: false } || light != previousShadowLight || matrix != previousShadowMatrix || casters.Count != previousShadowCasters.Count || !casters.SequenceEqual(previousShadowCasters))
        {
            return false;
        }
        foreach ((PixelImage image, LinkedListNode<CachedTexture> node) in previousShadowTextures)
        {
            if (!textures.TryGetValue(image, out LinkedListNode<CachedTexture>? current) || !ReferenceEquals(node, current) || node.Value.Texture.IsDisposed)
            {
                return false;
            }
        }
        foreach ((PixelImage image, LinkedListNode<CachedTexture> node) in previousShadowTextures)
        {
            presentedTextureImages.Add(image);
            recentTextures.Remove(node);
            recentTextures.AddLast(node);
        }
        return true;
    }

    private void RememberFieldShadow(FieldLight light, System.Numerics.Matrix4x4 matrix, IReadOnlyList<FieldShadowTriangle> casters)
    {
        // Keep at most one stream's worth of prior geometry.
        if (casters.Count > MaximumStreamVertices / 3)
        {
            return;
        }
        PixelImage? previous = null;
        foreach (FieldShadowTriangle caster in casters)
        {
            if (caster.Material.DynamicTexture)
            {
                InvalidateFieldShadow();
                return;
            }
            PixelImage? image = caster.Material.Texture;
            if (image is null || ReferenceEquals(previous, image))
            {
                continue;
            }
            previous = image;
            if (!textures.TryGetValue(image, out LinkedListNode<CachedTexture>? node))
            {
                // Transient textures and images evicted during the pass cannot prove the same texels next frame.
                InvalidateFieldShadow();
                return;
            }
            previousShadowTextures.TryAdd(image, node);
        }
        previousShadowCasters.AddRange(casters);
        previousShadowLight = light;
        previousShadowMatrix = matrix;
    }

    private void BindFieldShadow()
    {
        FieldGroundShadowSettings shadow = fieldLightingScene!.GroundShadow;
        effect.Parameters["FieldShadowParameters"].SetValue(new Vector4(1, shadow.Opacity, shadow.Softness / FieldShadowMapSize, 1f / FieldShadowMapSize));
        effect.Parameters["FieldShadowTexture"].SetValue(fieldShadowTarget);
    }

    private void InvalidateFieldShadow()
    {
        previousShadowCasters.Clear();
        previousShadowTextures.Clear();
        previousShadowLight = null;
    }

    private void ResetDeviceResources(object? sender, EventArgs args)
    {
        CancelBattleTexturePreload();
        CancelFieldBackgroundPreload();
        ResetEncodedTextureUploads();
        ClearNativePageUploads();
        ReleaseRenderTargets();
        ReleaseFieldShadowTarget();
        InvalidatePresentation();
    }

    private void ReleaseRenderTargets()
    {
        target?.Dispose();
        target = null;
        workingTarget?.Dispose();
        workingTarget = null;
    }

    private void ReleaseFieldShadowTarget()
    {
        InvalidateFieldShadow();
        fieldShadowTarget?.Dispose();
        fieldShadowTarget = null;
    }
}
