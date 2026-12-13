using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeUltimeciaMaterialsTests
{
    [Fact]
    public void Selected_native_battle_renders_the_complete_authored_material_planes()
    {
        string directory = TestResources.GameDirectory;
        string root = Path.Combine(directory, "DEMASTER_EXP");
        string[] paths = Enumerable.Range(0, 5).Select(row => $"textures/battle.fs/hd_new/c0m121_{row}.png").ToArray();
        Assert.SkipUnless(paths.All(path => File.Exists(Path.Combine(root, path)) && !File.Exists(Path.Combine(root, Path.ChangeExtension(path, ".dds")))), "Select installed Ultimecia sheets with the original horizontal eye strip.");
        using RemasteredGameDataSource source = ExpandedNativePresentationTests.OpenSelectedLooseBattleResources();
        ResourceService resources = new(source, "en");
        DemasterTextureResolver resolver = new(new(1, [], paths.Select(path => new ModFile("Fixture", ModFormat.Demaster, path, 1, () => File.ReadAllBytes(Path.Combine(root, path))))));
        resources.Prepare(new LegacyMonsterSheetResolver(resolver)).Commit();
        using GameAssets assets = new(directory, resources: resources);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: resources, sharedAssets: assets);
        BattleSession fight = world.StartDiagnosticBattle(new(511, 1, 0x80, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            Fixture = new([], [], true) { CombatParty = [0, 255, 255] }
        });
        for (int callback = 0; callback < 360 && (!fight.NativeEntryReady || fight.ObserveDiagnosticDrainBlockers().Count != 0); callback++)
        {
            fight.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
        }
        Assert.True(fight.NativeEntryReady);
        BattleCombatant caster = Assert.Single(fight.Combatants, actor => actor.ModelId == 121 && !actor.IsPlayer);
        Assert.True(caster.IsActive);
        Assert.False(caster.Hidden);
        Assert.False(caster.Suspended);
        BattlePresentationProcess process = fight.Presentation!;
        BattleModelOwner owner = process.FindOriginalActor(NativeBattleModelSlot.Decode(3))!;
        NativeBattleGraphicsModel model = process.Graphics.ActorModels.Get(owner);
        Assert.Equal(2, model.Flags0 & 6);
        Assert.Equal(0, model.Flags2!.Value & 0x84);
        Assert.Equal(1u, model.SequenceState!.MeshMask124 & 1);
        NativeBattleGraphicsResource graphics = world.BattleResources.ReadNativeGraphicsResource(fight.GetCombatantDefinition(caster.Id));
        Assert.Equal(69, NativeBattleBodyBoneMatrices.Require(model, graphics.PoseSource!).Length);
        NativeBattleRawMesh mesh = Assert.Single(graphics.Geometry!.Value);
        Assert.Equal(2157, mesh.Vertices.Length);
        Assert.Equal(3484, mesh.Polygons.Length);

        BattleScenePresentation scene = new(world.BattleResources, fight.ReadDefinition());
        ResourceTextureList materials = Assert.IsType<ResourceTextureList>(world.BattleResources.LoadEnemy(121).Textures);
        TextureValue legacySquarePage = materials.GetTexture(1);
        Assert.Equal((1536, 1536), (legacySquarePage.Image.Width, legacySquarePage.Image.Height));
        Assert.Equal(0, legacySquarePage.Image[1535, 1535].A);
        byte[] before = scene.Render(fight, 720, 504).ToArray();

        resources.Prepare(resolver).Commit();
        TextureValue face = materials.GetTexture(0);
        TextureValue squarePage = materials.GetTexture(1);
        Assert.Equal((768, 768), (face.Image.Width, face.Image.Height));
        Assert.Equal((768, 768), (squarePage.Image.Width, squarePage.Image.Height));
        Assert.Equal(255, squarePage.Image[767, 767].A);
        Assert.NotNull(face.Variants);
        var closed = face.Variants!["eyes-closed"];
        Assert.Equal((768, 768), (closed.Width, closed.Height));
        Assert.False(closed.Pixels.AsSpan().SequenceEqual(face.Image.Pixels));
        IReadOnlyList<NativeBattleTextureReplacement> bound = NativeBattleTextureReplacements.Bind(world.BattleResources.LoadEnemy(121), model.BodyTextureSlots!);
        Assert.Contains(bound, entry => ReferenceEquals(entry.Image, face.Image));
        Assert.Contains(bound, entry => ReferenceEquals(entry.Image, closed));
        byte[] after = scene.Render(fight, 720, 504);
        Assert.False(before.AsSpan().SequenceEqual(after));

        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_MODEL_VISUAL_EVIDENCE");
        if (output is not null)
        {
            Directory.CreateDirectory(output);
            Save("ultimecia-before", before);
            Save("ultimecia-after", after);
        }

        void Save(string name, byte[] rgba)
        {
            using var bitmap = GameUi.BattlePreviewCanvas.BitmapFromRgba(rgba, 720, 504);
            bitmap.Save(Path.Combine(output!, name + ".png"));
        }
    }

    private sealed class LegacyMonsterSheetResolver(DemasterTextureResolver resolver) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            if (context.NativeSheet is not { ModelRowZeroEyeMotion: true } sheet)
            {
                return resolver.Resolve(context);
            }
            TextureBuildContext legacy = new(context.Key, context.Source, context.Revision, context.Layout, context.LogicalWidth, context.LogicalHeight, () => context.Original, context.Region)
            {
                NativeSheet = sheet with { ModelRowZeroEyeMotion = false, ModelSheetReference = null }
            };
            return resolver.Resolve(legacy);
        }
    }
}
