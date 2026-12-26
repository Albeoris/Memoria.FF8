using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunKnightsStage()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt, JointPoint: (slot, _) => new(0, -slot * 100, 800), ActorModel: slot => new() { ShadowSuppressed = slot == 5 })
        {
            ModelMask = 0x70,
            ActorRoot = slot => slot == 6 ? new(1000, 0, -200) : new(0, -20, 800)
        };
        var state = Ff7BattlePrimaryEffects.ScheduleKnights(new(), targetZ: 800, targets: 0x10);
        int pieces = 0;
        int gate = 0;
        Ff7BattlePrimaryKnightsLift? lift = null;
        for (int age = 0; age <= 100; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            if (age is 22 or 55 or 86)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (state.Draws.OfType<Ff7BattlePrimaryKnightsFloorDraw>().SingleOrDefault() is { } ground)
            {
                Check(ground.Age == age - 15 && ground.Dust.Length <= 70, $"Knights tunnel grid changed at {age}.");
                pieces += ground.Dust.Length;
            }
            gate += state.Draws.OfType<Ff7BattlePrimaryKnightsGateDraw>().Count();
            if (age == 15)
            {
                lift = state.Slots.OfType<Ff7BattlePrimaryKnightsLift>().Single();
                Check(lift.Actors.Length == 2 && lift.Actors[0].Height == 380 && lift.Actors[1].Height == 380 && lift.Actors[0].Angle == lift.Actors[1].Angle, "Knights lost co-located actor binding.");
            }
            if (age == 24)
            {
                Check(state.ActorWrites.Count == 2 && state.ActorWrites.All(write => write.WorldY == 979), "Knights targets did not follow the collapsing floor.");
            }
            if (age == 54)
            {
                Check(state.ActorWrites.All(write => write.Modifiers?.ShadowSuppressed == true && write.WorldY == 1446), "Knights retained shadows after the drop.");
            }
            if (age >= 84)
            {
                Check(state.HideScene && state.SceneActorMask == 0x30 && state.ActorWrites.Count == 2 && state.ActorWrites[0].WorldY == state.ActorWrites[1].WorldY, "Knights hid an active target or separated a multi-part enemy.");
                Check(state.Draws.OfType<Ff7BattlePrimaryKnightsSkyDraw>().Any() == (age >= 85), "Knights sky started on the wrong pass.");
            }
        }
        Check(pieces == 1640 && gate == 58, $"Knights submitted {pieces} pieces and {gate} gate passes.");
        Check(Ff7BattlePrimaryEffects.KnightsFloorRing(1, 0) == (241, 120) && Ff7BattlePrimaryEffects.KnightsFloorRing(39, 0) == (1483, 3), "Knights floor profile changed.");
        CheckStars(306, 438, 0, 357);
        CheckStars(661, 874, 0, 503);
        CheckStars(306, 438, 3, 358);
        CheckStars(661, 874, 3, 504);
        Ff7BattleRng burst = new(new byte[3988], new(new byte[8]));
        context = context with { NextCrt = burst.NextCrt };
        var slots = new Ff7BattlePrimaryCallback?[state.Slots.Count];
        slots[0] = lift! with { Age = 1024 };
        state = new() { Slots = slots };
        var face = new Ff7BattleKnightsFace(default, default, default, new(82, -3783, -78), new(-543, -4056, -154));
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var faces = Ff7PcExecutableData.LoadKnightsShatter(Ff7Installation.Discover(directory));
            Check(faces.Length == 244 && faces[0].Center == face.Center && faces[0].Normal == face.Normal, $"Knights shatter face changed to {faces[0]}.");
        }
        int flashes = 0;
        for (int age = 1039; age <= 1114; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            if (age == 1039)
            {
                Check(state.ActorWrites.Count == 2 && state.ActorWrites.All(w => w.Modifiers?.Visible == false && w.WorldY == 380), "Knights did not hide the targets before the return.");
                continue;
            }
            if (age is 1055 or 1080)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            var shatter = state.Draws.OfType<Ff7BattlePrimaryKnightsShatterDraw>().Single();
            Check(shatter.Age == age - 1040 && shatter.Impulses.Length == 244, "Knights shatter was interrupted.");
            flashes++;
            var shard = shatter.Pose(0, face);
            if (age == 1055)
            {
                Check(shard.Rotation == new BattleRotationWords(-15, 18, -12) && shard.Scale == 4057 && burst.Capture().CrtSeed == 0xE32F6ED5, $"Knights first fracture changed to {shard}.");
            }
            if (age == 1085)
            {
                Check(shard.Position == new Ff7BattleParticlePoint(-736, -9978, -317) && shard.Rotation == new BattleRotationWords(-872, -838, 722) && shard.Scale == 4031, $"Knights first flying shard changed to {shard}.");
            }
            if (age == 1114)
            {
                Check(shard.Position == new Ff7BattleParticlePoint(-2082, -22289, -843) && shatter.Flash == 2, "Knights final shard or flash changed.");
            }
        }
        Check(flashes == 75 && !state.HasCallbacks && burst.Capture().CrtSeed == 0x7CB00A0E, "Knights final callback or CRT tail changed.");
        Check(state.ActorWrites.Count == 2 && state.ActorWrites.All(w => w.WorldY == -20 && w.Modifiers?.Visible == true && w.Modifiers.ShadowSuppressed == (w.Target == 5)), "Knights did not restore the original model and shadow flags.");

        void CheckStars(int start, int end, int cast, int expected)
        {
            var skySlots = new Ff7BattlePrimaryCallback?[state.Slots.Count];
            skySlots[0] = new Ff7BattlePrimaryKnightsController { Age = start, Targets = 16 };
            Ff7BattlePrimaryState sky = new() { Slots = skySlots, KnightsStagesCompleted = cast };
            var skyContext = context with { KnightPose = (_, _) => null };
            int total = 0;
            for (int age = start; age <= end; age++)
            {
                sky = Ff7BattlePrimaryEffects.Advance(sky, skyContext);
                if (age == end - 14)
                {
                    sky = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(sky))!;
                }
                var draw = sky.Draws.OfType<Ff7BattlePrimaryKnightsSkyDraw>().Single();
                Check(draw.Stars.All(p => p.Age < 10) && (age != end || draw.Stars.Length == 0), $"Knights held a star beyond the emitter tail at {age}.");
                total += draw.Stars.Length;
            }
            Check(total == expected * 10, $"Knights submitted {total} star samples from tick {start} on cast {cast}.");
        }
    }
}
