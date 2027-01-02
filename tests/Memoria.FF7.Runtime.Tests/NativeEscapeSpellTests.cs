using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeEscapeSpellTests
{
    public static void Run()
    {
        CheckCallbacks();
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII Escape because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        CheckInstalled(Ff7Installation.Discover(directory));
    }

    private static void CheckInstalled(Ff7Installation installation)
    {
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave initial = original.Capture();
        Ff7CharacterState cloud = initial.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0x49);
        Ff7Progress progress = initial.Progress with { FullCombatEnabled = true, Party = [0, 1, 2], Characters = initial.Progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = record } : character).ToArray() };
        using Ff7Session host = Ff7Session.Restore(installation, initial with { Progress = progress });
        host.Host.StartEncounter(new FieldHostRequest(1L << 40, host.Host.Process.Actors[0].Entity, 7, 0, new FieldBattleCommand(311)), 0);
        Ff7SessionSave entry = host.Capture();
        foreach (bool blocked in new[] { false, true })
        {
            Ff7BattleSnapshot ready = entry.Battle! with { Intro = null, RequestFlags = (ushort)(blocked ? 8 : 0), Actors = entry.Battle.Actors.ToArray() };
            Ff7BattleActorState caster = ready.Actors[0];
            ready.Actors[0] = caster with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = caster.Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
            using Ff7Session session = Ff7Session.Restore(installation, entry with { Battle = ready });
            Ff7BattleSession battle = session.Battle!;
            Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == Ff7BattleCommand.Magic && candidate.Argument == 0x19);
            Check(option.ValidTargets == 1 && !option.SelectSingle && battle.Submit(0, option.Command, option.Argument, 1), "Escape did not accept the automatic caster selection.");
            bool denied = false;
            int sounds = 0;
            int frame = -1;
            int previous = -1;
            bool compared = false;
            Ff7Session? restored = null;
            try
            {
                for (int tick = 0; tick < 1200 && battle.Outcome == Ff7BattleOutcome.Fighting; tick++)
                {
                    battle.Advance(waitForCommand: true);
                    Ff7BattleSoundReceipt[] emitted = battle.DrainSoundRequests();
                    if (restored is not null)
                    {
                        restored.Battle!.Advance(waitForCommand: true);
                        Check(emitted.SequenceEqual(restored.Battle.DrainSoundRequests()), "Escape changed a sound after restoring.");
                    }
                    denied |= battle.EscapeBlocked;
                    sounds += emitted.Count(value => value.Sound == 93 && value.Pan == 64 && value.ReleaseQueueBank is null);
                    if (blocked)
                    {
                        Check(battle.PrimaryEffects?.HideScene != true && battle.ActorModelOutput(0).Visible, "A prohibited Escape hid the scene.");
                        if (denied && battle.Action is null)
                        {
                            break;
                        }
                        continue;
                    }
                    if (battle.PrimaryEffects is not { } primary || primary.Tick == previous)
                    {
                        continue;
                    }
                    previous = primary.Tick;
                    if (restored is not null && !compared)
                    {
                        Check(JsonSerializer.Serialize(primary) == JsonSerializer.Serialize(restored.Battle!.PrimaryEffects), "Escape changed the next primary pass after restoring.");
                        compared = true;
                    }
                    if (primary.Draws.OfType<Ff7BattlePrimaryEscapeDraw>().SingleOrDefault() is { } draw)
                    {
                        Check(draw.Frame == ++frame && primary.HideScene == (frame != 0), "Escape changed the grid sequence or scene visibility.");
                        if (frame == 29)
                        {
                            Ff7BattleSnapshot snapshot = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(battle.Capture()))!;
                            restored = Ff7Session.Restore(installation, entry with { Battle = snapshot });
                        }
                    }
                }
                Check(battle.Outcome == (blocked ? Ff7BattleOutcome.Fighting : Ff7BattleOutcome.Escaped) && denied == blocked && battle.Actors[0].Actor.MagicPoints == 999 - option.Cost, $"Escape with request restriction {blocked} ended {battle.Outcome}, denial {denied}.");
                Check(sounds == (blocked ? 0 : 1) && frame == (blocked ? -1 : 59), $"Escape with request restriction {blocked} reached frame {frame}, centered sound count {sounds}.");
                if (!blocked)
                {
                    Check(compared && JsonSerializer.Serialize(battle.Capture()) == JsonSerializer.Serialize(restored!.Battle!.Capture()), "Escape did not preserve the final outcome after restoring.");
                }
            }
            finally
            {
                restored?.Dispose();
            }
        }
    }

    private static void CheckCallbacks()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleEscape(new(), random.NextCrt, 8);
        Check(random.Capture().CrtSeed == 0x776B1EF1, "Escape did not initialize all tiles from the original random stream.");
        Span<Ff7BattleEscapePoint> points = stackalloc Ff7BattleEscapePoint[Ff7BattlePrimaryEscapeDraw.VertexCount];
        for (int tick = 0; tick <= 65; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state);
            Check(state.HasOwner(8) == (tick < 65) && state.HideScene == (tick != 0) && state.ImpactTargets == 0, $"Escape changed its scene and callback lifetime at {tick}.");
            if (tick >= 60)
            {
                Check(state.Draws.Count == 0, "Escape drew tiles in its final hold.");
                continue;
            }
            Ff7BattlePrimaryEscapeDraw draw = (Ff7BattlePrimaryEscapeDraw)state.Draws.Single();
            Check(draw.Owner == 8 && draw.Frame == tick && draw.Tiles.Length == 840, "Escape changed tile ownership or dimensions.");
            draw.BuildGrid(points);
            if (tick == 0)
            {
                Check(draw.Tiles[0] == new Ff7BattleEscapeTile(-471, -477, -322, -42, -31, -20) && draw.Tiles[^1] == new Ff7BattleEscapeTile(-23, -353, -453, 37, 9, -21), "Escape changed CRT order or angular increments.");
                Check(points[0] == new Ff7BattleEscapePoint(-161, -121) && points[^1] == new Ff7BattleEscapePoint(161, 48), "Escape changed initial grid corners.");
            }
            if (tick >= 29)
            {
                Check(points[0] == new Ff7BattleEscapePoint(-212, -159) && points[^1] == new Ff7BattleEscapePoint(181, 54), "Escape did not retain the last ripple grid.");
            }
            if (tick is 30 or 31 or 59)
            {
                Matrix4x4 first = draw.Tiles[0].Transform(tick - 30, -205, -153, 512);
                Vector3 expected = tick switch
                {
                    30 => new(-862, -643, 2028),
                    31 => new(-904, -670, 2010),
                    _ => new(-2080, 198, 1874)
                };
                Check(first.Translation == expected, $"Unexpected Escape fragment position at {tick}, {first.Translation}.");
                if (tick == 31)
                {
                    Check(new Vector3(first.M11, first.M12, first.M13) * 4096 == new Vector3(7300, -5824, 13460), "Escape changed the first rotated fragment basis.");
                }
            }
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
