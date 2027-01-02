using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeGlassShatterTests
{
    public static void Run()
    {
        CheckExhaustedTail();
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleGlassShatter(new());
        int shards = 0;
        int flashes = 0;
        int fans = 0;
        for (int tick = 0; tick <= 53; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 53) && state.ImpactTargets == 0, $"Glass Shatter timing at {tick}.");
            Check(state.PositionedSounds.Count == (tick <= 16 ? 1 : 0), $"Glass Shatter sound count at {tick}.");
            if (tick <= 16)
            {
                Check(state.PositionedSounds[0].Sound == (tick < 16 ? 487 : 551), "Glass Shatter sound selection.");
            }
            if (tick == 30)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 16)
            {
                Ff7BattlePrimaryGlassBurstDraw first = state.Draws.OfType<Ff7BattlePrimaryGlassBurstDraw>().First();
                Vector3 next = first.Shards[0].Transform(first.Origin, 1).Translation;
                Check(first.Origin == new Ff7BattleBraverPoint(-2128, -799, -414) && next == new Vector3(-2165, -1009, 51), $"Glass Shatter first shard {first.Origin} → {next}.");
                Check(first.Shards[0].Spin == new BattleRotationWords(-196, 135, -244), "Glass Shatter spin.");
            }
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryGlassBurstDraw burst:
                        shards += burst.Shards.Length;
                        break;
                    case Ff7BattlePrimaryGlassFlashDraw flash:
                        Check(flash.Frame is >= 4 and <= 7, "Glass Shatter flash frame.");
                        flashes++;
                        break;
                    case Ff7BattlePrimaryGlassFanDraw fan:
                        fans += fan.Rim.Length;
                        break;
                }
            }
        }
        Check(shards == 13800 && flashes == 244 && fans == 192 && random.Capture().CrtSeed == 0x39AF7764, $"Glass Shatter stream {shards}/{flashes}/{fans} {random.Capture().CrtSeed:X}.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(path))
        {
            int muzzleCount = 0;
            NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(path), 0x7D, null, -1, Age, [(460, 0x194), (462, 0x194)], checkResult: battle => battle.Actors[0].Actor.HitPoints == 9999, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 30, observe: battle => muzzleCount += battle.SecondaryEffects?.Muzzles.Count ?? 0);
            Check(muzzleCount >= 180, $"Glass Shatter lost its two gun emitters, saw {muzzleCount} muzzle frames.");
        }
    }

    private static void CheckExhaustedTail()
    {
        Ff7BattleSecondaryCallback?[] slots = new Ff7BattleSecondaryCallback?[Ff7BattleSecondaryEffects.Capacity];
        slots[0] = new Ff7BattleGunDustCallback(new(10, -20, 0), 1024, 2048);
        slots[^1] = new Ff7BattleGunEmitter(4, 19, 1500, 0, 1);
        int samples = 0;
        Ff7BattleSecondaryState state = Ff7BattleSecondaryEffects.Advance(new() { Slots = slots }, (_, _, point) => point, _ => default, () => ++samples);
        Check(samples == 3 && state.Muzzles.Count == 0 && state.Dust.Count == 1, "A full gun tail must consume the casing samples without wrapping.");
        Check(state.Slots[0] is Ff7BattleGunDustCallback { Age: 1 } && state.Slots[^1] is Ff7BattleGunEmitter { Age: 1 }, "A saturated gun emitter overwrote a live callback.");
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryGlassController>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
