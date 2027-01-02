using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativeDynamiteTests
{
    public static void Run()
    {
        CheckSequence();
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")))
        {
            Console.WriteLine("SKIP installed FFVII Dynamite. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        int lastTick = -1;
        int contacts = 0;
        int fragments = 0;
        int fuses = 0;
        InstalledBattleCatalogTests.CheckLimit(0x9F, battle =>
        {
            if (battle.PrimaryEffects is not { } primary || primary.Tick == lastTick)
            {
                return;
            }
            lastTick = primary.Tick;
            if (primary.ImpactTargets > 0)
            {
                Check(primary.Slots.OfType<Ff7BattlePrimaryDynamiteController>().Single().Age == 111, "Dynamite lost the impact delay after restoration.");
                contacts++;
            }
            fragments += primary.Draws.OfType<Ff7BattlePrimaryDynamiteFragmentDraw>().Count();
            fuses += primary.Draws.OfType<Ff7BattlePrimaryDynamiteFuseDraw>().Count();
        });
        Check(contacts == 1 && fragments == 600 && fuses == 48, $"Dynamite did not finish through the installed animation. Contacts {contacts}, fragments {fragments}, fuses {fuses}.");
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => new(0, 512, 0), _ => 510, random.NextCrt, JointPoint: (_, _) => new(-500, -200, 6200)) { JointRotation = (_, _) => default };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleDynamite(new(), 0, 0x10, new(500, -100, 7400));
        for (int tick = 0; tick < 120; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 119) && state.ImpactTargets == (tick == 110 ? 16 : 0), "Dynamite changed its callback or impact duration.");
            int sound = tick switch { 42 => 278, 90 => 250, _ => -1 };
            Check(sound == -1 ? state.PositionedSounds.Count == 0 : state.PositionedSounds is [{ } cue] && cue.Sound == sound, "Dynamite changed the fuse or blast sound.");
            var model = state.Draws.OfType<Ff7BattlePrimaryDynamiteModelDraw>().SingleOrDefault();
            Check(model?.Resource == (tick < 17 ? null : tick < 90 ? 0 : 1), "Dynamite changed its mesh timing.");
            var fuse = state.Draws.OfType<Ff7BattlePrimaryDynamiteFuseDraw>().SingleOrDefault();
            Check((fuse?.Points.Length ?? 0) == (tick >= 42 && tick < 90 ? 20 : 0), "Dynamite lost the burning fuse.");
            switch (tick)
            {
                case 17:
                    Check(model!.Position == new Ff7BattleBraverPoint(-507, -250, 6165) && model.Basis.Right == new Ff7BattleBraverPoint(2769, -1071, -780), $"Dynamite changed its local hand orientation. {model}");
                    break;
                case 42:
                    Check(fuse!.Origin == new Ff7BattleBraverPoint(-498, -339, 6321) && fuse.Points[0] == new Ff7BattleParticlePoint(-505, -347, 6188) && fuse.Points[1] == new Ff7BattleParticlePoint(-388, -362, 6372), $"Dynamite changed its first sparks. {fuse.Origin} {fuse.Points[0]} {fuse.Points[1]}");
                    break;
                case 70:
                    Check(fuse!.Origin == new Ff7BattleBraverPoint(-500, -380, 6200) && fuse.Points[0] == new Ff7BattleParticlePoint(-438, -478, 6311), "Dynamite lost the transfer to its flight joint.");
                    break;
                case 90:
                    Check(model!.Position == new Ff7BattleBraverPoint(500, 0, 7400), "Dynamite missed the ground.");
                    break;
                case 102:
                    state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
                    Check(state.Slots.OfType<Ff7BattlePrimaryDynamiteFragment>().Count(fragment => fragment.Roll == 13 * 512) == 20, "Dynamite lost the debris spin during restoration.");
                    break;
            }
        }
        Check(state.SoundReleases.Count == 2 && random.Capture().CrtSeed == 0x91895751, $"Dynamite changed its final random stream. {random.Capture().CrtSeed:X8}");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
