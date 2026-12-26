using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeDragonDiveTests
{
    public static void Run()
    {
        CheckSequence();
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed FFVII Dragon Dive. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using (LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path))
        {
            var model = Ff7BattleEffectModel.Read(magic, "ff7/data/battle/limit3/d_dive/", "explo_1.rsd", vertexScale: 400);
            var vertices = Ff7PcExecutableData.LoadBattleDragonDiveAnimation(installation, model.Mesh);
            Check(vertices.Indices.Length == 243 && vertices.Positions[0] == new Vector3(0, -1669, -1278) && vertices.Positions[122] == new Vector3(0, -8663, -2361), "Dragon Dive changed its source animation.");
        }
        int lastTick = -1;
        int contacts = 0;
        int models = 0;
        int sparks = 0;
        int placements = 0;
        InstalledBattleCatalogTests.CheckLimit(0xA0, battle =>
        {
            if (battle.PrimaryEffects is not { } primary || primary.Tick == lastTick)
            {
                return;
            }
            lastTick = primary.Tick;
            models += primary.Draws.OfType<Ff7BattlePrimaryDragonDiveModelDraw>().Count();
            sparks += primary.Draws.OfType<Ff7BattlePrimaryDragonDiveSparkDraw>().Count();
            if (primary.Slots.OfType<Ff7BattlePrimaryDragonDiveController>().SingleOrDefault() is { } controller && primary.TargetReactions.Count > 0)
            {
                Check(primary.TargetReactions is [{ } cue] && cue.Row == contacts && controller.Rows[contacts] == cue.Target && controller.Age == 81 + contacts * 28, "Dragon Dive did not dispatch the selected indexed hit.");
                contacts++;
            }
            if (primary.ActorWrites.SingleOrDefault(write => write.WorldYaw.HasValue) is { } point)
            {
                var placement = battle.VisualPlacement(point.Target);
                Check(placement.Position == new Vector3(point.WorldX!.Value, point.WorldY!.Value, point.WorldZ!.Value) && placement.Yaw == point.WorldYaw, "Dragon Dive lost the actor's current position or facing.");
                placements++;
            }
        });
        Check(contacts == 6 && placements == 169 && models == 90 && sparks == 480, $"Dragon Dive did not complete through the installed animation. Contacts {contacts}, placements {placements}, models {models}, sparks {sparks}.");
    }

    private static void CheckSequence()
    {
        JsonElement oldWrite = JsonSerializer.SerializeToElement(new Ff7BattleActorModelWrite(0, YawDelta: 12));
        Check(!oldWrite.TryGetProperty(nameof(Ff7BattleActorModelWrite.WorldYaw), out _) && oldWrite.Deserialize<Ff7BattleActorModelWrite>() is { WorldYaw: null, YawDelta: 12 }, "The optional world facing changed existing actor writes.");
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, 512, 0), _ => 510, random.NextCrt) { ActorRoot = slot => slot == 0 ? default : new(500, 0, 7400) };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleDragonDive(new(), 0, [4, 4, 4, 4, 4, 4], context);
        int draws = 0;
        for (int tick = 0; tick <= 241; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            draws += state.Draws.Count;
            Check(state.HasCallbacks == (tick < 241), "Dragon Dive changed its last spark.");
            if (tick is >= 70 and <= 237)
            {
                Check(state.ActorWrites is [{ WorldX: 236, WorldY: 0, WorldZ: 3398, WorldYaw: 2091 }], "Dragon Dive changed its radial offset.");
            }
            if (tick == 80)
            {
                Check(state.Hitmarks is [{ Target: 4, Style: 35, Scale: 4096 }] && state.PositionedSounds is [{ Sound: 346, Actor: 0 }], "Dragon Dive changed its first contact.");
            }
            if (tick == 85)
            {
                Check(state.Draws is [Ff7BattlePrimaryDragonDiveModelDraw { Phase: 0, Width: 2000, Height: 2000 }, Ff7BattlePrimaryGeyserFlashDraw { Red: 0, Blue: 0 }, Ff7BattlePrimaryDragonDiveSparkDraw { Position: { X: 594, Y: -467, Z: 8896 } }], "Dragon Dive changed its first burst.");
            }
            if (tick == 113)
            {
                Check(state.Draws[0] is Ff7BattlePrimaryDragonDiveModelDraw { Phase: 5 }, "Dragon Dive discarded the previous burst's end pose.");
            }
            if (tick == 239)
            {
                Check(state.ActorWrites is [{ WorldX: 0, WorldY: 0, WorldZ: 0, WorldYaw: 512 }] && state.SoundReleases is [{ Sound: 48, QueueBank: 15 }, { Sound: 346, QueueBank: 15 }, { Sound: 250, QueueBank: 15 }], "Dragon Dive did not return Cid and release the sound bank.");
                Check(state.Draws[0] is Ff7BattlePrimaryDragonDiveModelDraw { Phase: 5, Width: 400, Height: 4800 } && state.Draws[1] is Ff7BattlePrimaryGeyserFlashDraw { Red: 0, Blue: 24 }, "Dragon Dive changed the closing burst.");
            }
        }
        Check(state.Draws is [Ff7BattlePrimaryDragonDiveSparkDraw { Position: { X: 1998, Y: -3312, Z: 7452 }, Frame: 7 }] && draws == 660 && random.Capture().CrtSeed == 0xC0807F19, "Dragon Dive changed the final particle or CRT sequence.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
