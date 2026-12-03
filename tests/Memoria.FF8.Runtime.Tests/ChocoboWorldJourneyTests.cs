using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class ChocoboWorldJourneyTests
{
    private static ChocoboWorldPlayState Battle(uint seed = 0x12345678)
    {
        byte[] raw = new byte[512];
        raw[0] = 3;
        raw[1] = 1;
        raw[2] = raw[3] = raw[500] = raw[508] = 6;
        raw[14] = 2;
        raw[47] = 3;
        raw[52] = 2;
        raw[53] = (byte)ChocoboWorldButtons.Left;
        raw[498] = raw[506] = 0x21;
        raw[503] = raw[511] = 0x24;
        return new() { World = raw.ToImmutableArray(), RandomSeed = seed };
    }

    private static GameSession Start()
    {
        byte[] mirror = new byte[64];
        mirror[0] = 1;
        GameSession session = new(new()
        {
            Scene = SceneKind.Field,
            FieldName = "start0",
            GameplayPreferences = new() { ChocoboWorldMode = ChocoboWorldMode.Memoria },
            MenuRandom = NativeMenuRandomState.FromColdProcess(),
            PocketStation = new(NativeInputConfiguration.OriginalInitHash, mirror.ToImmutableArray()),
            Economy = new()
            {
                Version = 1,
                Rule = NativeEconomy.InitializationRule,
                InitOutSha256 = NativeInputConfiguration.OriginalInitHash,
                Items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray(),
                Gil = 0,
                PastGil = 0,
                EventBankGil72 = 0,
                EventBankPastGil76 = 0
            }
        });
        session.StartChocoboWorld();
        return session;
    }

    private static GameSession WithPlay(GameSession session, ChocoboWorldPlayState play)
    {
        return new(session.State with { ChocoboWorldJourney = session.State.ChocoboWorldJourney! with { Play = play } });
    }

    private static ChocoboWorldPlayState Edit(ChocoboWorldPlayState play, Action<byte[]> update)
    {
        byte[] raw = play.World.ToArray();
        update(raw);
        return play with { World = raw.ToImmutableArray() };
    }

    [Fact]
    public void Readiness_matches_native_release_trace_including_wrong_side_and_rng()
    {
        ChocoboWorldPlayState play = Battle();
        (ChocoboWorldButtons Released, int Boko, int Enemy, byte Draws, uint Seed)[] trace =
        [
            (0, 0x2317, 0x23C1, 2, 0x5B3F58B2),
            (ChocoboWorldButtons.Left, 0x2269, 0x232B, 5, 0x5B96988F),
            (ChocoboWorldButtons.Left, 0x21D4, 0x22FA, 7, 0x18310381),
            (ChocoboWorldButtons.Right, 0x2187, 0x22CD, 10, 0x342D28BA)
        ];
        foreach (var row in trace)
        {
            play = ChocoboWorldSimulation.Advance(play, 0, row.Released);
            Assert.Equal(row.Boko, play.BokoReadiness);
            Assert.Equal(row.Enemy, play.EnemyReadiness);
            Assert.Equal(row.Draws, play.World[44]);
            Assert.Equal(row.Seed, play.RandomSeed);
        }
    }

    [Fact]
    public void Auto_uses_the_same_held_and_release_edges_as_manual_play_and_yields_to_manual_input()
    {
        GameSession manual = WithPlay(Start(), Battle());
        GameSession automatic = new(manual.State);
        automatic.ToggleChocoboWorldAutoBattle();
        bool press = true;
        for (int i = 0; i < 250 && manual.ChocoboWorldPlay!.Phase == ChocoboWorldPhase.Battle; i++)
        {
            ChocoboWorldPlayState current = manual.ChocoboWorldPlay!;
            ChocoboWorldButtons held = 0;
            if (current.AcceptsBattleInput)
            {
                held = press ? current.ExpectedDirection : 0;
                press = !press;
            }
            else
            {
                press = true;
            }
            automatic.TickChocoboWorld(0);
            manual.TickChocoboWorld(held);
            Assert.Equal(manual.ChocoboWorldPlay!.World.AsSpan().ToArray(), automatic.ChocoboWorldPlay!.World.AsSpan().ToArray());
            Assert.Equal(manual.ChocoboWorldPlay.RandomSeed, automatic.ChocoboWorldPlay.RandomSeed);
        }

        automatic = WithPlay(Start(), Battle());
        automatic.ToggleChocoboWorldAutoBattle();
        automatic.TickChocoboWorld(0);
        automatic.TickChocoboWorld(ChocoboWorldButtons.Right);
        automatic.TickChocoboWorld(0);
        Assert.Equal(ChocoboWorldButtons.Left, automatic.ChocoboWorldPlay!.ExpectedDirection);
        automatic.TickChocoboWorld(0);
        automatic.ClearChocoboWorldInput();
        automatic.TickChocoboWorld(0);
        Assert.Equal(ChocoboWorldButtons.Left, automatic.ChocoboWorldPlay.ExpectedDirection);
        automatic.TickChocoboWorld(0);
        Assert.Equal(ChocoboWorldButtons.Right, automatic.ChocoboWorldPlay.ExpectedDirection);
    }

    [Fact]
    public void Home_grants_each_trip_once_and_refuses_a_stale_preview()
    {
        GameSession session = Start();
        NativeChocoboWorldTransferTable table = new(Enumerable.Repeat((byte)33, 512).ToImmutableArray());
        Assert.Equal(1, session.ChocoboWorldPlay!.Level);
        for (int trip = 1; trip <= 2; trip++)
        {
            session.TickChocoboWorld(0);
            session = WithPlay(session, Edit(session.ChocoboWorldPlay!, raw => raw[20] = 2));
            ChocoboImportPreview first = session.PreviewChocoboWorldHome(table);
            Assert.True(first.CanImport, first.Message);
            Assert.Equal(2, Assert.Single(first.Items).Count);
            session.TickChocoboWorld(0);
            Assert.Throws<InvalidOperationException>(() => session.CommitChocoboWorldHome(first));
            ChocoboImportPreview reviewed = session.PreviewChocoboWorldHome(table);
            session.CommitChocoboWorldHome(reviewed);
            Assert.Equal(0, session.State.PocketStation!.Flags & 2);
            Assert.Equal(0, session.State.ChocoboWorldJourney!.NativeWorld[14]);
            Assert.Equal(2, session.State.ChocoboWorldJourney.NativeWorld[20]);
            Assert.Equal(2 * trip, session.State.Economy!.Items.Single(item => item.ItemId == 33).Count);
            Assert.Null(session.ChocoboWorldPlay);
            Assert.Throws<InvalidOperationException>(() => session.CommitChocoboWorldHome(reviewed));
            session.StartChocoboWorld();
            Assert.Equal(0, session.ChocoboWorldPlay!.ClassCounts.Sum());
        }
    }

    [Fact]
    public void Attachment_checks_world_identity_handles_the_selected_bank_and_preserves_opaque_bytes()
    {
        GameSession first = Start();
        var outbound = first.ChocoboWorldPlay!;
        byte[] image = outbound.World.ToArray();
        image.AsSpan(0, 256).CopyTo(image.AsSpan(256));
        image[256 + 47] = 1;
        image[256 + 16] = 15;
        image[476] = 107;
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(264), 9);
        GameSession incoming = new(first.State with { ChocoboWorldJourney = null });
        NativeChocoboWorldImport import = new("PC", "id", 1, 9, first.State.PocketStation!.WorldId, 0, 1, 6, 6, 0, 3, [0, 0, 0, 0], image.AsSpan(256, 64).ToArray().ToImmutableArray(), image.ToImmutableArray());
        byte[] foreign = (byte[])image.Clone();
        foreign[256 + 40] ^= 1;
        Assert.Throws<InvalidOperationException>(() => incoming.AttachChocoboWorld(import with { RawWorld = foreign.ToImmutableArray() }));
        Assert.Null(incoming.State.ChocoboWorldJourney);
        incoming.AttachChocoboWorld(import);
        Assert.Equal(15, incoming.ChocoboWorldPlay!.World[16]);
        Assert.Equal(107, incoming.ChocoboWorldPlay.World[476]);
        Assert.Equal(10u, BinaryPrimitives.ReadUInt32LittleEndian(incoming.ChocoboWorldPlay.World.AsSpan(8, 4)));
        Assert.Null(incoming.State.ChocoboWorldJourney!.Home);
    }

    [Fact]
    public void Travel_wraps_and_held_acceleration_is_independent_of_turn_release()
    {
        ChocoboWorldPlayState play = Edit(Battle(), raw =>
        {
            raw[47] = 1;
            raw[15] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(16), 0x47FE);
            BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(18), 0x0432);
        });
        play = ChocoboWorldSimulation.Advance(play, ChocoboWorldButtons.Right, 0);
        Assert.Equal(0, play.Word(16));
        Assert.Equal(0x432, play.Word(18));
        play = ChocoboWorldSimulation.Advance(play, ChocoboWorldButtons.Right, 0);
        Assert.Equal(12, play.Word(16));
        play = ChocoboWorldSimulation.Advance(play, 0, ChocoboWorldButtons.Up);
        Assert.Equal(16, play.Word(16));
        Assert.Equal(1, play.Facing);
    }

    [Theory]
    [InlineData(0, 1, 64)]
    [InlineData(1, 5, 8)]
    [InlineData(3, 17, 8)]
    [InlineData(4, 1, 0)]
    [InlineData(6, 1, 0)]
    [InlineData(11, 1, 64)]
    [InlineData(12, 8, 64)]
    public void Scene_outcomes_commit_their_flags_items_or_next_phase(int kind, int expectedPhase, int expectedFlags)
    {
        ChocoboWorldPlayState play = Edit(Battle(), raw =>
        {
            raw[47] = 2;
            raw[48] = (byte)kind;
            raw[52] = 6;
            raw[62] = 2;
            raw[22] = 0x98;
        });
        play = ChocoboWorldSimulation.Advance(play, 0, 0);
        Assert.Equal(expectedPhase, play.World[47]);
        Assert.Equal(expectedFlags, play.World[0] & expectedFlags);
        Assert.Equal(kind == 6 ? 99 : 98, play.ClassCounts[2]);
        Assert.Equal(kind is 4 or 11 ? 1 : 0, play.World[45]);
        play.Validate();
    }

    [Fact]
    public void Completed_medal_line_levels_up_and_remaining_cells_are_distinct()
    {
        ChocoboWorldPlayState play = Edit(Battle(), raw =>
        {
            raw[47] = 17;
            raw[52] = 6;
            raw[53] = 1;
            raw[54] = 0;
            raw[55] = 2;
            raw[50] = 7;
        });
        play = ChocoboWorldSimulation.Advance(play, 0, 0);
        Assert.Equal(2, play.Level);
        Assert.Equal(0, play.MedalGrid);
        Assert.Equal(8, Enumerable.Range(0, 8).Select(i => (play.World[24 + 2 * i], play.World[25 + 2 * i])).Distinct().Count());
        play.Validate();
    }

    [Theory]
    [InlineData(0x20, 0, 10)]
    [InlineData(0x50, 0, 11)]
    [InlineData(0x50, 128, 12)]
    [InlineData(0x75, 0, 13)]
    [InlineData(0, 0, 0)]
    [InlineData(0, 64, 9)]
    public void Crossing_an_event_point_selects_the_native_milestone(int packedLevel, int flags, int expectedEvent)
    {
        ChocoboWorldPlayState play = Edit(Battle(), raw =>
        {
            raw[0] |= (byte)flags;
            raw[1] = (byte)packedLevel;
            raw[47] = 1;
            raw[24] = 1;
            raw[16] = 0xFE;
            raw[17] = 3;
        });
        play = ChocoboWorldSimulation.Advance(play, ChocoboWorldButtons.Right, 0);
        Assert.Equal(ChocoboWorldPhase.Event, play.Phase);
        Assert.Equal(expectedEvent, play.EventKind);
        Assert.Equal(1, play.World[54]);
        for (int tick = 0; tick < 650 && play.Phase == ChocoboWorldPhase.Event; tick++)
        {
            play = ChocoboWorldSimulation.Advance(play, 0, tick == 0 ? ChocoboWorldButtons.Action : 0);
        }
        Assert.NotEqual(ChocoboWorldPhase.Event, play.Phase);
        play.Validate();
        if (expectedEvent == 9)
        {
            Assert.Equal(ChocoboWorldPhase.Battle, play.Phase);
            Assert.Equal(99, play.EnemyHp);
        }
    }

    [Fact]
    public void Defeat_rests_and_recovers_while_mog_can_rescue_boko()
    {
        var defeated = Edit(Battle(), raw =>
        {
            raw[52] = 10;
            raw[500] = 0;
        });
        var recovering = ChocoboWorldSimulation.Advance(defeated, 0, 0);
        for (int tick = 0; tick < 140; tick++)
        {
            recovering = ChocoboWorldSimulation.Advance(recovering, 0, 0);
        }
        Assert.Equal(ChocoboWorldPhase.Rest, recovering.Phase);
        Assert.True(recovering.Hp > 0);
        recovering = ChocoboWorldSimulation.Advance(recovering, 0, ChocoboWorldButtons.Action);
        Assert.Equal(ChocoboWorldPhase.Travel, recovering.Phase);

        var assisted = Edit(defeated, raw =>
        {
            raw[0] |= 28;
            raw[498] = raw[499] = 0x99;
            raw[508] = 1;
        });
        for (int tick = 0; tick < 120 && assisted.Phase == ChocoboWorldPhase.Battle; tick++)
        {
            assisted = ChocoboWorldSimulation.Advance(assisted, 0, 0);
        }
        Assert.Equal(ChocoboWorldPhase.Medal, assisted.Phase);
        Assert.Equal(1, assisted.Hp);
    }

    [Theory]
    [InlineData(ChocoboWorldButtons.Up, 0x5112)]
    [InlineData(ChocoboWorldButtons.Down, 0x1234)]
    public void Confirmed_weapon_choice_keeps_the_selected_digits(ChocoboWorldButtons choice, int weapon)
    {
        var play = Edit(Battle(), raw =>
        {
            raw[47] = 2;
            raw[48] = 5;
            raw[52] = 3;
            raw[56] = 0x51;
            raw[57] = 0x12;
            raw[58] = 0x12;
            raw[59] = 0x34;
        });
        Assert.Equal(ChocoboWorldPhase.WeaponChoice, play.Phase);
        play = ChocoboWorldSimulation.Advance(play, 0, choice);
        for (int tick = 0; tick < 120 && play.Phase != ChocoboWorldPhase.Travel; tick++)
        {
            play = ChocoboWorldSimulation.Advance(play, 0, 0);
        }
        Assert.Equal(ChocoboWorldPhase.Travel, play.Phase);
        Assert.Equal(weapon, play.Weapon);
    }

    [Fact]
    public void Locked_unselected_and_away_mirrors_do_not_start_a_replacement_trip()
    {
        GameSession active = Start();
        GameState prior = active.State;
        Assert.Throws<InvalidOperationException>(active.StartChocoboWorld);
        Assert.Same(prior, active.State);
        foreach (GameState blocked in new[]
        {
            prior with { ChocoboWorldJourney = null, PocketStation = null },
            prior with { ChocoboWorldJourney = null, PocketStation = prior.PocketStation! with { Raw = new byte[64].ToImmutableArray() } },
            prior with { GameplayPreferences = prior.GameplayPreferences with { ChocoboWorldMode = ChocoboWorldMode.NativeImport } },
            prior with { Scene = SceneKind.Title }
        })
        {
            GameSession session = new(blocked);
            Assert.Throws<InvalidOperationException>(session.StartChocoboWorld);
        }
    }

    [Fact]
    public void Home_relocates_a_point_under_boko_before_drawing_loot_and_preserves_the_companion_image()
    {
        GameSession session = Start();
        var play = Edit(session.ChocoboWorldPlay!, raw =>
        {
            Array.Clear(raw, 16, 4);
            for (byte point = 0; point < 8; point++)
            {
                raw[24 + point * 2] = point;
                raw[25 + point * 2] = point;
            }
            raw[20] = 1;
        });
        session = WithPlay(session, play);
        var random = session.State.MenuRandom!;
        var table = new NativeChocoboWorldTransferTable(Enumerable.Repeat((byte)33, 512).ToImmutableArray());
        var preview = session.PreviewChocoboWorldHome(table);
        session.CommitChocoboWorldHome(preview);
        Assert.Equal(random.Advance(3), session.State.MenuRandom);
        Assert.Equal((byte)random.Advance(1).Seed * 18 >> 8, session.State.PocketStation!.Raw[24]);
        Assert.Equal((byte)random.Advance(2).Seed * 18 >> 8, session.State.PocketStation.Raw[25]);
        Assert.Equal(0, session.State.ChocoboWorldJourney!.NativeWorld[24]);
    }

    [Fact]
    public void Full_inventory_refuses_home_without_consuming_the_find_rng_or_receipt()
    {
        GameSession session = Start();
        session = WithPlay(session, Edit(session.ChocoboWorldPlay!, raw => raw[23] = 1));
        session = new(session.State with { Economy = session.State.Economy!.AddItem(15, 100, out _) });
        GameState before = session.State;
        var table = new NativeChocoboWorldTransferTable(Enumerable.Repeat((byte)15, 512).ToImmutableArray());
        var preview = session.PreviewChocoboWorldHome(table);
        Assert.False(preview.CanImport);
        Assert.Throws<InvalidOperationException>(() => session.CommitChocoboWorldHome(preview));
        Assert.Same(before, session.State);
        Assert.Equal(1, session.ChocoboWorldPlay!.ClassCounts[3]);
        Assert.Empty(session.State.ChocoboRewards.NativeImportSources);
    }

    [Fact]
    public void Ninth_empty_strike_can_defeat_the_boss_and_completion_survives_the_victory_scene()
    {
        var play = Edit(Battle(), raw =>
        {
            raw[1] = 0;
            raw[52] = 4;
            raw[498] = raw[499] = 0;
            raw[501] = raw[509] = 4;
            raw[508] = 1;
        }) with { BokoMisses = 8 };
        play = ChocoboWorldSimulation.Advance(play, 0, 0);
        Assert.Equal(0, play.EnemyHp);
        Assert.Equal(0, play.BokoMisses);
        for (int tick = 0; tick < 30 && play.Phase == ChocoboWorldPhase.Battle; tick++)
        {
            play = ChocoboWorldSimulation.Advance(play, 0, 0);
        }
        Assert.Equal(ChocoboWorldPhase.Victory, play.Phase);
        play = ChocoboWorldSimulation.Advance(play, 0, ChocoboWorldButtons.Action);
        Assert.Equal(ChocoboWorldPhase.Victory, play.Phase);
        for (int tick = 0; tick < 200 && play.Phase == ChocoboWorldPhase.Victory; tick++)
        {
            play = ChocoboWorldSimulation.Advance(play, 0, 0);
        }
        Assert.Equal(ChocoboWorldPhase.Travel, play.Phase);
        Assert.True((play.World[0] & 32) != 0);
    }
}
