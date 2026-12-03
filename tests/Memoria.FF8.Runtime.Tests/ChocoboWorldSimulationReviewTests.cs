using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class ChocoboWorldSimulationReviewTests
{
    private static ChocoboWorldPlayState Play(int phase, Action<byte[]>? initialize = null)
    {
        byte[] image = new byte[512];
        image[0] = 3;
        image[1] = 1;
        image[2] = image[3] = 6;
        image[14] = 2;
        image[47] = (byte)phase;
        for (byte point = 0; point < 8; point++)
        {
            image[24 + point * 2] = 17;
            image[25 + point * 2] = (byte)(point + 1);
        }
        initialize?.Invoke(image);
        ChocoboWorldPlayState play = new() { World = image.ToImmutableArray(), RandomSeed = 0x12345678 };
        play.Validate();
        return play;
    }

    private static ChocoboWorldPlayState Tick(ChocoboWorldPlayState play, ChocoboWorldButtons released = 0) => ChocoboWorldSimulation.Advance(play, 0, released);

    [Fact]
    public void Idle_dispatch_starts_after_900_updates_and_a_release_restores_ordinary_pace()
    {
        ChocoboWorldPlayState play = Play(1) with { IdleTicks = 899 };
        play = Tick(play);
        Assert.Equal(4, play.Word(16));
        Assert.Equal(900, play.IdleTicks);
        play = Tick(play);
        Assert.Equal(52, play.Word(16));
        play = Tick(play, ChocoboWorldButtons.Up);
        Assert.Equal(56, play.Word(16));
        Assert.Equal(1, play.Facing);
        Assert.Equal(1, play.IdleTicks);
    }

    [Fact]
    public void Status_map_up_and_down_rotate_Boko_and_combined_release_can_open_the_menu()
    {
        ChocoboWorldPlayState play = Tick(Play(1), ChocoboWorldButtons.Action | ChocoboWorldButtons.Right);
        Assert.Equal(ChocoboWorldPhase.Status, play.Phase);
        Assert.Equal(0, play.StatusPage);
        play = Tick(play, ChocoboWorldButtons.Up);
        Assert.Equal(3, play.Facing);
        play = Tick(play, ChocoboWorldButtons.Down);
        Assert.Equal(0, play.Facing);
    }

    [Fact]
    public void Rival_battle_initialization_matches_native_timers_and_rng()
    {
        ChocoboWorldPlayState play = Play(3, image =>
        {
            image[500] = image[508] = 6;
            image[501] = image[509] = 8;
            image[54] = 38;
        });
        play = Tick(play);
        Assert.Equal(5, play.EnemyKind);
        Assert.Equal(0x1BD9, play.BokoReadiness);
        Assert.Equal(0x2054, play.EnemyReadiness);
        Assert.Equal(6, play.World[44]);
        Assert.Equal(0xB795D116u, play.RandomSeed);
        play.Validate();
    }

    [Fact]
    public void Idle_Mog_rescue_survives_with_one_hp_and_still_enters_rest()
    {
        ChocoboWorldPlayState play = Play(3, image =>
        {
            image[0] |= 24;
            image[52] = 13;
            image[498] = image[499] = 0x99;
            image[508] = 6;
        }) with { IdleTicks = 900 };
        play = Tick(play);
        Assert.Equal(ChocoboWorldPhase.Rest, play.Phase);
        Assert.Equal(1, play.Hp);
        Assert.Equal(16, play.World[0] & 24);
        Assert.Equal(31, play.World[56]);
        Assert.Equal(191, play.Word(58));
        Assert.Equal(2, play.World[44]);
        Assert.Equal(0x5B3F58B2u, play.RandomSeed);
    }

    [Fact]
    public void A_full_health_rest_roll_starts_waking_before_travel()
    {
        ChocoboWorldPlayState play = Play(8, image =>
        {
            image[56] = 31;
            image[57] = 5;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(54), 900);
        }) with { RandomSeed = 0xB3E97B5B };
        play = Tick(play);
        Assert.Equal(ChocoboWorldPhase.Rest, play.Phase);
        Assert.Equal(1, play.World[52]);
        Assert.Equal(63, play.World[56]);
        Assert.Equal(6, play.AnimationTicks);
        for (int tick = 0; tick < 6; tick++)
        {
            play = Tick(play);
            Assert.Equal(ChocoboWorldPhase.Rest, play.Phase);
        }
        Assert.Equal(ChocoboWorldPhase.Travel, Tick(play).Phase);
    }

    [Fact]
    public void Idle_medal_owner_includes_its_extra_native_candidate_index()
    {
        ChocoboWorldPlayState play = Play(17, image =>
        {
            image[53] = 1;
            image[54] = 255;
            image[55] = 2;
            image[56] = 8;
        }) with { IdleTicks = 900 };
        Assert.Equal(1 << 8, Tick(play).MedalGrid);
    }

    [Fact]
    public void Weapon_prompt_requires_a_direction_and_uses_the_action_bit_to_skip_confirmation()
    {
        ChocoboWorldPlayState play = Play(2, image =>
        {
            image[48] = 5;
            image[52] = 3;
            image[61] = 15;
        });
        play = Tick(play, ChocoboWorldButtons.Action);
        Assert.Equal(3, play.World[52]);
        play = Tick(play, ChocoboWorldButtons.Up | ChocoboWorldButtons.Action);
        Assert.Equal(5, play.World[52]);
        Assert.True(play.OfferedWeaponSelected);
        play = Tick(play, ChocoboWorldButtons.Right | ChocoboWorldButtons.Action);
        Assert.Equal(8, play.EventKind);
        Assert.Equal(1, play.World[52]);
    }

    [Fact]
    public void Ordinary_victory_waits_for_the_longer_Boko_channel()
    {
        ChocoboWorldPlayState play = Play(3, image =>
        {
            image[52] = 4;
            image[54] = 8;
            image[498] = image[499] = 0x11;
            image[500] = 6;
            image[508] = 1;
        });
        play = Tick(play);
        Assert.Equal(16, play.World[52]);
        for (int tick = 1; tick <= 44; tick++)
        {
            play = Tick(play);
            Assert.Equal(tick < 9 ? 16 : 18, play.World[52]);
        }
        Assert.Equal(ChocoboWorldPhase.Medal, Tick(play).Phase);
    }

    [Fact]
    public void Attached_battle_victory_reads_both_independent_channels()
    {
        ChocoboWorldPlayState play = Play(3, image =>
        {
            image[52] = 16;
            image[500] = 6;
            image[54] = 8;
        });
        List<int> channels = [];
        ChocoboWorldPlayState attached = ChocoboWorldSimulation.Attach(play.World.ToArray(), play.RandomSeed, channel =>
        {
            channels.Add(channel);
            return channel == 1 ? 2 : 20;
        });
        Assert.Equal(new[] { 1, 0 }, channels);
        Assert.Equal(2, attached.AnimationTicks);
        Assert.Equal(20, attached.BokoVictoryTicks);
        attached = Tick(Tick(Tick(attached)));
        Assert.Equal(18, attached.World[52]);
        Assert.Equal(17, attached.AnimationTicks);
        Assert.Equal(ChocoboWorldPhase.Battle, attached.Phase);
    }

    [Theory]
    [InlineData(ChocoboWorldButtons.Up, 0x0777, 1, 12)]
    [InlineData(ChocoboWorldButtons.Down, 0x0123, 6, 6)]
    public void Opponent_id_choice_commits_after_nine_updates(ChocoboWorldButtons choice, int expectedId, int rank, int maxHp)
    {
        ChocoboWorldPlayState play = Play(20, image =>
        {
            image[6] = 6;
            image[12] = 0x23;
            image[13] = 1;
            image[53] = 255;
            image[504] = 0x77;
            image[505] = 7;
        });
        Assert.Equal(777, play.OpponentBokoId);
        Assert.Equal(ChocoboWorldOpponentChoice.Waiting, play.OpponentChoice);
        play = Tick(play, choice);
        for (int tick = 0; tick < 7; tick++)
        {
            play = Tick(play);
        }
        Assert.Equal(ChocoboWorldPhase.OpponentChoice, play.Phase);
        Assert.Equal(8, play.World[54]);
        play = Tick(play);
        Assert.Equal(ChocoboWorldPhase.Travel, play.Phase);
        Assert.Equal(expectedId, play.Word(12));
        Assert.Equal(rank, play.World[6]);
        Assert.Equal(maxHp, play.MaxHp);
    }
}
