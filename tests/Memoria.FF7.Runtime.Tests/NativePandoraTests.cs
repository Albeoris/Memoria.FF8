using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;

internal static class NativePandoraTests
{
    public static void Run()
    {
        CheckSequence();
        NativeSharedEffectTests.CheckInstalled(0x17, null, 295, 250, Age, CheckFrame, finish: CheckDamage, fixedPan: 64, cachedSecond: 296);
    }

    private static int? Age(Ff7BattlePrimaryState primary)
    {
        return primary.Slots.OfType<Ff7BattlePrimaryPandoraController>().SingleOrDefault()?.Age - 1;
    }

    private static void CheckFrame(Ff7BattleSession battle, Ff7BattlePrimaryState state, int age)
    {
        Check(state.HideScene == (age is >= 23 and < 225), "Pandora's Box changed scene visibility.");
        if (age == 250)
        {
            Check(state.Draws.OfType<Ff7BattlePrimaryPandoraShatterDraw>().Single().Frame == 25, "Pandora's Box lost its shatter on impact.");
        }
    }

    private static void CheckDamage(Ff7BattleSession battle, Ff7BattleSnapshot initial, ushort targets)
    {
        foreach (Ff7BattleActorState actor in battle.Actors)
        {
            uint hp = initial.Actors.Single(value => value.Actor.Slot == actor.Actor.Slot).Actor.HitPoints;
            Check((actor.Actor.HitPoints < hp) == ((targets & 1 << actor.Actor.Slot) != 0), "Pandora's Box changed the wrong actor's HP.");
        }
    }

    private static void CheckSequence()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => throw new InvalidOperationException(), _ => default, _ => 490, random.NextCrt)
        {
            CurrentCamera = () => new(new(150, -1100, -6500), new(0, -620, 0))
        };
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.SchedulePandora(new(), 0x30, owner: 6);
        int[] models = new int[6];
        int lines = 0;
        int shards = 0;
        for (int tick = 0; tick <= 256; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.HasCallbacks == (tick < 256), "Pandora's Box changed its release timing.");
            Check(state.HideScene == (tick is >= 23 and < 225), "Pandora's Box changed arena visibility.");
            Check(state.ImpactTargets == (tick == 250 ? 0x30 : 0), "Pandora's Box changed impact timing.");
            Check(tick == 255 ? state.SoundReleases.SequenceEqual([new(295, 15), new(296, 15)]) : state.SoundReleases.Count == 0, "Pandora's Box did not release its cached sounds in order.");
            foreach (Ff7BattlePrimaryDraw draw in state.Draws)
            {
                Check(draw.Owner == 6, "Pandora's Box lost its draw owner.");
                switch (draw)
                {
                    case Ff7BattlePrimaryPandoraModelDraw model:
                        models[model.Model]++;
                        if (tick == 90 && model.Model == 0)
                        {
                            Check(model.Position == new Ff7BattleBraverPoint(-200, -40, 512) && model.Basis.Right == new Ff7BattleBraverPoint(0, 0, 2912), "Pandora's Box changed the question mark's first transform.");
                        }
                        if (tick == 225 && model.Model == 0)
                        {
                            Check(model.Position == new Ff7BattleBraverPoint(0, -445, 11312) && model.Basis.Right == new Ff7BattleBraverPoint(2911, 0, 17), "Pandora's Box did not stop the question mark's turn.");
                        }
                        break;
                    case Ff7BattlePrimaryPandoraLinesDraw stream:
                        int visible = stream.Stars.Count(star => star.Visible(stream.Focal));
                        Check(stream.Stars.Length <= 300 && visible > 0, "Pandora's Box emitted an invalid streak pool.");
                        lines += visible;
                        if (tick == 40)
                        {
                            Check(visible == 7 && stream.Stars[0] is { X: -855, Y: -2378, Z: 19766, Red: 123, Green: 102, Blue: 96 }, "Pandora's Box changed the first streak.");
                        }
                        break;
                    case Ff7BattlePrimaryPandoraShatterDraw shatter:
                        shards++;
                        Check(shatter.Frame == tick - 225, "Pandora's Box changed its grid timing.");
                        if (tick == 225)
                        {
                            Check(shatter.Grid.Tiles.Length == 840 && shatter.Grid.Tiles[0] == new Ff7BattlePandoraTile(11, -30, -51, -128), "Pandora's Box changed the first tile motion.");
                            Check(shatter.Grid.Spin[0] == new BattleRotationWords(28, -11, -47), "Pandora's Box changed the tile rotation bank.");
                            Check(shatter.Grid.Center(0, 0) == new Vector3(-624, -464, 2048) && shatter.Grid.Center(0, 2) == new Vector3(-864, -852, 1800), "Pandora's Box integrated gravity or depth friction in the wrong order.");
                        }
                        break;
                    default:
                        throw new InvalidOperationException("Pandora's Box emitted an unexpected packet.");
                }
            }
            if (tick is 165 or 225)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(models.SequenceEqual([136, 66, 66, 66, 51, 404]), "Pandora's Box changed model counts.");
        Check(lines == 14520 && shards == 31 && random.Capture().CrtSeed == 0xBA746A44, $"Pandora's Box changed streak count {lines}, tile passes {shards} or random stream {random.Capture().CrtSeed:X8}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
