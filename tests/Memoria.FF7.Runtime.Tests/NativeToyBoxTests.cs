using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeToyBoxTests
{
    public static void Run()
    {
        Trace(0x49, 1, new(1325, -1440, -1271), new(0, -9432, 0), new(-231, 0, 305));
        Trace(0x48, 2, new(100, -2, 300), new(6616, 0, -416), new(498, 0, 2463));
        Trace(0x4A, 3, new(100, -2, 300), new(4378, 0, -275), new(444, 0, 2168));
        Trace(0x4B, 4, new(100, -2, 300), new(4597, 0, -289), new(281, 0, 1283));
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }
    }

    private static void Trace(byte selector, int resource, Ff7BattleBraverPoint center, Ff7BattleBraverPoint right, Ff7BattleParticlePoint first)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (_, _) => new(1900, -350, -2000))
        {
            TargetMaskCenter = _ => new(100, -800, 300)
        };
        bool hammer = resource == 1;
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleToyBox(new(), 0, 16, selector, 17);
        int sparks = 0;
        for (int tick = 0; tick <= 27; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 27) && state.ImpactTargets == (tick == 16 ? 16 : 0), $"Toy Box {selector:X2} changed its lifetime or contact at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 0 || !hammer && tick == 6 ? 1 : 0), "Toy Box changed sound timing.");
            if (tick == 16)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 27)
            {
                break;
            }
            Ff7BattlePrimaryToyBoxDraw model = (Ff7BattlePrimaryToyBoxDraw)state.Draws[0];
            Check(model.Resource == resource, "Toy Box dropped a model frame.");
            if (tick == (hammer ? 14 : 6))
            {
                Check(model.Position == center && model.Basis!.Right == right, $"Toy Box {selector:X2} model changed to {model.Position}, {model.Basis!.Right}.");
                Ff7BattlePrimaryToyBoxDraw particles = (Ff7BattlePrimaryToyBoxDraw)state.Draws[1];
                Check(particles.Sprites![0].Point == first && particles.Scale == (resource == 4 ? 10532 : 14815), $"Toy Box {selector:X2} changed first particle to {particles.Sprites![0]}.");
            }
            foreach (Ff7BattlePrimaryToyBoxDraw draw in state.Draws.Cast<Ff7BattlePrimaryToyBoxDraw>())
            {
                sparks += draw.Sprites?.Length ?? 0;
            }
        }
        Check(sparks == (hammer ? 384 : 576) && random.Capture().CrtSeed == (hammer ? 0x3A2D7DC1u : 0xE0486980u), $"Toy Box {selector:X2} changed its spark count or random sequence.");
    }

    private static void CheckInstalled()
    {
        int selector = -1;
        int previous = -1;
        int started = 0;
        int drawn = 0;
        int[] contacts = new int[7];
        int[] damage = new int[7];
        int[] finalHealth = new int[7];
        int target = -1;
        NativeCaitSlotsTests.CheckPresentations(0x6F, battle =>
        {
            if (battle.Action?.Command.ToyEffect is byte effect && selector != effect)
            {
                selector = effect;
                previous = -1;
                Check(battle.Action is { Animation: 0x3D, Command.AttackId: 0x6F, EffectRowCount: 1 }, "Toy Box lost its selected action.");
                Ff7BattleHit hit = battle.LastHit!;
                target = hit.Target;
                damage[selector - 0x46] = hit.Damage.Damage;
                started |= 1 << (selector - 0x46);
            }
            if (battle.Action is null && selector != -1)
            {
                finalHealth[selector - 0x46] = checked((int)battle.Actors.Single(actor => actor.Actor.Slot == target).Actor.HitPoints);
            }
            if (battle.PrimaryEffects is not { } state || state.Tick == previous || selector == -1)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                bool matched = selector switch
                {
                    0x46 => draw is Ff7BattlePrimaryFallingRocksDraw,
                    0x47 => draw is Ff7BattlePrimaryIcicleDropDraw,
                    0x48 => draw is Ff7BattlePrimaryToyBoxDraw { Resource: 2 },
                    0x49 => draw is Ff7BattlePrimaryToyBoxDraw { Resource: 1 },
                    0x4A => draw is Ff7BattlePrimaryToyBoxDraw { Resource: 3 },
                    0x4B => draw is Ff7BattlePrimaryToyBoxDraw { Resource: 4 },
                    0x4C => draw is Ff7BattlePrimaryCometMeshDraw { Multiple: true },
                    _ => false
                };
                if (matched)
                {
                    drawn |= 1 << (selector - 0x46);
                }
            }
            contacts[selector - 0x46] += state.TargetReactions.Count;
        });
        Check(started == 127 && drawn == 127 && contacts.All(value => value == 1) && damage.All(value => value > 0), $"Toy Box routes {started:X2} drew {drawn:X2}, contacts {string.Join(',', contacts)}, damage {string.Join(',', damage)}.");
        Check(finalHealth.SequenceEqual(damage.Select(value => Math.Max(0, 500 - value))), $"Toy Box dealt {string.Join(',', damage)}, final HP {string.Join(',', finalHealth)}.");
        Console.WriteLine($"Toy Box selected powers 32..80, damage {string.Join(',', damage)}, final HP {string.Join(',', finalHealth)}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
