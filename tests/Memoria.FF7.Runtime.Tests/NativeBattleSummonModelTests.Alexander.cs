using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void RunAlexander()
    {
        Ff7BattleRng random = new(new byte[3988], new(new byte[8]));
        Ff7BattlePrimaryContext context = new((_, _, _) => default, _ => default, _ => 0, random.NextCrt) { SummonRoot = () => Vector3.Zero };
        var state = Ff7BattlePrimaryEffects.ScheduleAlexander(new(), 300, 2048);
        var counts = new int[16];
        Check(Ff7BattlePrimaryEffects.AlexanderShake(5) == (-50, 0) && Ff7BattlePrimaryEffects.AlexanderShake(46) == (0, 50) && Ff7BattlePrimaryEffects.AlexanderShake(84) == (5, 0) && Ff7BattlePrimaryEffects.AlexanderShake(179) == (-40, 0), "Alexander shake axes changed.");
        for (int age = 0; age <= 298; age++)
        {
            state = Ff7BattlePrimaryEffects.Advance(state, context);
            Check(state.ImpactTargets == 0 && state.PositionedSounds.Count == 0, "Alexander duplicated a sound or contact.");
            if (age is 110 or 192 or 219 or 254)
            {
                state = JsonSerializer.Deserialize<Ff7BattlePrimaryState>(JsonSerializer.SerializeToUtf8Bytes(state))!;
            }
            foreach (var draw in state.Draws.OfType<Ff7BattlePrimaryAlexanderDraw>())
            {
                counts[draw.Resource]++;
            }
            var main = state.Slots.OfType<Ff7BattlePrimaryAlexander>().SingleOrDefault();
            if (age == 6)
            {
                Check(main!.Smoke[0] is { Point: { X: 467, Y: 0, Z: 4334 }, Age: 0, Scale: 7532 }, "Alexander first smoke packet changed.");
            }
            if (age == 144)
            {
                Check(main!.Smoke.Count(p => p.Age >= 0) == 166 && main.Rocks.Length == 0, "Alexander smoke and falling rock lifetimes changed.");
            }
            if (age == 179)
            {
                Check(main!.Smoke.Length == 40 && main.Smoke[0].Point == new Ff7BattleParticlePoint(4199, 0, 3774), "Alexander paired landing bursts changed.");
            }
            if (age == 215)
            {
                var beams = main!.Beams;
                Check(beams.Length == 62 && beams[0] == new Ff7BattleParticlePoint(-1118, 0, 6352) && beams[1] == new Ff7BattleParticlePoint(-1211, 0, 5588) && beams[31] == new Ff7BattleParticlePoint(840, 0, 7528), $"Alexander beam endpoints changed to {beams[0]}, {beams[1]}, {beams[31]}.");
            }
            if (age == 250)
            {
                Check(main!.Rocks.Length == 40 && main.Cracks.Length == 300 && main.Cracks[0] == new Ff7BattleParticlePoint(-774, 0, 4104), "Alexander explosion changed its debris or ground triangles.");
            }
            if (age == 291)
            {
                Check(main is { Cracks.Length: 0, Beams.Length: 0, Rays.Length: 0, Rocks.Length: 0, Smoke.Length: 0 }, "Alexander retained discarded layers.");
            }
            uint? seed = age switch
            {
                5 => 0x3D6C1037,
                44 => 0xB7653E35,
                75 => 0x8EDDCABE,
                105 => 0x10F7126C,
                149 => 0x2D496DC7,
                179 => 0x45F776E7,
                195 => 0x15A0DFE5,
                215 => 0xF77637AF,
                245 => 0x4BE00A3E,
                250 => 0x334CD4C4,
                _ => null
            };
            Check(seed is null || random.Capture().CrtSeed == seed, $"Alexander changed its CRT stream at {age} to {random.Capture().CrtSeed:X8}.");
        }
        Check(!state.HasCallbacks && state.StageTransparency == 0 && counts[0] == 5 && counts[1] == 25 && counts[15] == 90 && counts[3..15].All(c => c == 1), "Alexander terminal callback or model lifetime changed.");
        int last = -1;
        bool installed = CheckSummonLayers(0x41, battle =>
        {
            if (battle.PrimaryEffects is { } effects && effects.Slots.OfType<Ff7BattlePrimaryAlexander>().SingleOrDefault() is { } active)
            {
                int age = active.Age - 1;
                if (age == last)
                {
                    return;
                }
                Check(age == last + 1 && battle.Action?.Summon?.Age == age + 16, $"Alexander lost synchronization at {age}.");
                if (age == 75)
                {
                    Check(active.Rocks.Length == 3 && battle.Action?.Summon?.Model is not null, "Alexander spawned rocks before the installed model.");
                }
                last = age;
            }
        });
        if (installed)
        {
            Check(last == 297, $"Alexander stopped before party return. Last age {last}.");
            var installation = Ff7Installation.Discover(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")!);
            var geometry = Ff7PcExecutableData.LoadBattleAlexander(installation);
            Check(geometry.Surface.Faces.Length == 755 && geometry.Terrain.Position(0, 1) == new Vector3(810, 187, -3713) && geometry.Terrain.Position(0, 4) == new Vector3(810, 750, -3713) && geometry.Terrain.Position(0, 40) == new Vector3(810, 12094, -3713), "Alexander terrain interpolation changed.");
            Check(geometry.Rocks.All(mesh => mesh.Faces.Length == 20) && geometry.Ray.Faces.Length == 4, "Alexander rock or ray mesh changed.");
        }
    }
}
