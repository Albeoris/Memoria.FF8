using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeSearchTests
{
    public static void Run()
    {
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 126, () => throw new InvalidDataException("Search consumed random data."), JointPoint: (slot, _) => new(125 + slot * 250, -700, 900));
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleSearch(new() { SearchScopeCounter = 30 }, 0, 0x10);
        int draws = 0;
        for (int tick = 0; tick < 50; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == (tick == 16 ? 0x10 : 0), $"Search contact at {tick}.");
            draws += state.Draws.Count;
            if (tick == 1)
            {
                Ff7BattlePrimaryScopeMeshDraw mesh = state.Draws.OfType<Ff7BattlePrimaryScopeMeshDraw>().First();
                Matrix4x4 transform = mesh.Mesh.Transform(mesh.Basis, mesh.Source);
                Check(mesh.Search && mesh.Mesh is { Model: 1, TransverseScale: 5120, Transparency: 3968 }, "Search used the wrong scale or shared its counter with Search Scope.");
                Check(transform.M11 * 4096 == 187 && transform.M21 * 4096 == -1914 && transform.M31 * 4096 == -305, $"Search first beam {transform}.");
                Ff7BattlePrimaryScopeSpriteDraw sprite = state.Draws.OfType<Ff7BattlePrimaryScopeSpriteDraw>().First(draw => draw.Frame == 0);
                Check(sprite.Position == new Ff7BattleBraverPoint(1122, -641, 936), $"Search first endpoint {sprite}.");
            }
            if (tick == 20)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
        }
        Check(draws == 640 && !state.HasCallbacks && state.StageTransparency == 0 && state.SearchCounter == 4 && state.SearchScopeCounter == 30, $"Search ended at {draws} draws and counter {state.SearchCounter}.");
        Ff7BattlePrimaryState again = Ff7BattlePrimaryEffects.Advance(Ff7BattlePrimaryEffects.ScheduleSearch(state, 0, 0x10), context);
        Check(again.Draws.OfType<Ff7BattlePrimaryScopeMeshDraw>().First().Mesh.Transparency == 3968, "Search lost its counter between casts.");

        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(path))
        {
            NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(path), 0x11, 98, 16, Age, [(849, 0x328)], sourcePan: true, checkResult: battle => battle.Actors[0].Actor.HitPoints == 9999);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryScopeController>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
