using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunBahamut()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt)
        {
            SummonRoot = () => new(0, -18000, -8000)
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBahamut(new(), -8000, 0);
        int[] counts = new int[28];
        int rays = 0;
        for (int tick = 0; tick <= 365; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasOwner(0) == (tick < 360) && state.HideScene == (tick is >= 9 and < 155), $"Bahamut stage changed at {tick}.");
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                switch (draw)
                {
                    case Ff7BattlePrimaryBahamutModelDraw model:
                        counts[model.Resource]++;
                        if (tick is 85 or 86 && model.Resource == 4)
                        {
                            Check(model.Position == new Ff7BattleParticlePoint(0, -16000, -8000) && model.Fade == (tick == 85 ? 256 : 74), $"Bahamut second wind changed at {tick}.");
                        }
                        if (tick == 315 && model.Resource == 9)
                        {
                            Check(model.Position == new Ff7BattleParticlePoint(221, -2130, 626) && model.Scale == 298 && model.Rotation == new BattleRotationWords(3262, 2917, 3111), $"Bahamut first explosion changed. {model}");
                        }
                        break;
                    case Ff7BattlePrimaryBahamutSpriteDraw sprite:
                        counts[sprite.Resource]++;
                        break;
                    case Ff7BattlePrimaryBahamutRaysDraw streaks:
                        rays += streaks.Rays.Length;
                        break;
                }
            }
            if (tick is 32 or 269 or 323)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(counts[..10] is [0, 656, 290, 55, 55, 35, 35, 35, 60, 125] && counts[10..26].All(value => value == 30) && counts[26..] is [75, 48] && rays == 1200, $"Bahamut emitted {string.Join(',', counts)} and {rays} rays.");
        Check(random.Capture().CrtSeed == 0xF443500F && !state.HasCallbacks && state.StageTransparency == 0, "Bahamut retained a layer or shifted the random stream.");
        int last = -1;
        bool installed = CheckSummonLayers(0x3F, battle =>
        {
            if (battle.PrimaryEffects is { } primary && primary.Slots.OfType<Ff7BattlePrimaryBahamutController>().FirstOrDefault() is { } controller)
            {
                int frame = controller.Age - 1;
                if (frame == last)
                {
                    return;
                }
                Check(frame == last + 1 && battle.Action?.Summon?.Age == frame + 16, $"Bahamut lost synchronization at {frame}.");
                if (frame is >= 85 and < 140)
                {
                    Check(primary.Draws.OfType<Ff7BattlePrimaryBahamutModelDraw>().Any(draw => draw.Resource == 3), "Bahamut lost the wind at the installed model.");
                }
                last = frame;
            }
        });
        if (installed)
        {
            Check(last == 359, $"Bahamut stopped early on frame {last}.");
        }
    }
}
