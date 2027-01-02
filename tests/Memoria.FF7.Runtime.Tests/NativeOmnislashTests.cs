using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeOmnislashTests
{
    private static ReadOnlySpan<int> Hits => [75, 80, 86, 95, 101, 107, 115, 121, 126, 132, 141, 147, 153, 161, 243];

    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, 1024, 0), _ => 126, random.NextCrt, JointPoint: (slot, _) => new(125 + slot * 250, -700, 900), ActorModel: _ => new())
        {
            ActorRoot = slot => new(125 + slot * 250, 0, slot == 0 ? 2300 : -1250)
        };
        ImmutableArray<byte> targets = [4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4, 5, 4];
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleOmnislash(new(), 0, targets, context);
        int[] counts = new int[16];
        int contacts = 0;
        int moves = 0;
        for (int tick = 0; tick <= 279; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(0) == (tick < 279), $"Omnislash callback lifetime changed at {tick}.");
            int sound = tick switch { 0 => 654, 20 => 392, 30 => 0, 69 => 26, 171 => 48, 185 => 577, 219 => 393, _ => -1 };
            if (Hits.Contains(tick))
            {
                bool final = tick == 243;
                Check(state.PositionedSounds is [{ Channel: 1 } first, { Channel: 2 } second] && first.Sound == (final ? 645 : 316) && second.Sound == (final ? 554 : 27), $"Omnislash strike changed sound channels at {tick}.");
            }
            else
            {
                Check(sound == -1 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ } cue] && cue.Sound == sound && cue.Channel == (tick == 20 ? 2 : 1), $"Omnislash changed sound timing or channel at {tick}.");
            }
            foreach (var cue in state.PositionedSounds)
            {
                Ff7BattleSoundRouting expected = cue.Sound is 654 or 577 or 645 ? Ff7BattleSoundRouting.PreloadedChannel : Ff7BattleSoundRouting.DirectChannel;
                Check(cue.Routing == expected && cue.Point == (tick == 69 ? new Ff7BattleBraverPoint(375, 0, 1819) : new Ff7BattleBraverPoint(125, 0, 2300)), $"Omnislash changed root pan or sound ownership at {tick}.");
            }
            foreach (Ff7BattlePrimaryReactionReceipt receipt in state.TargetReactions)
            {
                Check(receipt.Row == contacts && targets[contacts] == receipt.Target && tick == Hits[contacts], $"Omnislash lost row {contacts} at {tick}.");
                contacts++;
            }
            foreach (Ff7BattleActorModelWrite move in state.ActorWrites)
            {
                Check(move.Target == 0 && move.WorldY == 0 && (tick < 74 ? move.WorldZ == 2300 - 481 * (tick - 68) : move.WorldZ == 376 && move.WorldX == 1125 + 250 * (contacts & 1)), $"Omnislash step changed at {tick}.");
                moves++;
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryOmnislashModelDraw model:
                        counts[model.Resource]++;
                        break;
                    case Ff7BattlePrimaryOmnislashLinesDraw lines:
                        counts[lines.Resource] += lines.Lines.Length;
                        break;
                    case Ff7BattlePrimaryOmnislashSpriteDraw sprites:
                        counts[sprites.Resource] += sprites.Resource == 14 ? 2 : sprites.Sprites.Length;
                        break;
                    case Ff7BattlePrimaryOmnislashColumnDraw:
                        counts[15] += 2;
                        break;
                }
            }
            if (tick is 86 or 244)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(contacts == 15 && moves == 18 && state.StageTransparency == 0 && state.SoundReleases.Count == 11, $"Omnislash left {contacts} contacts, {moves} moves, stage {state.StageTransparency} or {state.SoundReleases.Count} releases.");
        Check(counts.SequenceEqual([140, 60, 0, 2460, 80, 40, 40, 144, 16, 160, 224, 4332, 520, 2272, 170, 120]) && random.Capture().CrtSeed == 0x3D6A6FD6, $"Omnislash counts {string.Join(',', counts)} or seed {random.Capture().CrtSeed:X8} changed.");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }
    }

    private static void CheckInstalled()
    {
        int start = -1;
        int count = 0;
        int previous = -1;
        InstalledBattleCatalogTests.CheckLimit(0x86, battle =>
        {
            if (battle.PrimaryEffects is not { } state || state.Tick == previous || battle.Action is not { Applied: true })
            {
                return;
            }
            previous = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryOmnislashController>().FirstOrDefault() is { Age: 1 } controller)
            {
                start = state.Tick;
                Check(controller.Targets.Length == Hits.Length, $"Installed Omnislash resolved {controller.Targets.Length} strikes.");
            }
            if (start >= 0 && state.TargetReactions is [{ Row: { } row } receipt])
            {
                Check(row == count && state.Tick - start == Hits[count] && battle.DamagePopups().Any(p => p.Hit.Target == receipt.Target && p.Hit.Tick == battle.Tick), $"Omnislash lost installed strike {count} at {state.Tick - start}.");
                count++;
            }
        });
        Check(count == 15, $"Omnislash published {count} installed strikes.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
