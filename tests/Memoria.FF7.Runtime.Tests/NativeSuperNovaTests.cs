using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSuperNovaTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, ActorRootZ: slot => (short)(1000 + slot * 100))
        {
            ModelMask = 0x17,
            SuperNovaProjection = () => (new(-68, -2968, -14049), new(0, 0, 25))
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSuperNova(new(), 4, 7);
        int draws = 0;
        int attacks = 0;
        int sounds = 0;
        long total = 0;
        long peak = 0;
        for (int tick = 0; tick <= 1811; tick++)
        {
            int time = tick - 65;
            long before = GC.GetAllocatedBytesForCurrentThread();
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            total += bytes;
            peak = Math.Max(peak, bytes);
            if (tick < 64)
            {
                Check(state.Slots[0] is Ff7BattlePrimarySuperNovaController { Age: 0 }, "Super Nova missed the initial alignment gate.");
            }
            Check(state.HideScene == (time is >= 99 and < 1377), $"Super Nova scene visibility at {time}.");
            Check(state.ImpactTargets == (time == 1677 ? 7 : 0), $"Super Nova contact at {time}.");
            draws += state.Draws.Count;
            sounds += state.PositionedSounds.Count;
            if (time == 20)
            {
                Check(state.PositionedSounds is [{ Sound: 740, Routing: Ff7BattleSoundRouting.Single }, { Sound: 503, Routing: Ff7BattleSoundRouting.DirectChannel }, { Sound: 676, Channel: 2, Routing: Ff7BattleSoundRouting.DirectChannel }], "Super Nova mixed up the stream and both numbered channels.");
            }
            if (time is 510 or 655)
            {
                Check(state.PositionedSounds is [{ Sound: 437, Channel: 1, Routing: Ff7BattleSoundRouting.PreloadedChannel }], "Super Nova must duplicate the loaded buffer without cutting the stream.");
            }
            if (time == 1647)
            {
                Check(state.PositionedSounds is [{ Sound: 0, Channel: 2 }, { Sound: 742, Routing: Ff7BattleSoundRouting.Single }, { Sound: 688, Channel: 2, Routing: Ff7BattleSoundRouting.DirectChannel }], "Super Nova changed its final stop and stream ordering.");
            }
            if (time == 1636)
            {
                Check(state.ActorWrites.Count == 3 && state.ActorWrites[2].WorldZ == 1200, "Super Nova failed to restore party placements.");
            }
            if (time == 1716)
            {
                Check(state.SoundReleases.Select(cue => cue.Sound).SequenceEqual(new ushort[] { 306, 304 }), "Super Nova sound bank cleanup.");
            }
            if (time is 250 or 823 or 1080 or 1540 or 1667)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (state.ImpactTargets != 0)
            {
                attacks++;
            }
        }
        Check(!state.HasCallbacks && state.Draws.Count == 0 && state.FinalStage.Flags == 0 && attacks == 1, "Super Nova did not retire.");
        Check(draws == 32325 && sounds == 30 && random.Capture().CrtSeed == 0x0A0C99F9, $"Super Nova {draws} draws, {sounds} sounds, CRT {random.Capture().CrtSeed:X8}.");
        Console.WriteLine($"Super Nova primary pass {total / 1812} B/tick, largest tick {peak} B.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(path))
        {
            NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(path), 0x8F, null, 1677, Age, [(924, 0x3BE), (926, 0x3BE)], [306, 304], maxTicks: 12000, restoreWhen: battle => battle.PrimaryEffects is { } primary && Age(primary) == 1080, observe: Observe);
        }
    }

    private static void Observe(Ff7BattleSession battle)
    {
        if (battle.PrimaryEffects is not { } primary || Age(primary) is not int time || time is not (100 or 479 or 1377 or 1647))
        {
            return;
        }
        Ff7BattleSuperNovaCamera camera = battle.Capture().Camera!.SuperNovaCamera!;
        Ff7BattleCameraPoint expected = time switch
        {
            100 => new(-66, -1900, 8686),
            479 => new(0, 100, 2500),
            1377 => new(400, 0, 3860),
            _ => new(0, -2500, 25000)
        };
        Check(camera.Track.Position.Point == expected, $"Super Nova camera at {time} was {camera.Track.Position.Point}.");
        if (time == 479)
        {
            Check(camera.Orbit == new Ff7BattleParticlePoint(-68, -2968, -14049), $"Super Nova orbit center {camera.Orbit}.");
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimarySuperNovaController>().SingleOrDefault()?.Age - 2;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
