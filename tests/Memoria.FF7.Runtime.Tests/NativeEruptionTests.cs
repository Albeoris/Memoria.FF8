using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeEruptionTests
{
    public static void Run()
    {
        VerifyTimeline();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x76, 357, 60, Age, [(720, 0x2BB)], sourcePan: true);
            NativeSceneEffectTests.CheckInstalled(installation, 0x76, 357, 60, Age, [(888, 0x336)], sourcePan: true, prepare: initial => initial.Actors[0] = initial.Actors[0] with { Actor = initial.Actors[0].Actor with { Level = 9 } });
            NativeSceneEffectTests.CheckInstalled(installation, 0x76, 357, 60, Age, [(888, 0x336)], sourcePan: true, checkResult: battle => battle.LastHit is { AttackId: 0x336, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999, prepare: initial => initial.Actors[0] = initial.Actors[0] with { Actor = initial.Actors[0].Actor with { Level = 8 } });
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryEruptionController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline()
    {
        int random = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleEruption(new(), 3, new(-1100, -680, 1100), owner: 7);
        int draws = 0;
        for (int tick = 0; tick <= 87; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 87), $"Eruption changed its owner lifetime on pass {tick}.");
            Check(state.ImpactTargets == (tick == 60 ? 3 : 0), $"Eruption changed its contact mask on pass {tick}.");
            int shake = tick < 80 ? (tick & 1) == 0 ? 64 : -64 : 0;
            Check(state.CameraFocusYDelta == shake, $"Eruption changed its camera shake on pass {tick}.");
            Ff7BattlePrimaryGrandSparkFlashDraw? tint = state.Draws.OfType<Ff7BattlePrimaryGrandSparkFlashDraw>().SingleOrDefault();
            int? red = tick < 80 ? Math.Min(16, Math.Min(tick, 81 - tick)) * 8 : null;
            Check(tint?.Red == red, $"Eruption changed its screen pulse on pass {tick}.");
            Ff7BattlePrimaryEruptionDraw? field = state.Draws.OfType<Ff7BattlePrimaryEruptionDraw>().SingleOrDefault();
            if (field is not null)
            {
                Check(field.Selector == 0x76, "Eruption used a different magma bank.");
                draws += field.Particles.Count(particle => particle.Scale > 0);
            }
            if (tick == 1)
            {
                Check(field!.Particles.Length == 13 && field.Particles[0] is { Scale: 7680, Position: { X: -912, Y: -1030, Z: 1129 } } && field.Particles[1] is { Scale: 7168, Position: { X: -839, Y: -1030, Z: 1175 } }, "Eruption changed its initial velocity and launch displacement.");
            }
            if (tick == 31)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == 32)
            {
                Check(field!.Particles.Length == 300 && field.Particles.All(particle => particle.Scale > 0) && random == 900, "Eruption consumed CRT samples after its pool filled.");
            }
            if (tick == 45)
            {
                Check(field!.Particles[0] is { Scale: 6690, Position: { X: -2099, Y: -2528, Z: 2709 } }, "Eruption changed its first free slot after the apex.");
            }
            if (tick == 86)
            {
                Check(field!.Particles.Single(particle => particle.Scale > 0) is { Scale: 4374, Fade: 15, Position: { X: -509, Y: -464, Z: -735 } }, "Eruption changed its final ember.");
            }
        }
        Check(random == 1176 && draws == 11723 && !state.HasCallbacks, $"Eruption consumed {random} draws and submitted {draws} sprites.");
        state = Ff7BattlePrimaryEffects.ScheduleEruption(state, 1, new(-1100, -680, 1100));
        state = Ff7BattlePrimaryEffects.Advance(state, context);
        Check(state.Draws is [Ff7BattlePrimaryGrandSparkFlashDraw { Red: 8 }], "Eruption lost the retained tint on its next cast.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
