using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFrozenShellTests
{
    public static void Run()
    {
        CheckSequence(false);
        CheckSequence(true);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Cold Snap and Avalanche. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        foreach (bool avalanche in new[] { false, true })
        {
            Ff7BattleFrozenShell shell = Ff7PcExecutableData.LoadBattleFrozenShell(installation, avalanche);
            int length = avalanche ? 36 : 80;
            Check(shell.Mesh.Faces.Length == length && shell.FallRanks.Order().SequenceEqual(Enumerable.Range(0, length)), "Frozen shell lost its ordered face bank.");
            Check(avalanche ? shell.FallRanks[0] == 0 && shell.FallRanks[31] == 35 : shell.FallRanks[47] == 0 && shell.FallRanks[77] == 79, "Frozen shell changed the first or last face.");
        }
        NativeSceneEffectTests.CheckInstalled(installation, 0x5F, 101, 65, ColdAge, [(209, 0x29B), (685, 0x29B), (688, 0x29B)], sourcePan: true, restoreWhen: battle => battle.PrimaryEffects is { } primary && ColdAge(primary) == 51);
        NativeSceneEffectTests.CheckInstalled(installation, 0x21, 395, 90, SnowAge, [(208, 0x2A5), (680, 0x2A5), (692, 0x2A5)], sourcePan: true);
        NativeSceneEffectTests.CheckInstalled(installation, 0x21, 395, 90, SnowAge, [(694, 0x2A5)], sourcePan: true, sourceSlot: 5);
    }

    private static int? SnowAge(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryAvalancheController>().SingleOrDefault()?.Age - 1;
    }

    private static int? ColdAge(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryColdSnapController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckSequence(bool avalanche)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Vector3 Joint(int slot, int selector)
        {
            Check(slot == 0 && selector == 6 || slot == 4 && selector == 0, "Ice attack changed its source or target joint.");
            return slot == 0 ? new(-500, -200, 6200) : new(500, -300, 7400);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 510, random.NextCrt, JointPoint: Joint);
        Ff7BattlePrimaryState state = avalanche
            ? Ff7BattlePrimaryEffects.ScheduleAvalanche(new(), 0x10, new(-500, -200, 6200), new(500, 0, 7400), 5)
            : Ff7BattlePrimaryEffects.ScheduleColdSnap(new(), 0, 0x10, 5);
        int[] counts = new int[14];
        int final = avalanche ? 104 : 78;
        for (int tick = 0; tick <= final; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < final) && state.ImpactTargets == (tick == (avalanche ? 90 : 65) ? 0x10 : 0), $"Ice attack changed timing at {tick}.");
            int focus = avalanche && tick < 50 ? 64 - 128 * (tick & 1) : 0;
            Check(state.CameraFocusYDelta == focus, "Avalanche changed its focus offset.");
            int sound = avalanche ? tick switch { 40 => 393, 70 => 394, _ => -1 } : tick == 13 ? 391 : -1;
            Check(sound < 0 ? state.PositionedSounds.Count == 0 : state.PositionedSounds.Single() is { } cue && cue.Sound == sound && cue.Actor == (avalanche ? -1 : 4), "Ice attack changed its sound owner.");
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Owner == 5, "Ice attack changed its resource owner.");
                switch (draw)
                {
                    case Ff7BattlePrimaryFrozenModelDraw model:
                        counts[model.Model]++;
                        if (!avalanche && counts[0] == 1 && model.Model == 0)
                        {
                            Check(model.Position == new Ff7BattleBraverPoint(-318, -212, 6295) && model.Basis.Right == new Ff7BattleBraverPoint(786, 0, -655), $"Cold Snap changed the first lance. {model}");
                        }
                        if (avalanche && tick == 49)
                        {
                            Check(model is { Weight: 32, Position.Z: 23168, Basis.Right.Z: 22892 }, $"Avalanche changed the final model. {model}");
                        }
                        break;
                    case Ff7BattlePrimaryFrozenSpriteDraw sprite:
                        counts[sprite.Resource]++;
                        if (counts[sprite.Resource] == 1 && sprite.Resource is 4 or 11)
                        {
                            Ff7BattleBraverPoint expected = avalanche ? new(1029, -161, 7857) : new(500, -1510, 7400);
                            Check(sprite.Position == expected, $"Ice attack changed the first particle. {sprite}");
                        }
                        break;
                    case Ff7BattlePrimaryFrozenShellDraw shell:
                        counts[13]++;
                        if (shell.Step == 29)
                        {
                            int sum = Enumerable.Range(0, avalanche ? 36 : 80).Sum(shell.FallAge);
                            Check(sum * (avalanche ? 40 : 20) == (avalanche ? 29520 : 31200), "Frozen shell changed its face motion.");
                        }
                        break;
                }
            }
            if (tick == (avalanche ? 73 : 22))
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        int[] expectedCounts = avalanche ? [43, 7, 1440, 84, 144, 0, 0, 0, 0, 0, 0, 0, 0, 60] : [315, 2, 2, 2, 2, 2, 2, 2, 16, 30, 144, 360, 20, 30];
        Check(counts.SequenceEqual(expectedCounts), $"Ice attack changed packet totals. {string.Join(',', counts)}");
        Check(random.Capture().CrtSeed == (avalanche ? 0x7DD156CA : 0x68994074) && state.StageTransparency == 0, "Ice attack changed random stream or lighting.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
