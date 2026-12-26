using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeDiceTests
{
    public static void Run()
    {
        NativeBattleDamageTests.DiceRolls();
        Trace(1, 0xD6AE67D6, [9, 22, 24, 24], [(-819, -1280), (-580, -1066), (-1655, 520), (-1374, -38), (-1022, 20), (-1248, -545)]);
        Trace(4, 0xAAD059A5, [9, 22, 23], [(-1583, -603), (-1826, -541), (-1027, 336), (-350, -707), (-1442, 233), (-1251, -466)]);
        Ff7BattleDamageResult previous = JsonSerializer.Deserialize<Ff7BattleDamageResult>("""{"Missed":false,"Critical":false,"Damage":800}""");
        Check(previous is { Damage: 800, DiceFaces: 0 }, "A saved result without die faces was reinterpreted.");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }
    }

    private static void Trace(uint seed, uint final, int[] expectedSounds, (short X, short Z)[] expectedPoints)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8], CrtSeed: seed));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, 680, 0), _ => 126, random.NextCrt, JointPoint: (slot, joint) => slot == 0 && joint == 6 ? new(100, -800, 300) : throw new InvalidOperationException("Dice used a different joint."));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleDice(new(), 0, 16, 0xFF543210, 17);
        List<int> sounds = [];
        for (int tick = 0; tick <= 61; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 61) && state.ImpactTargets == (tick == 55 ? 16 : 0), $"Dice lifetime or contact changed at {tick}.");
            Check(state.Draws.Count == (tick is >= 9 and <= 59 ? 6 : 0), $"Dice lost a model at {tick}.");
            foreach (Ff7BattlePrimaryPositionedSound sound in state.PositionedSounds)
            {
                Check(sound.Sound == (tick == 9 ? 21 : 550) && sound.Point is not null, "Dice lost its positional sound.");
                sounds.Add(tick);
            }
            if (tick == 24)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            for (int i = 0; i < state.Draws.Count; i++)
            {
                Ff7BattlePrimaryDiceDraw draw = (Ff7BattlePrimaryDiceDraw)state.Draws[i];
                Check(draw.Face == i && draw.Resource == (tick < 51 ? 0 : 1) && draw.Weight == Math.Min(255, 256 - Math.Max(0, tick - 51) * 32), $"Dice face, model or fade changed at {tick}.");
                if (tick == 10 && i == 0 && seed == 1)
                {
                    Ff7BattleSearchScopeBasis expected = new(new(1269, 577, 519), new(-777, 943, 849), new(0, -996, 1106));
                    Check(draw.Position == new Ff7BattleParticlePoint(-7, -1209, 190) && draw.Basis == expected, $"First die changed to {draw.Position} and {draw.Basis}.");
                }
                if (tick == 59)
                {
                    Check((draw.Position.X, draw.Position.Z) == expectedPoints[i] && draw.Position.Y == -100, $"Die {i} of seed {seed} settled at {draw.Position} after {string.Join(',', sounds)}, seed {random.Capture().CrtSeed:X8}.");
                    if (seed == 1 && i == 0)
                    {
                        Ff7BattleSearchScopeBasis expected = new(new(-552, 0, -1381), new(-1, 1488, 0), new(1381, 1, -552));
                        Check(draw.Basis == expected, $"First die landed at the wrong angle {draw.Basis}.");
                    }
                }
            }
        }
        Check(random.Capture().CrtSeed == final && sounds.SequenceEqual(expectedSounds), "Dice changed the collision or bounce sequence.");
    }

    private static void CheckInstalled()
    {
        int previous = -1;
        int contacts = 0;
        int frames = 0;
        bool thrown = false;
        uint faces = 0;
        InstalledBattleCatalogTests.CheckLimit(0xAA, battle =>
        {
            if (battle.Action?.PendingDisplayHit is { Damage.DiceFaces: > 0 } hit)
            {
                faces = hit.Damage.DiceFaces;
            }
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            if (state.Slots.OfType<Ff7BattlePrimaryDiceController>().FirstOrDefault() is { Age: 10 } controller)
            {
                Ff7BattleBraverPoint point = state.PositionedSounds.Single().Point!;
                byte pan = Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, point.Position);
                Check(battle.Action?.Animation == 0x3C && controller.Faces == faces && faces != 0 && battle.Capture().SoundRequests.Any(sound => sound.Sound == 21 && sound.Pan == pan), "Dice lost its damage result, animation or throw sound.");
                thrown = true;
            }
            if (state.Draws.OfType<Ff7BattlePrimaryDiceDraw>().Any())
            {
                int index = 0;
                foreach (Ff7BattlePrimaryDiceDraw draw in state.Draws.OfType<Ff7BattlePrimaryDiceDraw>())
                {
                    Check(draw.Face == (faces >> (index * 4) & 15), "Dice rolled new faces during presentation.");
                    index++;
                }
                Check(index is >= 2 and <= 6 && (faces >> (index * 4) & 15) == 15, "Dice count differs from the packed damage roll.");
                frames++;
            }
            if (state.ImpactTargets != 0)
            {
                contacts++;
            }
        });
        Check(thrown && frames == 51 && contacts == 1, $"Dice ended with throw {thrown}, frames {frames}, contacts {contacts}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
