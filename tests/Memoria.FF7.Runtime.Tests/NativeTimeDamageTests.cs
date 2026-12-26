using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

internal static class NativeTimeDamageTests
{
    public static void Run()
    {
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleTimeDamage(new(), 0x31, new(125, -700, 900));
        Span<Ff7BattleTimeDamageVertex> grid = stackalloc Ff7BattleTimeDamageVertex[Ff7BattlePrimaryTimeDamageDraw.VertexCount];
        Span<Vector2> orbit = stackalloc Vector2[Ff7BattlePrimaryTimeDamageDraw.Segments];
        for (int tick = 0; tick <= 53; tick++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state);
            Check(state.HasCallbacks == (tick < 53) && state.ImpactTargets == (tick == 39 ? 1 : 0), $"Time Damage timing at {tick}.");
            Check(state.PositionedSounds.Count == (tick == 4 ? 1 : 0), $"Time Damage sound count at {tick}.");
            if (tick == 4)
            {
                Check(state.PositionedSounds[0] is { Sound: 385, Point: { X: 0, Y: 0, Z: 0 } }, "Time Damage hand sound.");
            }
            if (tick is 9 or 39)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            if (tick is >= 4 and < 49)
            {
                Ff7BattlePrimaryTimeDamageDraw draw = (Ff7BattlePrimaryTimeDamageDraw)state.Draws.Single();
                Check(draw.Frame == tick - 4 && draw.UsesCapture == (tick < 39) && draw.SolidHands == (tick is >= 14 and < 39), $"Time Damage layers at {tick}.");
                draw.BuildGrid(grid, 512);
                draw.BuildOrbit(orbit, 0, 512);
                Check(grid[256] == new Ff7BattleTimeDamageVertex(0, 60, 0, 60), "Time Damage boundary moved.");
                if (tick == 14)
                {
                    Check(grid[128] == new Ff7BattleTimeDamageVertex(0, 17, 0, 30) && draw.Intensity == 128 && draw.OrbitRadius == 1000, "Time Damage lens.");
                }
                if (tick == 48)
                {
                    Check(draw.OrbitRadius == 4600 && draw.Intensity == 13, "Time Damage fade.");
                }
            }
            else
            {
                Check(state.Draws.Count == 0, "Time Damage retained its clock.");
            }
        }
        Check(state.StageFade.Transparency == 0, "Time Damage retained its stage fade.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(path))
        {
            NativeSceneEffectTests.CheckInstalled(Ff7Installation.Discover(path), 0x77, null, 39, Age, [(738, 0x2D6), (739, 0x2D6), (956, 0x2D6)], checkResult: battle => battle.Actors[0].Actor.HitPoints == 9999 - 212, elapsedSeconds: 2 * 3600 + 12 * 60 + 59);
        }
    }

    private static int? Age(Ff7BattlePrimaryState state) => state.Slots.OfType<Ff7BattlePrimaryTimeDamageController>().SingleOrDefault()?.Age - 1;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidDataException(message);
        }
    }
}
