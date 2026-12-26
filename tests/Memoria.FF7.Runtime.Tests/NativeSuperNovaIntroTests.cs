using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSuperNovaIntroTests
{
    public static void Run()
    {
        CheckArena();
        CheckIntro();
        if (Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") is { Length: > 0 } path)
        {
            Ff7Installation installation = Ff7Installation.Discover(path);
            Ff7BattleSuperNovaStage stage = Ff7BattleSuperNovaStage.Load(installation);
            using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
            Ff7BattleArenaResources arena = Ff7BattleArenaResources.Load(archive, 57);
            Check(arena.StageData.Span is [4, 8, ..] && arena.Geometry.Count == 8, "Unexpected final stage type or active mesh count.");
            for (int section = 6; section <= 8; section++)
            {
                Ff7BattleSuperNovaFace[] faces = stage[section];
                PcPolygonModel mesh = arena.Geometry[section - 1].Polygon;
                Check(faces.Length == 176 && faces.Length == mesh.Polygons.Count && faces[0].A == mesh.Vertices[0], "Super Nova stage fragments did not match the live arena.");
                Check(faces[0] is { Shade: 127, A: { X: 8090, Y: 5877, Z: 0 }, B: { X: 10000, Y: 0, Z: 0 }, C: { X: 7000, Y: 0, Z: -5000 }, Center: { X: 8363, Y: 1959, Z: -1666 } }, "Super Nova changed the stage coordinates or signed centroid.");
            }
            int[] order = stage.Order(6, new Vector3(0, 0, -32000));
            Check(order.AsSpan(0, 7).SequenceEqual([61, 66, 70, 76, 80, 85, 86]) && order.AsSpan(168).SequenceEqual([151, 152, 161, 163, 169, 170, 171, 172]), "Super Nova fragment ranks diverged from the original pass.");
        }
    }

    private static void CheckArena()
    {
        Ff7BattlePrimaryState state = new();
        for (int pass = 0; pass <= 64; pass++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state);
        }
        Check(state.FinalStage.Angles(64) == new BattleRotationWords(520, 390, 260), "Final arena angles drifted before Super Nova.");
        Check(Enumerable.Range(0, Ff7BattleFinalStage.PartCount).Select(state.FinalStage.PartIndex).SequenceEqual([0, 4, 1, 2, 3, 7]), "Final arena submitted the wrong live parts.");
        state = state with { FinalStage = state.FinalStage with { Flags = 7 } };
        state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
        state = Ff7BattlePrimaryEffects.Advance(state);
        Check(state.FinalStage.Angles(state.Tick) == new BattleRotationWords(520, 390, 260) && Enumerable.Range(0, Ff7BattleFinalStage.PartCount).All(index => state.FinalStage.PartIndex(index) == -1), "Final arena did not stop on the first hidden pass.");
        state = Ff7BattlePrimaryEffects.Advance(state with { FinalStage = state.FinalStage with { Flags = 0 } });
        Check(state.FinalStage.Angles(state.Tick) == new BattleRotationWords(528, 396, 264), "Final arena did not resume after release.");
    }

    private static void CheckIntro()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, random.NextCrt);
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSuperNova(new(), 4, 7);
        for (int tick = 0; tick <= 84; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            if (tick is 63 or 64)
            {
                Check(state.Slots.OfType<Ff7BattlePrimarySuperNovaController>().Single().Age == tick - 63, "Super Nova advanced before the arena spin angles had separated.");
            }
        }
        Check(state.FinalStage is { Flags: 7, DrawFlags: 0 } && random.Capture().CrtSeed == 1, "Super Nova changed the last ordinary stage pass.");
        state = Ff7BattlePrimaryEffects.Advance(state, context);
        Check(state.FinalStage is { DrawFlags: 7, Hold: 1 } && state.Draws.Count == 5, "Super Nova changed the first opening pass.");
        Ff7BattleSuperNovaStar[] stars = state.Draws.OfType<Ff7BattlePrimarySuperNovaIntroDraw>().Single(draw => draw.Part == Ff7BattleSuperNovaIntroPart.Stars).Stars!;
        Check(stars.Length == 200 && stars[0] == new Ff7BattleSuperNovaStar(-2882, -514, 9602, 0, 2) && stars[77] == new Ff7BattleSuperNovaStar(6383, -2691, -11728, 4, 0) && stars[^1] == new Ff7BattleSuperNovaStar(12214, 6417, -5039, 1, 0), $"Super Nova lost the original star positions. {stars[0]}, {stars[77]}, {stars[^1]}.");
        for (int time = 21; time <= 1377; time++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            if (time == 110)
            {
                // Continue just the opening layers after the controller has submitted its last one.
                state = state with { Slots = state.Slots.Select(layer => layer is Ff7BattlePrimarySuperNovaIntro ? layer : null).ToArray() };
            }
            Check(state.Draws.Count == (time is < 80 or >= 110 and < 170 ? 5 : 4), $"Super Nova opening lost a layer at {time}.");
            if (time == 39)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (time == 40)
            {
                Ff7BattlePrimarySuperNovaIntroDraw layer = (Ff7BattlePrimarySuperNovaIntroDraw)state.Draws[0];
                Check(layer is { Part: Ff7BattleSuperNovaIntroPart.Fragments, Variant: 424 } && layer.Fragment(0) == (21, -600) && layer.Fragment(38) == (2, -600) && layer.Fragment(40) == (0, 0), "Restored Super Nova fragments changed roll or displacement.");
                Check(state.Draws[1] is Ff7BattlePrimarySuperNovaIntroDraw { Stars: { } saved } && saved.SequenceEqual(stars), "Restored Super Nova changed the star field.");
            }
            if (time == 140)
            {
                Check(state.Draws[0] is Ff7BattlePrimarySuperNovaIntroDraw { Part: Ff7BattleSuperNovaIntroPart.Chart, Frame: 30, Variant: 254 }, "Super Nova lost the chart brightness peak.");
            }
        }
        Check(!state.HasCallbacks && state.FinalStage.ExtraRoll == 240 && random.Capture().CrtSeed == 0xAFD940C9, "Super Nova changed star lifetime, roll or random consumption.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
