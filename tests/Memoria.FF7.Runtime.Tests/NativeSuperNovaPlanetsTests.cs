using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeSuperNovaPlanetsTests
{
    private const string Directory = "ff7/data/battle/weapon/s_nova/";

    public static void Run()
    {
        VerifyTimeline();
        VerifyOrbits();
        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            Ff7Installation installation = Ff7Installation.Discover(path);
            VerifyResources(installation);
        }
    }

    private static void VerifyTimeline()
    {
        int calls = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, () => ++calls * 97 & 32767);
        Ff7BattlePrimaryCallback?[] slots = new Ff7BattlePrimaryCallback?[Ff7BattlePrimaryEffects.Capacity];
        slots[1] = new Ff7BattlePrimarySuperNovaController(4, 7) { Age = 161, Owner = 3 };
        Ff7BattlePrimaryState state = new() { Slots = slots };
        int[] counts = new int[54];
        for (int time = 160; time < 710; time++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Ff7BattlePrimarySuperNovaPlanetDraw[] batch = state.Draws.OfType<Ff7BattlePrimarySuperNovaPlanetDraw>().ToArray();
            foreach (Ff7BattlePrimarySuperNovaPlanetDraw draw in batch)
            {
                counts[draw.Resource]++;
            }
            if (time == 209)
            {
                Check(batch.Length == 4 && batch.All(draw => draw is { Resource: 50, Weight: 34, Position.X: -1149 }), "Super Nova changed the formula timing or drag.");
            }
            if (time == 225)
            {
                Check(batch.Length == 4 && batch[^1] is { Resource: 52, Frame: 3, Position.Y: 260 }, "Super Nova changed the last formula.");
            }
            if (time == 235)
            {
                Ff7BattlePrimarySuperNovaPlanetDraw[] pair = batch.Where(draw => draw.Resource == 48).ToArray();
                Check(pair is [{ Basis.Right: { X: -4095, Y: 0, Z: 74 }, Basis.Up.Z: -1830, Weight: 64 }, { Basis.Right.X: -2730 }], $"Super Nova changed the paired comet bases {pair[0].Basis}.");
            }
            if (time == 403)
            {
                Ff7BattlePrimarySuperNovaPlanetDraw galaxy = batch.First(draw => draw.Resource == 47);
                Check(galaxy is { Basis.Right: { X: -11907, Y: -2313, Z: -17487 }, Basis.Forward.X: -16910 }, $"Super Nova changed the galaxy basis {galaxy.Basis}.");
            }
            if (time is 530 or 531)
            {
                Check(batch[0] is { Resource: 1 } && batch[0].Frame == time - 530, "Super Nova changed Pluto's first displacement.");
            }
            if (time == 615)
            {
                Check(batch.Length == 35 && batch[0] is { Resource: 4, Position: { X: 1847, Y: 765, Z: 2000 }, Basis.Right.X: -18683 }, "Super Nova changed the Saturn ring transform.");
                Check(batch[1] is { Resource: 5, Position: { X: -418, Y: -504, Z: 1388 } } && batch[^3] is { Position: { X: 3272, Y: 1114, Z: 2472 } }, $"Super Nova changed its ice field {batch[1].Position}, {batch[^3].Position}.");
                Check(batch[^2] is { Resource: 48, Position: { X: -15235, Y: -6309, Z: -4461 }, Basis.Right: { X: 9405, Y: 0, Z: -17898 } }, $"Super Nova changed the ring comet {batch[^2]}.");
            }
            if (time == 659)
            {
                Check(batch.Single(draw => draw.Resource == 8).Scale == 0, "Super Nova changed the first burst.");
                state = Restore(state);
            }
            if (time == 660)
            {
                Check(batch.Any(draw => draw is { Resource: 8, Scale: 1024 }), "Super Nova lost the restored burst.");
            }
        }
        Check(!state.Slots.OfType<Ff7BattlePrimarySuperNovaPlanet>().Any() && calls == 192, $"Super Nova retained a planet callback or consumed {calls} CRT draws.");
        Check(counts[50] == 140 && counts[52] == 120 && counts[51] == 30 && counts[53] == 30 && counts[46] == 60, "Super Nova changed its formula and caption counts.");
        Check(counts[48] == 720 && counts[47] == 135 && counts[1] == 83 && counts[2] == 48 && counts[3] == 48 && counts[4] == 95 && counts[5] + counts[6] + counts[7] == 2176 && counts[8] == 896, $"Super Nova emitted {string.Join(',', counts)}.");
    }

    private static void VerifyOrbits()
    {
        int sample = 0;
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, () => throw new InvalidOperationException())
        {
            SuperNovaProjection = () => (new(-68, -2968, -14049), new((short)++sample, 0, 25))
        };
        Ff7BattlePrimaryCallback?[] slots = new Ff7BattlePrimaryCallback?[Ff7BattlePrimaryEffects.Capacity];
        slots[0] = new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Planet, 28, new(0, 0, 900));
        slots[1] = new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Sort, 28, new(0, 0, 900), Frame: 0);
        slots[2] = new Ff7BattlePrimarySuperNovaPlanet(Ff7BattleSuperNovaPlanetPart.Jupiter, 9, new(0, 0, 0));
        Ff7BattlePrimaryState state = new() { Slots = slots };
        for (int tick = 0; tick <= 138; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            if (tick == 3)
            {
                state = Restore(state);
            }
            Check((state.Slots[1] is not null) == (tick < 5), "Super Nova changed the number of sorting passes.");
            if (tick < 90)
            {
                Ff7BattlePrimarySuperNovaPlanetDraw first = (Ff7BattlePrimarySuperNovaPlanetDraw)state.Draws[0];
                Check(first.Resource == 28 && first.Frame == Math.Max(0, tick - 30), "Super Nova changed the Mercury breakup.");
                if (tick == 31)
                {
                    Check(first.Ranking is { First.X: -67, Third.X: -65, Fifth: { X: -63, Y: -2968, Z: -14024 } }, "Super Nova lost the projection samples.");
                }
            }

            Ff7BattlePrimarySuperNovaPlanetDraw last = (Ff7BattlePrimarySuperNovaPlanetDraw)state.Draws[^1];
            Check(last.Resource == 9 && last.Frame == (tick <= 70 ? 0 : 256 - Math.Max(1, 256 >> Math.Min(8, tick - 70))), "Super Nova changed Jupiter's displacement.");
            if (tick == 71)
            {
                Check(last is { Basis.Right.X: -16512, Basis.Up.Y: 16512, Basis.Forward.Z: -16512 }, "Super Nova changed Jupiter's scale.");
            }
        }
        Check(sample == 5 && !state.HasCallbacks, "Super Nova did not release its planet layers.");
    }

    private static void VerifyResources(Ff7Installation installation)
    {
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleEffectModel model = Ff7BattleEffectModel.Read(archive, Directory, "jupiter1.rsd", vertexScale: 25);
        var vertices = Ff7PcExecutableData.LoadBattleSuperNovaJupiter(installation, model.Mesh);
        Check(vertices.Length == 1080 && model.Mesh.Vertices.Count == vertices.Length, "Super Nova lost the original Jupiter geometry.");
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 point = model.Mesh.Vertices[i];
            Check(vertices[i].Interpolate(0) == new Vector3((int)point.X, (int)point.Y, (int)point.Z), $"Super Nova changed the Jupiter vertex order at {i}.");
        }
        Check(vertices[7].Interpolate(128) == new Vector3(0, -61, -53) && vertices[22].Interpolate(128) == new Vector3(0, 61, -53), "Super Nova changed signed Jupiter displacement.");
        Ff7BattleSuperNovaFace[] pluto = Ff7PcExecutableData.LoadBattleSuperNovaPlanet(installation, 1);
        Ff7BattleSuperNovaFace[] mercury = Ff7PcExecutableData.LoadBattleSuperNovaPlanet(installation, 28);
        Ff7BattleSuperNovaFace[] venus = Ff7PcExecutableData.LoadBattleSuperNovaPlanet(installation, 29);
        Check(pluto.Length == 512 && pluto[0].A == new Vector3(101, -101, -67) && pluto[0].UvA == new Vector2(204, 47), "Invalid Super Nova Pluto fragments.");
        Check(mercury.Length == 320 && venus.Length == 320 && mercury[0].UvA == new Vector2(95, 16) && venus[0].UvA == new Vector2(95, 17), "Super Nova changed its planet texture windows.");
        int[] first = Ff7BattleSuperNovaStage.Order(mercury, new(-32000, 0, 0), new(-68, -2968, -14024));
        int[] second = Ff7BattleSuperNovaStage.Order(venus, new(0, 0, 32000), new(-18, -2968, -14052));
        Check(first.AsSpan(0, 7).SequenceEqual([38, 131, 276, 307, 120, 130, 36]) && second.AsSpan(0, 7).SequenceEqual([32, 149, 270, 309, 147, 154, 138]), "Super Nova changed its orbital fragment ranks.");
    }

    private static Ff7BattlePrimaryState Restore(Ff7BattlePrimaryState state) => JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
