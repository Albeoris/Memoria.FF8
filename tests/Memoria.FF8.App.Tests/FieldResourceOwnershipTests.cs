using System.Text;
using System.Text.Json;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class FieldResourceOwnershipTests
{
    [Fact]
    public void SceneModKeepsItsBorrowedModelLiveThroughFieldCachePressure()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        int objectId;
        string fieldName;
        using (GameWorld baseline = new(NewGame(assets), directory, sharedAssets: assets))
        {
            baseline.EnsureField();
            objectId = baseline.Events.Actors.First().ObjectId;
            fieldName = baseline.Field!.Name;
        }

        FieldScenePatch patch = new()
        {
            SchemaVersion = 1,
            FieldId = 74,
            FieldName = fieldName,
            Actors = [new FieldActorPatch { ObjectId = objectId, Model = new FieldModelReference { FieldId = 175, ModelId = 9 }, AnimationId = 1 }]
        };
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(patch, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        ModFile file = new("Memoria/borrowed-model", ModFormat.Memoria, $"fields/{fieldName}.json", 1, () => content);
        Assert.True(FieldSceneMods.TryPrepare(new ModCatalogSnapshot(1, [], [file]), out FieldSceneMods mods, out var diagnostics));
        Assert.Empty(diagnostics);
        using GameWorld world = new(NewGame(assets), directory, sharedAssets: assets, readSceneMods: () => mods);
        world.EnsureField();
        FieldAssets source = assets.LoadField(175);
        ResourceTextureList textures = Assert.IsType<ResourceTextureList>(source.Models[9].Textures);
        TextureKey key = textures.TextureKeys[0];
        TextureKey sourceBackground = source.Background[0].Texture!.TextureKey!.Value;
        var original = textures.GetTexture(0);
        ActorState actor = world.Events.Actors.Single(candidate => candidate.ObjectId == objectId);
        FieldActorSample before = world.CaptureFieldActor(actor);
        Assert.True(before.Visual.ModelId >= world.Field!.Models.Count);

        string[] mapList = Encoding.ASCII.GetString(assets.ReadResource(new ResourceKey("field/mapdata/maplist"))).Replace("\r", "").Split('\n');
        for (int id = 106; id < 175 && assets.Resources.CaptureTextureContextsForPreparation().Any(context => context.Key == sourceBackground); id++)
        {
            if (!string.IsNullOrWhiteSpace(mapList[id]) && assets.FindCatalogFieldId(mapList[id]) == id)
            {
                assets.LoadField(id);
            }
        }

        Assert.DoesNotContain(assets.Resources.CaptureTextureContextsForPreparation(), context => context.Key == sourceBackground);
        Assert.Contains(assets.Resources.CaptureTextureContextsForPreparation(), context => context.Key == key);
        Assert.Equal(before.Visual.ModelId, world.CaptureFieldActor(actor).Visual.ModelId);
        Assert.Same(original, textures.GetTexture(0));
        PixelImage replacement = new(original.LogicalWidth, original.LogicalHeight);
        assets.Resources.Prepare(new ModelTextureReplacement(key, replacement)).Commit();
        Assert.Same(replacement, textures.GetTexture(0).Image);
    }

    private sealed class ModelTextureReplacement(TextureKey key, PixelImage image) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            return context.Key == key ? new(image, "borrowed-model-test", image.Width, image.Height) : null;
        }
    }

    private static GameSession NewGame(GameAssets assets)
    {
        GameSession session = GameSession.CreateColdProcess(assets.ReadColdProcessNativeBattleMemory());
        session.StartNewGame();
        return session;
    }
}
