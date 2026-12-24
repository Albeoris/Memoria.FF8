using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal static class SettingsModelAppearance
{
    internal static readonly UiColor Background = new(212, 214, 216);
}

internal sealed partial class SettingsModelPreviewHost : IDisposable
{
    private readonly GraphicsDevice device;
    private readonly string gameDirectory;
    private readonly ResourceService? resources;
    private readonly IModelOverrideSource? modelOverrides;
    private GpuTriangleRenderer? renderer;
    private GameAssets? fieldAssets;
    private LgpArchive? ff7Archive;
    private BattlePreview? battleModel;
    private SettingsFieldModelPreview? fieldModel;
    private bool triedBattle;
    private bool triedField;
    private long catalogGeneration;
    private PreviewFrame? renderedFrame;
    private bool deviceReset;

    private readonly record struct PreviewFrame(SettingsModelKind Kind, int Width, int Height, int Samples, bool Shadows, bool CloseUp, float Pose);
    private sealed record BattlePreview(Func<float, int> IdleFrame, Action<ITriangleRenderer, int, int, int, bool> Render);

    internal Ff7Installation? Ff7Installation { get; }
    internal int TargetSampleRequest => renderer?.TargetSampleRequest ?? 0;

    internal SettingsModelPreviewHost(GraphicsDevice device, Ff7Installation installation)
        : this(device, string.Empty)
    {
        Ff7Installation = installation;
    }

    internal SettingsModelPreviewHost(GraphicsDevice device, string gameDirectory, ResourceService? resources = null, IModelOverrideSource? modelOverrides = null)
    {
        this.device = device;
        this.gameDirectory = gameDirectory;
        this.resources = resources;
        this.modelOverrides = modelOverrides;
        catalogGeneration = resources?.CatalogGeneration ?? 0;
        device.DeviceReset += ResetDevice;
    }

    internal bool IsAvailable(SettingsModelKind kind)
    {
        if (Ff7Installation is not null)
        {
            return kind == SettingsModelKind.BattleCloud && GetBattleModel() is not null;
        }
        if (string.IsNullOrWhiteSpace(gameDirectory))
        {
            return false;
        }
        if (resources is not null && catalogGeneration != resources.CatalogGeneration)
        {
            ResetModels();
            catalogGeneration = resources.CatalogGeneration;
        }
        return kind switch
        {
            SettingsModelKind.BattleSquall => GetBattleModel() is not null,
            SettingsModelKind.FieldSquall => GetFieldModel() is not null,
            SettingsModelKind.BattleCloud => false,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private BattlePreview? GetBattleModel()
    {
        if (!triedBattle)
        {
            triedBattle = true;
            try
            {
                if (Ff7Installation is not null)
                {
                    ff7Archive = Ff7Installation.OpenArchive(Ff7ResourceRole.BattleArchive);
                    battleModel = PrepareFf7Model(ff7Archive);
                }
                else
                {
                    using BattleAssets battleAssets = new(gameDirectory, resources, modelOverrides);
                    const int squall = 0;
                    const int standardCostume = 0;
                    const int revolver = 0;
                    BattleLoadoutModelPreview preview = battleAssets.WithPlayerModelResources(() => BattleLoadoutModelPreview.Prepare(battleAssets, squall, standardCostume, revolver));
                    battleModel = new(preview.IdleFrame, preview.Render);
                }
            }
            catch (Exception exception) when (IsAssetFailure(exception))
            {
                ReleaseBattleModel();
                Console.Error.WriteLine(exception);
            }
        }
        return battleModel;
    }

    private SettingsFieldModelPreview? GetFieldModel()
    {
        if (!triedField)
        {
            triedField = true;
            try
            {
                fieldAssets = new(gameDirectory, resources: resources, modelOverrides: modelOverrides);
                fieldModel = SettingsFieldModelPreview.TryCreate(fieldAssets);
            }
            catch (Exception exception) when (IsAssetFailure(exception))
            {
                Console.Error.WriteLine(exception);
            }
            if (fieldModel is null)
            {
                fieldAssets?.Dispose();
                fieldAssets = null;
            }
        }
        return fieldModel;
    }

    internal RenderTarget2D? Render(SettingsModelKind kind, int width, int height, int requestedSamples, bool shadows, bool closeUp, float seconds)
    {
        if (!IsAvailable(kind))
        {
            return null;
        }
        if (deviceReset)
        {
            renderer?.Dispose();
            renderer = null;
            renderedFrame = null;
            deviceReset = false;
        }
        bool battle = kind is SettingsModelKind.BattleSquall or SettingsModelKind.BattleCloud;
        int battlePose = battle ? battleModel!.IdleFrame(seconds) : 0;
        float pose = battle ? battlePose : fieldModel!.IdleFrame(seconds);
        int samples = GraphicsDeviceSettings.EffectiveSceneMsaaSamples(device, requestedSamples);
        PreviewFrame frame = new(kind, width, height, samples, !battle && shadows, closeUp, pose);
        if (renderedFrame == frame)
        {
            return renderer!.Target;
        }
        renderer ??= new(device) { ReuseResolvedTarget = true };
        renderer.RequestedMsaaSamples = requestedSamples;
        renderedFrame = null;
        BlendState blend = device.BlendState;
        DepthStencilState depth = device.DepthStencilState;
        RasterizerState rasterizer = device.RasterizerState;
        Rectangle scissor = device.ScissorRectangle;
        IndexBuffer? indices = device.Indices;
        try
        {
            if (battle)
            {
                battleModel!.Render(renderer, width, height, battlePose, closeUp);
            }
            else
            {
                fieldModel!.Render(renderer, width, height, seconds, shadows);
            }
            renderedFrame = frame;
            return renderer.Target;
        }
        catch (Exception exception) when (IsAssetFailure(exception))
        {
            Console.Error.WriteLine(exception);
            if (battle)
            {
                ReleaseBattleModel();
            }
            else
            {
                fieldModel = null;
                fieldAssets?.Dispose();
                fieldAssets = null;
            }
            return null;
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

    private static bool IsAssetFailure(Exception exception)
    {
        return exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException;
    }

    private void ResetDevice(object? sender, EventArgs args)
    {
        deviceReset = true;
    }

    private void ReleaseBattleModel()
    {
        battleModel = null;
        ff7Archive?.Dispose();
        ff7Archive = null;
    }

    private void ResetModels()
    {
        ReleaseBattleModel();
        fieldModel = null;
        fieldAssets?.Dispose();
        fieldAssets = null;
        triedBattle = false;
        triedField = false;
        renderedFrame = null;
    }

    public void Dispose()
    {
        device.DeviceReset -= ResetDevice;
        renderer?.Dispose();
        ResetModels();
    }
}
