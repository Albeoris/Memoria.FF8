using System.Numerics;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunLeviathan()
    {
        int calls = 0;
        int Next() => (++calls * 97) & 32767;
        Next();
        Ff7BattlePrimaryContext context = new((_, _, point) => point, _ => new(0, 1024, 0), _ => 313, Next, JointPoint: (_, _) => new(425, -825, -721));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleLeviathan(new(), 4420, 2048, 0x30, 0);
        int splashes = 0;
        for (int time = 0; time <= 243; time++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            var draws = state.Draws.OfType<Ff7BattlePrimaryLeviathanDraw>();
            splashes += draws.Count(draw => draw.Resource == 6);
            Check(calls == 1 + 2 * Math.Clamp(time - 207, 0, 20), $"Leviathan changed the CRT stream at {time}.");
            if (time == 0)
            {
                var drop = draws.First();
                Check(drop.Position == new Ff7BattleBraverPoint(-2880, -2023, 3132) && drop.Scale == 2225 && drop.SecondaryScale == 2232, $"Leviathan first drop has {drop}.");
            }
            if (time is 60 or 61 or 65 or 123 or 129 or 130)
            {
                var burst = draws.Single(draw => draw.Drops.HasValue).Drops!.Value;
                int count = time switch
                {
                    60 => 300,
                    61 => 288,
                    65 => 243,
                    123 => 12,
                    129 => 4,
                    _ => 1
                };
                Check(burst.Length == count, $"Leviathan has {burst.Length} airborne drops at {time}.");
                if (time == 60)
                {
                    Check(burst[0] == new Ff7BattleLeviathanDrop(new(-1589, -1037, 238), new(-278, 204, 42)), $"Leviathan spray began at {burst[0]}.");
                }
            }
            if (time == 160)
            {
                Check(draws.Single(draw => draw.Resource == 1).Position == new Ff7BattleBraverPoint(0, 3166, 8620) && draws.Single(draw => draw.Resource == 2).Position.Y == 3144, "Leviathan crest and foam lost their relative offset.");
            }
            if (time == 208)
            {
                Check(draws.First(draw => draw.Resource == 6).Position == new Ff7BattleBraverPoint(148, -800, -574), "Leviathan must sample the target joint and source yaw for the splash.");
            }
            if (time == 230)
            {
                var wave = draws.Single(draw => draw.Resource == 5);
                Check(wave.Position == new Ff7BattleBraverPoint(0, -200, 1920) && wave.Fade == 546, "Leviathan lost the translucent tail of the wave.");
            }
        }
        Check(!state.HasCallbacks && state.Draws.Count == 0 && splashes == 320, "Leviathan did not retire all splash rows.");

        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII Leviathan because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        var surface = Ff7PcExecutableData.LoadBattleLeviathanSurface(installation);
        Check(surface.Steps.Length == 160 && surface.Steps[0] == new Vector3(63, -8, 494), "Original Leviathan fragment directions changed.");
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7BattleSummonModelResources models = Ff7PcExecutableData.LoadSummonModels(installation);
        Ff7BattleSummonCameraResources cameras = Ff7PcExecutableData.LoadBattleActorModelResources(installation).SummonCameras!;
        int layers = 0;
        int impact = -1;
        RunCast(installation, original, models, cameras, 0x3E, battle =>
        {
            if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryLeviathanController>().FirstOrDefault() is not { } leviathan)
            {
                return;
            }
            foreach (var draw in battle.PrimaryEffects.Draws.OfType<Ff7BattlePrimaryLeviathanDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (impact < 0 && battle.DisplayedHit is { AttackId: 0x3E })
            {
                impact = leviathan.Age - 1;
            }
        });
        Check(layers == 511 && impact == 208, $"Leviathan layer set {layers:X}, contact at {impact}.");
        Console.WriteLine("PASS installed FFVII Leviathan");
    }
}
