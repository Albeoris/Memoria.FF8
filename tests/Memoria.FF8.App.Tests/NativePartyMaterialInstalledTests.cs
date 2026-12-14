using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed Junction resources")]
public sealed class NativePartyMaterialInstalledTests
{
    [Fact]
    public void Party_materials_survive_linked_uploads_and_eye_copies_in_all_player_slots()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select an installed Remastered game.");
        using InstalledBattleResourceFixture installed = new(directory);
        using BattleAssets assets = new(directory, installed.Host.Resources);
        (string Body, int First, int Last)[] catalog =
        [
            ("d0c000", 0, 6), ("d0c001", 0, 6), ("d1c003", 8, 11), ("d1c004", 8, 11),
            ("d2c006", 13, 16), ("d3c007", 18, 21), ("d4c009", 23, 27),
            ("d5c011", 28, 31), ("d5c012", 28, 31), ("d6c014", 33, 33), ("d7c016", -1, -1),
            ("d8c017", 35, 35), ("d8c018", 35, 35), ("d9c019", 37, 37), ("d9c020", 37, 37),
            ("dac021", 39, 39), ("dac022", 39, 39)
        ];
        foreach (var (name, first, last) in catalog)
        {
            BattleModel body = assets.LoadModel(name + ".dat");
            int character = Convert.ToInt32(name[1].ToString(), 16);
            for (int id = first; id <= last; id++)
            {
                BattleModel? linked = id < 0 ? null : assets.LoadWeapon(character, id, body);
                for (int slot = 0; slot < 3; slot++)
                {
                    Check(body, linked, slot, (byte)character, (byte)Math.Max(0, id));
                }
            }
        }
    }

    [Fact]
    public void The_rendered_party_frame_uses_the_second_body_material_after_linked_model_entry()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Select an installed Remastered game.");
        using InstalledBattleResourceFixture installed = new(directory);
        using GameAssets assets = new(directory, resources: installed.Host.Resources);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: installed.Host.Resources, sharedAssets: assets);
        BattleSession fight = world.StartDiagnosticBattle(new(104, 0x80, 0, 0, 0)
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
        NativeBattlePreparedPresentation frame = Assert.IsType<NativeBattlePreparedPresentation>(fight.PreparedPresentation);
        NativeBattlePreparedActor actor = Assert.Single(frame.Actors, actor => actor.IsPlayer && actor.ModelId == 4);
        Assert.NotNull(actor.LinkedTextures);
        BattleModel body = world.BattleResources.LoadPlayer(actor.ModelId, actor.Costume);
        NativeBattleTextureReplacement[] face = NativeBattleTextureReplacements.Bind(body, actor.BodyTextures)
            .Where(item => item.RequiresCompleteMaterialWords)
            .Select(item => item with { ActorId = actor.Id }).ToArray();
        Assert.NotEmpty(face);
        foreach (bool filtering in new[] { false, true })
        {
            BattleRenderer renderer = new(640, 480) { TextureFiltering = filtering };
            byte[] without = Render(null).ToArray();
            Assert.False(without.AsSpan().SequenceEqual(Render(face)), $"The original actor draw ignored its HD material with filtering={filtering}.");

            byte[] Render(NativeBattleTextureReplacement[]? replacements)
            {
                return renderer.RenderNativePrimitiveFrame(frame.Primitives, frame.Textures, capabilities: frame.PrimitiveCapabilities, textureWindowCache: frame.TextureWindows, replacements: replacements);
            }
        }
        BattleSession fork = fight.ForkForContinuation();
        fight.Tick();
        fork.Tick();
        BattleScenePresentation scene = new(world.BattleResources, fight.ReadDefinition()) { TextureFiltering = true };
        BattleScenePresentation restored = new(world.BattleResources, fork.ReadDefinition()) { TextureFiltering = true };
        Assert.Equal(scene.Render(fight, 640, 480), restored.Render(fork, 640, 480));
    }

    private static void Check(BattleModel body, BattleModel? linked, int slot, byte character, byte equipment)
    {
        NativeBattleModelTextureCache cache = NativeBattleModelTextureCache.Initialize508260(null);
        NativeBattleModelTextureCacheLoad player = cache.LoadPlayer(character, slot, body.NativeBodyTexturePack!);
        NativeBattleEffectTextureState state = NativeBattleModelTextures.Enqueue507400(NativeBattleEffectTextureState.FromColdProcess(), player.Upload!);
        IReadOnlyList<NativeBattleTextureReplacement> replacements = NativeBattleTextureReplacements.Bind(body, player.Binding);
        if (linked is not null)
        {
            NativeBattleModelTextureCacheLoad attachment = player.Cache.LoadLinkedWeapon(equipment, slot, linked.NativeWeaponTexturePack!);
            state = NativeBattleModelTextures.Enqueue507400(state, attachment.Upload!);
            replacements = [.. replacements, .. NativeBattleTextureReplacements.Bind(linked, attachment.Binding, true)];
        }
        state = state.Drain505D20().State;
        NativeBattleModelTextureProofs proofs = new();
        string label = $"{body.Name} / {linked?.Name} / slot {slot}";
        Verify(body, false);
        if (linked is not null)
        {
            Verify(linked, false);
        }
        Copy(1);
        Verify(body, true);
        Copy(0);
        Verify(body, false);

        void Copy(int variant)
        {
            NativeBattleTextureCopy copy = Assert.IsType<NativeBattleTextureCopy>(NativeBattleTextureMotion.Plan50C780(body.NativeTextureAnimations, player.Upload!.AllocatedSlots, 0, variant));
            state = state.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
        }

        void Verify(BattleModel model, bool closed)
        {
            ResourceTextureList textures = Assert.IsType<ResourceTextureList>(model.Textures);
            for (int index = 0; index < textures.Count; index++)
            {
                TextureValue value = textures.GetTexture(index);
                PixelImage expected = closed && value.Variants?.TryGetValue("eyes-closed", out PixelImage? alternate) == true ? alternate : value.Image;
                NativeBattleTextureReplacement material = replacements.First(item => ReferenceEquals(item.Image, expected));
                int row = (material.Page & 31) + ((material.Page >> 7) & 3) * 32;
                NativeBattlePcTextureWindowPixels retained = NativeBattlePcTextureWindowPixels.Capture(row, new(0, 0, 256, 256), state);
                NativeBattlePrimitiveTextureWindow page = new(0, 0, 256, 256);
                NativeBattleTextureReplacement? point = NativeBattleEffectTextureReader.TrySelectPointModelReplacement(state, material.Page, material.Clut, page, retained, replacements, null);
                Assert.True(ReferenceEquals(expected, point?.Image), $"{label} material {model.Name}:{index} closed={closed} lost the point image.");
                int height = (int)model.Meshes.SelectMany(mesh => mesh.Faces).Where(face => face.Texture == index).SelectMany(face => face.Uv).Max(uv => uv.Y) + 1;
                NativeBattlePrimitiveTextureWindow used = new(material.U, material.V, value.LogicalWidth, height);
                NativeBattleSamplerTexture sampler = Assert.IsType<NativeBattleSamplerTexture>(NativeBattleEffectTextureReader.TrySelectModelBinding(state, material.Page, material.Clut, 0, 0, 256, 256, retained, replacements, null, used, proofs));
                Assert.Same(value.NativeBattleSampling!.Image.Value, sampler.Image);
                Assert.Equal(ReferenceEquals(expected, value.Image) ? 0f : 0.5f, sampler.OffsetU);
                Assert.Equal(1f, sampler.ScaleU);
                Assert.Equal(1f, sampler.ScaleV);
                Assert.Equal(0f, sampler.OffsetV);
            }
        }
    }
}
