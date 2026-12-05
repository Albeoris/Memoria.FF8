using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF8.Tests;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverGuestLifecycleMotionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(6, 26, null)]
    [InlineData(4, 0, "victory-2")]
    public void Mapped_party_plays_its_original_intro_and_holds_its_victory_poses(int secondGuest, int secondVictoryPose, string? secondVictoryBank)
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        string path = TestResources.FixturePath("App.Tests.CrossoverGuestLifecycleMotion.Party");
        byte[] sourceBytes = File.ReadAllBytes(path);
        using MemoryStream stream = new(sourceBytes);
        CombinedSessionSave source = CombinedSessionCodec.Read(stream);
        if (secondVictoryBank is not null)
        {
            source = source with { Mappings = CharacterMappingAssociations.Assign(source.Mappings, 1, secondGuest), MixedCombatBindings = [new(0, 0), new(1, secondGuest)] };
        }
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(640, 480);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException("The battle fixture does not play field movies."), source, audioEnabled: false);
        Ff7ProfileTestResources.Configure(scene, ff8Root!);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, TestResources.ArtifactDirectory);
        scene.Continue(source);
        Ff7Session session = scene.Session!;
        IReadOnlyList<PcFieldEncounterTable> tables = PcFieldEncounterTable.Read(session.Field.Container.GetSection(PcFieldSectionKind.Encounters).Span);
        int table = session.Host.Process.BattleTable;
        ushort formation = tables[table == 0 ? 0 : 1].Standard.First(entry => entry.Frequency != 0).Formation;
        session.Host.StartEncounter(new(session.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(formation)), 0);
        Ff7BattleSession battle = EnterBattleScene(scene, Draw);
        Assert.Equal(new[] { 0, secondGuest }, battle.GuestVitalsBindings.OrderBy(binding => binding.HostSlot).Select(binding => binding.OriginCharacter));
        Assert.False(battle.IsActorPresentationReady(0));
        for (int tick = 0; tick < 40 && !battle.IsActorPresentationReady(0); tick++)
        {
            session.AdvanceTick(advanceClock: false);
        }
        Assert.True(battle.IsActorPresentationReady(0));
        Draw();
        NativeBattleGraphicsModel[] firstIntro = Models(scene.Capture());
        Assert.All(firstIntro, model =>
        {
            Assert.True(model.UsesEntryAnimationBank);
            Assert.Equal((byte)8, model.Sequence);
            Assert.Equal((byte)1, model.SequenceState!.PoseFrame114);
        });
        for (int tick = 0; tick < 48; tick++)
        {
            session.AdvanceTick(advanceClock: false);
        }
        Assert.True(battle.IntroActive);
        Draw();
        NativeBattleGraphicsModel[] inMotion = Models(scene.Capture());
        for (int slot = 0; slot < inMotion.Length; slot++)
        {
            Assert.True(inMotion[slot].SequenceState!.PoseFrame114 > firstIntro[slot].SequenceState!.PoseFrame114);
            Assert.False(inMotion[slot].CurrentBodyBoneMatrices!.Matrices.SequenceEqual(firstIntro[slot].CurrentBodyBoneMatrices!.Matrices));
        }
        for (int tick = 0; tick < 250 && battle.IntroActive; tick++)
        {
            session.AdvanceTick(advanceClock: false);
        }
        Assert.False(battle.IntroActive);
        Assert.All(Models(scene.Capture()), model =>
        {
            Assert.False(model.UsesEntryAnimationBank);
            Assert.Equal((byte)1, model.Sequence);
        });
        for (int tick = 0; tick < 6000 && battle.Outcome == Ff7BattleOutcome.Fighting; tick++)
        {
            if (battle.ReadyPlayer is int slot && battle.Commands(slot).FirstOrDefault(option => option.Command == Ff7BattleCommand.Attack && option.ValidTargets != 0) is { } attack)
            {
                int enemy = battle.Actors.First(actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints > 0 && (attack.ValidTargets & 1 << actor.Actor.Slot) != 0).Actor.Slot;
                Assert.True(battle.SubmitGuestAttack(slot, enemy));
            }
            session.AdvanceTick(advanceClock: false, turnBasedBattle: true);
        }
        Assert.Equal(Ff7BattleOutcome.Victory, battle.Outcome);
        Draw();
        CombinedSessionSave firstVictoryState = scene.Capture();
        NativeBattleGraphicsModel[] firstVictory = Models(firstVictoryState);
        Assert.Equal(new byte?[] { 30, (byte)secondVictoryPose }, firstVictory.Select(model => model.SequenceState!.Pose));
        Assert.Equal(new byte?[] { 18, secondVictoryBank is null ? (byte)18 : (byte)1 }, firstVictory.Select(model => model.Sequence));
        Assert.Equal(secondVictoryBank, firstVictory[1].ActiveAnimationBank);
        Assert.All(firstVictory, model => Assert.Equal((byte)1, model.SequenceState!.PoseFrame114));
        scene.SetFocusPaused(true);
        scene.Update(new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)), default);
        Assert.Equal(firstVictoryState.Ff7!.Battle!.Tick, battle.Tick);
        scene.SetFocusPaused(false);
        using MemoryStream snapshot = new();
        CombinedSessionCodec.Write(snapshot, firstVictoryState);
        snapshot.Position = 0;
        scene.Continue(CombinedSessionCodec.Read(snapshot));
        session = scene.Session!;
        battle = session.Battle!;
        Draw();
        Assert.Equal(firstVictory.Select(model => model.SequenceFrame), Models(scene.Capture()).Select(model => model.SequenceFrame));
        for (int tick = 0; tick < 400 && !battle.ResultReady; tick++)
        {
            session.AdvanceTick(advanceClock: false);
        }
        Assert.True(battle.ResultReady);
        Draw();
        NativeBattleGraphicsModel[] final = Models(scene.Capture());
        Assert.All(final, model => Assert.Equal((byte)60, model.SequenceState!.PoseFrame114));
        for (int slot = 0; slot < final.Length; slot++)
        {
            Assert.False(final[slot].CurrentBodyBoneMatrices!.Matrices.SequenceEqual(firstVictory[slot].CurrentBodyBoneMatrices!.Matrices));
        }
        session.AdvanceTick(advanceClock: false);
        Assert.Equal(final.Select(model => model.SequenceFrame), Models(scene.Capture()).Select(model => model.SequenceFrame));
        Assert.Equal(sourceBytes, File.ReadAllBytes(path));
        output.WriteLine($"{source.Ff7!.FieldName}, generation {source.Ff7.FieldGeneration}, field tick {source.Ff7.Process!.Tick}, formation {formation}, result tick {battle.Tick}.");

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new Rectangle(0, 0, target.Width, target.Height));
            Assert.Null(scene.Error);
            Assert.True(GpuTestDevice.Read(target).Select(pixel => pixel.PackedValue).Distinct().Count() > 16);
        }
    }

    internal static Ff7BattleSession EnterBattleScene(Ff7Scene scene, Action draw)
    {
        Ff7BattleSession battle = Assert.IsType<Ff7BattleSession>(scene.Session!.Battle);
        draw();
        for (int frame = 0; frame < 240; frame++)
        {
            scene.Update(new(TimeSpan.FromSeconds((frame + 1) / 60d), TimeSpan.FromSeconds(1d / 60)), default);
            Assert.Null(scene.Error);
            if (!scene.IsBattleEntryTransitionActive && battle.GuestVitalsBindings.Count > 0)
            {
                break;
            }
        }
        Assert.False(scene.IsBattleEntryTransitionActive);
        draw();
        return battle;
    }

    private static NativeBattleGraphicsModel[] Models(CombinedSessionSave save)
    {
        CrossoverMixedBattlePartySnapshot mixed = Assert.IsType<CrossoverMixedBattlePartySnapshot>(JsonSerializer.Deserialize<CrossoverMixedBattlePartySnapshot>(save.MixedBattlePayload!));
        return mixed.Guests.OrderBy(guest => guest.Vitals.HostSlot).Select(guest => guest.Attack.Presentation!.Model).ToArray();
    }
}
