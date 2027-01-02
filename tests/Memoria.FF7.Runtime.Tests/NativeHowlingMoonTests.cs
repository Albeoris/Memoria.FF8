using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeHowlingMoonTests
{
    public static void Run()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt, JointPoint: (_, _) => new(100, -800, 300))
        {
            ScriptCamera = () => new(new(1211, -1902, -5231), default),
            ActorRoot = _ => new(100, 0, 300)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleHowlingMoon(new(), 0, 1, 17);
        int[] counts = new int[4];
        for (int tick = 0; tick <= 76; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 76) && state.ImpactTargets == (tick == 65 ? 1 : 0), $"Howling Moon lifetime or contact changed at {tick}.");
            Check(state.StageRed == (tick < 70 ? 64 : 0) && state.StageTransparency == Math.Max(0, Math.Min(8, Math.Min(tick, 70 - tick))) * 256, $"Howling Moon stage tint changed at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 0 ? 2 : tick == 70 ? 1 : 0) && state.SoundReleases.Count == (tick == 70 ? 1 : 0), $"Howling Moon sound timing changed at {tick}.");
            if (tick == 0)
            {
                Check(state.PositionedSounds is [{ Sound: 296, Channel: 1, Routing: Ff7BattleSoundRouting.DirectChannel }, { Sound: 426, Channel: 2, PlayCached: false, Routing: Ff7BattleSoundRouting.PreloadedChannel }], "Howling Moon must play 426 on its own physical channel.");
            }
            if (tick == 59)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryHowlingMoonDraw draw in state.Draws.Cast<Ff7BattlePrimaryHowlingMoonDraw>())
            {
                counts[draw.Resource] += draw.Sprites?.Length ?? 255;
                if (tick == 2)
                {
                    Ff7BattleSearchScopeBasis expected = new(new(3137, 0, 623), new(119, 3139, -596), new(-612, 609, 3078));
                    Check(draw.Center == new Ff7BattleParticlePoint(0, -2400, 800) && draw.Basis == expected, $"Howling Moon changed its anchor or camera basis to {draw.Center} and {draw.Basis}.");
                }
                if (tick == 58 && draw.Resource == 3)
                {
                    Check(draw.Sprites![0] is { Point: { X: 116, Y: 0, Z: 566 }, Scale: 2303 }, $"Howling Moon smoke changed to {draw.Sprites![0]}.");
                }
                if (tick == 58 && draw.Resource == 1)
                {
                    Check(draw is { Frame: 56, Brightness: 96, Ripple: 1299 } && Ff7BattlePrimaryEffects.HowlingMoonRowOffset(draw, 1) == -1298, "Howling Moon changed the first deformed row.");
                }
            }
        }
        Check(counts.SequenceEqual([9180, 7650, 0, 768]) && random.Capture().CrtSeed == 0x3A2D7DC1, "Howling Moon changed the strip count, particles or random stream.");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }
    }

    private static void CheckInstalled()
    {
        int sounds = 0;
        int layers = 0;
        int contacts = 0;
        int previous = -1;
        bool buffed = false;
        InstalledBattleCatalogTests.CheckLimit(0xA4, battle =>
        {
            buffed |= battle.Actors[0].AttackModifier == 60 && (battle.Actors[0].Actor.Statuses & 0x800100) == 0x800100;
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimaryHowlingMoonDraw draw in state.Draws.OfType<Ff7BattlePrimaryHowlingMoonDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (state.Slots.OfType<Ff7BattlePrimaryHowlingMoonController>().FirstOrDefault() is { Age: 1 } controller)
            {
                byte pan = Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, controller.Anchor!.Position);
                var requests = battle.Capture().SoundRequests;
                Check(battle.Action is { Animation: 0x40, Command.TargetMask: 1 } && requests.Any(sound => sound.Sound == 296 && sound.Pan == pan) && requests.Any(sound => sound is { Sound: 426, Channel: 2, PlayCached: false } && sound.Pan == pan), "Howling Moon lost its self-target animation or opening sound pair.");
                sounds++;
            }
            if (state.SoundReleases.Any(release => release.Sound == 426))
            {
                Check(state.PositionedSounds.Single() is { Sound: 0, Channel: 1 } && state.SoundReleases.Single().QueueBank == 15, "Howling Moon lost its closing sound and release.");
                sounds++;
            }
            if (state.ImpactTargets != 0)
            {
                Check(state.ImpactTargets == 1, "Howling Moon affected another actor.");
                contacts++;
            }
        });
        Check(layers == 11 && sounds == 2 && contacts == 1 && buffed, $"Howling Moon ended with layers {layers}, sounds {sounds}, contacts {contacts} and buff {buffed}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
