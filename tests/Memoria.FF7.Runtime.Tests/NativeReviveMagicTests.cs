using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeReviveMagicTests
{
    public static void Run()
    {
        CheckCallbacks(false);
        CheckCallbacks(true);
        CheckLife2Callbacks(0x10, false);
        CheckLife2Callbacks(0x10, true);
        CheckLife2Callbacks(0x70, false);
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII revival magic because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using (LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path))
        {
            Ff7BattleSummonModel model = Ff7BattleSummonModel.Load(archive, "angeldat");
            Check(model.Sequence is { HiddenFrames: 1, FadeIn: true, LoopFrom: 0 } && model.Sequence.Clips.SequenceEqual([0]), "The angel must wait while hidden and loop its first clip.");
            Check(model.Model.BodyClips[0].FrameCount == 15 && model.Parts.Count(part => part is not null) == 4 && model.Frame(0, 15) == model.Frame(0, 0), "The angel must loop its original skeletal animation.");
        }
        NativeSharedEffectTests.CheckMagic(7, (ushort?)null, 382, 40, Age, CheckLifeParticle, finish: CheckRevival, prepare: KnockOutAlly);
        NativeSharedEffectTests.CheckMagic(8, (ushort?)null, 423, 60, Life2Age, CheckLife2Frame, finish: CheckFullRevival, prepare: KnockOutAlly);
        NativeSharedEffectTests.CheckInstalled(5, null, 423, 60, Life2Age, CheckLife2Frame, finish: CheckFullRevival, prepare: KnockOutAlly, preferredTargets: 2);
        NativeSharedEffectTests.CheckInstalled(5, null, 423, 60, Life2Age, CheckLife2Frame, finish: CheckWhisperHealing, prepare: WoundAlly, preferredTargets: 2);
        NativeSceneEffectTests.CheckInstalled(installation, 0x90, 382, 40, Age, [(912, 0x3AE), (924, 0x3AE)], checkResult: battle => battle.Actors[0].Actor.HitPoints == 1, maxTicks: 2400);
    }

    private static void KnockOutAlly(Ff7BattleSnapshot snapshot)
    {
        Ff7BattleActorState ally = snapshot.Actors[1];
        snapshot.Actors[1] = ally with { Actor = ally.Actor with { HitPoints = 0, Statuses = Ff7NativeBattleActionResolver.Death } };
    }

    private static int? Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryReviveController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckLifeParticle(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 18)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryReviveParticleDraw>().Count(draw => draw.Clut == 0x78C7) == 2, "Life must draw two recovery particles at emission.");
        }
    }

    private static void CheckRevival(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleAiActor ally = battle.Actors[1].Actor;
        Check(targets == 2 && initial.Actors[1].Actor.HitPoints == 0 && ally.HitPoints > 0 && (ally.Statuses & Ff7NativeBattleActionResolver.Death) == 0, "Life did not revive the selected fallen ally.");
    }

    private static void CheckFullRevival(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        CheckRevival(battle, initial, targets);
        Ff7BattleAiActor ally = battle.Actors[1].Actor;
        Check(ally.HitPoints == ally.MaxHitPoints, "Full revival did not restore maximum HP.");
    }

    private static void WoundAlly(Ff7BattleSnapshot snapshot)
    {
        Ff7BattleActorState ally = snapshot.Actors[1];
        snapshot.Actors[1] = ally with { Actor = ally.Actor with { HitPoints = 20, Statuses = Ff7NativeBattleActionResolver.Poison } };
    }

    private static void CheckWhisperHealing(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        Ff7BattleAiActor ally = battle.Actors[1].Actor;
        Check(targets == 2 && initial.Actors[1].Actor.HitPoints == 20 && ally.HitPoints == ally.MaxHitPoints && (ally.Statuses & Ff7NativeBattleActionResolver.Poison) == 0, "Angel Whisper did not heal and cleanse the selected living ally.");
    }

    private static int? Life2Age(Ff7BattlePrimaryState state)
    {
        return state.Slots.OfType<Ff7BattlePrimaryLife2Controller>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckLife2Frame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        if (age == 35)
        {
            Check(state.StageTransparency == 4096 && state.Draws.OfType<Ff7BattlePrimaryLife2SparkDraw>().Count() == 48, "Full revival lost the background fade or spark layers.");
            Check(state.Draws.OfType<Ff7BattlePrimaryLife2MeshDraw>().Count() == 2 && state.Draws.OfType<Ff7BattlePrimaryReviveModelDraw>().Single().ScriptAge == 5, "Full revival lost the angel or light meshes.");
        }
    }

    private static void CheckLife2Callbacks(ushort mask, bool descending)
    {
        bool group = mask == 0x70;
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattleActorModelModifiers original = new(Red: 22, Green: 33, Blue: 44, Transparency: 812);
        Ff7BattleActorModelModifiers[] actors = Enumerable.Repeat(original, 10).ToArray();
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), slot => slot == (group ? 0 : 4) ? new(0, 512, 0) : throw new InvalidOperationException(), _ => 490, random.NextCrt,
            JointPoint: (slot, selector) => !group && slot == 4 && selector == 0 ? new(500, -300, 7400) : throw new InvalidOperationException(),
            ActorModel: slot => actors[slot])
        {
            ModelMask = (ushort)(mask | 1),
            ActorRoot = slot => slot == (group ? 0 : 4) ? new(0, 0, 0) : throw new InvalidOperationException(),
            TargetMaskCenter = targets => group && targets == mask ? new(500, 0, 7400) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleLife2(new(), 0, mask, descending, 5);
        Ff7BattleSecondaryState secondary = new();
        int meshes = 0;
        int sparks = 0;
        for (int tick = 0; tick <= 76; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            foreach (Ff7BattleSecondaryCallback callback in state.SecondaryCallbacks)
            {
                secondary = Ff7BattleSecondaryEffects.ScheduleCallback(secondary, callback);
            }
            foreach (Ff7BattleActorModelWrite write in state.ActorWrites)
            {
                actors[write.Target] = write.Modifiers!;
            }
            Check(state.ImpactTargets == (tick == 60 ? mask : 0) && state.HasCallbacks == (tick < 76), "Full revival changed impact or release timing.");
            Check(state.Draws.All(draw => draw.Owner == 5), "Full revival lost a child owner.");
            Ff7BattlePrimaryReviveModelDraw? model = state.Draws.OfType<Ff7BattlePrimaryReviveModelDraw>().SingleOrDefault();
            Ff7BattlePrimaryReviveModelDraw? fade = secondary.ReviveModels.SingleOrDefault();
            Check((model is not null) == (tick is >= 30 and <= 54) && (fade is not null) == (tick is >= 56 and <= 70), "Full revival changed the primary to secondary model transition.");
            meshes += state.Draws.OfType<Ff7BattlePrimaryLife2MeshDraw>().Count();
            sparks += state.Draws.OfType<Ff7BattlePrimaryLife2SparkDraw>().Count();
            switch (tick)
            {
                case 10:
                    Check(state.StageTransparency == 4096 && actors[0].Transparency == 3681 && actors[4].Red == 0, "Full revival changed the stage and actor fade ramps.");
                    break;
                case 12:
                    Ff7BattlePrimaryLife2MeshDraw mesh = state.Draws.OfType<Ff7BattlePrimaryLife2MeshDraw>().Single();
                    Check(mesh.Basis.Right.X == (group ? 4096 : 2048) && mesh.Basis.Up.Y == (descending ? 2730 : group ? -5460 : -2730), "The light mesh changed scale or orientation.");
                    break;
                case 24:
                    Ff7BattlePrimaryLife2SparkDraw spark = state.Draws.OfType<Ff7BattlePrimaryLife2SparkDraw>().First();
                    Check(spark.Position == new Ff7BattleBraverPoint(group ? (short)-859 : (short)-159, descending ? (short)-2400 : (short)-60, group ? (short)6734 : (short)7434) && spark.Scale == 1323 && spark.Brightness == 255, "Full revival changed its launch volume or random sequence.");
                    break;
                case 38:
                    Check(actors[4].Transparency == 4096 && actors[0].Transparency == 3681, "The target must begin its own fade before the other actors.");
                    state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                    break;
                case 40:
                    Check(state.Draws.OfType<Ff7BattlePrimaryLife2MeshDraw>().Single() is { Weight: 0 } last && last.Basis.Up.Y == (descending ? 117 : group ? -258 : -117), "The light mesh changed its final contraction.");
                    break;
                case 45:
                    Check(model is { Yaw: 512, ScriptAge: 15 } && model.Position.Y == (descending ? -1568 : -640), "The angel changed its transition to full speed.");
                    break;
                case 54:
                    Ff7BattlePrimaryLife2SparkDraw final = state.Draws.OfType<Ff7BattlePrimaryLife2SparkDraw>().Last();
                    Check(final.Position.Y == (descending ? -362 : group ? -2232 : -1495) && final.Brightness == 64, "Full revival changed spark deceleration.");
                    break;
                case 60:
                    Check(actors[4].Transparency == 10 && actors[0].Transparency == 3681 && fade is { ScriptAge: 30, FadeOut: 4 }, "The revival contact lost its actor blend or model.");
                    secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
                    break;
                case 68:
                    Check(fade is { Transparency: 4388 } && actors[0].Transparency == 3584, "The stage must update the angel slot during its exit.");
                    break;
                case 70:
                    Check(fade is { Transparency: 3364, FadeOut: 14 } && fade.Position.Y == (descending ? -68 : -2640), "The final angel draw changed height or transparency.");
                    break;
            }
        }
        Check(actors.All(actor => actor == original) && state.StageTransparency == 0 && !secondary.HasCallbacks, "Full revival failed to restore actor and stage colors.");
        Check(meshes == 77 && sparks == (group ? 1275 : 1020) && random.Capture().CrtSeed == (group ? 0x3382D38E : 0x4325149D), "Full revival changed its draw counts or random stream.");
    }

    private static void CheckCallbacks(bool group)
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        ushort targets = group ? (ushort)0x70 : (ushort)0x10;
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), slot => slot == 0 ? new(0, 512, 0) : throw new InvalidOperationException(), _ => 490, random.NextCrt, JointPoint: Joint)
        {
            BaseCollisionRadius = _ => 510,
            TargetMaskCenter = mask => mask == targets && group ? new(500, 0, 7400) : throw new InvalidOperationException()
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleReviveMagic(new(), 0, targets, group, 5);
        Ff7BattleSecondaryState secondary = new();
        int particles = 0;
        for (int tick = 0; tick <= 49; tick++)
        {
            secondary = Ff7BattleSecondaryEffects.Advance(secondary, context.ActorPoint, context.ActorRotation, random.NextCrt);
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            foreach (Ff7BattleSecondaryCallback callback in state.SecondaryCallbacks)
            {
                secondary = Ff7BattleSecondaryEffects.ScheduleCallback(secondary, callback);
            }
            Check(state.ImpactTargets == (tick == 40 ? targets : 0), "Revival must contact every selected target at age 40.");
            Check(state.HasCallbacks == (tick < 46), "The resource release must retire on pass 46.");
            Check(state.Draws.All(draw => draw.Owner == 5), "Revival lost a child owner.");
            Ff7BattlePrimaryReviveModelDraw? model = state.Draws.OfType<Ff7BattlePrimaryReviveModelDraw>().SingleOrDefault();
            Check((model is not null) == (tick is >= 2 and <= 32), "Unexpected primary model span.");
            if (tick == 17)
            {
                Check(model is { Yaw: 2560, ScriptAge: 15 } && model.Position.Y == (group ? -1610 : -790), "The model must descend for fifteen passes using the source yaw.");
            }
            Ff7BattlePrimaryReviveParticleDraw[] draws = state.Draws.OfType<Ff7BattlePrimaryReviveParticleDraw>().ToArray();
            particles += draws.Length;
            Check(draws.All(draw => draw.Clut == (group ? 0x7947 : 0x78C7)), "The angel used a different palette.");
            if (tick == 18)
            {
                Check(group
                    ? draws.Length == 16 && draws[0] is { X: 500, Y: -1568, Z: 7400, Scale: 7142 }
                    : draws.Length == 2 && draws[0] is { X: 617, Y: -1014, Z: 6742, Scale: 5635 }, "The first angel particle lost its native scale or position.");
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick == (group ? 35 : 38))
            {
                Check(group
                    ? draws[^1] is { Frame: 7, X: -1152, Y: -365, Z: 9080, Scale: 6068 }
                    : draws[^1] is { Frame: 2, X: 531, Y: 197, Z: 7511, Scale: 7093 }, "The final angel particle changed trajectory or animation frame.");
            }
            Ff7BattlePrimaryReviveModelDraw? fade = secondary.ReviveModels.SingleOrDefault();
            Check((fade is not null) == (tick is >= 34 and <= 48), "The secondary actor fade changed duration.");
            if (tick == 40)
            {
                secondary = JsonSerializer.Deserialize<Ff7BattleSecondaryState>(JsonSerializer.SerializeToUtf8Bytes(secondary))!;
            }
            if (tick == 48)
            {
                Check(fade is { FadeOut: 14, ScriptAge: 46 } && fade.Position.Y == (group ? -2156 : -1336), "The angel must finish fading after the controller retires.");
            }
        }
        Check(!secondary.HasCallbacks && particles == (group ? 960 : 242) && random.Capture().CrtSeed == (group ? 0x30F1BC41 : 0x5772403F), "Revival changed particle count or CRT order.");

        Vector3 Joint(int slot, int selector)
        {
            Check(!group && slot == 4, "Group revival must use the target mask center.");
            return selector switch
            {
                0 => new(500, -123, 7400),
                10 => new(0, -300, 0),
                _ => throw new InvalidOperationException()
            };
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
