using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleAnimationPresentationTests
{
    [Fact]
    public void Player_sequence_sections_bind_to_the_original_weapon_or_body()
    {
        using BattleAssets assets = InstalledAssets();
        BattleModel squall = assets.LoadPlayer(0);
        BattleSequenceSet sequences = assets.LoadPlayerSequences(0, 0, squall);
        Assert.Null(squall.Sequences);
        Assert.Same(assets.LoadWeapon(0, 0, squall).Sequences, sequences);
        Assert.All(new[] { 3, 4, 13, 17 }, sequence => Assert.True(sequences.Contains(sequence)));
        BattleModel edea = assets.LoadPlayer(7);
        Assert.Same(edea.Sequences, assets.LoadPlayerSequences(7, 29, edea));
        Assert.True(edea.Sequences!.Contains(13));
    }

    [Fact]
    public void Every_installed_character_animation_projects_finite_final_vertices()
    {
        using BattleAssets assets = InstalledAssets();
        foreach (int character in assets.PlayerCharacterIds)
        {
            for (int costume = 0; costume < assets.PlayerModelNames(character).Count; costume++)
            {
                BattleModel body = assets.LoadPlayer(character, costume);
                for (int animation = 0; animation < body.Animations.Count; animation++)
                {
                    Assert.All(body.Pose(animation, body.Animations[animation].Frames.Count - 1, false).SelectMany(mesh => mesh), vertex => Assert.True(float.IsFinite(vertex.X) && float.IsFinite(vertex.Y) && float.IsFinite(vertex.Z)));
                }
            }
        }
    }

    [Fact]
    public void One_shot_animation_holds_its_final_pose_without_interpolating_back_to_its_start()
    {
        using BattleAssets assets = InstalledAssets();
        BattleModel model = assets.LoadPlayer(0);
        int end = model.Animations[12].Frames.Count - 1;
        Vector3[] final = model.Pose(12, end, false).SelectMany(mesh => mesh).ToArray();
        Assert.Equal(final, model.Pose(12, end + 0.75f, false).SelectMany(mesh => mesh));
        Assert.Equal(final, model.Pose(12, 10000, false).SelectMany(mesh => mesh));
        Assert.NotEqual(final, model.Pose(12, 0, false).SelectMany(mesh => mesh));
    }

    [Fact]
    public void Glacial_Eye_entry_displays_Quistis_whip_flourish_before_returning_to_standing()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        session.SetCharacterVitals((game.ReadNewGameCharacterVitals() with { CombatParty = [3, 0, 255] }).RebuildParty().Rest());
        using GameWorld world = new(session, directory, sharedAssets: game);
        BattleSession battle = world.StartDiagnosticBattle(new(520, 0x80, 0, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1 });
        BattleDefinition definition = battle.ReadDefinition();
        BattleScenePresentation scene = new(world.BattleResources, definition);
        BattlePartyActorModel quistis = battle.ReadBattlePresentationRoster().Party.OfType<BattlePartyActorModel>().Single(owner => owner.Actor.ActorId == "party-3");
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);

        AdvanceToPose(8, 1);
        NativeBattleGraphicsModel first = process.Graphics.ActorModels.Get(quistis);
        Assert.Equal((byte)45, first.SequenceState!.PoseLimit115);
        Assert.Equal((byte)45, first.SequenceState.LinkedPose!.Limit);
        NativeBattleActionMatrix firstTip = first.CurrentLinkedBoneMatrices!.Matrices[^1];

        AdvanceToPose(8, 31);
        NativeBattleGraphicsModel extended = process.Graphics.ActorModels.Get(quistis);
        Assert.Equal((byte)31, extended.SequenceState!.LinkedPose!.Frame);
        NativeBattleActionMatrix extendedTip = extended.CurrentLinkedBoneMatrices!.Matrices[^1];
        Assert.True(Math.Abs(extendedTip.Z - firstTip.Z) > 2000, "The whip must extend through the original entry clip.");
        Assert.False(battle.NativeEntryReady);

        BattleSession fork = battle.ForkForContinuation();
        battle.Tick();
        fork.Tick();
        byte[] pixels = scene.Render(battle, 320, 240, null).ToArray();
        Assert.Contains(scene.PresentedNativeFrame!.Primitives.LastCommands, command =>
            command.Command.PresentationActorId == quistis.Actor.ActorId && command.Command.PilotGeometry?.Identity.Bank == 0x507BF0);
        Assert.Equal(pixels, new BattleScenePresentation(world.BattleResources, definition).Render(fork, 320, 240, null));

        AdvanceToPose(1, 1);
        NativeBattleGraphicsModel standing = process.Graphics.ActorModels.Get(quistis);
        Assert.Equal((byte)30, standing.SequenceState!.PoseLimit115);
        Assert.Equal((byte)30, standing.SequenceState.LinkedPose!.Limit);
        Assert.False(standing.UsesEntryAnimationBank);
        Assert.Equal(new byte[] { 0, 0, 1 }, battle.Events
            .Where(item => item.ActorId == quistis.Actor.ActorId && item.NativeSound is { ActorSound: true })
            .Select(item => item.NativeSound!.SoundId));

        void AdvanceToPose(byte sequence, byte frame)
        {
            for (int callback = 0; callback < 160; callback++)
            {
                if (process.Graphics.ActorModels.TryGet(quistis, out NativeBattleGraphicsModel? model) &&
                    model.Sequence == sequence && model.SequenceState?.PoseFrame114 == frame)
                {
                    return;
                }
                battle.Tick();
            }
            Assert.Fail($"Quistis did not reach sequence {sequence}, pose frame {frame}.");
        }
    }

    private static BattleAssets InstalledAssets()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed battle resources are required.");
        return new BattleAssets(directory);
    }
}
