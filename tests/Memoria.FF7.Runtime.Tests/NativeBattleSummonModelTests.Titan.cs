using System.Numerics;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunTitan()
    {
        int calls = 0;
        int Next() => (++calls * 97) & 32767;
        var fragments = Ff7BattlePrimaryEffects.PrepareTitan(Next);
        Check(calls == 1329 && fragments[0] == new Ff7BattleTitanFragment(0, 97, 194, 35) && fragments[171] == new Ff7BattleTitanFragment(190, 35, 132, 229), "Titan must seed both fragment banks before selecting its camera.");
        Next();
        Ff7BattlePrimaryState state = Ff7BattlePrimaryEffects.ScheduleTitan(new(), 2420, 2048, 0, fragments);
        Ff7BattlePrimaryContext context = new((_, _, point) => point, _ => default, _ => 100, Next);
        for (int time = 0; time <= 204; time++)
        {
            int before = calls;
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            int expected = time switch
            {
                >= 19 and < 60 => 15,
                99 => 76,
                >= 100 and < 163 => 16,
                >= 164 and < 170 => 50,
                _ => 0
            };
            Check(calls - before == expected, $"Unexpected Titan emissions at {time}.");
            int Count(int resource) => state.Draws.OfType<Ff7BattlePrimaryTitanDraw>().Count(draw => draw.Resource == resource);
            if (time == 19)
            {
                Check(Count(1) == 5, "Titan lost its opening dust.");
                var first = state.Draws.OfType<Ff7BattlePrimaryTitanDraw>().First(draw => draw.Resource == 1).Particle!;
                Check(first.Scale == 22805 && first.X == -356 && first.Z == -1254, $"Titan first dust is {first.X},{first.Z} at {first.Scale}.");
            }
            if (time == 99)
            {
                Check(Count(1) == 30 && Count(3) == 2, "Titan must launch both small stones and the dust burst with its second slab.");
            }
            if (time == 169)
            {
                Check(Count(2) == 60, "Titan must accumulate six impact smoke waves.");
            }
        }
        Check(calls == 3329 && !state.HasCallbacks && state.Draws.Count == 0, "Titan leaked a terrain callback or changed the CRT stream.");
        Check(Ff7BattlePrimaryEffects.TitanShake(4) == -10 && Ff7BattlePrimaryEffects.TitanShake(13) == 10 && Ff7BattlePrimaryEffects.TitanShake(14) == 0 && Ff7BattlePrimaryEffects.TitanShake(164) == -100 && Ff7BattlePrimaryEffects.TitanShake(180) == -4, "Titan camera shake changed phase.");

        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII Titan because MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        Ff7BattleTitanTerrain terrain = Ff7PcExecutableData.LoadBattleTitan(installation);
        Check(terrain.Ground.Faces.Length == 171 && terrain.Ground.Faces[0].Velocity == new Vector3(-76, -179, -50) && terrain.Slab.Faces.Length == 204 && terrain.Pit.Faces.Length == 31 && terrain.Stone.Faces.Length == 6, "Original Titan geometry changed.");
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7BattleSummonModelResources models = Ff7PcExecutableData.LoadSummonModels(installation);
        Ff7BattleSummonCameraResources cameras = Ff7PcExecutableData.LoadBattleActorModelResources(installation).SummonCameras!;
        int layers = 0;
        bool airborne = false;
        bool reset = false;
        RunCast(installation, original, models, cameras, 0x3C, battle =>
        {
            if (battle.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryTitanController>().FirstOrDefault() is not { } titan)
            {
                return;
            }
            foreach (var draw in battle.PrimaryEffects.Draws.OfType<Ff7BattlePrimaryTitanDraw>())
            {
                layers |= 1 << draw.Resource;
            }
            if (titan.Actors.Length != 0)
            {
                var actor = titan.Actors[0];
                Vector3 p = battle.VisualPlacement(actor.Slot).Position;
                airborne |= titan.Age == 132 && p.Y < actor.Position.Y;
                reset |= titan.Age == 165 && p == actor.Position.Position;
            }
        });
        Check(layers == 15 && airborne && reset, $"Titan layers or target placement incomplete ({layers}, {airborne}, {reset}).");
        Console.WriteLine("PASS installed FFVII Titan");
    }
}
