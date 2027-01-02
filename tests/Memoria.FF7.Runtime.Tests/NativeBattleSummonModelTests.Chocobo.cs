using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunChocobo()
    {
        foreach (bool fat in new[] { false, true })
        {
            int samples = 0;
            int eyes = 0;
            var random = new Ff7BattleRng(new byte[3988], new(new byte[8]));
            Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 510, () =>
            {
                samples++;
                return random.NextCrt();
            })
            {
                SummonPoint = (joint, local) =>
                {
                    Check(joint == 13 && local.X is -50 or 50 && local.Y == 120 && local.Z == -90, "Choco/Mog lost the native eye sockets.");
                    eyes++;
                    return local;
                }
            };
            var effects = Ff7BattlePrimaryEffects.ScheduleChocobo(new(), 300, 2048, fat);
            int[] counts = new int[19];
            int final = fat ? 91 : 150;
            for (int tick = 0; tick <= final; tick++)
            {
                effects = Ff7BattlePrimaryEffects.Advance(effects, context);
                if (tick is 36 or 49 or 59 or 83 or 93 or 133)
                {
                    effects = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(effects))!;
                }
                Check(effects.HasCallbacks == (tick < final) && effects.ImpactTargets == 0 && effects.PositionedSounds.Count == 0, "Chocobo changed the lifetime or duplicated a contact or sound.");
                int calls = fat ? 60 * Math.Clamp(tick - 45, 0, 6) : 12 * Math.Clamp(tick - 4, 0, 110);
                Check(samples == calls, $"Chocobo changed its random stream on {tick}. Expected {calls}, received {samples}.");
                foreach (var draw in effects.Draws.Cast<Ff7BattlePrimaryChocoboDraw>())
                {
                    counts[draw.Resource]++;
                    Check(draw.Fat == fat, "Chocobo selected the other resource group.");
                    if (!fat && draw.Resource == 0 && tick is 5 or 6 or 7)
                    {
                        Check(draw.Position.Z == (tick == 7 ? 15050 : 15300), "Choco/Mog sampled the updated running pose.");
                    }
                    if (!fat && draw.Resource == 17)
                    {
                        Check(draw.Position is { X: -50 or 50, Y: 120, Z: -90 } && draw.Frame == ((tick - 85) & 7) && draw.Scale == 512, "Choco/Mog changed the joint-bound eye animation.");
                    }
                    if (!fat && draw.Resource == 18 && tick is 65 or 68 or 71)
                    {
                        Check(draw.Scale == (tick == 65 ? 4096 : tick == 68 ? 8192 : 5120), "Choco/Mog lost the collision pulse.");
                    }
                    if (fat && draw.Resource == 17 && tick is 1 or 46 or 90)
                    {
                        Check(draw.Scale == (tick == 1 ? 4096 : 6000) && draw.Weight == (tick == 1 ? 4096 : tick == 46 ? 0 : 3822), "Fat Chocobo lost the shadow ramp.");
                    }
                }
            }
            if (fat)
            {
                Check(counts[0] == 15 && counts.Skip(1).Take(16).All(count => count == 90) && counts[17] == 90 && counts[18] == 12 && eyes == 0 && random.Capture().CrtSeed == 0x8871F849, $"Fat Chocobo changed the landing layers. {string.Join(',', counts)}");
            }
            else
            {
                Check(counts.Take(16).All(count => count == 330) && counts[16] == 140 && counts[17] == 100 && counts[18] == 20 && eyes == 98 && random.Capture().CrtSeed == 0xEDF54509, $"Choco/Mog changed a layer. {string.Join(',', counts)}");
            }
            Check(effects.Draws.Count == 0, "Chocobo retained draw packets.");
        }
    }
}
