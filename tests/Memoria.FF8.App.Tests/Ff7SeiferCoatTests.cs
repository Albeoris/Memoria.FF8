using System.Numerics;
using Albeoris.Games.FF8.Jsm.Core;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7SeiferCoatTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR")]
    public void BarretFieldAppearanceMovesOnlySeifersLowerCoatAndResetsAfterPlacement(string editionVariable)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable(editionVariable);
        Assert.SkipUnless(Directory.Exists(ff7) && Directory.Exists(ff8), $"Configure MEMORIA_FF7_GAME_DIR and {editionVariable} to test the installed field models.");

        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "md1stin").Models.Models[1];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        Ff7ModelAppearance appearance = Ff7ModelAppearance.CreateFieldCharacter(assets, (int)CharacterId.Seifer, descriptor, original);
        ModelCatalogEntry entry = assets.GetFieldModelSource("test3", 2);
        Ff8FieldAnatomy anatomy = Ff8FieldAnatomy.Profiles.Single(profile => profile.Character == CharacterId.Seifer);
        FieldModel target = CrossWorldSpringPackages.Apply(anatomy, entry, assets.LoadFieldModelSource(entry));
        Assert.Equal(new[] { 11, 23, 25 }, target.SpringBones.Select(joint => joint.Bone).Order());
        Assert.All(target.SpringBones, joint =>
        {
            Assert.Equal(new[] { 21, 22, 29, 30 }, joint.Colliders.Select(collider => collider.Bone).Order());
            Assert.All(joint.Colliders, collider => Assert.NotNull(collider.Tail));
        });
        int run = descriptor.Animations.ToList().FindIndex(name => Path.GetFileNameWithoutExtension(name).Equals("adcd", StringComparison.OrdinalIgnoreCase));
        Assert.True(run > 0);
        int runFrames = original.Animations["adcd.a"].Frames.Count;
        HashSet<int> lowerCoat = [11, 23, 25, 31, 32, 33, 34];
        bool sawSecondaryMotion = false;
        for (int tick = 0; tick < 40; tick++)
        {
            Ff7ActorSpringSample sample = new(tick, 0, 0, 1);
            Ff7ActorVisual actor = new(2, 1, tick * 3 * 4096, 0, 0, (byte)(tick * 3), run, tick % runFrames * 16)
            {
                PartyCharacter = 1,
                PhysicalSlot = 1,
                AnimationLoop = tick < 20,
                FieldLoopClock = new(16, ResetBeforeAdvance: true),
                SpringSample = sample
            };
            appearance.AdvanceFieldSprings(actor, descriptor, original, 1f / Ff7FieldTiming.CallbacksPerSecond);
            IReadOnlyList<Vector3> advanced = Read(actor);
            IReadOnlyList<Vector3> withoutHistory = Read(actor with { SpringSample = null });
            Assert.Equal(target.Vertices.Count, advanced.Count);
            for (int index = 0; index < advanced.Count; index++)
            {
                float distance = Vector3.Distance(advanced[index], withoutHistory[index]);
                if (lowerCoat.Contains(target.Vertices[index].Bone))
                {
                    sawSecondaryMotion |= distance > 0.05f;
                }
                else
                {
                    Assert.InRange(distance, 0f, 0.001f);
                }
            }

            Assert.Equal(advanced, Read(actor));
            Assert.Equal(withoutHistory, Read(actor with { PhysicalSlot = 2 }));
            Assert.Equal(withoutHistory, Read(actor with { SpringSample = sample with { PlacementEpoch = 1 } }));
        }
        Assert.True(sawSecondaryMotion);

        IReadOnlyList<Vector3> Read(Ff7ActorVisual actor)
        {
            Assert.True(appearance.TrySampleVertices(actor, descriptor, original, out var vertices));
            return vertices;
        }
    }
}
