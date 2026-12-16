using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed Junction resources")]
public sealed class NativeEnemySheetInstalledTests
{
    [Fact]
    public void Original_enemy_image_selectors_reach_material_catalogs_and_both_eye_planes()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select an installed Remastered game.");
        using RemasteredGameDataSource source = new(directory);
        ResourceService resources = new(source);
        using GameAssets game = new(directory, resources: resources);
        using BattleAssets assets = new(directory, resources);
        foreach (var record in SharedImages(source))
        {
            int id = record.Identity - 1000;
            string owner = $"battle/c0m{id:D3}.dat";
            BattleModel enemy = assets.LoadEnemy(id);
            var catalog = game.LoadCatalogModelMaterialUnit(new(owner, "Monster", "Battle enemy", owner, ""));
            Assert.Equal(enemy.Textures.Count, catalog.Count);
            for (int index = 0; index < catalog.Count; index++)
            {
                TextureSourceRegion region = enemy.TextureRegions[index];
                int row = (region.X - 640) / 64 * 2 + region.Y / 128;
                Assert.Equal(owner, catalog[index].Key.Owner.Path);
                Assert.Contains($"textures/battle.fs/hd_new/{record.Name}_{row}.png", DemasterTextureResolver.CandidatePaths(catalog[index]));
            }
            VerifySharedEyePlanes(id, enemy);
        }
    }

    [Fact]
    public void Enemy_draw_uses_the_selected_shared_images_through_entry_and_continuation()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select an installed Remastered game.");
        using InstalledBattleResourceFixture installed = new(directory);
        using GameAssets game = new(directory, resources: installed.Host.Resources);
        GameSession session = GameWorld.CreateColdProcess(game);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: installed.Host.Resources, sharedAssets: game);
        BattleSession fight = world.StartDiagnosticBattle(new(136, 0x80, 0, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([], [], true) { CombatParty = [0, 4, 5] }
        });
        for (int callback = 0; callback < 400 && !fight.NativeEntryReady; callback++)
        {
            fight.Tick();
        }
        Assert.True(fight.NativeEntryReady);
        using RemasteredGameDataSource source = new(directory);
        foreach (var record in SharedImages(source))
        {
            int id = record.Identity - 1000;
            BattleModel enemy = world.BattleResources.LoadEnemy(id);
            ResourceTextureList materials = Assert.IsType<ResourceTextureList>(enemy.Textures);
            for (int index = 0; index < materials.Count; index++)
            {
                TextureSourceRegion region = enemy.TextureRegions[index];
                int row = (region.X - 640) / 64 * 2 + region.Y / 128;
                string path = $"textures/battle.fs/hd_new/{record.Name}_{row}.png";
                ModFile? file = installed.Host.Mods.Catalog.Files.FirstOrDefault(file => file.RelativePath == path);
                if (file is null)
                {
                    continue;
                }
                PixelImage image = ModImageDecoder.Decode(file).Image;
                TextureValue value = materials.GetTexture(index);
                Assert.Contains(path, value.Provenance);
                Assert.Equal(TextureNativeBattleAllocation.MonsterAtlas, value.NativeBattleSampling!.Allocation);
                Assert.Equal(region.X / 64, value.NativeBattleSampling.DescriptorPage);
                for (int line = 0; line < Math.Min(value.Image.Height, image.Height); line++)
                {
                    Assert.True(image.Pixels.AsSpan(line * image.Width, value.Image.Width).SequenceEqual(value.Image.Pixels.AsSpan(line * value.Image.Width, value.Image.Width)));
                }
            }
            VerifySharedEyePlanes(id, enemy);
        }

        NativeBattlePreparedPresentation frame = Assert.IsType<NativeBattlePreparedPresentation>(fight.PreparedPresentation);
        NativeBattlePreparedActor actor = Assert.Single(frame.Actors, actor => !actor.IsPlayer && actor.ModelId == 88);
        BattleModel model = world.BattleResources.LoadEnemy(actor.ModelId);
        var replacements = NativeBattleTextureReplacements.Bind(model, actor.BodyTextures).Select(material => material with { ActorId = actor.Id }).ToArray();
        Assert.Equal(2, replacements.Select(material => material.Clut).Distinct().Count());
        foreach (bool filtering in new[] { false, true })
        {
            BattleRenderer renderer = new(640, 480) { TextureFiltering = filtering };
            byte[] complete = Render(replacements).ToArray();
            foreach (var group in replacements.GroupBy(material => material.Clut))
            {
                var without = replacements.Where(material => material.Clut != group.Key).ToArray();
                Assert.False(complete.AsSpan().SequenceEqual(Render(without)), $"The prepared draw ignored palette {group.Key} with filtering={filtering}.");
            }

            byte[] Render(NativeBattleTextureReplacement[] selected)
            {
                return renderer.RenderNativePrimitiveFrame(frame.Primitives, frame.Textures, capabilities: frame.PrimitiveCapabilities, textureWindowCache: frame.TextureWindows, replacements: selected);
            }
        }
        BattleSession fork = fight.ForkForContinuation();
        fight.Tick();
        fork.Tick();
        BattleScenePresentation scene = new(world.BattleResources, fight.ReadDefinition()) { TextureFiltering = true };
        BattleScenePresentation restored = new(world.BattleResources, fork.ReadDefinition()) { TextureFiltering = true };
        Assert.Equal(scene.Render(fight, 640, 480), restored.Render(fork, 640, 480));
    }

    private static RemasteredBattleImageRecord[] SharedImages(RemasteredGameDataSource source)
    {
        var aliases = source.ReadBattleImageTable().Where(record => record.Identity >= 1000 && record.Member == -1 && record.Name != $"c0m{record.Identity - 1000:D3}").ToArray();
        Assert.Contains(aliases, record => record.Identity == 1088 && record.Name == "d7c016");
        Assert.Contains(aliases, record => record.Identity == 1100 && record.Name == "d7c016");
        return aliases;
    }

    private static void VerifySharedEyePlanes(int id, BattleModel enemy)
    {
        if (id is not (86 or 87 or 88 or 100 or 119 or 120))
        {
            return;
        }
        ResourceTextureList materials = Assert.IsType<ResourceTextureList>(enemy.Textures);
        TextureValue face = materials.GetTexture(1);
        Assert.NotNull(face.Variants);
        PixelImage closed = face.Variants["eyes-closed"];
        Assert.False(face.Image.Pixels.AsSpan().SequenceEqual(closed.Pixels));
        NativeBattleModelTextureLoad load = NativeBattleModelTextures.Prepare507400(enemy.NativeBodyTexturePack!, 0x3F);
        var replacements = NativeBattleTextureReplacements.Bind(enemy, load.Binding);
        var state = NativeBattleModelTextures.Enqueue507400(NativeBattleEffectTextureState.FromColdProcess(), load).Drain505D20().State;
        NativeBattleModelTextureProofs proofs = new();
        Check(face.Image);
        Copy(1);
        Check(closed);
        state = NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(state));
        Check(closed);
        Copy(0);
        Check(face.Image);

        void Copy(int variant)
        {
            var copy = Assert.IsType<NativeBattleTextureCopy>(NativeBattleTextureMotion.Plan50C780(enemy.NativeTextureAnimations, load.AllocatedSlots, 0, variant));
            state = state.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
        }

        void Check(PixelImage expected)
        {
            var material = replacements.First(item => ReferenceEquals(item.Image, expected));
            int row = (material.Page & 31) + ((material.Page >> 7) & 3) * 32;
            NativeBattlePrimitiveTextureWindow page = new(0, 0, 256, 256);
            var retained = NativeBattlePcTextureWindowPixels.Capture(row, page, state);
            var point = NativeBattleEffectTextureReader.TrySelectPointModelReplacement(state, material.Page, material.Clut, page, retained, replacements, null);
            Assert.Same(expected, point?.Image);
            NativeBattlePrimitiveTextureWindow used = new(material.U, material.V, material.Width, material.Height);
            var sampler = Assert.IsType<NativeBattleSamplerTexture>(NativeBattleEffectTextureReader.TrySelectModelBinding(state, material.Page, material.Clut, 0, 0, 256, 256, retained, replacements, null, used, proofs));
            Assert.Same(face.NativeBattleSampling!.Image.Value, sampler.Image);
            Assert.Equal(ReferenceEquals(expected, closed) ? 0.5f : 0f, sampler.OffsetU);
        }
    }
}
