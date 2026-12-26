using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunBahamutZero()
    {
        Check(Ff7BattlePrimaryEffects.ZeroBlastHeight(0, 0) == -157 && Ff7BattlePrimaryEffects.ZeroBlastHeight(10, 10) == -1262 && Ff7BattlePrimaryEffects.ZeroBlastHeight(15, 40) == -2182 && Ff7BattlePrimaryEffects.ZeroBlastHeight(0, 85) == 0, "Bahamut ZERO shock front changed.");
        Check(Ff7BattlePrimaryEffects.ZeroSkyTilt(7 * 4096 / 15) * 2048 >> 12 == 212, "Bahamut ZERO lost its sky rotation.");
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt)
        {
            SummonPoint = (bone, offset) => Vector3.Transform(offset, Joint(bone)),
            SummonJoint = Joint
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleBahamutZero(new(), -3000, 2048);
        int[] counts = new int[35];
        int[] charges = [455, 461, 467, 471, 475, 478, 482, 485, 487, 490, 493, 495, 497, 499, 502, 504];
        int index = 0;
        int samples = 0;
        var rng = context.NextCrt;
        context = context with { NextCrt = () =>
        {
            samples++;
            return rng();
        } };
        for (int tick = 0; tick <= 772; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HideScene == (tick is >= 34 and < 655 or >= 664 and < 755), $"Bahamut ZERO background at {tick}.");
            int? expected = tick switch
            {
                394 => 0,
                429 => 560,
                502 => 812,
                665 => 832,
                666 => 887,
                694 => 1751,
                695 => 1757,
                _ => null
            };
            Check(expected == null || samples == expected, $"Bahamut ZERO sampled {samples} times at {tick}, expected {expected}.");
            foreach (var draw in state.Draws)
            {
                if (draw is Ff7BattlePrimaryZeroModelDraw item)
                {
                    counts[item.Resource]++;
                    if (item is { Resource: 10, Fade: 4096 })
                    {
                        Check(tick == charges[index++], $"Bahamut ZERO started a ring at {tick}.");
                    }
                    if (tick == 529 && item.Resource == 12)
                    {
                        Check(item.Depth == 20532 && item.Basis?.Forward == new Ff7BattleBraverPoint(4096, 0, 0), "Bahamut ZERO lost its close-up beam transform.");
                    }
                    if (tick == 514 && item.Resource == 11)
                    {
                        Check(item.Position == new Ff7BattleParticlePoint(-250, -13850, -7000), "Bahamut ZERO detached from the animated mouth.");
                    }
                }
                if (draw is Ff7BattlePrimaryZeroGroupDraw group)
                {
                    counts[group.Resource] += group.Particles.Length;
                    if (tick == 395)
                    {
                        Check(group.Particles[0] == new Ff7BattleZeroParticle(117, -1863, 41, 0), $"Bahamut ZERO first burst changed {group.Particles[0]}.");
                    }
                    if (tick == 666 && group.Resource == 20)
                    {
                        Check(group.Particles[0].Angle == 3456 && group.Particles[^1].Size == 5632, "Bahamut ZERO shock waves changed order.");
                    }
                }
            }
            if (tick is 405 or 483 or 674)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(counts[..12] is [25, 25, 25, 50, 550, 550, 110, 104, 2800, 45, 160, 90] && counts[12..23] is [70, 15, 30, 40, 115, 550, 10, 178, 75, 2820, 15] && counts[27] == 3008 && counts[34] == 756 && index == charges.Length, $"Bahamut ZERO draw counts changed {string.Join(',', counts)}.");
        Check(random.Capture().CrtSeed == 0x1108DF1C && !state.HasCallbacks && state.StageTransparency == 0, "Bahamut ZERO shifted the stream or retained effects.");
        bool reached = false;
        bool visible = false;
        bool installed = CheckSummonLayers(0x46, battle =>
        {
            if (battle.PrimaryEffects is { } primary)
            {
                reached |= primary.HideScene && primary.Draws.Any(draw => draw is Ff7BattlePrimaryZeroModelDraw { Resource: 11 });
                visible |= reached && !primary.HideScene && battle.Action?.Summon?.Age >= 771;
            }
        });
        Check(!installed || reached && visible, "Bahamut ZERO lost its beam or left the scene hidden.");

        static Matrix4x4 Joint(int bone)
        {
            Check(bone == 6, "Unexpected beam joint.");
            return Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(500, -14000, -7000);
        }
    }
}
