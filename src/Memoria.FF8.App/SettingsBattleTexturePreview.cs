using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed class SettingsBattleTexturePreview : IDisposable
{
    private const int PageSize = 256;
    private const int CropSize = 32;
    private const int CropU = 76;
    private const int CropV = 68;
    private readonly GraphicsDevice device;
    private readonly string gameDirectory;
    private readonly ResourceService? resources;
    private readonly GpuTriangleRenderer?[] renderers = new GpuTriangleRenderer?[2];
    private PixelImage? page;
    private long catalogGeneration = -1;
    private bool triedSource;
    private bool deviceReset;

    internal SettingsBattleTexturePreview(GraphicsDevice device, string gameDirectory, ResourceService? resources)
    {
        this.device = device;
        this.gameDirectory = gameDirectory;
        this.resources = resources;
        device.DeviceReset += ResetDevice;
    }

    internal bool IsAvailable => ReadPage() is not null;

    private PixelImage? ReadPage()
    {
        long generation = resources?.CatalogGeneration ?? 0;
        if (generation != catalogGeneration)
        {
            ResetTargets();
            catalogGeneration = generation;
            triedSource = false;
            page = null;
        }
        if (!triedSource && (resources is not null || !string.IsNullOrWhiteSpace(gameDirectory)))
        {
            triedSource = true;
            try
            {
                using IResourceSource? source = resources is null ? GameDataSourceFactory.Open(gameDirectory) : null;
                ResourceService selectedResources = resources ?? new ResourceService(source!);
                page = DecodeGunbladePage(GameAssets.ReadNativeCommonEffectTexture(selectedResources));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                Console.Error.WriteLine(exception);
            }
        }
        return page;
    }

    private static PixelImage DecodeGunbladePage(NativeBattleEffectInitializerAsset source)
    {
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess().EnqueueTim505E30(new(source.Name, source.Data)).State;
        textures = textures.Drain505D20().State;
        return NativeBattleEffectTextureReader.DecodePcRegion(textures, 0x3B, 0x3B27, 0, 0, PageSize, PageSize);
    }

    internal RenderTarget2D? Render(int size, bool enabled)
    {
        if (ReadPage() is not { } pixels)
        {
            return null;
        }
        if (deviceReset)
        {
            ResetTargets();
            deviceReset = false;
        }

        int slot = enabled ? 1 : 0;
        if (renderers[slot] is { PresentationVersion: > 0, Target: { IsDisposed: false } target } && target.Width == size)
        {
            return target;
        }

        GpuTriangleRenderer renderer = renderers[slot] ??= new(device) { ReuseResolvedTarget = true, RequestedMsaaSamples = 0 };
        BlendState blend = device.BlendState;
        DepthStencilState depth = device.DepthStencilState;
        RasterizerState rasterizer = device.RasterizerState;
        Microsoft.Xna.Framework.Rectangle scissor = device.ScissorRectangle;
        IndexBuffer? indices = device.Indices;
        try
        {
            DrawSample(renderer, size, pixels, enabled);
            return renderer.Target;
        }
        finally
        {
            renderer.Abort();
            device.BlendState = blend;
            device.DepthStencilState = depth;
            device.RasterizerState = rasterizer;
            device.ScissorRectangle = scissor;
            device.Indices = indices;
        }
    }

    private static void DrawSample(ITriangleRenderer renderer, int size, PixelImage page, bool enabled)
    {
        // Both views use the same subregion of the Gunblade trigger's indexed page and its native additive blend.
        TriangleMaterial material = new(page, TriangleBlend.Add, TriangleDepthComparison.Always, false, Sampler: SelectGunbladeSampler(enabled));
        TriangleVertex topLeft = Vertex(0, 0, CropU, CropV);
        TriangleVertex topRight = Vertex(size, 0, CropU + CropSize, CropV);
        TriangleVertex bottomLeft = Vertex(0, size, CropU, CropV + CropSize);
        TriangleVertex bottomRight = Vertex(size, size, CropU + CropSize, CropV + CropSize);
        renderer.Begin(size, size, new Vector4(0.055f, 0.06f, 0.075f, 1));
        renderer.Draw(topLeft, topRight, bottomLeft, material);
        renderer.Draw(topRight, bottomRight, bottomLeft, material);
        renderer.End();

        static TriangleVertex Vertex(float x, float y, float u, float v)
        {
            return new(new Vector2(x, y), 0.5f, 1, new Vector2(u, v) / PageSize, Vector4.One);
        }
    }

    private static TriangleSampler SelectGunbladeSampler(bool enabled)
    {
        if (!enabled)
        {
            return TriangleSampler.PointWrap;
        }

        NativeBattleSamplerState state = default;
        state.Apply(NativeBattleSamplerTransition.BeginSemiTransparent);
        state.Apply(NativeBattleSamplerTransition.SemiTransparentMaterialChange, opcode: 0x2E);
        NativeBattleSamplerBinding binding = NativeBattleSamplerBinding.ForVram(NativeBattleSamplerAllocation.PrimaryIndexed, type: 0x0B, page: 0x1B, eligible: false);
        return BattleTextureSampling.Select(state.Resolve(binding), binding.Allocation);
    }

    private void ResetDevice(object? sender, EventArgs args)
    {
        deviceReset = true;
    }

    private void ResetTargets()
    {
        for (int index = 0; index < renderers.Length; index++)
        {
            renderers[index]?.Dispose();
            renderers[index] = null;
        }
    }

    public void Dispose()
    {
        device.DeviceReset -= ResetDevice;
        ResetTargets();
    }
}
