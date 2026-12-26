using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativePulseOfLifeTests
{
    public static void Run()
    {
        static Vector3 Joint(int slot, int bone) => slot == 4 ? new(100, -800, 300) : new(1900, -350, -2000);

        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((slot, bone, _) => Joint(slot, bone), _ => default, slot => 126 + slot * 50, random.NextCrt, _ => 14, Joint);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.SchedulePulseOfLife(new(), 0, 48, 17);
        int[] counts = new int[3];
        for (int tick = 0; tick <= 116; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(17) == (tick < 116) && state.ImpactTargets == (tick == 97 ? 48 : 0), $"Pulse of Life changed lifetime or contact at {tick}.");
            Check(state.PositionedSounds.Count == (tick is 5 or 56 ? 1 : 0), "Pulse of Life changed sound timing.");
            if (tick is 64 or 97)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (Ff7BattlePrimaryPulseOfLifeDraw draw in state.Draws)
            {
                counts[draw.Resource] += draw.Copies;
                if (draw.Resource == 1)
                {
                    Check(draw.Frame == (tick - 97) / 2 && draw.Position == JointPoint(draw.Position.X == 100 ? 4 : 5), "Pulse of Life changed the loaded ring branch.");
                }
            }
            if (tick == 56)
            {
                Check(state.Draws.OfType<Ff7BattlePrimaryPulseOfLifeDraw>().Any(draw => draw is { Resource: 2, Position: { X: 67, Y: -2641, Z: 300 }, Roll: 2785, Scale: 1388, Radius: 326 }), "Pulse of Life changed its first descending light.");
            }
        }
        Check(state.StageTransparency == 0 && counts.SequenceEqual([110, 800, 600]) && random.Capture().CrtSeed == 0x30040731, "Pulse of Life changed the final stage, sprite count or random stream.");
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            CheckInstalled();
        }

        static Ff7BattleParticlePoint JointPoint(int slot)
        {
            Vector3 point = Joint(slot, 0);
            return new((short)point.X, (short)point.Y, (short)point.Z);
        }
    }

    private static void CheckInstalled()
    {
        int previous = -1;
        int contacts = 0;
        int sounds = 0;
        int layers = 0;
        bool cured = false;
        InstalledBattleCatalogTests.CheckLimit(0x93, battle =>
        {
            cured |= battle.Actors[0].Actor.HitPoints == 9999 && battle.Actors[1].Actor.HitPoints == battle.Actors[1].Actor.MaxHitPoints && (battle.Actors[1].Actor.Statuses & 1) == 0;
            if (battle.PrimaryEffects is not { } state || state.Tick == previous)
            {
                return;
            }
            previous = state.Tick;
            foreach (Ff7BattlePrimaryPulseOfLifeDraw draw in state.Draws.OfType<Ff7BattlePrimaryPulseOfLifeDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (state.Slots.OfType<Ff7BattlePrimaryPulseOfLifeController>().FirstOrDefault() is { Age: 6 or 57 } controller)
            {
                byte pan = Ff7NativeBattleSound.ProjectPointPan(battle.RenderCameraOutput, controller.SoundPoint!.Position);
                ushort id = (ushort)(controller.Age == 6 ? 21 : 286);
                Check(battle.Action is { Animation: 0x41 } && battle.Capture().SoundRequests.Any(sound => sound.Sound == id && sound.Pan == pan), "Pulse of Life lost its Limit animation or source sound.");
                sounds++;
            }
            if (state.ImpactTargets != 0)
            {
                Check(state.ImpactTargets == 3, "Pulse of Life missed an ally.");
                contacts++;
            }
        }, actors =>
        {
            actors[1] = actors[1] with { Actor = actors[1].Actor with { Statuses = 1, HitPoints = 0 } };
        });
        Check(cured && layers == 7 && contacts == 1 && sounds == 2, $"Pulse of Life ended with recovery {cured}, layers {layers}, contacts {contacts} and sounds {sounds}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
