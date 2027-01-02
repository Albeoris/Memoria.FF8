using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeBigWaveTests
{
    public static void Run()
    {
        VerifyTimeline(1, -1);
        VerifyTimeline(3, 1);
        VerifyTimeline(3, -1, sewer: true);
        VerifyTimeline(3, 1, sewer: true, reverse: true);
        foreach (bool reverse in new[] { false, true })
        {
            Ff7BattlePrimaryState level = Ff7BattlePrimaryEffects.ScheduleBigWave(new(), 1, Vector3.Zero, Vector3.Zero, sewer: true, reverse: reverse);
            Check(level.Slots.OfType<Ff7BattlePrimaryBigWaveController>().Single().Direction == 1, "Sewer Tsunami changed the equal-Z comparison.");
        }
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Ff7Installation installation = Ff7Installation.Discover(root);
            NativeSceneEffectTests.CheckInstalled(installation, 0x1A, 306, 40, Age, [(272, 0x364), (764, 0x2F9)], sourcePan: true);
            NativeSceneEffectTests.CheckInstalled(installation, 0x1A, 306, 40, Age, [(668, 0x293), (804, 0x293)], sourcePan: true, expectedTargets: 0x11);
            NativeSceneEffectTests.CheckInstalled(installation, 0x1A, 306, 40, Age, [(480, 0x1D5)], checkResult: battle => battle.LastHit is { AttackId: 0x1D5, Damage.Missed: true } && battle.Actors[0].Actor.HitPoints == 9999, sourcePan: true);
            NativeSceneEffectTests.CheckInstalled(installation, 0x48, 306, 40, Age, [(386, 0x144)], sourcePan: true, expectedTargets: 0x11);
            NativeSceneEffectTests.CheckInstalled(installation, 0x49, 306, 40, Age, [(387, 0x145)], sourcePan: true, expectedTargets: 0x11);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryBigWaveController>().FirstOrDefault()?.Age - 1;

    private static void VerifyTimeline(ushort targets, int direction, bool sewer = false, bool reverse = false)
    {
        int random = 0;
        int samples = 0;
        Vector3 Joint(int slot, int selector)
        {
            Check(selector == 0 && slot == samples / 2 % BitOperations.PopCount(targets), "Big Wave changed the impact joint order.");
            samples++;
            return new(425, -825, -721);
        }
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), () => ++random * 97 & 32767, JointPoint: Joint);
        Vector3 source = new(-1100, -680, (reverse ? 1100 : -1100) * direction);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBigWave(new(), targets, source, Vector3.Zero, owner: 7, sewer: sewer, reverse: reverse);
        int draws = 0;
        for (int tick = 0; tick < 60; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(7) == (tick < 59) && state.ImpactTargets == (tick == 40 ? targets : 0), $"Big Wave changed its impact or release on pass {tick}.");
            int fade = tick < 4 ? (tick + 1) * 1024 : tick < 20 ? 4096 : Math.Max(0, 27 - tick) * 512;
            Check(state.StageTransparency == fade, $"Big Wave changed its stage fade on pass {tick}.");
            Ff7BattlePrimaryBigWaveDraw[] batch = state.Draws.Cast<Ff7BattlePrimaryBigWaveDraw>().ToArray();
            Check(batch.All(draw => draw.Sewer == sewer), "Big Wave lost its resource directory.");
            draws += batch.Length;
            Ff7BattlePrimaryBigWaveDraw? surface = batch.SingleOrDefault(draw => draw.Resource >= 2);
            Check((surface is not null) == (tick < 50), $"Big Wave changed the surface lifetime on pass {tick}.");
            if (surface is not null)
            {
                Check(surface.Resource == (tick is >= 4 and <= 43 ? 2 : 3) && surface.Direction == direction, "Big Wave changed its texture descriptor or direction.");
                if (tick == 0)
                {
                    Check(surface.SurfacePoint(5, -4) == new Vector3(-3000, -2379, -12000 * direction), "Big Wave changed its initial crest.");
                    Check(surface.SurfaceU(5) == (192, 128) && surface.SurfaceV(-4) == (192, 128), "Big Wave changed its mirrored UV.");
                }
                if (tick == 1)
                {
                    Check(surface.Brightness == 64 && surface.SurfacePoint(5, -4) == new Vector3(-3000, -1167, -12603 * direction) && surface.SurfaceV(-4) == (255, 192), "Big Wave lost its signed negative travel step.");
                }
                if (tick == 16)
                {
                    Check(surface.SurfacePoint(5, 6) == new Vector3(-3000, -1167, -1368 * direction) && surface.SurfacePoint(6, 7) == new Vector3(-2000, -2282, -368 * direction), "Big Wave changed its moving grid.");
                }
                if (tick == 49)
                {
                    Check(surface.Brightness == 64 && surface.SurfacePoint(0, -4) == new Vector3(-8000, -200, -11603 * direction), "Big Wave changed the last surface draw.");
                }
            }
            if (tick == 37)
            {
                Ff7BattlePrimaryBigWaveDraw[] sprites = batch.Where(draw => draw.Resource < 2).ToArray();
                Check(sprites[0].Resource == 1 && sprites[0].Position == new Ff7BattleBraverPoint(222, -931, -730), "Big Wave changed the first hit spark.");
                Check(sprites[1].Resource == 0 && sprites[1].Position == new Ff7BattleBraverPoint(113, -1040, -839), "Big Wave changed the first explosion.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        int count = BitOperations.PopCount(targets);
        Check(random == 42 * count && samples == 14 * count && draws == 50 + 140 * count, $"Big Wave changed its random, joint or sprite count. Observed {random}, {samples}, {draws}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
